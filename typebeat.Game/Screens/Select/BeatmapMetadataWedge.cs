// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Utils;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapMetadataWedge : VisibilityContainer
    {
        private const float corner_radius = 10;

        private MetadataDisplay userTags = null!;
        private MetadataDisplay mapperTags = null!;

        private Container dropdown = null!;
        private FillFlowContainer dropdownContent = null!;

        /// <summary>
        /// Whether the tags and the typing pace are dropped down. Kept while the selection changes, and across visits to
        /// song select and restarts (<see cref="OsuSetting.SongSelectMetadataExpanded"/>, open by default).
        /// </summary>
        private readonly BindableBool expanded = new BindableBool();

        /// <summary>
        /// Whether the tags and the typing pace are dropped down, or on their way.
        /// </summary>
        public bool Expanded => expanded.Value;

        /// <summary>
        /// How far the dropdown is open, from 0 to 1.
        /// </summary>
        private float openProgress { get; set; }

        private Drawable typingPaceWedge = null!;
        private TypingPaceDisplay typingPaceDisplay = null!;

        public bool TypingPaceVisible => typingPaceWedge.Alpha > 0;

        protected override bool StartHidden => true;

        [Resolved]
        private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

        [Resolved]
        private IBindable<SongSelect.BeatmapSetLookupResult> onlineLookupResult { get; set; } = null!;

        [Resolved]
        private IBindable<IReadOnlyList<Mod>> mods { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private IBindable<APIState> apiState = null!;
        private ModSettingChangeTracker? settingChangeTracker;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        private Sample? wedgeAppearSample;
        private Sample? wedgeHideSample;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, OsuConfigManager config)
        {
            config.BindWith(OsuSetting.SongSelectMetadataExpanded, expanded);

            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;

            // This joins straight onto the panel above: its rounded top corners sit out of sight, above the edge of the scroll
            // container around this.
            Padding = new MarginPadding { Top = -corner_radius };

            // One block: the sections join without a gap, and share the rounded corners.
            InternalChild = new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                CornerRadius = corner_radius,
                Masking = true,
                Child = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Children = new Drawable[]
                            {
                                // Behind the button and not in it: the background takes every click that reaches it.
                                new WedgeBackground(),
                                new DropdownButton { Expanded = { BindTarget = expanded } },
                            },
                        },
                        dropdown = new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            // This cuts off what is not dropped down yet, with the block's own bottom corners: the mask around the
                            // block does not round what another one inside it draws. Its top ones sit higher, where it shows nothing.
                            Padding = new MarginPadding { Top = -corner_radius },
                            Child = new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                CornerRadius = corner_radius,
                                Masking = true,
                                Child = dropdownContent = new FillFlowContainer
                                {
                                    Y = corner_radius,
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Children = new[]
                                    {
                                        new Container
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Children = new Drawable[]
                                            {
                                                new WedgeBackground(),
                                                new Container
                                                {
                                                    RelativeSizeAxes = Axes.X,
                                                    AutoSizeAxes = Axes.Y,
                                                    Padding = new MarginPadding { Left = SongSelect.WEDGE_CONTENT_MARGIN, Right = 35, Top = 4, Bottom = 16 },
                                                    Children = new Drawable[]
                                                    {
                                                        new FillFlowContainer
                                                        {
                                                            RelativeSizeAxes = Axes.X,
                                                            AutoSizeAxes = Axes.Y,
                                                            Direction = FillDirection.Vertical,
                                                            Spacing = new Vector2(0f, 10f),
                                                            AutoSizeDuration = (float)transition_duration / 3,
                                                            AutoSizeEasing = Easing.OutQuint,
                                                            Children = new Drawable[]
                                                            {
                                                                userTags = new MetadataDisplay(BeatmapsetsStrings.ShowInfoUserTags)
                                                                {
                                                                    Alpha = 0,
                                                                },
                                                                mapperTags = new MetadataDisplay(BeatmapsetsStrings.ShowInfoMapperTags),
                                                            },
                                                        },
                                                    },
                                                },
                                            },
                                        },
                                        typingPaceWedge = new Container
                                        {
                                            Alpha = 0f,
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Children = new Drawable[]
                                            {
                                                new WedgeBackground(),
                                                new Container
                                                {
                                                    RelativeSizeAxes = Axes.X,
                                                    AutoSizeAxes = Axes.Y,
                                                    Padding = new MarginPadding { Left = SongSelect.WEDGE_CONTENT_MARGIN, Right = 40f, Vertical = 16 },
                                                    Child = typingPaceDisplay = new TypingPaceDisplay(),
                                                },
                                            },
                                        },
                                    }
                                },
                            },
                        },
                    }
                },
            };

            wedgeAppearSample = audio.Samples.Get(@"SongSelect/metadata-wedge-pop-in");
            wedgeHideSample = audio.Samples.Get(@"SongSelect/metadata-wedge-pop-out");
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Entering song select shows the dropdown as it was left, without animating it open.
            openProgress = expanded.Value ? 1f : 0f;
            expanded.BindValueChanged(e => this.TransformTo(nameof(openProgress), e.NewValue ? 1f : 0f, transition_duration, Easing.OutQuint));

            beatmap.BindValueChanged(_ => Scheduler.AddOnce(updateDisplay));
            onlineLookupResult.BindValueChanged(_ => Scheduler.AddOnce(updateDisplay));

            // The pace readouts follow the mods that rewrite the beatmap (Literate stamps the
            // authored punctuation into the cells), so a toggle has to convert the map again even
            // though the selection itself has not moved. updateTypingPace keys its own cache on
            // that state, so every other mod change is still free.
            //
            // The CLOCK is the other half, and it moves the figures without moving the cells: a rate
            // mod is a re-reading of the same converted map (see GetTypingPace), which is why the
            // converted beatmap is kept and only the profile is recomputed. The cache below is keyed
            // on both, so a toggle that changes neither is still free.
            mods.BindValueChanged(change =>
            {
                settingChangeTracker?.Dispose();
                settingChangeTracker = new ModSettingChangeTracker(change.NewValue);
                // A rate slider mutates the selected mod without replacing the mod list.
                settingChangeTracker.SettingChanged += _ => Scheduler.AddOnce(updateTypingPace);
                Scheduler.AddOnce(updateTypingPace);
            }, true);

            apiState = api.State.GetBoundCopy();
            apiState.BindValueChanged(_ => Scheduler.AddOnce(updateDisplay), true);
        }

        protected override void Update()
        {
            base.Update();
            dropdown.Height = dropdownContent.DrawHeight * openProgress;
        }

        private const double transition_duration = 300;

        protected override void PopIn()
        {
            this.FadeIn(transition_duration, Easing.OutQuint)
                .MoveToX(0, transition_duration, Easing.OutQuint);

            updateSubWedgeVisibility();
        }

        protected override void PopOut()
        {
            this.FadeOut(transition_duration, Easing.OutQuint)
                .MoveToX(-100, transition_duration, Easing.OutQuint);

            updateSubWedgeVisibility();
        }

        private void updateSubWedgeVisibility()
        {
            // We could consider hiding individual wedges based on zero data in the future.
            // Needs some experimentation on what looks good.

            bool wedgeVisible = State.Value == Visibility.Visible;

            // The typing pace wedge shows the server's figures when it has them and the local beatmap's
            // otherwise (see TypingPaceSource), so it does not wait on the lookup. A map with no lyric
            // lines simply drops its pace section rather than drawing an empty graph.
            bool showTypingPace = wedgeVisible && typingPaceAvailable;

            bool wasVisible = typingPaceWedge.Alpha > 0;
            bool nowVisible = showTypingPace;

            // play the transition sounds only when the wedge block as a whole appears or disappears, in sight
            if (expanded.Value)
            {
                if (nowVisible && !wasVisible)
                    playWedgeAppearSound();
                else if (!nowVisible && wasVisible)
                    playWedgeHideSound();
            }

            if (showTypingPace)
            {
                typingPaceWedge.Delay(100)
                               .FadeIn(transition_duration, Easing.OutQuint)
                               .MoveToX(0, transition_duration, Easing.OutQuint);
            }
            else
            {
                typingPaceWedge.FadeOut(transition_duration, Easing.OutQuint)
                               .MoveToX(-50, transition_duration, Easing.OutQuint);
            }
        }

        private void playWedgeAppearSound()
        {
            var wedgeAppearChannel1 = wedgeAppearSample?.GetChannel();
            if (wedgeAppearChannel1 == null)
                return;

            wedgeAppearChannel1.Balance.Value = -OsuGameBase.SFX_STEREO_STRENGTH / 2;
            wedgeAppearChannel1.Frequency.Value = 0.98f + RNG.NextDouble(0.04f);
            wedgeAppearChannel1.Play();

            Scheduler.AddDelayed(() =>
            {
                var wedgeAppearChannel2 = wedgeAppearSample?.GetChannel();
                if (wedgeAppearChannel2 == null)
                    return;

                wedgeAppearChannel2.Balance.Value = -OsuGameBase.SFX_STEREO_STRENGTH / 2;
                wedgeAppearChannel2.Frequency.Value = 0.90f + RNG.NextDouble(0.05f);
                wedgeAppearChannel2.Play();
            }, 100);
        }

        private void playWedgeHideSound()
        {
            var wedgeHideChannel = wedgeHideSample?.GetChannel();
            if (wedgeHideChannel == null)
                return;

            wedgeHideChannel.Balance.Value = -OsuGameBase.SFX_STEREO_STRENGTH / 2;
            wedgeHideChannel.Play();
        }

        private void updateDisplay()
        {
            updateMapperTags();
            updateTypingPace();
            updateOnlineDisplay();
        }

        private bool typingPaceAvailable;

        /// <summary>
        /// The figures computed from the local beatmap for the current selection and mods, and whether
        /// that computation is still running (the profile is then from an earlier selection).
        /// </summary>
        private TypingPaceProfile? typingPaceLocal;

        private bool typingPaceLocalPending;

        /// <summary>
        /// Identifies the in-flight pace request. Selection changes far faster than a playable
        /// beatmap loads, so results are matched against this rather than cancelled: a
        /// <see cref="CancellationToken"/> would still let an already-scheduled continuation from an
        /// older selection overwrite a newer one, and the same reasoning that makes API response
        /// handlers gate on request identity applies here.
        /// </summary>
        private int typingPaceRequestId;

        private WorkingBeatmap? typingPaceBeatmap;

        /// <summary>
        /// The shaping mod combination used to convert <see cref="typingPaceBeatmap"/>. Adding
        /// Polyglot alongside Literate changes the input stream even while both selections contain
        /// shaping mods, so the exact combination determines when to convert again.
        /// </summary>
        private string typingPaceConversionKey = string.Empty;

        /// <summary>
        /// The clock <see cref="typingPacePlayable"/>'s last profile was read at, so a rate toggle
        /// re-reads the map while any other mod change is free.
        /// </summary>
        private double typingPaceRate = double.NaN;

        /// <summary>
        /// The CONVERTED map the profile comes from, held so a clock change re-reads it rather than
        /// converting the beatmap all over again - the conversion is the expensive half, and a rate mod
        /// does not move a single cell.
        /// </summary>
        private IHasTypingPace? typingPacePlayable;

        /// <summary>
        /// The clock rate the selected mods play at: DT/NC 1.5x, HT 0.75x, and whatever a custom rate
        /// mod asks for. The same walk the difficulty model and the pp formula do, so the pace chart
        /// cannot read a different clock from the rating beside it.
        /// </summary>
        private double typingPaceClockRate()
        {
            double rate = 1;

            foreach (var mod in mods.Value.OfType<IApplicableToRate>())
                rate = mod.ApplyToRate(0, rate);

            return rate;
        }

        private void updateTypingPace()
        {
            var working = beatmap.Value;
            var conversionMods = ModUtils.BeatmapShapingMods(mods.Value);
            string conversionKey = string.Join(",", conversionMods.Select(m => m.GetType().FullName).OrderBy(name => name, StringComparer.Ordinal));
            double rate = typingPaceClockRate();

            // updateDisplay also fires on online-lookup and api-state changes, neither of which can
            // move a local pace figure; re-reading the map for those would be pure waste. The lookup
            // can bring the server's figures, though, so the choice between the two is made again.
            if (ReferenceEquals(typingPaceBeatmap, working) && typingPaceConversionKey == conversionKey && typingPaceRate == rate)
            {
                applyTypingPace();
                return;
            }

            // The map has to be converted again only when the CELLS can have moved. A rate change is a
            // re-reading of the map already held, so it takes the conversion it was handed.
            bool needsConversion = !ReferenceEquals(typingPaceBeatmap, working) || typingPaceConversionKey != conversionKey;
            IHasTypingPace? previous = typingPacePlayable;

            typingPaceBeatmap = working;
            typingPaceConversionKey = conversionKey;
            typingPaceRate = rate;

            int requestId = ++typingPaceRequestId;

            if (beatmap.IsDefault)
            {
                typingPaceAvailable = false;
                typingPacePlayable = null;
                typingPaceLocal = null;
                typingPaceLocalPending = false;
                updateSubWedgeVisibility();
                return;
            }

            typingPaceLocalPending = true;

            // Until this map is converted there is none to read again at another rate, the map before it least of all.
            if (needsConversion)
                typingPacePlayable = null;

            // The server's figures need no conversion, so they show at once when they apply.
            applyTypingPace();

            Task.Run(() =>
            {
                TypingPaceProfile? profile = null;

                try
                {
                    // Expensive and synchronous (it converts the beatmap), so never on the update thread.
                    IHasTypingPace? playable = needsConversion || previous == null
                        ? working.GetPlayableBeatmap(working.BeatmapInfo.Ruleset, conversionMods) as IHasTypingPace
                        : previous;

                    // The clock is read at, not multiplied into, the figures: DoubleTime shortens the
                    // fixed duration the target is re-expressed at as well as the map itself.
                    profile = playable?.GetTypingPace(rate);

                    Schedule(() =>
                    {
                        if (requestId == typingPaceRequestId)
                            typingPacePlayable = playable;
                    });
                }
                catch (Exception e)
                {
                    Logger.Log($@"Failed to compute typing pace for {working.BeatmapInfo}: {e.Message}");
                }

                Schedule(() =>
                {
                    if (requestId != typingPaceRequestId)
                        return;

                    typingPaceLocal = profile;
                    typingPaceLocalPending = false;
                    applyTypingPace();
                });
            });
        }

        /// <summary>
        /// Shows the server's pace figures when they apply to the selection, otherwise the local ones
        /// (see <see cref="TypingPaceSource"/>). While the local ones are still being computed and the
        /// server's do not apply, the display is left as it is, as it always was between selections.
        /// </summary>
        private void applyTypingPace()
        {
            if (beatmap.IsDefault)
                return;

            var beatmapInfo = beatmap.Value.BeatmapInfo;
            var lookup = onlineLookupResult.Value;
            var onlineBeatmap = lookup?.Status == SongSelect.BeatmapSetLookupStatus.Completed
                ? lookup.Result?.Beatmaps.FirstOrDefault(b => b.OnlineID == beatmapInfo.OnlineID)
                : null;

            bool modsChangePace = typingPaceConversionKey.Length > 0 || typingPaceRate != 1;
            var server = TypingPaceSource.ServerFigures(onlineBeatmap, beatmapInfo, modsChangePace);

            if (server == null && typingPaceLocalPending)
                return;

            var profile = server ?? typingPaceLocal;

            typingPaceAvailable = profile != null;
            typingPaceDisplay.Data = profile;
            updateSubWedgeVisibility();
        }

        /// <summary>
        /// Shows the mapper's tags, with the selected difficulty's own declared languages (backlog 472: every one of them,
        /// comma separated) as the first item when its mapper chose any. Clicking that item adds a <c>lang:</c> term for the
        /// primary language, which song select's filter matches against every map that declares it among its languages.
        /// </summary>
        private void updateMapperTags()
        {
            var metadata = beatmap.Value.Metadata;
            var items = new List<(LocalisableString text, Action action)>();

            if (metadata.Languages.Count > 0)
            {
                string term = $"lang:{metadata.Language.ToCanonicalName()}";
                items.Add((metadata.Languages.ToDisplayText(), () => songSelect?.AddToSearch(term)));
            }

            if (!string.IsNullOrEmpty(metadata.Tags))
                items.AddRange(metadata.Tags.Split(' ').Select(t => ((LocalisableString)t, (Action)(() => songSelect?.AddToSearch(t)))));

            mapperTags.Tags = items.ToArray();
        }

        private void updateOnlineDisplay()
        {
            if (onlineLookupResult.Value?.Status != SongSelect.BeatmapSetLookupStatus.Completed)
            {
                userTags.Tags = null;
                return;
            }

            updateUserTags();
            updateSubWedgeVisibility();
        }

        private CancellationTokenSource? userTagsCancellationSource;

        private void updateUserTags()
        {
            userTagsCancellationSource?.Cancel();
            userTagsCancellationSource = new CancellationTokenSource();

            var token = userTagsCancellationSource.Token;

            realm.RunAsync(r =>
            {
                // need to refetch because `beatmap.Value.BeatmapInfo` is not going to have the latest tags
                var refetchedBeatmap = r.Find<BeatmapInfo>(beatmap.Value.BeatmapInfo.ID);
                return refetchedBeatmap?.Metadata.UserTags.ToArray() ?? [];
            }, token).ContinueWith(t =>
            {
                string[] tags = t.GetResultSafely();

                Schedule(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    if (tags.Length == 0)
                    {
                        userTags.FadeOut(transition_duration, Easing.OutQuint);
                        return;
                    }

                    userTags.FadeIn(transition_duration, Easing.OutQuint);
                    userTags.Tags = tags.Select(tag => ((LocalisableString)tag, (Action)(() => songSelect?.AddToSearch($@"tag=""{tag}""!")))).ToArray();
                });
            }, token);
        }

        protected override void Dispose(bool isDisposing)
        {
            userTagsCancellationSource?.Cancel();
            userTagsCancellationSource = null;
            settingChangeTracker?.Dispose();
            base.Dispose(isDisposing);
        }
    }
}
