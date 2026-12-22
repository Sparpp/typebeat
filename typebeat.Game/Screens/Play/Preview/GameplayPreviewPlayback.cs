// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Textures;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Backgrounds;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Backgrounds;
using typebeat.Game.Skinning;
using osuTK;

namespace typebeat.Game.Screens.Play.Preview
{
    /// <summary>
    /// A demo beatmap played by autoplay on a loop, drawn the way gameplay draws it (backlog 586): the beatmap's
    /// background, dimmed and blurred as the game config in its dependencies says, and the drawable ruleset over it.
    /// No HUD, no storyboard, no sound. Rulesets build their <see cref="Ruleset.CreateGameplayPreview"/> from it.
    ///
    /// <para>It keeps everything to itself. The beatmap, ruleset and mods bindables its content sees are its own; its
    /// clock is a stopwatch of its own, so no track and no music is involved; the drawable ruleset's audio is muted
    /// and the ruleset is told it is a preview (<see cref="DrawableRuleset.IsGameplayPreview"/>); and the replay it
    /// plays is generated in memory, never stored, submitted or sent anywhere.</para>
    ///
    /// <para>LOOPING. When the demo reaches its end its clock goes back to the start in one step. Frame-stable
    /// playback is off (as <see cref="Player"/> turns it off for a skip), so the ruleset re-reads its replay at the new
    /// time at once instead of walking back through every frame in between. Nothing is lost by it: a replay is fed
    /// frame by frame at each frame's own time, however far a tick moves. The gameplay fades out before the jump and
    /// back in after it.</para>
    ///
    /// <para>A STILL (<see cref="Still"/>) shows one moment of a real map instead, held there: its clock never runs, and the
    /// map's own background and files (a lyric font it bundles) come from the working beatmap it is a copy of. It stands in for
    /// the whole screen, so its gameplay is laid out in the container <see cref="Player"/> lays gameplay out in: not scaled by the
    /// "UI scaling" setting, as the screens around it are, and in the part of the screen the player gives gameplay.</para>
    /// </summary>
    public partial class GameplayPreviewPlayback : CompositeDrawable
    {
        /// <summary>The demo beatmap's background: the game's default beatmap background.</summary>
        public const string BACKGROUND_TEXTURE = @"Backgrounds/bg1";

        private const double loop_fade_duration = 250;

        private readonly Ruleset ruleset;
        private readonly IBeatmap beatmap;
        private readonly IReadOnlyList<Mod> mods;
        private readonly double loopStart;
        private readonly double loopEnd;
        private readonly WorkingBeatmap? source;
        private readonly bool still;

        private readonly StopwatchClock stopwatch = new StopwatchClock();
        private readonly Bindable<double> dimLevel = new Bindable<double>();
        private readonly Bindable<double> blurLevel = new Bindable<double>();
        private readonly BindableDouble muted = new BindableDouble();

        private DependencyContainer dependencies = null!;
        private Background background = null!;
        private Container gameplay = null!;
        private Score? autoplay;
        private bool fadingOut;

        /// <summary>The drawable ruleset playing the demo, created when this loads.</summary>
        public DrawableRuleset DrawableRuleset { get; private set; } = null!;

        /// <summary>The demo's own time, from <c>loopStart</c> up to <c>loopEnd</c> and round again.</summary>
        public double CurrentTime => stopwatch.CurrentTime;

        /// <summary>Test seam: moves the demo's clock to <paramref name="time"/>, so a test need not wait a whole loop.</summary>
        internal void Seek(double time) => stopwatch.Seek(time);

        /// <param name="ruleset">The ruleset the demo is played in.</param>
        /// <param name="beatmap">The demo beatmap, not yet converted. It is this preview's from now on: its metadata names the background.</param>
        /// <param name="mods">The mods the demo is played and autoplayed under.</param>
        /// <param name="loopStart">The time the demo starts from, and goes back to.</param>
        /// <param name="loopEnd">The time it goes back at.</param>
        public GameplayPreviewPlayback(Ruleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod> mods, double loopStart, double loopEnd)
            : this(ruleset, beatmap, null, mods, loopStart, loopEnd, false)
        {
        }

        /// <summary>A still of <paramref name="beatmap"/> at <paramref name="time"/>, as gameplay would show it then.</summary>
        /// <param name="ruleset">The ruleset it is played in.</param>
        /// <param name="beatmap">The beatmap, not yet converted: a copy of <paramref name="source"/>'s, which this preview owns from now on.</param>
        /// <param name="source">The working beatmap it is a copy of, which gives the background and the files.</param>
        /// <param name="mods">The mods it is played and autoplayed under.</param>
        /// <param name="time">The moment shown.</param>
        public static GameplayPreviewPlayback Still(Ruleset ruleset, IBeatmap beatmap, WorkingBeatmap source, IReadOnlyList<Mod> mods, double time)
            => new GameplayPreviewPlayback(ruleset, beatmap, source, mods, time, double.PositiveInfinity, true);

        private GameplayPreviewPlayback(Ruleset ruleset, IBeatmap beatmap, WorkingBeatmap? source, IReadOnlyList<Mod> mods, double loopStart, double loopEnd, bool still)
        {
            if (loopEnd <= loopStart)
                throw new ArgumentException($"The loop must end after it starts ({loopStart} to {loopEnd}).", nameof(loopEnd));

            this.source = source;
            this.still = still;
            this.ruleset = ruleset;
            this.beatmap = beatmap;
            this.mods = mods;
            this.loopStart = loopStart;
            this.loopEnd = loopEnd;

            RelativeSizeAxes = Axes.Both;
            stopwatch.Seek(loopStart);
        }

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent) =>
            dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config, AudioManager audio, LargeTextureStore textures)
        {
            // Naming the background is also what tells a ruleset there is something to see behind its stage: type!beat
            // lays a readability scrim over a beatmap's background and covers a beatmap that has none.
            // A still keeps its map's own background.
            if (source == null)
                beatmap.BeatmapInfo.Metadata.BackgroundFile = BACKGROUND_TEXTURE;

            var working = new PreviewWorkingBeatmap(beatmap, audio, textures, source);
            var playable = working.GetPlayableBeatmap(ruleset.RulesetInfo, mods);

            var workingBindable = new Bindable<WorkingBeatmap>(working);
            var rulesetBindable = new Bindable<RulesetInfo>(ruleset.RulesetInfo);
            var modsBindable = new Bindable<IReadOnlyList<Mod>>(mods);

            dependencies.CacheAs<IBindable<WorkingBeatmap>>(workingBindable);
            dependencies.CacheAs(workingBindable);
            dependencies.CacheAs<IBindable<RulesetInfo>>(rulesetBindable);
            dependencies.CacheAs(rulesetBindable);
            dependencies.CacheAs<IBindable<IReadOnlyList<Mod>>>(modsBindable);
            dependencies.CacheAs(modsBindable);

            DrawableRuleset = ruleset.CreateDrawableRulesetWith(playable, mods);
            DrawableRuleset.IsGameplayPreview = true;
            DrawableRuleset.FrameStablePlayback = false;
            DrawableRuleset.Audio.AddAdjustment(AdjustableProperty.Volume, muted);

            autoplay = ruleset.GetAutoplayMod()?.CreateScoreFromReplayData(playable, mods);

            config.BindWith(OsuSetting.DimLevel, dimLevel);
            config.BindWith(OsuSetting.BlurLevel, blurLevel);

            gameplay = still ? new ScalingContainer(ScalingMode.Gameplay) : new Container { RelativeSizeAxes = Axes.Both };
            gameplay.Child = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Clock = new FramedClock(stopwatch),
                Child = DrawableRuleset,
            };

            InternalChildren = new Drawable[]
            {
                background = new BeatmapBackground(working, BACKGROUND_TEXTURE),
                gameplay,
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Before the drawable ruleset completes its own load (a parent completes first), as Player attaches a replay:
            // a ruleset that takes the keyboard or the OS text input for live play sees from the start that it is not live.
            if (autoplay != null)
                DrawableRuleset.SetReplayScore(autoplay);

            dimLevel.BindValueChanged(_ => updateBackground());
            blurLevel.BindValueChanged(_ => updateBackground(), true);

            if (!still)
                stopwatch.Start();
        }

        protected override void Update()
        {
            base.Update();

            if (still)
                return;

            // Ahead of the children, which take their time from the stopwatch when they update.
            if (stopwatch.CurrentTime >= loopEnd)
            {
                stopwatch.Seek(loopStart);
                fadingOut = false;
                gameplay.FadeIn(loop_fade_duration);
            }
            else if (!fadingOut && stopwatch.CurrentTime >= loopEnd - loop_fade_duration)
            {
                fadingOut = true;
                gameplay.FadeOut(loop_fade_duration);
            }
        }

        // As gameplay treats a beatmap's background (UserDimContainer, BackgroundScreenBeatmap).
        private void updateBackground()
        {
            background.Colour = OsuColour.Gray(1f - (float)dimLevel.Value);
            background.BlurTo(new Vector2((float)blurLevel.Value * BackgroundScreenBeatmap.USER_BLUR_FACTOR));
        }

        /// <summary>
        /// The beatmap as a working beatmap: a demo has the default background and no files, a still its source's background
        /// and files; neither has a track or a skin of its own.
        /// </summary>
        private class PreviewWorkingBeatmap : WorkingBeatmap
        {
            private readonly IBeatmap beatmap;
            private readonly TextureStore textures;
            private readonly WorkingBeatmap? source;

            public PreviewWorkingBeatmap(IBeatmap beatmap, AudioManager audio, TextureStore textures, WorkingBeatmap? source)
                : base(beatmap.BeatmapInfo, audio)
            {
                this.beatmap = beatmap;
                this.textures = textures;
                this.source = source;
            }

            protected override IBeatmap GetBeatmap() => beatmap;

            public override Texture GetBackground() => source?.GetBackground() ?? textures.Get(BACKGROUND_TEXTURE);

            // Nothing in a preview loads it; should anything ever, it gets a silent virtual track.
            protected override Track? GetBeatmapTrack() => null;

            protected internal override ISkin? GetSkin() => null;

            public override Stream? GetStream(string storagePath) => source?.GetStream(storagePath);
        }
    }
}
