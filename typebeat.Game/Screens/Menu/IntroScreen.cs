// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using JetBrains.Annotations;
using osu.Framework.Allocation;
using osu.Framework.Platform;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Overlays.Volume;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Backgrounds;
using osuTK;
using osuTK.Graphics;
using Realms;

namespace typebeat.Game.Screens.Menu
{
    public abstract partial class IntroScreen : StartupScreen
    {
        /// <summary>
        /// Whether we have loaded the menu previously.
        /// </summary>
        public bool DidLoadMenu { get; private set; }

        protected IBindable<bool> MenuMusic { get; private set; }

        private WorkingBeatmap initialBeatmap;

        /// <summary>
        /// The beatdrop timestamp (ms) of <see cref="initialBeatmap"/>, when one was selected.
        /// </summary>
        private double? beatdropTime;

        /// <summary>
        /// Whether a beatmap from the intro pool was selected to soundtrack the intro.
        /// When false, the intro runs silent.
        /// </summary>
        protected bool HasBeatdropTrack => beatdropTime != null;

        /// <summary>
        /// The words sung in <see cref="initialBeatmap"/>, on the song's clock. Empty with no beatdrop map, or one without lyrics.
        /// </summary>
        private IReadOnlyList<SungWord> beatdropWords = Array.Empty<SungWord>();

        protected ITrack Track { get; private set; }

        private const int exit_delay = 3000;

        /// <summary>
        /// How long quitting takes to fade the game and the music out before it closes. This is the short
        /// fade osu! used when its outro voice was off; with the voice gone (backlog 483) it is the only one.
        /// </summary>
        public const double EXIT_FADE_DURATION = 500;

        protected override bool PlayExitSound => false;

        private LeasedBindable<WorkingBeatmap> beatmap;

        private OsuScreen nextScreen;

        [Resolved]
        private MusicController musicController { get; set; }

        [CanBeNull]
        private readonly Func<OsuScreen> createNextScreen;

        protected override BackgroundScreen CreateBackground() => new BackgroundScreenDefault
        {
            Colour = Color4.Black
        };

        public override bool? AllowGlobalTrackControl => false;

        protected IntroScreen([CanBeNull] Func<MainMenu> createNextScreen = null)
        {
            this.createNextScreen = createNextScreen;
        }

        [Resolved]
        private BeatmapManager beatmaps { get; set; }

        [Resolved]
        private Storage storage { get; set; }

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config, RealmAccess realm)
        {
            // prevent user from changing beatmap while the intro is still running.
            beatmap = Beatmap.BeginLease(false);

            // There is no intro or exit voice (osu!'s "welcome" and "seeya", supporter variants
            // included): the "Interface voices" setting that gated them was removed in backlog 483,
            // and the game never plays a voice clip on start or quit.
            MenuMusic = config.GetBindable<bool>(OsuSetting.MenuMusic);

            // The editor's beatdrop demo reboots the game and parks a handoff naming the map it wants
            // heard (see IntroBeatdropDemo). Consuming it here reads and CLEARS it in one step, so the
            // launch after a demo is an ordinary one again. A handoff that is stale, corrupt, or names a
            // map that has since gone away resolves to nothing and falls straight through to the pool.
            var demo = IntroBeatdropDemo.Consume(storage);

            // The demo goes through the same set resolution as a real intro (IntroBeatdropPool.PickFromSet),
            // so it plays what the pool would play for this set: the highest star difficulty that declares a
            // beatdrop. The demoed difficulty's own beatdrop is taken from the handoff (the value that was on
            // screen in the editor) rather than re-read from its file.
            var demoPick = IntroBeatdropDemo.Resolve(demo, id => realm.Run(r =>
            {
                var demoInfo = r.Find<BeatmapInfo>(id);

                if (demoInfo?.BeatmapSet == null)
                    return null;

                // Membership is passed as an opt-in: a demo overrules the pool (see below).
                var pick = pickFromSet(demoInfo.BeatmapSet, true, demoInfo.ID, demo!.DropTime);
                return pick == null ? null : Tuple.Create(pick.Value.Difficulty, pick.Value.DropTime);
            }));

            if (demoPick != null)
            {
                // A demo overrules everything the pool would have decided: intro pool membership
                // (BeatmapSetInfo.IntroPoolInclusion, the song select "Use on game intro" toggle) is
                // neither read nor written, the anti-repeat history is left alone because a demo is not a
                // real intro appearance, and MenuMusic is ignored because a silent demo demos nothing.
                initialBeatmap = demoPick.Item1;
                beatdropTime = demoPick.Item2;
                Logger.Log($"Intro beatdrop demo: {initialBeatmap.Metadata.Artist} - {initialBeatmap.Metadata.Title} [{initialBeatmap.BeatmapInfo.DifficultyName}] (drop at {beatdropTime:0}ms)");
            }
            // The intro is soundtracked by a random user beatmap from the intro pool (by default the
            // maps that declare an intro beatdrop, see IntroBeatdropPool): subclasses start the track
            // so the drop lands exactly on the menu reveal. No candidates (or menu music disabled)
            // -> silent intro.
            else if (MenuMusic.Value)
            {
                var recentlyPlayed = readBeatdropHistory();
                Guid selectedSetId = Guid.Empty;

                realm.Run(r =>
                {
                    var usableBeatmapSets = r.All<BeatmapSetInfo>().Where(s => !s.DeletePending && !s.Protected).AsRealmCollection();

                    // Human-feeling shuffle (à la Spotify): rather than a uniform random pick (which
                    // happily repeats the same map two launches running), we bias away from what was
                    // recently played. Unplayed maps come first in a fresh random order; recently-played
                    // ones are pushed to the back, oldest-first, so the most recent map is dead last and
                    // only resurfaces when nothing else is in the pool. Taking the first pool member in
                    // this order therefore avoids repeats whenever the library allows it, and non-members
                    // only cost a decode along the way.
                    int recencyOf(BeatmapSetInfo s) => recentlyPlayed.IndexOf(s.ID.ToString());

                    var ordered = usableBeatmapSets.AsEnumerable()
                                                   .OrderBy(s => recencyOf(s) < 0 ? 0 : 1)
                                                   .ThenByDescending(s => recencyOf(s) < 0 ? RNG.Next() : recencyOf(s))
                                                   .ToList();

                    foreach (var setInfo in ordered)
                    {
                        // A set the stored facts already rule out (a set-level false, or every difficulty
                        // processed and none declaring a beatdrop) costs no decode at all. Only a set that
                        // may be a member, or cannot be known without one, goes on to be decoded.
                        if (IntroBeatdropPool.StoredCandidacy(setInfo.IntroPoolInclusion, setInfo.Beatmaps) == false)
                            continue;

                        // Per SET: an explicit set-level false costs no decode; otherwise the set's
                        // difficulties are decoded highest star first and the walk stops at the first
                        // beatdrop, which is the one that plays (see IntroBeatdropPool.PickFromSet).
                        var pick = pickFromSet(setInfo, setInfo.IntroPoolInclusion);

                        if (pick == null)
                            continue;

                        initialBeatmap = pick.Value.Difficulty;
                        beatdropTime = pick.Value.DropTime;
                        selectedSetId = setInfo.ID;
                        break;
                    }
                });

                if (initialBeatmap != null)
                {
                    writeBeatdropHistory(selectedSetId, recentlyPlayed);
                    Logger.Log($"Intro beatdrop track: {initialBeatmap.Metadata.Artist} - {initialBeatmap.Metadata.Title} (drop at {beatdropTime:0}ms)");
                }
                else
                    Logger.Log("No intro pool candidates; intro will run silent.");
            }

            if (initialBeatmap != null)
                beatdropWords = sungWordsOf(initialBeatmap);

            AddInternal(new ScrollAdjustsVolume());
        }

        private static IReadOnlyList<SungWord> sungWordsOf(WorkingBeatmap working)
        {
            try
            {
                return working.BeatmapInfo.Ruleset.CreateInstance().GetSungWords(working.Beatmap);
            }
            catch (Exception e)
            {
                // The intro then plays without the lyrics rather than holding up startup.
                Logger.Log($"Could not read the intro beatdrop map's lyrics: {e.Message}");
                return Array.Empty<SungWord>();
            }
        }

        /// <summary>
        /// The words sung in the beatdrop map, on the intro's own clock when it starts the track with
        /// <see cref="StartBeatdropTrack"/> and the same <paramref name="dropTime"/>. Empty when no beatdrop map was
        /// selected, or it has no lyrics.
        /// </summary>
        protected IReadOnlyList<SungWord> BeatdropWords(double dropTime)
        {
            if (beatdropTime is not double drop)
                return Array.Empty<SungWord>();

            return beatdropWords.Select(w => w with { StartTime = w.StartTime + dropTime - drop, EndTime = w.EndTime + dropTime - drop }).ToList();
        }

        /// <summary>
        /// Resolves one set through <see cref="IntroBeatdropPool.PickFromSet{TIn,TOut}"/>, decoding its
        /// difficulties through <see cref="beatmaps"/>. An unreadable or corrupt difficulty is skipped rather
        /// than allowed to block startup.
        /// </summary>
        /// <param name="setInfo">The set, live in realm.</param>
        /// <param name="inclusion">The set's intro pool override.</param>
        /// <param name="overrideBeatmapId">A difficulty whose beatdrop is supplied by the caller rather than read from its file (the demo).</param>
        /// <param name="overrideDropTime">That difficulty's beatdrop.</param>
        private (WorkingBeatmap Difficulty, double DropTime)? pickFromSet(BeatmapSetInfo setInfo, bool? inclusion, Guid? overrideBeatmapId = null, double overrideDropTime = 0)
            => IntroBeatdropPool.PickFromSet<BeatmapInfo, WorkingBeatmap>(setInfo.Beatmaps, b => b.StarRating, inclusion, beatmapInfo =>
            {
                try
                {
                    var working = beatmaps.GetWorkingBeatmap(beatmapInfo);

                    // GetWorkingBeatmap hands back the dummy rather than null for a map it cannot read.
                    if (working is DummyWorkingBeatmap)
                        return null;

                    double? drop = beatmapInfo.ID == overrideBeatmapId ? overrideDropTime : working.Beatmap.IntroBeatdropTime;
                    return (working, drop, beatmapInfo.Metadata.PreviewTime);
                }
                catch
                {
                    // an unreadable/corrupt map shouldn't block startup, try the next one.
                    return null;
                }
            });

        private const string beatdrop_history_filename = "intro_beatdrop_history.txt";

        /// <summary>
        /// How many recently-played beatdrop maps to remember and steer away from. Kept modest so
        /// a small flagged library still cycles rather than starving.
        /// </summary>
        private const int beatdrop_history_size = 8;

        /// <summary>
        /// The set IDs of recently-chosen intro beatdrop maps, most-recent first. Used to bias the
        /// intro shuffle away from immediate repeats (see the selection in <see cref="load"/>).
        /// </summary>
        private List<string> readBeatdropHistory()
        {
            try
            {
                if (!storage.Exists(beatdrop_history_filename))
                    return new List<string>();

                using var stream = storage.GetStream(beatdrop_history_filename);
                using var reader = new StreamReader(stream);

                return reader.ReadToEnd()
                             .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        private void writeBeatdropHistory(Guid selectedSetId, List<string> previous)
        {
            try
            {
                var updated = new List<string> { selectedSetId.ToString() };
                updated.AddRange(previous);

                updated = updated.Distinct().Take(beatdrop_history_size).ToList();

                using var stream = storage.CreateFileSafely(beatdrop_history_filename);
                using var writer = new StreamWriter(stream);

                foreach (string id in updated)
                    writer.WriteLine(id);
            }
            catch
            {
                // history is a best-effort nicety; failing to persist it just means the next
                // intro might repeat, which is harmless.
            }
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);
            ensureEventuallyArrivingAtMenu();
        }

        [Resolved]
        private INotificationOverlay notifications { get; set; }

        private void ensureEventuallyArrivingAtMenu()
        {
            // This intends to handle the case where an intro may get stuck.
            // Historically, this could happen if the host system's audio device is in a state it can't
            // play audio, causing a clock to never elapse time and the intro to never end.
            //
            // This safety measure gives the user a chance to fix the problem from the settings menu.
            Scheduler.AddDelayed(() =>
            {
                if (DidLoadMenu)
                    return;

                PrepareMenuLoad();
                LoadMenu();

                if (!Debugger.IsAttached)
                {
                    notifications.Post(new SimpleErrorNotification
                    {
                        Text = NotificationsStrings.AudioPlaybackIssue
                    });
                }
            }, 8000);
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            this.FadeIn(300);

            ApplyToBackground(b => b.FadeColour(Color4.Black, 100));

            var track = musicController.CurrentTrack;

            // ensure the track doesn't change or loop as we are exiting.
            track.Looping = false;
            Beatmap.Disabled = true;

            // we also handle the exit transition: no outro voice (see load), so a simple fade out.
            track.VolumeTo(0, EXIT_FADE_DURATION, Easing.Out);

            //don't want to fade out completely else we will stop running updates.
            Game.FadeTo(0.01f, EXIT_FADE_DURATION).OnComplete(_ => this.Exit());

            base.OnResuming(e);
        }

        private bool backgroundFaded;

        protected void FadeInBackground(float duration = 0)
        {
            ApplyToBackground(b => b.FadeColour(Color4.White, duration));
            backgroundFaded = true;
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            base.OnSuspending(e);
            initialBeatmap = null;

            if (!backgroundFaded)
                FadeInBackground(200);
        }

        protected void StartTrack()
        {
            var drawableTrack = musicController.CurrentTrack;

            initialBeatmap?.PrepareTrackForPreview(false, -2600);

            drawableTrack.VolumeTo(0f);
            drawableTrack.Restart();
            drawableTrack.VolumeTo(1, 2600, Easing.InCubic);
        }

        /// <summary>
        /// Starts the selected beatdrop beatmap's track, timed so the beatdrop lands
        /// <paramref name="dropTime"/> ms from now, the moment the intro animation reveals the
        /// menu. If the drop sits earlier in the song than <paramref name="dropTime"/>, playback
        /// is instead delayed (silence first) so the drop still lands on cue.
        /// No-op when no beatdrop beatmap was selected (<see cref="HasBeatdropTrack"/>).
        /// </summary>
        protected void StartBeatdropTrack(double dropTime)
        {
            if (beatdropTime is not double drop)
                return;

            double seekTime = drop - dropTime;
            double startDelay = 0;

            if (seekTime < 0)
            {
                startDelay = -seekTime;
                seekTime = 0;
            }

            // Ramp in over the available lead time but settle at full volume comfortably
            // before the drop, so the drop itself is never mid-fade.
            double rampTime = Math.Clamp(dropTime - startDelay - 250, 0, 2200);
            double seek = seekTime;

            Scheduler.AddDelayed(() =>
            {
                var drawableTrack = musicController.CurrentTrack;

                Track.RestartPoint = seek;
                drawableTrack.VolumeTo(0.3f);
                drawableTrack.Restart();
                drawableTrack.VolumeTo(1, rampTime, Easing.InCubic);
            }, startDelay);
        }

        protected override void LogoArriving(OsuLogo logo, bool resuming)
        {
            base.LogoArriving(logo, resuming);

            logo.Colour = Color4.White;
            logo.Triangles = false;
            logo.Ripple = false;

            if (!resuming)
            {
                // Null when the intro pool is empty (or menu music is disabled): the intro
                // then runs on the default (silent) beatmap.
                if (initialBeatmap != null)
                    beatmap.Value = initialBeatmap;
                Track = beatmap.Value.Track;

                // ensure the track starts at maximum volume
                musicController.CurrentTrack.FinishTransforms();

                logo.MoveTo(new Vector2(0.5f));
                logo.ScaleTo(Vector2.One);
                logo.Hide();
            }
            else
            {
                const int quick_appear = 350;
                int initialMovementTime = logo.Alpha > 0.2f ? quick_appear : 0;

                logo.MoveTo(new Vector2(0.5f), initialMovementTime, Easing.OutQuint);

                logo
                    .ScaleTo(1, initialMovementTime, Easing.OutQuint)
                    .FadeIn(quick_appear, Easing.OutQuint)
                    .Then()
                    .RotateTo(20, exit_delay * 1.5f)
                    .FadeOut(exit_delay);
            }
        }

        protected void PrepareMenuLoad()
        {
            if (nextScreen != null)
                return;

            nextScreen = createNextScreen?.Invoke();

            if (nextScreen != null)
                LoadComponentAsync(nextScreen);
        }

        protected void LoadMenu()
        {
            if (DidLoadMenu)
                return;

            beatmap.Return();

            DidLoadMenu = true;
            if (nextScreen != null)
                this.Push(nextScreen);
        }
    }
}
