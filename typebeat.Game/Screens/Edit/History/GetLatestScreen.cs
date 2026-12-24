// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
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
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using ChangeRow = typebeat.Game.Screens.Edit.History.VersionHistoryPanel.ChangeRow;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>
    /// Brings the local copy of a set up to the latest version online, and asks about what both sides changed (<see cref="LatestMerge"/>).
    /// The import is the first change to the copy, and leaving before it stops everything.
    /// </summary>
    internal partial class GetLatestScreen : OsuScreen
    {
        /// <summary>How long a question cannot be answered yet, or a double click would answer the next one too.</summary>
        public const double ANSWER_DELAY = 500;

        private readonly BeatmapInfo difficulty;
        private readonly BeatmapSetInfo set;
        private readonly IReadOnlySet<int> given;
        private readonly string? creator;
        private readonly Action<BeatmapInfo> switchTo;

        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private INotificationOverlay? notifications { get; set; }

        private VersionFiles files = null!;
        private FillFlowContainer flow = null!;

        private bool finished;

        /// <summary>
        /// <paramref name="given"/> are the difficulties given to anyone, <paramref name="creator"/> the owner's present name (null: keep the copy's).
        /// <paramref name="switchTo"/> opens <paramref name="difficulty"/> as it is then.
        /// </summary>
        public GetLatestScreen(BeatmapInfo difficulty, IReadOnlySet<int> given, string? creator, Action<BeatmapInfo> switchTo)
        {
            this.difficulty = difficulty;
            set = difficulty.BeatmapSet!;
            this.given = given;
            this.creator = creator;
            this.switchTo = switchTo;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            files = new VersionFiles(api, realm, storage, set.OnlineID);

            InternalChild = new Container
            {
                Masking = true,
                CornerRadius = 20,
                AutoSizeAxes = Axes.Both,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Children = new Drawable[]
                {
                    new Box
                    {
                        Colour = colourProvider.Background5,
                        RelativeSizeAxes = Axes.Both,
                    },
                    flow = new FillFlowContainer
                    {
                        Margin = new MarginPadding(20),
                        AutoSizeAxes = Axes.Y,
                        Width = 450,
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(15),
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            run().FireAndForget();
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (!finished)
            {
                // it leaves by itself, once everything has stopped or an import that had begun is done.
                cancellation.Cancel();
                return true;
            }

            return base.OnExiting(e);
        }

        private async Task run()
        {
            BeatmapInfo? opens = null;

            try
            {
                opens = await getLatest(cancellation.Token).ConfigureAwait(true);
            }
            catch (Exception e)
            {
                // an import that had begun can still fail after a cancel.
                if (e is not OperationCanceledException || !cancellation.IsCancellationRequested)
                {
                    Logger.Log($@"The latest version of set {set.OnlineID} could not be brought in: {e}");
                    notifications?.Post(new SimpleErrorNotification { Text = VersionHistoryStrings.GetLatestFailed });
                }
            }

            // before leaving, which is blocked until then.
            finished = true;

            if (opens != null)
                switchTo(opens);
            else
                this.Exit();
        }

        /// <summary>The difficulty to open, or null when nothing was changed.</summary>
        private async Task<BeatmapInfo?> getLatest(CancellationToken cancellationToken)
        {
            showWorking(VersionHistoryStrings.LookingForLatest);

            var versions = await files.ListAsync(cancellationToken).ConfigureAwait(true);

            if (versions.FirstOrDefault() is not APIBeatmapSetVersion latest)
                return stop(VersionHistoryStrings.NoLongerOnline);

            showWorking(VersionHistoryStrings.GettingVersion(latest.VersionNo));

            // not on the update thread, whose realm can still be from before a write elsewhere.
            var plan = await Task.Run(() => makePlan(versions, latest, cancellationToken), cancellationToken).ConfigureAwait(true);

            if (plan == null)
                return stop(VersionHistoryStrings.ChangedMeanwhile);

            if (plan.Merge == null)
                return stop(VersionHistoryStrings.UpToDate);

            var keepMine = new HashSet<LatestQuestion>();

            foreach (var question in plan.Questions)
            {
                if (await ask(question, plan.KnownOrigin, cancellationToken).ConfigureAwait(true))
                    keepMine.Add(question.Asked);
            }

            showWorking(VersionHistoryStrings.GettingVersion(latest.VersionNo));

            var (content, isLatest) = await Task.Run(() => build(plan.Merge, latest, keepMine, cancellationToken), cancellationToken).ConfigureAwait(true);

            showWorking(VersionHistoryStrings.GettingVersion(latest.VersionNo), canCancel: false);

            var (opens, keptIds) = await Task.Run(() => import(plan, content, isLatest, cancellationToken), cancellationToken).ConfigureAwait(true);

            if (opens == null)
                return stop(VersionHistoryStrings.ChangedMeanwhile);

            if (!keptIds)
                notifications?.Post(new SimpleErrorNotification { Text = VersionHistoryStrings.LatestOnlineIdsNotKept(latest.VersionNo) });

            return opens;
        }

        private BeatmapInfo? stop(LocalisableString reason)
        {
            notifications?.Post(new SimpleNotification { Text = reason });
            return null;
        }

        #region Off the update thread

        /// <summary>Null when the local copy is gone. The plan has no merge when there is nothing to bring in.</summary>
        private async Task<Plan?> makePlan(IReadOnlyList<APIBeatmapSetVersion> versions, APIBeatmapSetVersion latest, CancellationToken cancellationToken)
        {
            (string Name, string Hash)[]? stored = null;
            int? versionNo = null;
            var difficulties = Array.Empty<(string Name, int OnlineId)>();

            var planning = realm.Run(r =>
            {
                var managed = r.Find<BeatmapSetInfo>(set.ID);

                if ((stored = FilesOf(managed)) == null)
                    return null;

                versionNo = managed!.OnlineVersionNo;
                difficulties = managed.Beatmaps.AsEnumerable().Select(b => (b.DifficultyName, b.OnlineID)).ToArray();

                // whatever else differs is the player's own.
                return versionNo == latest.VersionNo && difficulties.All(d => d.OnlineId > 0)
                    ? null
                    : LatestMerge.PlanAsync(managed, files, versions, given, difficulty.Ruleset.CreateInstance(), cancellationToken);
            });

            if (stored == null)
                return null;

            if (planning == null)
                return new Plan(stored, null, false, []);

            var merge = await planning.ConfigureAwait(false);

            // without the ID of one that is online it cannot be submitted, and the import gives them back.
            if ((merge.SameAsLatest || versionNo == latest.VersionNo)
                && merge.Difficulties.All(d => d.Mine == null || d.Theirs == null || difficulties.Any(local => local.OnlineId == d.Theirs.OnlineId)))
            {
                realm.Write(r =>
                {
                    var managed = r.Find<BeatmapSetInfo>(set.ID);

                    if (FilesOf(managed)?.SequenceEqual(stored) == true && !(managed!.OnlineVersionNo >= merge.VersionNo))
                        managed.RecordOnlineVersionNo(merge.VersionNo, merge.OnlineIds);
                });

                return new Plan(stored, null, false, []);
            }

            var questions = new List<Question>();
            var origin = versions.FirstOrDefault(v => v.VersionNo == versionNo);

            foreach (var asked in merge.Questions)
            {
                if (asked.OnlineId is int onlineId)
                {
                    var outcome = merge.Difficulties.First(d => d.Question == asked);
                    questions.Add(new Question(asked, outcome.Mine == null, changesOf(asked, merge.Before(onlineId), outcome.Theirs, cancellationToken)));
                    continue;
                }

                // the copy as if it were a version. Its files are all in the local store, whatever the number.
                var mine = new APIBeatmapSetVersion
                {
                    VersionNo = latest.VersionNo,
                    Files = stored.Select(f => new APIMapReviewCopyFile { Filename = f.Name, Sha256 = f.Hash }).ToList(),
                };

                questions.Add(new Question(asked, false, await changesOfSet(origin ?? mine, latest, cancellationToken).ConfigureAwait(false)));
            }

            return new Plan(stored, merge, origin != null, questions);
        }

        private async Task<(IReadOnlyList<(string Name, byte[] Content)> Files, bool IsLatest)> build(LatestMerge merge, APIBeatmapSetVersion latest, IReadOnlySet<LatestQuestion> keepMine,
                                                                                                      CancellationToken cancellationToken)
        {
            var built = await merge.BuildAsync(keepMine, cancellationToken).ConfigureAwait(false);

            if (creator != null)
                built = built.Select(f => ReviewCopySource.IsChart(f.Name) ? (f.Name, VersionPackage.WithCreator(f.Content, creator)) : f).ToArray();

            return (built, built.Select(f => (f.Name, new MemoryStream(f.Content).ComputeSHA2Hash())).ToHashSet()
                                .SetEquals(latest.Files.Select(f => (f.Filename.ToStandardisedPath(), f.Sha256.ToLowerInvariant()))));
        }

        /// <summary>The difficulty to open, or null when the local copy is not what was planned on any more.</summary>
        private async Task<(BeatmapInfo? Opens, bool KeptIds)> import(Plan plan, IReadOnlyList<(string Name, byte[] Content)> content, bool isLatest, CancellationToken cancellationToken)
        {
            bool changedMeanwhile = false;

            try
            {
                var (imported, keptIds) = await VersionPackage.ImportAsync(beatmaps, set, content, isLatest, plan.Merge!.VersionNo, cancellationToken, () =>
                {
                    changedMeanwhile = realm.Run(r => FilesOf(r.Find<BeatmapSetInfo>(set.ID)))?.SequenceEqual(plan.Stored) != true;

                    if (changedMeanwhile)
                        throw new InvalidDataException(@"The local copy is not what was planned on any more.");
                }).ConfigureAwait(false);

                return (imported.PerformRead(s => (s.Beatmaps.FirstOrDefault(b => difficulty.OnlineID > 0 && b.OnlineID == difficulty.OnlineID)
                                                   ?? s.Beatmaps.FirstOrDefault(b => b.DifficultyName == difficulty.DifficultyName)
                                                   ?? s.Beatmaps.First()).Detach()), keptIds);
            }
            catch (InvalidDataException) when (changedMeanwhile)
            {
                return (null, false);
            }
        }

        /// <summary>Null when it is not there any more.</summary>
        public static (string Name, string Hash)[]? FilesOf(BeatmapSetInfo? managed)
            => managed?.DeletePending == false ? managed.Files.AsEnumerable().Select(f => (f.Filename, f.File.Hash)).Order().ToArray() : null;

        /// <summary>What changed on the whole map, and any setting that changed on some difficulties only.</summary>
        private async Task<ChangeRow[]> changesOfSet(APIBeatmapSetVersion older, APIBeatmapSetVersion newer, CancellationToken cancellationToken)
        {
            var converter = difficulty.Ruleset.CreateInstance().CreateReviewChangeConverter()!;
            var sections = await new VersionComparer(files, converter).CompareAsync(older, newer, cancellationToken).ConfigureAwait(false);

            return sections.SelectMany(s => rowsOf(s.OnlineId == null ? s : s with { Changes = s.Changes.Where(c => c.Flag.Scope == MapReviewWire.SCOPE_SETTING).ToArray() })).ToArray();
        }

        /// <summary>
        /// What changed on one difficulty, in what <see cref="LatestMerge"/> counts as its own. None if either side lacks it.
        /// </summary>
        private ChangeRow[] changesOf(LatestQuestion asked, LatestMerge.Difficulty? before, LatestMerge.Difficulty? after, CancellationToken cancellationToken)
        {
            if (before == null || after == null)
                return [];

            var ruleset = difficulty.Ruleset.CreateInstance();

            // a copy, as the merge still needs its own.
            var old = ChartFile.Read(before.Chart.Write(), ruleset);
            old.Fields = after.Fields;

            bool newImage = false;

            if ((before.HasOwnBackground || after.HasOwnBackground) && before.Background.Key != after.Background.Key)
                // under another name the chart says it.
                newImage = after.Background.IsNamed(before.Background.Name.ToStandardisedPath());
            else
                old.BackgroundFile = after.Background.Name;

            // the second one stands in for the others, or a setting would count as the whole map's.
            var changes = ruleset.CreateReviewChangeConverter()!.Compare(
            [
                new ReviewChangeDifficulty(after.OnlineId, string.Empty, Encoding.UTF8.GetString(old.Write()), Encoding.UTF8.GetString(after.Chart.Write())),
                new ReviewChangeDifficulty(0, string.Empty, string.Empty, string.Empty),
            ], cancellationToken).ToList();

            if (newImage)
                changes.Insert(0, new VersionChange(0, string.Empty, VersionHistoryStrings.Background.ToString(), new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_SET }));

            return rowsOf(new VersionSection(asked.Name, after.OnlineId, VersionSectionState.Changed, changes)).ToArray();
        }

        private static IEnumerable<ChangeRow> rowsOf(VersionSection section)
            => section.Changes.Count == 0 ? [] : section.Changes.Select(c => new ChangeRow(section, c)).Prepend(new ChangeRow(section, null));

        #endregion

        /// <summary>Whether the player keeps their own.</summary>
        private async Task<bool> ask(Question question, bool knownOrigin, CancellationToken cancellationToken)
        {
            var answered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var (onlineId, name, deletedOnline, theirVersion) = question.Asked;
            string? uploader = theirVersion?.Uploader?.OnlineID == api.LocalUser.Value.OnlineID ? null : theirVersion?.Uploader?.Username;

            var title = (onlineId, deletedOnline, question.DeletedHere, uploader) switch
            {
                // which side changed it is not known then.
                (null, _, _, _) when !knownOrigin => VersionHistoryStrings.DetailsDifferentOnline,
                (_, false, false, _) when !knownOrigin => VersionHistoryStrings.DifficultyDifferentOnline(name),
                (null, _, _, null) => VersionHistoryStrings.AlsoChangedDetailsOnline,
                (null, _, _, _) => VersionHistoryStrings.AlsoChangedDetails(uploader),
                (_, true, _, null) => VersionHistoryStrings.DeletedDifficultyOnline(name),
                (_, true, _, _) => VersionHistoryStrings.DeletedDifficulty(uploader, name),
                (_, _, true, null) => VersionHistoryStrings.ChangedOnlineWhatYouDeleted(name),
                (_, _, true, _) => VersionHistoryStrings.ChangedWhatYouDeleted(uploader, name),
                (_, _, _, null) => VersionHistoryStrings.AlsoChangedDifficultyOnline(name),
                _ => VersionHistoryStrings.AlsoChangedDifficulty(uploader, name),
            };

            var keepMine = new RoundedButton
            {
                Text = question.DeletedHere ? VersionHistoryStrings.KeepDeleted : VersionHistoryStrings.KeepMine,
                RelativeSizeAxes = Axes.X,
                Action = () => answered.TrySetResult(true),
                Enabled = { Value = false },
            };

            var useTheirs = question.DeletedHere ? new RoundedButton() : new DangerousRoundedButton();
            useTheirs.Text = deletedOnline ? VersionHistoryStrings.DeleteMineToo : uploader == null ? VersionHistoryStrings.UseLatest : VersionHistoryStrings.UseTheirs(uploader);
            useTheirs.RelativeSizeAxes = Axes.X;
            useTheirs.Action = () => answered.TrySetResult(false);
            useTheirs.Enabled.Value = false;

            flow.Child = textOf(title, 24);

            if (question.Changes.Count > 0)
            {
                var changes = new VersionHistoryPanel.ChangeList
                {
                    RelativeSizeAxes = Axes.X,
                    Height = Math.Min(question.Changes.Count, 10) * VersionHistoryPanel.DrawableChange.HEIGHT,
                };

                flow.Add(textOf(knownOrigin ? VersionHistoryStrings.WhatTheyChanged : VersionHistoryStrings.HowTheirsDiffers));
                flow.Add(changes);
                changes.Show(question.Changes);
            }
            else if (!deletedOnline)
                flow.Add(textOf(VersionHistoryStrings.ChangesNotListed));

            flow.AddRange(new Drawable[]
            {
                textOf(VersionHistoryStrings.StaysInHistory),
                keepMine,
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(5),
                    Children = new Drawable[]
                    {
                        useTheirs,
                        textOf(question.DeletedHere ? VersionHistoryStrings.DifficultyComesBack(name)
                            : onlineId == null ? VersionHistoryStrings.DetailsEditsAreLost
                            : VersionHistoryStrings.EditsAreLost(name)),
                    },
                },
                cancelButton(),
            });

            Scheduler.AddDelayed(() => keepMine.Enabled.Value = useTheirs.Enabled.Value = true, ANSWER_DELAY);

            using (cancellationToken.Register(() => answered.TrySetCanceled(cancellationToken)))
                return await answered.Task.ConfigureAwait(true);
        }

        private void showWorking(LocalisableString text, bool canCancel = true)
        {
            BackButtonVisibility.Value = canCancel;

            flow.Children = new Drawable[]
            {
                textOf(text, 24),
                new LoadingSpinner
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    State = { Value = Visibility.Visible },
                },
            };

            if (canCancel)
                flow.Add(cancelButton());
        }

        private RoundedButton cancelButton() => new RoundedButton
        {
            Text = WebCommonStrings.ButtonsCancel,
            RelativeSizeAxes = Axes.X,
            BackgroundColour = colourProvider.Background3,
            Action = this.Exit,
        };

        private OsuTextFlowContainer textOf(LocalisableString text, float size = 14) => new OsuTextFlowContainer(t => t.Font = OsuFont.Default.With(size: size))
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            TextAnchor = Anchor.TopCentre,
            Text = text,
        };

        protected override void Dispose(bool isDisposing)
        {
            // the game closes: an import must not begin any more.
            cancellation.Cancel();
            base.Dispose(isDisposing);
        }

        private sealed record Plan((string Name, string Hash)[] Stored, LatestMerge? Merge, bool KnownOrigin, IReadOnlyList<Question> Questions);

        private sealed record Question(LatestQuestion Asked, bool DeletedHere, IReadOnlyList<ChangeRow> Changes);
    }
}
