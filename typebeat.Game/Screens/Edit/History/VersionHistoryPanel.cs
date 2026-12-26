// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Pooling;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>The uploads of the set being edited, and what changed between two. Takes no focus, so editing goes on beside it.</summary>
    [Cached]
    public partial class VersionHistoryPanel : OverlayContainer
    {
        public const float WIDTH = 400;

        /// <summary>Null hides every go-back button.</summary>
        public readonly Bindable<Action<APIBeatmapSetVersion>?> GoBack = new Bindable<Action<APIBeatmapSetVersion>?>();

        public Action<double>? SeekTo { get; set; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private VersionPreviewPlayer player { get; set; } = null!;

        [Resolved]
        private EditorRulesetAction rulesetAction { get; set; } = null!;

        private IReviewChangeConverter converter = null!;

        /// <summary>Kept for the panel's life, as it holds the charts downloaded so far.</summary>
        public VersionFiles? Files { get; private set; }

        private VersionComparer? comparer;

        private GetBeatmapSetVersionsRequest? listRequest;

        /// <summary>Whatever is being worked out about the versions picked: what changed, or a preview of it.</summary>
        private CancellationTokenSource? comparison;
        private CancellationTokenSource? renames;

        private Container body = null!;
        private FillFlowContainer top = null!;
        private VersionList versions = null!;
        private FillFlowContainer compareRow = null!;
        private VersionDropdown older = null!;
        private VersionDropdown newer = null!;
        private ChangeList changes = null!;
        private OsuTextFlowContainer messageText = null!;
        private RoundedButton tryAgain = null!;
        private LoadingSpinner loading = null!;
        private RoundedButton previewButton = null!;

        internal readonly Bindable<APIBeatmapSetVersion?> Picked = new Bindable<APIBeatmapSetVersion?>();

        /// <summary>The changes to preview.</summary>
        internal readonly Bindable<ImmutableHashSet<VersionChange>> Ticked = new Bindable<ImmutableHashSet<VersionChange>>(ImmutableHashSet<VersionChange>.Empty);

        /// <summary>The versions listed, newest first.</summary>
        internal IReadOnlyList<VersionRow> Rows => versions.RowData;

        /// <summary>The comparison shown (test support).</summary>
        internal IReadOnlyList<VersionSection> Sections { get; private set; } = [];

        /// <summary>What is said in place of a comparison, if anything (test support).</summary>
        internal LocalisableString Message { get; private set; }

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            converter = editorBeatmap.BeatmapInfo.Ruleset.CreateInstance().CreateReviewChangeConverter()!;

            RelativeSizeAxes = Axes.Y;
            Width = WIDTH;

            Children = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background4,
                },
                body = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        changes = new ChangeList { RelativeSizeAxes = Axes.Both },
                        new FillFlowContainer
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Direction = FillDirection.Vertical,
                            Spacing = new Vector2(0, 10),
                            Children = new Drawable[]
                            {
                                messageText = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 14))
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    TextAnchor = Anchor.TopCentre,
                                    Colour = colourProvider.Content2,
                                },
                                tryAgain = new RoundedButton
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Size = new Vector2(120, 30),
                                    Text = EditorReviewStrings.TryAgain,
                                    Alpha = 0,
                                },
                            },
                        },
                        loading = new LoadingSpinner { Size = new Vector2(40) },
                    },
                },
                previewButton = new RoundedButton
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.BottomCentre,
                    Y = -8,
                    Size = new Vector2(WIDTH - 24, 30),
                    Action = preview,
                },
                // over the changes, as the dropdowns' menus open onto them.
                top = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0, 6),
                    Padding = new MarginPadding { Horizontal = 12, Vertical = 8 },
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 30,
                            Children = new Drawable[]
                            {
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Text = VersionHistoryStrings.Title,
                                    Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold),
                                },
                                new IconButton
                                {
                                    Anchor = Anchor.CentreRight,
                                    Origin = Anchor.CentreRight,
                                    Icon = FontAwesome.Solid.Times,
                                    IconScale = new Vector2(0.7f),
                                    Action = Hide,
                                },
                            },
                        },
                        versions = new VersionList { RelativeSizeAxes = Axes.X },
                        compareRow = new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.X,
                            Height = 40,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(10, 0),
                            Alpha = 0,
                            Children = new Drawable[]
                            {
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Text = VersionHistoryStrings.Compare,
                                    Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold),
                                    Colour = colourProvider.Content2,
                                },
                                // of a fixed size, as a dropdown grows with its menu.
                                new Container
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Size = new Vector2(110, 40),
                                    Child = older = new VersionDropdown { RelativeSizeAxes = Axes.X },
                                },
                                new SpriteIcon
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Icon = FontAwesome.Solid.ArrowRight,
                                    Size = new Vector2(12),
                                    Colour = colourProvider.Content2,
                                },
                                new Container
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Size = new Vector2(110, 40),
                                    Child = newer = new VersionDropdown { RelativeSizeAxes = Axes.X },
                                },
                            },
                        },
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Picked.BindValueChanged(picked =>
            {
                var earlier = versions.RowData.Select(r => r.Version).SkipWhile(v => v != picked.NewValue).Skip(1).ToList();

                older.Items = earlier;
                older.Current.Value = earlier.FirstOrDefault();
                newer.Current.Value = picked.NewValue;
                compareRow.Alpha = earlier.Count > 0 ? 1 : 0;

                compareAgain();
            });

            older.Current.BindValueChanged(_ => compareAgain());

            // unlike a click in the list, this keeps the older one if it still is.
            newer.Current.BindValueChanged(picked =>
            {
                var kept = older.Current.Value;
                Picked.Value = picked.NewValue;

                if (older.Items.Contains(kept))
                    older.Current.Value = kept;
            });

            // not during a tap-timing pass, which drops the taps after any time gone back to. Scheduled, as closing the
            // editor ends one off the update thread.
            rulesetAction.Armed.BindValueChanged(_ => Scheduler.AddOnce(() => previewButton.Enabled.Value = !rulesetAction.Armed.Value), true);

            Ticked.BindValueChanged(ticked =>
            {
                previewButton.Alpha = ticked.NewValue.Count > 0 ? 1 : 0;
                previewButton.Text = VersionHistoryStrings.PreviewChanges(ticked.NewValue.Count);
            }, true);
        }

        protected override void PopIn()
        {
            this.FadeIn(200, Easing.OutQuint);
            fetch();
        }

        protected override void PopOut()
        {
            this.FadeOut(200, Easing.OutQuint);
            cancel();
            player.Hide();
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            versions.Height = Math.Min(versions.RowData.Count * DrawableVersion.HEIGHT, DrawHeight * 0.4f);
            body.Padding = new MarginPadding { Top = top.DrawHeight, Horizontal = 12, Bottom = previewButton.Alpha > 0 ? previewButton.Height + 16 : 8 };
        }

        private void fetch()
        {
            cancel();

            versions.RowData.Clear();
            Picked.Value = null;
            say(default);
            loading.Show();

            int setId = beatmap.Value.BeatmapSetInfo.OnlineID;
            comparer ??= new VersionComparer(Files = new VersionFiles(api, realm, storage, setId), converter);

            var request = listRequest = new GetBeatmapSetVersionsRequest(setId);

            // scheduled, as a disposed panel no longer runs what is scheduled on it.
            request.Success += response => Schedule(() =>
            {
                if (listRequest == request)
                    list(response.Versions);
            });
            request.Failure += e => Schedule(() =>
            {
                if (listRequest != request)
                    return;

                if (InlineChartsReviewCopyFetcher.StatusOf(e) == HttpStatusCode.NotFound)
                    say(VersionHistoryStrings.Unavailable);
                else
                    say(VersionHistoryStrings.LoadFailed, fetch);
            });

            // Cancel() needs the API.
            request.AttachAPI(api);
            api.Queue(request);
        }

        private void list(IReadOnlyList<APIBeatmapSetVersion> found)
        {
            if (found.Count == 0)
            {
                say(VersionHistoryStrings.Unavailable);
                return;
            }

            // the server may have cut the list, so its oldest row need not be the first upload.
            versions.RowData.AddRange(found.Select((version, i) => new VersionRow(version, uploaderOf(version), new Bindable<LocalisableString>(
                i + 1 < found.Count ? summaryOf(found[i + 1], version)
                : version.VersionNo == 1 ? VersionHistoryStrings.FirstUpload
                : default))));

            newer.Items = found.SkipLast(1);
            Picked.Value = found[0];

            var mine = renames = new CancellationTokenSource();

            for (int i = 0; i + 1 < found.Count; i++)
                sayRenamed(versions.RowData[i], found[i + 1], mine);
        }

        /// <summary>Until it is found that a difficulty was renamed, and if it cannot be, the row says one as added and one as removed.</summary>
        private void sayRenamed(VersionRow row, APIBeatmapSetVersion before, CancellationTokenSource mine)
        {
            var (gone, added) = VersionSummary.OnOneSide(before.Files, row.Version.Files);

            if (gone.Count == 0 || added.Count == 0)
                return;

            comparer!.FindRenamedAsync(before, row.Version, mine.Token).ContinueWith(task =>
            {
                // reading Exception marks it as observed.
                if (task.Exception != null)
                    Logger.Log($@"Versions {before.VersionNo} and {row.Version.VersionNo} could not be searched for renamed difficulties: {task.Exception}");
                else if (!task.IsCanceled)
                {
                    var renamed = task.GetResultSafely();

                    Schedule(() =>
                    {
                        if (renames == mine)
                            row.Summary.Value = summaryOf(before, row.Version, renamed);
                    });
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private LocalisableString uploaderOf(APIBeatmapSetVersion version)
            => version.Uploader == null ? VersionHistoryStrings.NoUploader
                : version.Uploader.OnlineID == api.LocalUser.Value.OnlineID ? VersionHistoryStrings.You
                : version.Uploader.Username;

        private static LocalisableString summaryOf(APIBeatmapSetVersion before, APIBeatmapSetVersion version, IReadOnlyList<(string From, string To)>? renamed = null)
        {
            var differing = VersionSummary.Between(before.Files, version.Files, renamed);
            return differing.Skip(1).Aggregate(differing.FirstOrDefault(), (all, next) => LocalisableString.Interpolate($"{all}, {next}"));
        }

        /// <summary>Compares anew, once per frame, as a new pick changes both sides.</summary>
        private void compareAgain()
        {
            // at once: a comparison that has just ended would else still be shown under the new pick.
            cancelComparison();
            say(default);
            loading.Show();

            Scheduler.AddOnce(compare);
        }

        private void compare()
        {
            // the list is being read again.
            if (Picked.Value is not APIBeatmapSetVersion version)
                return;

            if (older.Current.Value is not APIBeatmapSetVersion before)
            {
                say(VersionHistoryStrings.NothingEarlier);
                return;
            }

            var mine = comparison = new CancellationTokenSource();

            comparer!.CompareAsync(before, version, mine.Token).ContinueWith(task =>
            {
                // reading Exception marks it as observed.
                bool failed = task.Exception != null || task.IsCanceled;

                Schedule(() =>
                {
                    if (comparison != mine)
                        return;

                    if (failed)
                    {
                        Logger.Log($@"Versions {before.VersionNo} and {version.VersionNo} could not be compared: {task.Exception}");
                        say(VersionHistoryStrings.LoadFailed, compareAgain);
                    }
                    else if (task.GetResultSafely() is { Count: > 0 } sections)
                        show(sections);
                    else
                        say(VersionHistoryStrings.NoChanges);
                });
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private void show(IReadOnlyList<VersionSection> sections)
        {
            loading.Hide();
            player.Hide();
            Ticked.Value = ImmutableHashSet<VersionChange>.Empty;
            Sections = sections;
            changes.Show(sections.SelectMany(s => s.Changes.Select(c => new ChangeRow(s, c)).Prepend(new ChangeRow(s, null))));
        }

        private void say(LocalisableString message, Action? retry = null)
        {
            show([]);

            messageText.Text = Message = message;
            tryAgain.Action = retry;
            tryAgain.Alpha = retry == null ? 0 : 1;
        }

        private void preview()
        {
            // a second click takes the place of the first.
            cancelComparison();

            var mine = comparison = new CancellationTokenSource();
            var before = older.Current.Value!;
            var after = Picked.Value!;
            var ticked = Ticked.Value;
            var sections = Sections.Where(s => s.Changes.Any(ticked.Contains)).ToList();
            string? audio = beatmap.Value.BeatmapSetInfo.GetFile(editorBeatmap.Metadata.AudioFile)?.File.Hash;

            Task.Run(() =>
            {
                var items = new List<VersionPreviewItem>();
                bool otherAudio = false;

                foreach (var section in sections)
                {
                    mine.Token.ThrowIfCancellationRequested();

                    var was = converter.LinesOf(section.OlderChart!);
                    var now = converter.LinesOf(section.NewerChart!);

                    items.AddRange(section.Changes.Where(ticked.Contains).Select(c => new VersionPreviewItem(c, section.Name.ToString(), was, now)));
                    otherAudio |= hasOtherAudio(before, section.OlderChart!) || hasOtherAudio(after, section.NewerChart!);
                }

                return new VersionPreview(before.VersionNo, after.VersionNo, items, otherAudio);
            }, mine.Token).ContinueWith(task =>
            {
                // reading Exception marks it as observed.
                var failure = task.Exception;

                Schedule(() =>
                {
                    if (comparison != mine || rulesetAction.Armed.Value)
                        return;

                    if (failure != null)
                        Logger.Error(failure, $@"The changes from version {before.VersionNo} to {after.VersionNo} could not be previewed");
                    else
                        player.Show(task.GetResultSafely());
                });
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

            bool hasOtherAudio(APIBeatmapSetVersion version, string chart)
                => !string.Equals(VersionFiles.AudioOf(version, Encoding.UTF8.GetBytes(chart)), audio, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The changes a row's tick box is for: those with a place in the song, on a difficulty both versions have.</summary>
        private static IReadOnlyList<VersionChange> tickableOf(ChangeRow row)
            => row.Section.OlderChart == null
                ? []
                : (row.Change == null ? row.Section.Changes : [row.Change]).Where(c => (c.Flag.NewerMs ?? c.Flag.TargetMs ?? c.Flag.AnchorMs) != null).ToList();

        /// <summary>Ticks all of these, or none if they all were.</summary>
        private void toggle(IReadOnlyList<VersionChange> changes)
            => Ticked.Value = changes.All(Ticked.Value.Contains) ? Ticked.Value.Except(changes) : Ticked.Value.Union(changes);

        private void cancel()
        {
            var request = listRequest;
            listRequest = null;
            request?.Cancel();

            renames?.Cancel();
            renames = null;

            cancelComparison();
        }

        private void cancelComparison()
        {
            comparison?.Cancel();
            comparison = null;
        }

        /// <summary>Where a change is in the open map now, or null if it is on another difficulty or nowhere in the song.</summary>
        private double? timeOf(ChangeRow row)
            => row.Change != null && row.Section.OnlineId == editorBeatmap.BeatmapInfo.OnlineID ? converter.TimeOf(row.Change.Flag, editorBeatmap) : null;

        protected override void Dispose(bool isDisposing)
        {
            cancel();
            base.Dispose(isDisposing);
        }

        internal sealed record VersionRow(APIBeatmapSetVersion Version, LocalisableString Uploader, Bindable<LocalisableString> Summary);

        /// <summary>A change, or its section's heading when <paramref name="Change"/> is null.</summary>
        internal sealed record ChangeRow(VersionSection Section, VersionChange? Change);

        internal partial class VersionDropdown : OsuDropdown<APIBeatmapSetVersion?>
        {
            protected override LocalisableString GenerateItemText(APIBeatmapSetVersion? item) => item == null ? default : EditorReviewStrings.VersionNumber(item.VersionNo);

            protected override DropdownMenu CreateMenu() => base.CreateMenu().With(m => m.MaxHeight = 200);
        }

        internal partial class VersionList() : VirtualisedListContainer<VersionRow, DrawableVersion>(DrawableVersion.HEIGHT, 10)
        {
            protected override ScrollContainer<Drawable> CreateScrollContainer() => new OsuScrollContainer { ScrollbarOverlapsContent = false };
        }

        internal partial class ChangeList() : VirtualisedListContainer<ChangeRow, DrawableChange>(DrawableChange.HEIGHT, 30)
        {
            public void Show(IEnumerable<ChangeRow> rows)
            {
                RowData.Clear();
                Scroll.ScrollToStart(false);
                RowData.AddRange(rows);
            }

            protected override ScrollContainer<Drawable> CreateScrollContainer() => new OsuScrollContainer { ScrollbarOverlapsContent = false };
        }

        internal partial class DrawableVersion : PoolableDrawable, IHasCurrentValue<VersionRow>
        {
            public const float HEIGHT = 48;

            private const float button_width = 110;

            private readonly BindableWithCurrent<VersionRow> current = new BindableWithCurrent<VersionRow>();

            public Bindable<VersionRow> Current
            {
                get => current.Current;
                set => current.Current = value;
            }

            private readonly Bindable<APIBeatmapSetVersion?> picked = new Bindable<APIBeatmapSetVersion?>();
            private readonly Bindable<Action<APIBeatmapSetVersion>?> goBackAction = new Bindable<Action<APIBeatmapSetVersion>?>();
            private readonly Bindable<LocalisableString> summaryText = new Bindable<LocalisableString>();

            /// <summary>Whether this is the version compared (test support).</summary>
            internal bool Selected => picked.Value == Current.Value.Version;

            [Resolved]
            private VersionHistoryPanel panel { get; set; } = null!;

            [Resolved]
            private OverlayColourProvider colourProvider { get; set; } = null!;

            private Box background = null!;
            private Container text = null!;
            private OsuSpriteText number = null!;
            private TruncatingSpriteText uploader = null!;
            private DrawableDate date = null!;
            private TruncatingSpriteText summary = null!;
            private RoundedButton goBack = null!;

            [BackgroundDependencyLoader]
            private void load()
            {
                RelativeSizeAxes = Axes.X;
                Height = HEIGHT;
                Padding = new MarginPadding { Bottom = 4 };

                InternalChild = new OsuClickableContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 5,
                    Action = () => panel.Picked.Value = Current.Value.Version,
                    Children = new Drawable[]
                    {
                        background = new Box { RelativeSizeAxes = Axes.Both },
                        text = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Child = new FillFlowContainer
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                Direction = FillDirection.Vertical,
                                Children = new Drawable[]
                                {
                                    new FillFlowContainer
                                    {
                                        AutoSizeAxes = Axes.Both,
                                        Direction = FillDirection.Horizontal,
                                        Spacing = new Vector2(8, 0),
                                        Children = new Drawable[]
                                        {
                                            number = new OsuSpriteText { Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold) },
                                            uploader = new TruncatingSpriteText
                                            {
                                                Font = OsuFont.GetFont(size: 14, weight: FontWeight.SemiBold),
                                                MaxWidth = 110,
                                            },
                                            date = new DrawableDate(default, 12, false)
                                            {
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                Colour = colourProvider.Content2,
                                            },
                                        },
                                    },
                                    summary = new TruncatingSpriteText
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        Font = OsuFont.GetFont(size: 12),
                                        Colour = colourProvider.Content2,
                                    },
                                },
                            },
                        },
                        goBack = new RoundedButton
                        {
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            Size = new Vector2(button_width, 26),
                            Margin = new MarginPadding { Right = 6 },
                            Action = () => panel.GoBack.Value?.Invoke(Current.Value.Version),
                        },
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                picked.BindTo(panel.Picked);
                picked.BindValueChanged(_ => updateSelection());

                goBackAction.BindTo(panel.GoBack);
                goBackAction.BindValueChanged(action =>
                {
                    goBack.Alpha = action.NewValue == null ? 0 : 1;
                    text.Padding = new MarginPadding { Left = 8, Right = action.NewValue == null ? 8 : button_width + 12 };
                }, true);

                summaryText.BindValueChanged(changed => summary.Text = changed.NewValue);

                Current.BindValueChanged(_ =>
                {
                    var (version, by, changed) = Current.Value;

                    number.Text = EditorReviewStrings.VersionNumber(version.VersionNo);
                    uploader.Text = by;
                    date.Date = version.CreatedAt;

                    // a pooled row goes on to another version.
                    summaryText.UnbindBindings();
                    summaryText.BindTo(changed);

                    goBack.Text = VersionHistoryStrings.GoBackTo(version.VersionNo);

                    updateSelection();
                }, true);
            }

            private void updateSelection()
            {
                background.Colour = Selected ? colourProvider.Background2 : colourProvider.Background5;
                number.Colour = uploader.Colour = Selected ? colourProvider.Highlight1 : colourProvider.Content1;
            }
        }

        internal partial class DrawableChange : PoolableDrawable, IHasCurrentValue<ChangeRow>
        {
            public const float HEIGHT = 24;

            private readonly BindableWithCurrent<ChangeRow> current = new BindableWithCurrent<ChangeRow>();

            public Bindable<ChangeRow> Current
            {
                get => current.Current;
                set => current.Current = value;
            }

            private readonly Bindable<ImmutableHashSet<VersionChange>> ticked = new Bindable<ImmutableHashSet<VersionChange>>(ImmutableHashSet<VersionChange>.Empty);

            private IReadOnlyList<VersionChange> tickable = [];

            [Resolved]
            private VersionHistoryPanel? panel { get; set; }

            [Resolved]
            private OverlayColourProvider colourProvider { get; set; } = null!;

            private OsuClickableContainer tick = null!;
            private SpriteIcon tickIcon = null!;
            private Container heading = null!;
            private TruncatingSpriteText name = null!;
            private OsuSpriteText count = null!;
            private OsuHoverContainer change = null!;
            private TruncatingSpriteText place = null!;
            private TruncatingSpriteText text = null!;

            [BackgroundDependencyLoader]
            private void load()
            {
                RelativeSizeAxes = Axes.X;
                Height = HEIGHT;

                InternalChildren = new Drawable[]
                {
                    heading = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 5,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = colourProvider.Background5,
                            },
                            columns(name = new TruncatingSpriteText
                            {
                                RelativeSizeAxes = Axes.X,
                                Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold),
                            }, new Dimension(), count = new OsuSpriteText
                            {
                                Font = OsuFont.GetFont(size: 12),
                                Colour = colourProvider.Content2,
                                Margin = new MarginPadding { Left = 8 },
                            }, new Dimension(GridSizeMode.AutoSize)),
                        },
                    },
                    change = new OsuHoverContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = columns(place = new TruncatingSpriteText
                        {
                            Font = OsuFont.GetFont(size: 13),
                            Colour = colourProvider.Content2,
                            MaxWidth = 200,
                        }, new Dimension(GridSizeMode.AutoSize), text = new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.GetFont(size: 13),
                            Colour = colourProvider.Content1,
                        }, new Dimension()),
                    },
                    tick = new OsuClickableContainer
                    {
                        Size = new Vector2(HEIGHT),
                        Action = () => panel?.toggle(tickable),
                        Child = tickIcon = new SpriteIcon
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Size = new Vector2(13),
                        },
                    },
                };
            }

            private static GridContainer columns(Drawable left, Dimension leftSize, Drawable right, Dimension rightSize)
            {
                left.Anchor = left.Origin = right.Anchor = right.Origin = Anchor.CentreLeft;

                return new GridContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Left = HEIGHT, Right = 8 },
                    ColumnDimensions = [leftSize, rightSize],
                    Content = new[] { new[] { left, right } },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                Current.BindValueChanged(_ => update(), true);

                if (panel != null)
                    ticked.BindTo(panel.Ticked);

                ticked.BindValueChanged(_ => updateTick(), true);
            }

            private void updateTick()
            {
                bool on = tickable.All(ticked.Value.Contains);

                tick.Alpha = tickable.Count > 0 ? 1 : 0;
                tickIcon.Icon = on ? FontAwesome.Solid.CheckSquare : FontAwesome.Regular.Square;
                tickIcon.Colour = on ? colourProvider.Highlight1 : colourProvider.Content2;
            }

            private void update()
            {
                var section = Current.Value.Section;

                heading.Alpha = Current.Value.Change == null ? 1 : 0;
                change.Alpha = 1 - heading.Alpha;

                tickable = panel == null ? [] : tickableOf(Current.Value);
                updateTick();

                if (Current.Value.Change is VersionChange shown)
                {
                    place.Text = shown.Place;
                    place.Margin = new MarginPadding { Right = shown.Place.Length > 0 ? 8 : 0 };
                    text.Text = shown.Text;
                    change.Action = panel?.timeOf(Current.Value) == null ? null : seek;
                    return;
                }

                name.Text = section.Name;
                name.Colour = panel != null && section.OnlineId == panel.editorBeatmap.BeatmapInfo.OnlineID ? colourProvider.Highlight1 : colourProvider.Content1;
                count.Text = section.State == VersionSectionState.Added ? VersionHistoryStrings.DifficultyAdded
                    : section.State == VersionSectionState.Removed ? VersionHistoryStrings.DifficultyRemoved
                    : VersionHistoryStrings.ChangeCount(section.Changes.Count);
            }

            // found again, as the map may have been edited since the row was drawn.
            private void seek()
            {
                if (panel?.timeOf(Current.Value) is double time)
                    panel.SeekTo?.Invoke(time);
            }
        }
    }
}
