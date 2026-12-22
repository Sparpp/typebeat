// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JetBrains.Annotations;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Pooling;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using osu.Framework.Threading;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Select.Filter;
using osuTK;
using osuTK.Graphics;
using Realms;

namespace typebeat.Game.Screens.Select
{
    [Cached]
    public partial class BeatmapCarousel : Carousel<BeatmapInfo>
    {
        public Action<BeatmapInfo>? RequestPresentBeatmap { private get; init; }

        /// <summary>
        /// From the provided beatmaps, select the most appropriate one for the user's skill.
        /// </summary>
        public required Action<IEnumerable<GroupedBeatmap>> RequestRecommendedSelection { private get; init; }

        /// <summary>
        /// Selection requested for the provided beatmap.
        /// </summary>
        public required Action<GroupedBeatmap> RequestSelection { private get; init; }

        private IBindableList<BeatmapSetInfo> detachedBeatmaps = null!;

        private readonly LoadingLayer loading;

        private readonly BeatmapCarouselFilterGrouping grouping;

        private readonly Container loadingBand;

        /// <summary>
        /// Total number of beatmap difficulties displayed with the filter.
        /// </summary>
        public int MatchedBeatmapsCount => Filters.Last().BeatmapItemsCount;

        private float handScale = 1;

        /// <summary>
        /// The size the hand is drawn at, compared to what it lies in. It fills that at any scale.
        /// </summary>
        public float HandScale
        {
            get => handScale;
            set
            {
                if (handScale == value)
                    return;

                handScale = value;
                Scale = new Vector2(value);
                Size = new Vector2(1 / value);
                groupLabel.HandScale = value;
            }
        }

        public BeatmapCarousel()
        {
            DebounceDelay = 100;

            // One notch of the mouse wheel turns the hand by one card.
            Scroll.ScrollDistance = HandGeometry.SLOT_LENGTH;

            // At either end the hand can be pulled a little further, and goes back by itself.
            Scroll.ClampExtension = HandGeometry.MAX_PULL;

            // How quickly the hand follows a wheel turn or a jump: the framework eases by exp(-decay * ms).
            Scroll.DistanceDecayScroll = Scroll.DistanceDecayJump = Math.Log(2) / HandGeometry.TURN_HALF_TIME;

            Filters = new ICarouselFilter[]
            {
                new BeatmapCarouselFilterMatching(() => Criteria!),
                new BeatmapCarouselFilterSorting(() => Criteria!),
                grouping = new BeatmapCarouselFilterGrouping
                {
                    GetCriteria = () => Criteria!,
                    GetCollections = GetAllCollections,
                    GetLocalUserTopRanks = GetBeatmapInfoGuidToTopRankMapping,
                    GetFavouriteBeatmapSets = GetFavouriteBeatmapSets,
                }
            };

            AddInternal(groupLabel = new HandGroupLabel
            {
                // As a click on the group's divider does: opens it, or closes it while it is open.
                Clicked = group =>
                {
                    if (grouping.ItemMap.TryGetValue(group, out var groupItem))
                        Activate(groupItem.item);
                },
            });

            // Only over the band the hand occupies: the carousel covers the whole screen, and a loading layer blocks input.
            AddInternal(loadingBand = new Container
            {
                Anchor = Anchor.BottomLeft,
                Origin = Anchor.BottomLeft,
                RelativeSizeAxes = Axes.X,
                Child = loading = new LoadingLayer(),
            });
        }

        [BackgroundDependencyLoader]
        private void load(BeatmapStore beatmapStore, AudioManager audio, OsuConfigManager config, CancellationToken? cancellationToken)
        {
            setupPools();
            detachedBeatmaps = beatmapStore.GetBeatmapSets(cancellationToken);
            loadSamples(audio);

            config.BindWith(OsuSetting.RandomSelectAlgorithm, randomAlgorithm);
        }

        /// <summary>
        /// Whether the list is grouped. Each group then has a divider in the ring (see <see cref="HandCardGroup"/>), standing before its
        /// songs, which are in the ring too while the group is open. Any number of groups may be open.
        /// </summary>
        private bool grouped => grouping.GroupItems.Count > 0;

        /// <summary>
        /// The name of the group of the card in the middle of the ring, above the cards, while the list is grouped.
        /// </summary>
        private readonly HandGroupLabel groupLabel;

        /// <summary>
        /// The second ring: the selected mapset's difficulties, with the selected one at the front, from left to right. They stand
        /// amongst the cards of the first (as unmanaged panels), so as to be drawn behind the front half of it and in front of the back.
        /// </summary>
        private readonly List<HandDifficultyTab> difficultyTabs = new List<HandDifficultyTab>();

        private GroupedBeatmapSet? difficultyRingSet;

        /// <summary>
        /// How far round <see cref="difficultyTabs"/> is turned, in cards. Eased towards the selected one.
        /// </summary>
        private float difficultyRingTurn;

        private float difficultyRingAlpha;

        /// <summary>
        /// The shape of the ring for the hand's size this frame (see <see cref="HandGeometry.RingShapeFor"/>).
        /// </summary>
        private RingShape ringShape = HandGeometry.RingShapeFor(HandGeometry.CARD_WIDTH * 8, 1);

        protected override void LoadComplete()
        {
            base.LoadComplete();
            detachedBeatmaps.BindCollectionChanged(beatmapSetsChanged, true);

            Scroll.DistanceDecayScroll = Scroll.DistanceDecayJump = Math.Log(2) / HandGeometry.RING_TURN_HALF_TIME;

            // The ring's first and last cards come round to the middle like any other.
            EndsReachTheMiddle = true;
        }

        #region Beatmap source hookup

        private void beatmapSetsChanged(object? beatmaps, NotifyCollectionChangedEventArgs changed) => Schedule(() =>
        {
            // This callback is scheduled to ensure there's no added overhead during gameplay.
            // If this ever becomes an issue, it's important to note that the actual carousel filtering is already
            // implemented in a way it will only run when at song select.
            //
            // The overhead we are avoiding here is that of this method directly – things like Items.IndexOf calls
            // that can be slow for very large beatmap libraries. There are definitely ways to optimise this further.

            // TODO: moving management of BeatmapInfo tracking to BeatmapStore might be something we want to consider.
            // right now we are managing this locally which is a bit of added overhead.
            IEnumerable<BeatmapSetInfo>? newItems = changed.NewItems?.Cast<BeatmapSetInfo>();
            IEnumerable<BeatmapSetInfo>? oldItems = changed.OldItems?.Cast<BeatmapSetInfo>();

            switch (changed.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    if (!newItems!.Any())
                        return;

                    Items.AddRange(newItems!.SelectMany(s => s.Beatmaps));
                    break;

                case NotifyCollectionChangedAction.Remove:
                    bool selectedSetDeleted = false;

                    foreach (var set in oldItems!)
                    {
                        foreach (var beatmap in set.Beatmaps)
                        {
                            Items.RemoveAll(i => i is BeatmapInfo bi && beatmap.Equals(bi));
                            selectedSetDeleted |= CheckModelEquality((CurrentSelection as GroupedBeatmap)?.Beatmap, beatmap);
                        }
                    }

                    // After removing all items in this batch, we want to make an immediate reselection
                    // based on adjacency to the previous selection if it was deleted.
                    //
                    // This needs to be done immediately to avoid song select making a random selection.
                    // This needs to be done in this class because we need to know final display order.
                    // This needs to be done with attention to detail of which beatmaps have not been deleted.
                    if (selectedSetDeleted && CurrentSelectionIndex != null)
                    {
                        var items = GetCarouselItems()!;
                        if (items.Count == 0)
                            break;

                        bool success = false;

                        // Try selecting forwards first
                        for (int i = CurrentSelectionIndex.Value + 1; i < items.Count; i++)
                        {
                            if (attemptSelection(items[i]))
                            {
                                success = true;
                                break;
                            }
                        }

                        if (success)
                            break;

                        // Then try backwards (we might be at the end of available items).
                        for (int i = Math.Min(items.Count - 1, CurrentSelectionIndex.Value); i >= 0; i--)
                        {
                            if (attemptSelection(items[i]))
                                break;
                        }

                        bool attemptSelection(CarouselItem item)
                        {
                            if (item.Model is GroupedBeatmapSet || (item.Model is GroupedBeatmap && !grouping.BeatmapSetsGroupedTogether))
                            {
                                if (item.Model is GroupedBeatmap groupedBeatmap)
                                {
                                    // check the new selection wasn't deleted above
                                    if (!Items.Contains(groupedBeatmap.Beatmap))
                                        return false;

                                    RequestSelection(groupedBeatmap);
                                    return true;
                                }

                                if (item.Model is GroupedBeatmapSet groupedSet)
                                {
                                    if (oldItems.Contains(groupedSet.BeatmapSet))
                                        return false;

                                    selectRecommendedDifficultyForBeatmapSet(groupedSet);
                                    return true;
                                }
                            }

                            return false;
                        }
                    }

                    break;

                case NotifyCollectionChangedAction.Move:
                    // We can ignore move operations as we are applying our own sort in all cases.
                    break;

                case NotifyCollectionChangedAction.Replace:
                    var oldSetBeatmaps = oldItems!.Single().Beatmaps;
                    var newSetBeatmaps = newItems!.Single().Beatmaps.ToList();

                    // Handling replace operations is a touch manual, as we need to locally diff the beatmaps of each version of the beatmap set.
                    // Matching is done based on online IDs, then difficulty names as these are the most stable thing between updates (which are usually triggered
                    // by users editing the beatmap or by difficulty/metadata recomputation).
                    //
                    // In the case of difficulty reprocessing, this will trigger multiple times per beatmap as it's always triggering a set update.
                    // We may want to look to improve this in the future either here or at the source (only trigger an update after all difficulties
                    // have been processed) if it becomes an issue for animation or performance reasons.
                    foreach (var beatmap in oldSetBeatmaps)
                    {
                        int previousIndex = Items.IndexOf(beatmap);
                        Debug.Assert(previousIndex >= 0);

                        // we're intentionally being lenient with there being two difficulties with equal online ID or difficulty name.
                        // this can be the case when the user modifies the beatmap using the editor's "external edit" feature.
                        BeatmapInfo? matchingNewBeatmap =
                            newSetBeatmaps.FirstOrDefault(b => b.OnlineID > 0 && b.OnlineID == beatmap.OnlineID) ??
                            newSetBeatmaps.FirstOrDefault(b => b.DifficultyName == beatmap.DifficultyName && b.Ruleset.Equals(beatmap.Ruleset));

                        if (matchingNewBeatmap != null)
                        {
                            // TODO: should this exist in song select instead of here?
                            // we need to ensure the global beatmap is also updated alongside changes.
                            if (CurrentBeatmap != null && beatmap.Equals(CurrentBeatmap))
                            {
                                var id = matchingNewBeatmap.ID;

                                // The matching beatmap may have been deleted or invalidated in some way since this event was fired.
                                // Let's make sure we have the most up-to-date realm state of the current beatmap.
                                var refreshedNewBeatmap = realm.Run(r => r.FindWithRefresh<BeatmapInfo>(id)?.Detach());

                                if (refreshedNewBeatmap != null)
                                {
                                    matchingNewBeatmap = refreshedNewBeatmap;

                                    // we don't know in which group the matching new beatmap is, but that's fine - we can keep the previous one for now.
                                    // we are about to modify `Items`, which - if required - will trigger a re-filter,
                                    // which will pick a correct group - if one is present - via `HandleFilterCompleted()`.
                                    RequestSelection(new GroupedBeatmap(CurrentGroupedBeatmap?.Group, matchingNewBeatmap));
                                }
                            }

                            Items.ReplaceRange(previousIndex, 1, [matchingNewBeatmap]);
                            newSetBeatmaps.Remove(matchingNewBeatmap);
                        }
                        else
                        {
                            Items.RemoveAt(previousIndex);
                        }
                    }

                    // Add any items which weren't found in the previous pass (difficulty names didn't match).
                    foreach (var beatmap in newSetBeatmaps)
                        Items.Add(beatmap);

                    break;

                case NotifyCollectionChangedAction.Reset:
                    Items.Clear();
                    break;
            }
        });

        #endregion

        #region Selection handling

        /// <summary>
        /// The groups whose songs the hand shows. Empty when not grouping.
        /// </summary>
        private HashSet<GroupDefinition> shownGroups = new HashSet<GroupDefinition>();

        /// <summary>
        /// The mapset holding the current selection.
        /// </summary>
        protected GroupedBeatmapSet? ExpandedBeatmapSet { get; private set; }

        /// <summary>
        /// The groups that should be open. Some may be filtered away at the moment, and are open again when they are back. The hand changes
        /// over to these when it can, see <see cref="syncShownState"/>.
        /// </summary>
        private readonly HashSet<GroupDefinition> openGroups = new HashSet<GroupDefinition>();

        /// <summary>
        /// Whether the last open group was closed by hand, so that none is opened for want of one. Selecting something opens its group again.
        /// </summary>
        private bool allGroupsClosed;

        /// <summary>
        /// Whether <see cref="shownGroups"/> is up to date with <see cref="openGroups"/>.
        /// </summary>
        private bool shownGroupsValid;

        private GroupMode? lastGroupMode;

        private void openGroup(GroupDefinition group)
        {
            openGroups.Add(group);
            allGroupsClosed = false;
            shownGroupsValid = false;
        }

        /// <summary>
        /// Opens <paramref name="group"/>, or closes it while it is open. The others stay as they are.
        /// </summary>
        private void toggleGroup(GroupDefinition group)
        {
            // One of those shown may have been opened only for want of another (see resolveShownGroups). It counts as open from here on.
            // Not when a group was opened or closed just before, which those shown have yet to follow.
            if (shownGroupsValid)
                openGroups.UnionWith(shownGroups);

            if (openGroups.Remove(group))
            {
                allGroupsClosed = !openGroups.Any(grouping.GroupItems.ContainsKey);
                shownGroupsValid = false;
            }
            else
                openGroup(group);
        }

        protected override bool ShouldActivateOnKeyboardSelection(CarouselItem item) =>
            grouping.BeatmapSetsGroupedTogether && item.Model is GroupedBeatmap;

        /// <summary>
        /// The currently selected <see cref="GroupedBeatmap"/>.
        /// </summary>
        /// <remarks>
        /// The selection is never reset due to not existing. It can be set to anything.
        /// If no matching carousel item exists, there will be no visually selected item while waiting for potential new item which matches.
        /// </remarks>
        public GroupedBeatmap? CurrentGroupedBeatmap
        {
            get => CurrentSelection as GroupedBeatmap;
            set => CurrentSelection = value;
        }

        /// <summary>
        /// The currently selected <see cref="BeatmapInfo"/>.
        /// </summary>
        /// <remarks>
        /// This is a property mostly dedicated to external consumers who only care about showing some particular copy of a beatmap
        /// (there could be multiple cards for one beatmap due to grouping).
        /// Through this property, the carousel basically figures out what group to use internally.
        /// </remarks>
        public BeatmapInfo? CurrentBeatmap
        {
            get => CurrentGroupedBeatmap?.Beatmap;
            set
            {
                if (value == null)
                {
                    CurrentGroupedBeatmap = null;
                    return;
                }

                if (CurrentGroupedBeatmap != null && value.Equals(CurrentGroupedBeatmap.Beatmap))
                    return;

                // it is not universally guaranteed that the carousel items will be materialised at the time this is set.
                // therefore, in cases where it is known that they will not be, default to a null group.
                // even if grouping is active, this will be rectified to a correct group on the next invocation of `HandleFilterCompleted()`.
                CurrentGroupedBeatmap = IsLoaded && !IsFiltering
                    ? GetCarouselItems()?.Select(item => item.Model).OfType<GroupedBeatmap>().FirstOrDefault(gb => gb.Beatmap.Equals(value))
                    : new GroupedBeatmap(null, value);
            }
        }

        protected override void HandleItemActivated(CarouselItem item)
        {
            try
            {
                switch (item.Model)
                {
                    case GroupDefinition group:
                        // The divider stays in the middle either way.
                        toggleGroup(group);
                        return;

                    case GroupedBeatmapSet groupedSet:
                        // The selected mapset stays this one card, its difficulties in the ring behind it. As with a difficulty, the
                        // click after the one that selected it starts it.
                        if (CurrentSelection is GroupedBeatmap selected && groupedSet.Equals(ExpandedBeatmapSet) && grouping.ItemMap.ContainsKey(selected))
                        {
                            RequestPresentBeatmap?.Invoke(selected.Beatmap);
                            return;
                        }

                        selectNearDifficultyForBeatmapSet(groupedSet, item);
                        return;

                    case GroupedBeatmap groupedBeatmap:
                        if (CurrentSelection != null && CheckModelEquality(CurrentSelection, groupedBeatmap))
                        {
                            RequestPresentBeatmap?.Invoke(groupedBeatmap.Beatmap);
                            return;
                        }

                        RequestSelection(groupedBeatmap);
                        return;
                }
            }
            finally
            {
                playActivationSound(item);
            }
        }

        protected override void HandleItemSelected(object? model)
        {
            base.HandleItemSelected(model);

            switch (model)
            {
                case GroupedBeatmapSet:
                case GroupDefinition:
                    throw new InvalidOperationException("Groups should never become selected");

                case GroupedBeatmap groupedBeatmap:
                    var set = groupedBeatmap.Beatmap.BeatmapSet!;

                    // A selection made before items exist has no group yet; it is given one once filtering completes.
                    if (groupedBeatmap.Group != null)
                        openGroup(groupedBeatmap.Group);

                    allGroupsClosed = false;
                    shownGroupsValid = false;

                    setExpandedSet(new GroupedBeatmapSet(groupedBeatmap.Group, set));
                    break;
            }
        }

        protected override bool HandleItemsChanged(NotifyCollectionChangedEventArgs args)
        {
            switch (args.Action)
            {
                case NotifyCollectionChangedAction.Add:
                case NotifyCollectionChangedAction.Remove:
                case NotifyCollectionChangedAction.Move:
                case NotifyCollectionChangedAction.Reset:
                    return true;

                case NotifyCollectionChangedAction.Replace:
                    var oldBeatmaps = args.OldItems!.OfType<BeatmapInfo>().ToList();
                    var newBeatmaps = args.NewItems!.OfType<BeatmapInfo>().ToList();

                    for (int i = 0; i < oldBeatmaps.Count; i++)
                    {
                        var oldBeatmap = oldBeatmaps[i];
                        var newBeatmap = newBeatmaps[i];

                        // Ignore changes which don't concern us.
                        //
                        // Here are some examples of things that can go wrong:
                        // - Background difficulty calculation runs and causes a realm update.
                        //   We use `BeatmapDifficultyCache` and don't want to know about these.
                        // - Background user tag population runs and causes a realm update.
                        //   We don't display user tags so want to ignore this.
                        bool equalForDisplayPurposes =
                            // covers import-as-update flows, such as updating the beatmap with the latest online versions, or external editing inside editor
                            oldBeatmap.ID == newBeatmap.ID &&
                            // covers changes to the installed file
                            oldBeatmap.Hash == newBeatmap.Hash &&
                            // Website corrections preserve file hashes.
                            oldBeatmap.Metadata.Title == newBeatmap.Metadata.Title &&
                            oldBeatmap.Metadata.TitleUnicode == newBeatmap.Metadata.TitleUnicode &&
                            oldBeatmap.Metadata.Artist == newBeatmap.Metadata.Artist &&
                            oldBeatmap.Metadata.ArtistUnicode == newBeatmap.Metadata.ArtistUnicode &&
                            oldBeatmap.Metadata.Source == newBeatmap.Metadata.Source &&
                            oldBeatmap.Metadata.Tags == newBeatmap.Metadata.Tags &&
                            // sanity check
                            oldBeatmap.OnlineID == newBeatmap.OnlineID &&
                            // displayed on card
                            oldBeatmap.Status == newBeatmap.Status &&
                            // displayed on card
                            oldBeatmap.DifficultyName == newBeatmap.DifficultyName &&
                            // The update button can change without changing the installed map's hash or status.
                            oldBeatmap.BeatmapSet?.AllBeatmapsUpToDate == newBeatmap.BeatmapSet?.AllBeatmapsUpToDate &&
                            // hidden changed, needs re-filter
                            oldBeatmap.Hidden == newBeatmap.Hidden &&
                            // might be used for grouping, returning from gameplay
                            oldBeatmap.LastPlayed == newBeatmap.LastPlayed &&
                            // "Group by WPM" and "Sort by WPM" (see StoredBeatmapFacts); written by save and by the
                            // background backfill, which churns only once, after the realm schema 59 migration
                            oldBeatmap.TargetWpm.Equals(newBeatmap.TargetWpm) &&
                            // the "wpm" and "cpm" search filters, backfilled the same way after schema 69
                            oldBeatmap.AverageWpm.Equals(newBeatmap.AverageWpm) &&
                            // the "freestyle" search filter, likewise after schema 70
                            oldBeatmap.FreestylePercentage.Equals(newBeatmap.FreestylePercentage) &&
                            // "Group by enabled on intro": the stored beatdrop, and the set's own override, which the
                            // "Use on game intro" toggle writes and which must move the set the moment it is toggled
                            oldBeatmap.HasIntroBeatdrop == newBeatmap.HasIntroBeatdrop &&
                            oldBeatmap.BeatmapSet?.IntroPoolInclusion == newBeatmap.BeatmapSet?.IntroPoolInclusion;

                        if (equalForDisplayPurposes)
                            return false;
                    }

                    return true;

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        protected override void FindCarouselItemsForSelection(ref Selection keyboardSelection, ref Selection selection, IList<CarouselItem> items)
        {
            if (keyboardSelection.Model != null && grouping.ItemMap.TryGetValue(cardModelFor(keyboardSelection.Model), out var keyboardSelectionItem))
                keyboardSelection = keyboardSelection with { CarouselItem = keyboardSelectionItem.item, Index = keyboardSelectionItem.index };

            if (selection.Model != null && grouping.ItemMap.TryGetValue(cardModelFor(selection.Model), out var selectionItem))
                selection = selection with { CarouselItem = selectionItem.item, Index = selectionItem.index };
        }

        /// <summary>
        /// The model whose card stands for <paramref name="model"/> in the hand: a difficulty's is its mapset's, while mapsets are kept
        /// together.
        /// </summary>
        private object cardModelFor(object model)
            => model is GroupedBeatmap groupedBeatmap && grouping.BeatmapSetsGroupedTogether ? setOf(groupedBeatmap) : model;

        private static GroupedBeatmapSet setOf(GroupedBeatmap groupedBeatmap) => new GroupedBeatmapSet(groupedBeatmap.Group, groupedBeatmap.Beatmap.BeatmapSet!);

        protected override void HandleFilterCompleted()
        {
            base.HandleFilterCompleted();

            // Grouped another way, the groups are others, even where they are called the same.
            bool groupModeChanged = lastGroupMode != Criteria?.Group;
            lastGroupMode = Criteria?.Group;

            if (groupModeChanged)
            {
                openGroups.Clear();
                allGroupsClosed = false;
            }

            attemptSelectSingleFilteredResult();

            if (CurrentSelection is GroupedBeatmap selection)
            {
                // Check whether the selection-group mapping is still valid post-filter.
                if (!grouping.ItemMap.ContainsKey(selection))
                {
                    // If the group no longer exists (or the item no longer exists in the previous group), grab an arbitrary other instance of the beatmap under the first group encountered.
                    var newSelection = GetCarouselItems()?
                                       .Select(i => i.Model)
                                       .OfType<GroupedBeatmap>()
                                       .FirstOrDefault(gb => CheckModelEquality(gb.Beatmap, selection.Beatmap));

                    // Only change the selection if we actually got a positive hit.
                    // This is necessary so that selection isn't lost if the card reappears later due to e.g. unapplying some filter criteria that made it disappear in the first place.
                    if (newSelection != null)
                        CurrentSelection = newSelection;
                }
            }

            // Transfer the flag state across to the new models.
            if (ExpandedBeatmapSet != null) setExpandedSet(ExpandedBeatmapSet);

            if (groupModeChanged && CurrentSelection is GroupedBeatmap { Group: GroupDefinition selectionGroup })
                openGroups.Add(selectionGroup);

            // A filter result applies at once.
            applyShownState(resolveShownGroups());

            foreach (var card in Scroll.Panels.OfType<HandCardMapset>().Where(p => p.Item != null))
                updateVisibleBeatmaps((GroupedBeatmapSet)card.Item!.Model, card);
        }

        /// <summary>
        /// In the ring, a mapset is entered at the end nearer to where the selection was: at its first difficulty when it comes after
        /// the selection, at its last when it comes before. The ring then turns on by one card rather than jumping across the mapset.
        /// </summary>
        private void selectNearDifficultyForBeatmapSet(GroupedBeatmapSet set, CarouselItem setItem)
        {
            if (CurrentSelectionItem == null || !grouping.SetItems.TryGetValue(set, out var items))
            {
                selectRecommendedDifficultyForBeatmapSet(set);
                return;
            }

            var difficulties = items.Where(i => i.Model is GroupedBeatmap)
                                    .OrderBy(i => grouping.ItemMap[i.Model].index)
                                    .Select(i => (GroupedBeatmap)i.Model)
                                    .ToList();

            if (difficulties.Count == 0)
                return;

            bool fromBefore = setItem.CarouselYPosition > CurrentSelectionItem.CarouselYPosition;
            RequestSelection(fromBefore ? difficulties[0] : difficulties[^1]);
        }

        /// <summary>
        /// With the selected mapset's difficulties in a ring behind it (see <see cref="difficultyTabs"/>), down selects the difficulty to
        /// the right of the selected one and up the one to its left. Past the last one either way, the keyboard moves on to the songs
        /// beside it, as it does along the ring, marking them without selecting them; coming back to the selected mapset, it is back on
        /// the selected difficulty.
        /// </summary>
        protected override bool HandleKeyboardTraversal(int direction)
        {
            if (!grouping.BeatmapSetsGroupedTogether || CurrentSelection is not GroupedBeatmap selected
                || CurrentSelectionItem == null)
                return false;

            // Down is to the right, up to the left.
            int side = Math.Sign(direction);
            bool onSelection = CurrentKeyboardSelectionItem == CurrentSelectionItem;

            if (onSelection && difficultyRingSet != null)
            {
                // From the selection itself rather than the cards, which only catch up with it in the next update.
                int index = difficultyTabs.FindIndex(t => CheckModelEquality(t.DifficultyItem.Model, selected));
                int next = index + side;

                if (index >= 0 && next >= 0 && next < difficultyTabs.Count)
                {
                    Activate(difficultyTabs[next].DifficultyItem);
                    return true;
                }
            }

            TraverseKeyboardSelection(side);

            if (CurrentKeyboardSelectionItem?.Model is GroupedBeatmapSet set && set.Equals(setOf(selected)))
            {
                // Leaving the selected difficulty, past the mapset's own card; coming back to it, onto the selected difficulty.
                if (onSelection)
                    TraverseKeyboardSelection(side);
                else
                    SetKeyboardSelection(selected);
            }

            return true;
        }

        /// <summary>
        /// In the ring, left and right turn it by one card, on to the next mapset, which is entered at its nearer end (see
        /// <see cref="selectNearDifficultyForBeatmapSet"/>). They go straight past the divider of an open group, from its songs to
        /// those of the group beside it, and stop at that of a closed one, marking it: its songs are not there to go on to.
        /// </summary>
        protected override bool HandleSetTraversal(int direction)
        {
            if (!grouped || CurrentKeyboardSelectionItem is not CarouselItem from || GetCarouselItems() is not IList<CarouselItem> all)
                return false;

            // With the keyboard on another song than the selected one, that one is selected first.
            if (from != CurrentSelectionItem && from.Model is not GroupDefinition && !isCardOfSelection(from))
                return false;

            int start = all.IndexOf(from);

            if (start < 0)
                return false;

            int step = Math.Sign(direction);

            for (int i = (start + step + all.Count) % all.Count; i != start; i = (i + step + all.Count) % all.Count)
            {
                var item = all[i];

                if (!item.IsVisible || (item.Model is GroupDefinition && item.IsExpanded))
                    continue;

                if (item.Model is GroupDefinition)
                    SetKeyboardSelection(item.Model);
                else if (!isCardOfSelection(item))
                    Activate(item);
                else if (from.Model is GroupDefinition)
                {
                    // Back on the selected song, from a divider. Activating it would start it.
                    SetKeyboardSelection(CurrentSelection);
                }
                else
                {
                    // Its own card, as the keyboard is on one of its difficulties.
                    continue;
                }

                return true;
            }

            return true;
        }

        /// <summary>
        /// Whether <paramref name="item"/>'s card is the one standing for the current selection.
        /// </summary>
        private bool isCardOfSelection(CarouselItem item)
            => CurrentSelection is GroupedBeatmap selected && CheckModelEquality(cardModelFor(selected), cardModelFor(item.Model));

        private void selectRecommendedDifficultyForBeatmapSet(GroupedBeatmapSet set)
        {
            // Selecting a set isn't valid – let's re-select the first visible difficulty.
            if (grouping.SetItems.TryGetValue(set, out var items))
            {
                var beatmaps = items.Select(i => i.Model).OfType<GroupedBeatmap>();
                RequestRecommendedSelection(beatmaps);
            }
        }

        /// <summary>
        /// If we don't have a selection and there's a single beatmap set returned, select it for the user.
        /// </summary>
        private void attemptSelectSingleFilteredResult()
        {
            var items = GetCarouselItems();

            if (items == null || items.Count == 0) return;

            BeatmapSetInfo? beatmapSetInfo = null;

            foreach (var item in items)
            {
                if (item.Model is GroupedBeatmap groupedBeatmap)
                {
                    var beatmapInfo = groupedBeatmap.Beatmap;

                    if (beatmapSetInfo == null)
                    {
                        beatmapSetInfo = beatmapInfo.BeatmapSet!;
                        continue;
                    }

                    // Found a beatmap with a different beatmap set, abort.
                    if (!beatmapSetInfo.Equals(beatmapInfo.BeatmapSet))
                        return;
                }
            }

            var beatmaps = items.Select(i => i.Model).OfType<GroupedBeatmap>();

            // do not request recommended selection if the user already had selected a difficulty within the single filtered beatmap set,
            // as it could change the difficulty that will be selected
            var preexistingSelection = beatmaps.FirstOrDefault(b => b.Equals(CurrentSelection as GroupedBeatmap));

            if (preexistingSelection != null)
            {
                // the selection might not have an item associated with it, if it was fully filtered away previously
                // in this case, request to reselect it
                if (CurrentSelectionItem == null)
                    RequestSelection(preexistingSelection);

                return;
            }

            RequestRecommendedSelection(beatmaps);
        }

        protected override bool CheckValidForGroupSelection(CarouselItem item) => item.Model is GroupDefinition;

        protected override bool CheckValidForSetSelection(CarouselItem item)
        {
            switch (item.Model)
            {
                case GroupedBeatmapSet:
                    return true;

                // Only where difficulties are not shown as mapsets.
                case GroupedBeatmap:
                    return !grouping.BeatmapSetsGroupedTogether;

                case GroupDefinition:
                    return false;

                default:
                    throw new ArgumentException($"Unsupported model type {item.Model}");
            }
        }

        private void setExpandedSet(GroupedBeatmapSet set)
        {
            if (ExpandedBeatmapSet != null && grouping.ItemMap.TryGetValue(ExpandedBeatmapSet, out var previous))
                previous.item.IsExpanded = false;

            // It's important that we update the stored ExpandedBeatmapSet even when
            // sets are not grouped together.
            //
            // This is stored when selection is changed and used later to ensure correct
            // visual states are achieved (see call of this method in `HandleFilterCompleted`
            // for an important case).
            ExpandedBeatmapSet = set;

            if (grouping.ItemMap.TryGetValue(set, out var current))
                current.item.IsExpanded = true;
        }

        /// <summary>
        /// Those of <see cref="openGroups"/> that exist. Unless every group was closed by hand there is always one, so the hand is not
        /// without songs for want of an open group: that of the selection, else the first.
        /// </summary>
        private HashSet<GroupDefinition> resolveShownGroups()
        {
            var groups = openGroups.Where(grouping.GroupItems.ContainsKey).ToHashSet();

            if (grouped && groups.Count == 0 && !allGroupsClosed)
            {
                if (CurrentSelection is GroupedBeatmap { Group: GroupDefinition selectionGroup } && grouping.GroupItems.ContainsKey(selectionGroup))
                    groups.Add(selectionGroup);
                else if (GetCarouselItems()?.Select(i => i.Model).OfType<GroupDefinition>().FirstOrDefault() is GroupDefinition first)
                    groups.Add(first);
            }

            return groups;
        }

        private bool isInShownGroup(GroupDefinition? group) => !grouped || (group != null && shownGroups.Contains(group));

        /// <summary>
        /// Makes the hand show the songs of <paramref name="groups"/>.
        /// </summary>
        private void applyShownState(HashSet<GroupDefinition> groups)
        {
            var opened = groups.Except(shownGroups).ToList();

            shownGroups = groups;
            shownGroupsValid = true;

            foreach (var group in opened)
                openedAt[group] = Time.Current;

            toggledAt = Time.Current;
            followersWait = 0;
            followersDuration = slide_out_duration;
            panelMoves.Clear();

            applyVisibility();

            // The selection's card is there again. Not while the keyboard is on a divider, which stays in the middle as it is opened.
            if (CurrentSelection is GroupedBeatmap { Group: GroupDefinition selectionGroup } && opened.Contains(selectionGroup)
                                                                                             && CurrentKeyboardSelectionModel is not GroupDefinition)
                ResetKeyboardSelection();
        }

        /// <summary>
        /// Gives every item its visibility for the shown state: a divider per group, and one card per mapset of the shown groups (or per
        /// difficulty, while mapsets are not kept together).
        /// </summary>
        private void applyVisibility()
        {
            var items = GetCarouselItems();

            if (items == null)
                return;

            bool setsTogether = grouping.BeatmapSetsGroupedTogether;

            foreach (var item in items)
            {
                switch (item.Model)
                {
                    case GroupDefinition g:
                        item.IsVisible = true;
                        item.IsExpanded = shownGroups.Contains(g);
                        break;

                    case GroupedBeatmapSet s:
                        item.IsVisible = isInShownGroup(s.Group);
                        item.IsExpanded = s.Equals(ExpandedBeatmapSet);
                        break;

                    case GroupedBeatmap b:
                        item.IsVisible = !setsTogether && isInShownGroup(b.Group);
                        break;
                }
            }

            InvalidateLayout();
        }

        protected override double? GetScrollTarget()
        {
            double? target = base.GetScrollTarget();

            // if the base implementation returned null, it means that the keyboard selection has been filtered out and is no longer visible
            // attempt a fallback to other possibly expanded items (set first, then group)
            if (target == null)
            {
                CarouselItem? targetItem = null;

                if (ExpandedBeatmapSet != null && grouping.ItemMap.TryGetValue(ExpandedBeatmapSet, out var setItem) && (setItem.item.IsVisible || !grouped))
                    targetItem = setItem.item;

                // With the selection's group closed, its divider, or without a selection the first open group's.
                if (targetItem == null && ExpandedBeatmapSet?.Group is GroupDefinition group && grouping.ItemMap.TryGetValue(group, out var groupItem))
                    targetItem = groupItem.item;

                targetItem ??= GetCarouselItems()?.FirstOrDefault(i => i.Model is GroupDefinition && i.IsExpanded);

                if (targetItem != null)
                    target = middleOf(targetItem);
            }

            return target;
        }

        private static double middleOf(CarouselItem item) => item.CarouselYPosition + item.DrawHeight / 2;

        // As far as the cards themselves, so that the first and the last one stop right at the edge of the screen.
        protected override (float Before, float After) GetPanelExtent(CarouselItem item)
        {
            if (item.Model is GroupDefinition)
                return (HandGeometry.SLEEVE_WIDTH / 2, HandGeometry.SLEEVE_WIDTH / 2);

            const float half_card = HandGeometry.CARD_WIDTH / 2;

            int stackSize = item.Model is GroupedBeatmapSet set && grouping.SetItems.TryGetValue(set, out var items) ? items.Count(i => i.Model is GroupedBeatmap) : 1;

            return (half_card, half_card + HandGeometry.StackWidth(stackSize));
        }

        // Some card always comes to rest in the middle, except at the ends of the hand. The dividers of open groups are turned past: the
        // hand rests at a song either side of them.
        protected override double? GetSettleTarget(double targetMiddle)
        {
            double? settle = GetNearestVisibleMiddle(targetMiddle, isOpenDivider);

            // Turned as far as an open sleeve, it goes on to what is past that, however little further it is back to where it was.
            if (GetNearestVisibleMiddle(targetMiddle) is double nearest && nearest != settle && nearest != restingMiddle)
            {
                var beyond = GetCarouselItems()!.Where(i => i.IsVisible && !isOpenDivider(i)).Select(middleOf);

                settle = nearest > restingMiddle
                    ? beyond.Where(m => m > nearest).Select(m => (double?)m).FirstOrDefault() ?? settle
                    : beyond.Where(m => m < nearest).Select(m => (double?)m).LastOrDefault() ?? settle;
            }

            restingMiddle = settle ?? targetMiddle;
            return settle;
        }

        private static bool isOpenDivider(CarouselItem item) => item.Model is GroupDefinition && item.IsExpanded;

        /// <summary>
        /// Where the middle of the hand last rested, or was sent to, from where the user turns it.
        /// </summary>
        private double restingMiddle;

        #endregion

        #region Audio

        private Sample? sampleChangeDifficulty;
        private Sample? sampleChangeSet;
        private Sample? sampleToggleGroup;

        private double audioFeedbackLastPlaybackTime;

        private void loadSamples(AudioManager audio)
        {
            sampleChangeDifficulty = audio.Samples.Get(@"SongSelect/select-difficulty");
            sampleChangeSet = audio.Samples.Get(@"SongSelect/select-expand");
            sampleToggleGroup = audio.Samples.Get(@"SongSelect/select-group");

            spinSample = audio.Samples.Get("SongSelect/random-spin");
            randomSelectSample = audio.Samples.Get(@"SongSelect/select-random");
        }

        private void playActivationSound(CarouselItem item)
        {
            if (Time.Current - audioFeedbackLastPlaybackTime >= OsuGameBase.SAMPLE_DEBOUNCE_TIME)
            {
                switch (item.Model)
                {
                    case GroupDefinition:
                        sampleToggleGroup?.Play();
                        return;

                    case GroupedBeatmapSet:
                        sampleChangeSet?.Play();
                        return;

                    case GroupedBeatmap:
                        sampleChangeDifficulty?.Play();
                        return;
                }

                audioFeedbackLastPlaybackTime = Time.Current;
            }
        }

        #endregion

        #region Hand

        /// <summary>
        /// Sinks every card but the selected one out of view below the screen.
        /// </summary>
        public bool VisuallyFocusSelected { get; set; }

        private float selectionFocusOffset;

        /// <summary>
        /// The band the hand takes input in: from a little above the highest card down to the bottom of the screen.
        /// </summary>
        protected override bool ReceivesInputAt(Vector2 screenSpacePosition)
        {
            var local = ToLocalSpace(screenSpacePosition);

            if (local.X >= 0 && local.X <= DrawWidth && local.Y <= DrawHeight && local.Y >= HandGeometry.BandTop(DrawSize))
                return true;

            // The tops of the second ring's cards reach higher.
            return difficultyTabs.Any(t => t.IsPresent && t.Parent != null && t.ReceivePositionalInputAt(screenSpacePosition));
        }

        protected override void Update()
        {
            loadingBand.Height = Math.Max(0, DrawHeight - HandGeometry.BandTop(DrawSize));

            // Before the carousel creates this frame's cards, so a change applied at once never shows the old view's cards.
            ringShape = HandGeometry.RingShapeFor(DrawWidth, HandScale);
            DisplayHalfExtent = ringShape.VisibleSlots * HandGeometry.SLOT_LENGTH;

            syncShownState();

            if (!Scroll.UserScrolling)
                restingMiddle = Scroll.Target + DrawWidth / 2;

            base.Update();

            selectionFocusOffset = (float)Interpolation.DampContinuously(selectionFocusOffset,
                VisuallyFocusSelected ? HandGeometry.TOP_FROM_BOTTOM + HandGeometry.CARD_HEIGHT : 0, 100, Time.Elapsed);

            updateGroupLabel();

            updateDifficultyRing();
        }

        /// <summary>
        /// Shows the selected mapset's difficulties in the second ring, behind the first, turned so the selected one is at the front, or
        /// fades the ring away when there is no mapset selected.
        /// </summary>
        private void updateDifficultyRing()
        {
            List<CarouselItem>? items = null;

            // The carousel may have retired every panel (after a new filter), these with them.
            if (difficultyTabs.Any(t => t.LifetimeEnd != double.MaxValue || t.Parent == null))
            {
                clearDifficultyRing();
                difficultyRingSet = null;
            }

            if (grouping.BeatmapSetsGroupedTogether && CurrentSelection is GroupedBeatmap
                && ExpandedBeatmapSet != null && isInShownGroup(ExpandedBeatmapSet.Group)
                && grouping.SetItems.TryGetValue(ExpandedBeatmapSet, out var setItems))
            {
                items = setItems.Where(i => i.Model is GroupedBeatmap).OrderBy(i => grouping.ItemMap[i.Model].index).ToList();

                // A mapset of one difficulty has it behind it too.
                if (items.Count == 0)
                    items = null;
            }

            if (items != null && (!ExpandedBeatmapSet!.Equals(difficultyRingSet) || !difficultyTabs.Select(t => t.DifficultyItem).SequenceEqual(items)))
            {
                bool sameSet = ExpandedBeatmapSet.Equals(difficultyRingSet);

                clearDifficultyRing();

                foreach (var item in items)
                {
                    var tab = new HandDifficultyTab(item) { Action = () => Activate(item) };
                    difficultyTabs.Add(tab);
                    AddUnmanagedPanel(tab);
                }

                difficultyRingSet = ExpandedBeatmapSet;

                // A mapset newly selected comes in with its selected difficulty at the front already.
                if (!sameSet)
                {
                    difficultyRingAlpha = 0;
                    difficultyRingTurn = Math.Max(0, difficultyTabs.FindIndex(t => CheckModelEquality(t.DifficultyItem.Model, CurrentSelection)));
                }
            }

            // While the keyboard is off on another song, that song is in the middle, so the ring makes way.
            bool keyboardOnSelection = CurrentKeyboardSelectionItem == null || CurrentKeyboardSelectionItem == CurrentSelectionItem;

            difficultyRingAlpha = (float)Interpolation.DampContinuously(difficultyRingAlpha, items != null && keyboardOnSelection ? 1 : 0, 60, Time.Elapsed);

            if (items == null && difficultyRingAlpha < 0.01f)
            {
                clearDifficultyRing();
                difficultyRingSet = null;
                return;
            }

            if (items == null)
                difficultyRingSet = null;

            int selectedIndex = difficultyTabs.FindIndex(t => CheckModelEquality(t.DifficultyItem.Model, CurrentSelection));

            if (selectedIndex >= 0)
                difficultyRingTurn = (float)Interpolation.DampContinuously(difficultyRingTurn, selectedIndex, HandGeometry.RING_TURN_HALF_TIME, Time.Elapsed);

            var shape = HandGeometry.DifficultyRingShape(ringShape);

            // The panels' space, which the cards of the first ring are placed in as if it were this carousel's.
            var origin = Scroll.Panels.ToLocalSpace(ToScreenSpace(Vector2.Zero));

            for (int i = 0; i < difficultyTabs.Count; i++)
            {
                var tab = difficultyTabs[i];
                float slot = i - difficultyRingTurn;

                tab.Selected = i == selectedIndex;

                var pose = HandGeometry.Ring(slot, tab.Lift, DrawSize, shape);
                float brightness = pose.Brightness * HandGeometry.DIFFICULTY_RING_BRIGHTNESS;

                // Its top shows over the selected card of the first ring, which stands lifted in front of it.
                tab.Position = origin + pose.Position + new Vector2(0, selectionFocusOffset - HandGeometry.SELECTED_LIFT - HandGeometry.DIFFICULTY_RING_PEEK);
                tab.Scale = pose.Scale * HandGeometry.DIFFICULTY_RING_SCALE;
                tab.Colour = new Color4(brightness, brightness, brightness, 1);
                tab.Alpha = pose.Opacity * difficultyRingAlpha;
                // Behind every card of the front half of the first ring, in front of every card of its back half.
                SetPanelDepth(tab, HandGeometry.DIFFICULTY_RING_DEPTH + (HandGeometry.RingDepth(slot, shape) + 1000) / 1000);
            }
        }

        private void clearDifficultyRing()
        {
            foreach (var tab in difficultyTabs)
            {
                if (tab.Parent == Scroll.Panels)
                    Scroll.Panels.Remove(tab, true);
            }

            difficultyTabs.Clear();
        }

        /// <summary>
        /// Names the group of whatever is in the middle of the ring while the list is grouped, changing as the ring is turned from one
        /// group to the next, and stands clear of the selected mapset's difficulties when they stand behind it.
        /// </summary>
        private void updateGroupLabel()
        {
            GroupDefinition? group = null;

            if (grouped)
            {
                group = Scroll.Panels.OfType<HandCard>()
                              .Where(c => c.Item != null)
                              .MinBy(c => Math.Abs(GetDistanceFromMiddle(c)))?.Item?.Model switch
                {
                    GroupDefinition g => g,
                    object model => groupOf(model),
                    _ => null,
                };
            }

            int count = group != null && grouping.ItemMap.TryGetValue(group, out var groupItem) ? groupItem.item.NestedItemCount : 0;

            groupLabel.Show(group, count);
            groupLabel.Alpha = grouped ? 1 - selectionFocusOffset / (HandGeometry.TOP_FROM_BOTTOM + HandGeometry.CARD_HEIGHT) : 0;
            groupLabel.Raise = (float)Interpolation.DampContinuously(groupLabel.Raise,
                HandGeometry.GROUP_LABEL_RING_CLEARANCE * HandScale, HandGeometry.SETTLE_HALF_TIME, Time.Elapsed);
        }

        /// <summary>
        /// The mapsets whose cards show in the opening of a group's sleeve: its first few, in the list's order.
        /// </summary>
        private IReadOnlyList<BeatmapSetInfo> peekingSetsOf(GroupDefinition group)
        {
            if (!grouping.GroupItems.TryGetValue(group, out var items))
                return Array.Empty<BeatmapSetInfo>();

            return items.Where(i => i.Model is GroupedBeatmapSet or GroupedBeatmap)
                        .OrderBy(i => grouping.ItemMap[i.Model].index)
                        .Select(i => i.Model is GroupedBeatmapSet s ? s.BeatmapSet : ((GroupedBeatmap)i.Model).Beatmap.BeatmapSet!)
                        .Distinct()
                        .Take(HandCardGroup.PEEKING_CARDS)
                        .ToList();
        }

        private static GroupDefinition? groupOf(object model) => model switch
        {
            GroupedBeatmapSet s => s.Group,
            GroupedBeatmap b => b.Group,
            _ => null,
        };

        private HandCardGroup? dividerOf(GroupDefinition group)
            => Scroll.Panels.OfType<HandCardGroup>().FirstOrDefault(p => p.Item != null && p.Group.Equals(group));

        /// <summary>
        /// When each group was last opened: those of its cards that come into view right then come out of its divider.
        /// </summary>
        private readonly Dictionary<GroupDefinition, double> openedAt = new Dictionary<GroupDefinition, double>();

        /// <summary>
        /// When groups were last opened or closed, which everything after them in the ring makes room for.
        /// </summary>
        private double toggledAt = double.NegativeInfinity;

        /// <summary>
        /// How long a card takes to slide out of the sleeve of its group, or back into it. What is after the sleeve in the ring moves with
        /// the furthest of them.
        /// </summary>
        private const double slide_out_duration = 480;

        private const double slide_in_duration = 420;

        /// <summary>
        /// How much later each card starts than the one before it: out of the sleeve the furthest first, and into it the nearest. The
        /// more there are the closer together they are, so that the last starts no later than <see cref="longest_stagger"/>.
        /// </summary>
        private const double slide_stagger = 34;

        private const double longest_stagger = 130;

        private static double staggerOf(int cards) => cards < 2 ? 0 : Math.Min(slide_stagger, longest_stagger / (cards - 1));

        /// <summary>
        /// How far along a slide is, from 0 to 1, <paramref name="progress"/> of the way through its time: it gathers speed quickly and
        /// comes gently to rest.
        /// </summary>
        private static double slideEasing(double progress)
            => 1 - Math.Pow(1 - Math.Pow(Math.Clamp(progress, 0, 1), 1.6), 3.2);

        /// <summary>
        /// A card on its way out of the sleeve of its group.
        /// </summary>
        /// <param name="Item">The card's item. A card with another has been put to other use since.</param>
        /// <param name="Sleeve">The sleeve.</param>
        /// <param name="Order">The place of the card in the sleeve, from the front.</param>
        /// <param name="From">Where along the axis it starts, from the middle of the sleeve.</param>
        /// <param name="StartsAt">When it starts.</param>
        private sealed record EmergingCard(CarouselItem Item, HandCardGroup Sleeve, int Order, double From, double StartsAt);

        /// <summary>
        /// A card on its way back into the sleeve of its group.
        /// </summary>
        /// <param name="Model">What the card is for.</param>
        /// <param name="Sleeve">The sleeve.</param>
        /// <param name="Order">The place of the card in the sleeve, from the front.</param>
        /// <param name="From">Where along the axis it starts, from the middle of the sleeve.</param>
        /// <param name="To">Where along the axis it comes to rest, from the middle of the sleeve.</param>
        /// <param name="FromLift">How far it was lifted.</param>
        /// <param name="StartsAt">When it starts.</param>
        private sealed record ReturningCard(object Model, HandCardGroup Sleeve, int Order, double From, double To, float FromLift, double StartsAt);

        private readonly Dictionary<HandCard, EmergingCard> emergingCards = new Dictionary<HandCard, EmergingCard>();

        private readonly Dictionary<HandCard, ReturningCard> returningCards = new Dictionary<HandCard, ReturningCard>();

        /// <summary>
        /// How long what is after a sleeve that closes waits, until the furthest card of it starts.
        /// </summary>
        private double followersWait;

        /// <summary>
        /// How long what is after a sleeve that opens or closes takes to get to its place.
        /// </summary>
        private double followersDuration = slide_out_duration;

        /// <summary>
        /// The panels making room, or closing up, since groups were last opened or closed: where each goes, how far from there it was, and
        /// when it starts.
        /// </summary>
        private readonly Dictionary<ICarouselPanel, (double Target, double Offset, double StartsAt)> panelMoves
            = new Dictionary<ICarouselPanel, (double, double, double)>();

        private EmergingCard? getEmerging(HandCard card)
        {
            if (!emergingCards.TryGetValue(card, out var emerging))
                return null;

            if (card.Item == emerging.Item && emerging.Sleeve.Item != null && Time.Current - emerging.StartsAt < slide_out_duration)
                return emerging;

            emergingCards.Remove(card);
            return null;
        }

        private ReturningCard? getReturning(HandCard card)
        {
            if (!returningCards.TryGetValue(card, out var returning))
                return null;

            if (card.Item == null && card.LeavingTo != null && returning.Sleeve.Item != null)
                return returning;

            returningCards.Remove(card);
            return null;
        }

        protected override double MovePanel(ICarouselPanel panel, double target)
        {
            if (panel is HandCard card && getEmerging(card) is EmergingCard emerging)
            {
                double from = sleeveMiddle(emerging.Sleeve) + emerging.From - emerging.Item.DrawHeight / 2;
                return from + (target - from) * slideEasing((Time.Current - emerging.StartsAt) / slide_out_duration);
            }

            if (Time.Current - toggledAt >= followersDuration + followersWait)
                return base.MovePanel(panel, target);

            // From where it is, if that is not where it was going.
            if (!panelMoves.TryGetValue(panel, out var move) || move.Target != target)
                panelMoves[panel] = move = (target, panel.DrawYPosition - target, Math.Max(Time.Current, toggledAt + followersWait));

            return target + move.Offset * (1 - slideEasing((Time.Current - move.StartsAt) / followersDuration));
        }

        private readonly DrawablePool<HandSleeveBack> sleeveBackPool = new DrawablePool<HandSleeveBack>(10);

        /// <summary>
        /// Gives every sleeve in the ring its back, which goes along with it, behind whatever slides out of it.
        /// </summary>
        private void updateSleeveBacks()
        {
            foreach (var back in Scroll.Panels.OfType<HandSleeveBack>().ToArray())
            {
                if (back.Front is HandCardGroup front && front.Parent == Scroll.Panels && front.Back == back && back.LifetimeEnd == double.MaxValue)
                    continue;

                if (back.Front?.Back == back)
                    back.Front.Back = null;

                back.Hide();
                back.Expire();
            }

            foreach (var sleeve in Scroll.Panels.OfType<HandCardGroup>().ToArray())
            {
                // One that is new, and not one that is on its way out.
                if (sleeve.Back == null)
                {
                    if (sleeve.Item == null)
                        continue;

                    var back = sleeveBackPool.Get();
                    back.Attach(sleeve);
                    AddUnmanagedPanel(back);
                }

                sleeve.Back!.Follow();

                float depth = sleeve.Depth;

                // The first card out of it stays over the edge of its back.
                if (sleeve.Item?.IsExpanded == true)
                {
                    var first = Scroll.Panels.OfType<HandCard>()
                                      .Where(c => c is not HandCardGroup && c.Item != null && c.Item.CarouselYPosition > sleeve.Item.CarouselYPosition)
                                      .MinBy(c => c.Item!.CarouselYPosition);

                    if (first != null && sleeve.Group.Equals(groupOf(first.Item!.Model)))
                        depth = Math.Max(depth, first.Depth);
                }

                SetPanelDepth(sleeve.Back!, depth + 0.5f);
            }
        }

        /// <summary>
        /// The cards on their way out of or into a sleeve, which are placed once that is, as they are drawn between its pocket and its back.
        /// </summary>
        private readonly List<HandCard> slidingCards = new List<HandCard>();

        protected override void UpdateAfterChildren()
        {
            slidingCards.Clear();

            base.UpdateAfterChildren();

            foreach (var card in slidingCards)
            {
                if (getReturning(card) is ReturningCard returning)
                    placeReturningCard(card, returning);
                else
                    placeCard(card);
            }

            updateSleeveBacks();
        }

        /// <summary>
        /// Moves a card on into the sleeve of its group.
        /// </summary>
        private void placeReturningCard(HandCard card, ReturningCard returning)
        {
            double progress = slideEasing((Time.Current - returning.StartsAt) / slide_in_duration);

            card.LeavingMiddle = sleeveMiddle(returning.Sleeve) + returning.From + (returning.To - returning.From) * progress;

            float slot = (float)((card.LeavingMiddle - ViewMiddle) / HandGeometry.SLOT_LENGTH);

            card.PlaceInRow(slot, returning.FromLift + (returning.Sleeve.Lift - returning.FromLift) * (float)progress,
                selectionFocusOffset, HandGeometry.SETTLE_HALF_TIME, Time.Elapsed, DrawSize, ringShape);

            SetPanelDepth(card, depthInSleeve(card, returning.Sleeve, returning.Order, depthAt(slot)));
        }

        private static double sleeveMiddle(HandCardGroup sleeve) => sleeve.DrawYPosition + HandGeometry.SLEEVE_LENGTH / 2;

        /// <summary>
        /// The depth of a card on its way out of or into <paramref name="sleeve"/>: between its pocket and its back until it is past the
        /// edge of the back.
        /// </summary>
        /// <param name="card">The card.</param>
        /// <param name="sleeve">The sleeve.</param>
        /// <param name="order">Its place amongst the cards in the sleeve, from the front.</param>
        /// <param name="depth">Its depth out of the sleeve.</param>
        private static float depthInSleeve(HandCard card, HandCardGroup sleeve, float order, float depth)
        {
            float cardLeft = card.X - HandGeometry.CARD_WIDTH / 2 * card.Scale.X;
            float sleeveRight = sleeve.X + HandGeometry.SLEEVE_WIDTH / 2 * sleeve.Scale.X;

            return cardLeft < sleeveRight ? sleeve.Depth + 0.01f * (1 + Math.Clamp(order, 0, 40)) : depth;
        }

        /// <summary>
        /// Opens and closes groups in place, when others should be open than are.
        /// </summary>
        private void syncShownState()
        {
            if (shownGroupsValid || GetCarouselItems() == null || IsFiltering)
                return;

            var groups = resolveShownGroups();

            if (groups.SetEquals(shownGroups))
                shownGroupsValid = true;
            else
                applyShownState(groups);
        }

        /// <summary>
        /// The cards of a group come out of its divider when it opens and go back into it when it closes; the difficulties of a mapset gather into it
        /// when mapsets are kept together again. Everything else comes and goes as the hand turns.
        /// </summary>
        protected override void HandlePanelsChanged(IReadOnlyList<Drawable> added, IReadOnlyList<(Drawable Panel, CarouselItem Item)> removed)
        {
            base.HandlePanelsChanged(added, removed);

            // The cards of a group just opened slide out of its sleeve, from where their edges were showing.
            foreach (var cards in added.OfType<HandCard>().Where(c => c is not HandCardGroup && c.Item != null).GroupBy(c => groupOf(c.Item!.Model)))
            {
                if (cards.Key is not GroupDefinition openedGroup || !openedAt.TryGetValue(openedGroup, out double at) || Time.Current - at >= 250
                    || dividerOf(openedGroup) is not HandCardGroup divider)
                    continue;

                var inOrder = cards.OrderBy(c => c.Item!.CarouselYPosition).ToList();

                double stagger = staggerOf(inOrder.Count);

                for (int i = 0; i < inOrder.Count; i++)
                {
                    var card = inOrder[i];
                    double from = HandGeometry.StowedOffset(HandCardGroup.PeekOf(i));
                    double startsAt = Time.Current + (inOrder.Count - 1 - i) * stagger;

                    card.TakePlaceOf(divider, atOnce: true);

                    if (divider.Back?.PictureOf(i) is PanelSetBackground picture)
                        card.Picture?.ShowSameAs(picture);

                    // Opened again while it was still on its way in, it turns round where it is.
                    var returning = returningCards.FirstOrDefault(r => r.Value.Sleeve == divider && r.Key.Item == null && CheckModelEquality(r.Value.Model, card.Item!.Model));

                    if (returning.Key != null)
                    {
                        from = returning.Key.LeavingMiddle - sleeveMiddle(divider);
                        startsAt = Time.Current;
                        card.TakePlaceOf(returning.Key, atOnce: true);
                    }

                    card.DrawYPosition = sleeveMiddle(divider) + from - card.Item!.DrawHeight / 2;
                    emergingCards[card] = new EmergingCard(card.Item, divider, i, from, startsAt);
                }

                // None is to be seen twice.
                foreach (var (card, returning) in returningCards.Where(r => r.Value.Sleeve == divider && r.Key.Item == null).ToArray())
                {
                    card.StayBeforeLeaving(0, 0);
                    returningCards.Remove(card);
                }
            }

            // How far the furthest card of a group just closed was from its sleeve.
            double closedLength = 0;
            double closedMiddle = double.PositiveInfinity;

            var returned = new List<(HandCard Card, CarouselItem Item, double Middle)>();

            foreach (var (panel, item) in removed)
            {
                // The cards of a group just closed slide back into its sleeve, and are gone once they are in it.
                if (panel is HandCard leaving and not HandCardGroup && groupOf(item.Model) is GroupDefinition group && !shownGroups.Contains(group)
                    && grouping.ItemMap.TryGetValue(group, out var divider) && divider.item.IsVisible)
                {
                    double middle = leaving.DrawYPosition + item.DrawHeight / 2;

                    leaving.Leave(middle, divider.item, 0);
                    returned.Add((leaving, item, middle));

                    closedLength = Math.Max(closedLength, middle - middleOf(divider.item));
                    closedMiddle = Math.Min(closedMiddle, middleOf(divider.item));
                    continue;
                }

                // Pushed or turned out of view: it goes there rather than to stop where it is.
                if (panel is HandCard card && grouping.ItemMap.TryGetValue(item.Model, out var current) && current.item.IsVisible)
                    card.Leave(card.DrawYPosition + item.DrawHeight / 2, current.item, 0);
            }

            foreach (var cards in returned.GroupBy(r => groupOf(r.Item.Model)!))
            {
                if (dividerOf(cards.Key) is HandCardGroup sleeve)
                    slideIn(sleeve, cards.OrderBy(c => c.Middle).ToList());
            }

            // What comes into view after it follows its cards in.
            foreach (var card in added.OfType<HandCard>().Where(c => c.Item != null && middleOf(c.Item) > closedMiddle))
                card.DrawYPosition = Math.Max(card.DrawYPosition, card.Item!.CarouselYPosition + closedLength);

            foreach (var difficulties in removed.Where(r => r.Panel is HandCardDifficulty).GroupBy(r => setOf((GroupedBeatmap)r.Item.Model)))
            {
                // Otherwise they only went out of view, or the filter took them or the whole mapset away.
                if (grouping.ItemMap.TryGetValue(difficulties.Key, out var stack) && stack.item.IsVisible)
                {
                    gather(difficulties.Select(d => ((HandCardDifficulty)d.Panel, d.Item)).OrderBy(d => d.Item1.DrawYPosition).ToList(),
                        stack.item, added.OfType<HandCardMapset>().FirstOrDefault(c => c.Item == stack.item));
                }
            }
        }

        /// <summary>
        /// Slides the cards of a group just closed back into its sleeve, the nearest first. They are gone once they are all in, but for the
        /// edges of the first few, which come to rest where the sleeve then shows them itself.
        /// </summary>
        private void slideIn(HandCardGroup sleeve, IReadOnlyList<(HandCard Card, CarouselItem Item, double Middle)> cards)
        {
            double stagger = staggerOf(cards.Count);
            double wait = (cards.Count - 1) * stagger;
            double length = wait + slide_in_duration;

            var sets = cards.Select(c => c.Item.Model is GroupedBeatmapSet s ? s.BeatmapSet : ((GroupedBeatmap)c.Item.Model).Beatmap.BeatmapSet!).ToList();
            bool edgesStayOut = sleeve.PeekingSets.All(sets.Contains);

            for (int i = 0; i < cards.Count; i++)
            {
                var (card, item, middle) = cards[i];
                int edge = edgesStayOut && sets.IndexOf(sets[i]) == i ? sleeve.PeekingSets.ToList().IndexOf(sets[i]) : -1;

                emergingCards.Remove(card);
                returningCards[card] = new ReturningCard(item.Model, sleeve, i, middle - sleeveMiddle(sleeve),
                    HandGeometry.StowedOffset(edge >= 0 ? HandCardGroup.PeekOf(edge) : -4), card.Lift, Time.Current + i * stagger);

                // A little longer than it takes, so that there is no moment without either.
                card.StayBeforeLeaving(length + 30, 0);
            }

            sleeve.ExpectCards(Time.Current + length, edgesStayOut);
            followersWait = Math.Max(followersWait, wait);
            followersDuration = slide_in_duration;
        }

        private void gather(IReadOnlyList<(HandCardDifficulty Card, CarouselItem Item)> difficulties, CarouselItem stackItem, HandCardMapset? stack)
        {
            double firstMiddle = difficulties[0].Card.DrawYPosition + difficulties[0].Item.DrawHeight / 2;

            // It fades in in front of them, coming from where its first difficulty is.
            if (stack != null)
            {
                stack.DrawYPosition = firstMiddle - stackItem.DrawHeight / 2;
                stack.TakePlaceOf(difficulties[0].Card, atOnce: false);
            }

            for (int i = 0; i < difficulties.Count; i++)
            {
                var (card, item) = difficulties[i];

                card.Leave(card.DrawYPosition + item.DrawHeight / 2, stackItem, 0);
                card.StayBeforeLeaving(HandGeometry.GATHERED_AFTER, HandGeometry.GATHERED_FADE);
            }
        }

        protected override void UpdatePanelLayout(Drawable panel)
        {
            // The second ring's cards are placed by updateDifficultyRing.
            if (panel is not HandCard card)
                return;

            if (card.Item == null)
            {
                // Fading away: it stays where it was, unless it is on its way to another card's place.
                if (getReturning(card) != null)
                    slidingCards.Add(card);
                else if (card.LeavingTo is CarouselItem destination)
                    updateLeavingCard(card, destination);

                return;
            }

            if (getEmerging(card) != null)
                slidingCards.Add(card);
            else
                placeCard(card);
        }

        /// <summary>
        /// Places a card in the ring.
        /// </summary>
        private void placeCard(HandCard card)
        {
            if (card.Item == null)
                return;

            double elapsed = Time.Elapsed;

            float slot = (float)(GetDistanceFromMiddle(card) / HandGeometry.SLOT_LENGTH);

            bool hovered = (card is HandCardGroup sleeve ? sleeve.SleeveHovered : card.IsHovered) && !IsUserDragging;
            bool selected = card.Selected.Value;

            // With the difficulties behind it, the selected mapset's card shows the selected one's star rating.
            if (card is HandCardMapset mapsetCard)
            {
                mapsetCard.ShownDifficulty = grouping.BeatmapSetsGroupedTogether && CurrentSelection is GroupedBeatmap gb
                                             && card.Item.Model is GroupedBeatmapSet set && set.Equals(setOf(gb))
                    ? gb.Beatmap
                    : null;
            }

            float lift = selected ? HandGeometry.SELECTED_LIFT : hovered ? HandGeometry.HOVER_LIFT : 0;
            var emerging = getEmerging(card);

            // In its sleeve it goes up and down with that.
            if (emerging != null)
                lift = emerging.Sleeve.Lift + (lift - emerging.Sleeve.Lift) * (float)slideEasing((Time.Current - emerging.StartsAt) / slide_out_duration);

            // The card sits in the row at its slot every frame (the view itself is what animates); only its lift, its sink
            // and whatever still separates it from the row (a card being dealt, or sliding in) are eased.
            card.PlaceInRow(slot, lift,
                selected ? 0 : selectionFocusOffset,
                HandGeometry.SETTLE_HALF_TIME, elapsed, DrawSize, ringShape);

            // Front to back round the ring, so a card behind is never drawn over one in front of it, hovered or not.
            float depth = depthAt(slot) - (hovered ? 1 : 0) - (selected ? 2 : 0);

            SetPanelDepth(card, emerging != null ? depthInSleeve(card, emerging.Sleeve, emerging.Order, depth) : depth);
        }

        private float depthAt(float slot) => HandGeometry.RingDepth(slot, ringShape);

        /// <summary>
        /// Moves a card that is leaving on towards the place of the one it turns into or gathers into, as that moves to its own.
        /// </summary>
        private void updateLeavingCard(HandCard card, CarouselItem destination)
        {
            card.LeavingMiddle = Interpolation.DampContinuously(card.LeavingMiddle, middleOf(destination) + card.LeavingOffset, MOVE_HALF_TIME, Time.Elapsed);

            float slot = (float)((card.LeavingMiddle - ViewMiddle) / HandGeometry.SLOT_LENGTH);

            card.PlaceInRow(slot,
                destination == CurrentSelectionItem ? HandGeometry.SELECTED_LIFT : 0,
                selectionFocusOffset,
                HandGeometry.SETTLE_HALF_TIME, Time.Elapsed, DrawSize, ringShape);

            float depth = depthAt((float)((middleOf(destination) - ViewMiddle) / HandGeometry.SLOT_LENGTH));

            // Mostly difficulties, behind the stack they go into, in the order they lay in.
            depth += 2 - card.LeavingOffset * 0.01f;

            SetPanelDepth(card, depth);
        }

        #endregion

        #region Filtering

        public FilterCriteria? Criteria { get; private set; }

        private ScheduledDelegate? loadingDebounce;

        public void Filter(FilterCriteria criteria, bool showLoadingImmediately = false)
        {
            bool resetDisplay = grouping.BeatmapSetsGroupedTogether != BeatmapCarouselFilterGrouping.ShouldGroupBeatmapsTogether(criteria);

            Criteria = criteria;

            loadingDebounce ??= Scheduler.AddDelayed(() =>
            {
                if (loading.State.Value == Visibility.Visible)
                    return;

                Scroll.FadeColour(OsuColour.Gray(0.5f), 1000, Easing.OutQuint);
                loading.Show();
            }, showLoadingImmediately ? 0 : 250);

            FilterAsync(resetDisplay).ContinueWith(_ => Schedule(() =>
            {
                loadingDebounce?.Cancel();
                loadingDebounce = null;

                Scroll.FadeColour(OsuColour.Gray(1f), 500, Easing.OutQuint);
                loading.Hide();
            }));
        }

        protected override Task<IEnumerable<CarouselItem>> FilterAsync(bool clearExistingPanels = false)
        {
            if (Criteria == null)
                return Task.FromResult(Enumerable.Empty<CarouselItem>());

            return base.FilterAsync(clearExistingPanels);
        }

        #endregion

        #region Fetches for grouping support

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        /// <remarks>
        /// FOOTGUN WARNING: this being sorted on the realm side before detaching is IMPORTANT.
        /// realm supports sorting as an internal operation, and realm's implementation of string sorting does NOT match dotnet's
        /// with respect to treatment of punctuation characters like <c>-</c> or <c>_</c>, among others.
        /// All other places that show lists of collections also use the realm-side sorting implementation,
        /// because they use the sorting operation inside subscription queries for efficient drawable management,
        /// so this usage kind of has to follow suit.
        /// </remarks>
        protected virtual List<BeatmapCollection> GetAllCollections() => realm.Run(r => r.All<BeatmapCollection>().OrderBy(c => c.Name).AsEnumerable().Detach());

        protected virtual Dictionary<Guid, ScoreRank> GetBeatmapInfoGuidToTopRankMapping(FilterCriteria criteria) => realm.Run(r =>
        {
            var topRankMapping = new Dictionary<Guid, ScoreRank>();

            var allLocalScores = r.GetAllLocalScoresForUser(criteria.LocalUserId)
                                  .Filter($@"{nameof(ScoreInfo.Ruleset)}.{nameof(RulesetInfo.ShortName)} == $0", criteria.Ruleset?.ShortName)
                                  .OrderByDescending(s => s.TotalScore)
                                  .ThenBy(s => s.Date);

            foreach (var score in allLocalScores)
            {
                Debug.Assert(score.BeatmapInfo != null);

                if (topRankMapping.ContainsKey(score.BeatmapInfo.ID))
                    continue;

                topRankMapping[score.BeatmapInfo.ID] = score.GetDisplayRank();
            }

            return topRankMapping;
        });

        /// <remarks>
        /// Note that calling <c>.ToHashSet()</c> below has two purposes:
        /// one being performance of contain checks in filtering code,
        /// another being slightly better thread safety (as <see cref="ILocalUserState.FavouriteBeatmapSets"/> could be mutated during async filtering).
        /// </remarks>
        protected HashSet<int> GetFavouriteBeatmapSets() => api.LocalUserState.FavouriteBeatmapSets.ToHashSet();

        #endregion

        #region Drawable pooling

        private readonly DrawablePool<HandCardDifficulty> difficultyCardPool = new DrawablePool<HandCardDifficulty>(20);
        private readonly DrawablePool<HandCardStandalone> standaloneCardPool = new DrawablePool<HandCardStandalone>(20);
        private readonly DrawablePool<HandCardMapset> mapsetCardPool = new DrawablePool<HandCardMapset>(20);
        private readonly DrawablePool<HandCardGroup> groupCardPool = new DrawablePool<HandCardGroup>(10);

        private void setupPools()
        {
            AddInternal(difficultyCardPool);
            AddInternal(standaloneCardPool);
            AddInternal(mapsetCardPool);
            AddInternal(groupCardPool);
            AddInternal(sleeveBackPool);
        }

        protected override bool CheckModelEquality(object? x, object? y)
        {
            // In the confines of the carousel logic, we assume that CurrentSelection (and all items) are using non-stale
            // BeatmapInfo reference, and that we can match based on beatmap / beatmapset (GU)IDs.
            //
            // If there's a case where updates don't come in as expected, diagnosis should start from BeatmapStore, ensuring
            // it is doing a Replace operation on the list. If it is, then check the local handling in beatmapSetsChanged
            // before changing matching requirements here.

            if (x is GroupedBeatmapSet groupedSetX && y is GroupedBeatmapSet groupedSetY)
                return groupedSetX.Equals(groupedSetY);

            if (x is GroupedBeatmap groupedBeatmapX && y is GroupedBeatmap groupedBeatmapY)
                return groupedBeatmapX.Equals(groupedBeatmapY);

            // `BeatmapInfo` is no longer used directly in carousel items, but in rare circumstances still is used for model equality comparisons
            // (see `beatmapSetsChanged()` deletion handling logic, which aims to find a beatmap close to the just-deleted one, disregarding grouping concerns)
            if (x is BeatmapInfo beatmapInfoX && y is BeatmapInfo beatmapInfoY)
                return beatmapInfoX.Equals(beatmapInfoY);

            if (x is StarDifficultyGroupDefinition starX && y is StarDifficultyGroupDefinition starY)
                return starX.Equals(starY);

            if (x is RankDisplayGroupDefinition rankX && y is RankDisplayGroupDefinition rankY)
                return rankX.Equals(rankY);

            if (x is RankedStatusGroupDefinition statusX && y is RankedStatusGroupDefinition statusY)
                return statusX.Equals(statusY);

            // NOTE: this branch must be AFTER all branches that compare `GroupDefinition` subtypes!
            // this is an optimisation measure. any subclass of `GroupDefinition` will pass the `is GroupDefinition` check,
            // and testing a subclass of `GroupDefinition` against any other `GroupDefinition` (or subclass thereof)
            // will result in a casting cascade of `Equals(GroupDefinition) -> Equals(object) -> Equals(GroupDefinitionSubClass)`
            // (that last one only if the type check passes)
            if (x is GroupDefinition groupX && y is GroupDefinition groupY)
                return groupX.Equals(groupY);

            return base.CheckModelEquality(x, y);
        }

        protected override Drawable GetDrawableForDisplay(CarouselItem item)
        {
            switch (item.Model)
            {
                case GroupedBeatmap:
                    if (!grouping.BeatmapSetsGroupedTogether)
                        return standaloneCardPool.Get();

                    return difficultyCardPool.Get();

                case GroupedBeatmapSet groupedBeatmapSet:
                    var mapsetCard = mapsetCardPool.Get();
                    updateVisibleBeatmaps(groupedBeatmapSet, mapsetCard);
                    return mapsetCard;

                // A divider, in the ring.
                case GroupDefinition group:
                    var divider = groupCardPool.Get();
                    divider.PeekingSets = peekingSetsOf(group);
                    return divider;
            }

            // Group headers get no other card (see `applyVisibility`).
            throw new InvalidOperationException();
        }

        /// <summary>
        /// Tells a mapset card which of its difficulties survived the current filter, for its difficulty spectrum
        /// (<see cref="HandCardMapset.SpreadDisplay"/>). Restored from upstream along with that display (backlog 471).
        /// </summary>
        private void updateVisibleBeatmaps(GroupedBeatmapSet groupedBeatmapSet, HandCardMapset mapsetCard)
        {
            HashSet<BeatmapInfo> visibleBeatmaps = [];
            if (grouping.SetItems.TryGetValue(groupedBeatmapSet, out var visibleItems))
                visibleBeatmaps = visibleItems.Where(i => i.Model is GroupedBeatmap).Select(i => ((GroupedBeatmap)i.Model).Beatmap).ToHashSet();

            mapsetCard.VisibleBeatmaps.Value = visibleBeatmaps;
        }

        #endregion

        #region Random selection handling

        private readonly Bindable<RandomSelectAlgorithm> randomAlgorithm = new Bindable<RandomSelectAlgorithm>();
        private readonly HashSet<BeatmapInfo> previouslyVisitedRandomBeatmaps = new HashSet<BeatmapInfo>();
        private readonly List<GroupedBeatmap> randomHistory = new List<GroupedBeatmap>();

        private Sample? spinSample;
        private Sample? randomSelectSample;

        public bool NextRandom()
        {
            var carouselItems = GetCarouselItems();

            if (carouselItems?.Any() != true)
                return false;

            var selectionBefore = CurrentSelectionItem;
            // The selected difficulty itself: the selection's item may be its mapset's card.
            var beatmapBefore = selectionBefore == null ? null : CurrentGroupedBeatmap;

            bool success;

            if (beatmapBefore != null)
            {
                // keep track of visited beatmaps and sets for rewind
                randomHistory.Add(beatmapBefore);
                // keep track of visited beatmaps for "RandomPermutation" random tracking.
                // note that this is reset when we run out of beatmaps, while `randomHistory` is not.
                previouslyVisitedRandomBeatmaps.Add(beatmapBefore.Beatmap);
            }

            if (grouping.BeatmapSetsGroupedTogether)
                success = nextRandomSet();
            else
                success = nextRandomBeatmap();

            if (!success)
            {
                if (beatmapBefore != null)
                    randomHistory.RemoveAt(randomHistory.Count - 1);
                return false;
            }

            // CurrentSelectionItem won't be valid until UpdateAfterChildren.
            // We probably want to fix this at some point since a few places are working-around this quirk.
            ScheduleAfterChildren(() =>
            {
                if (selectionBefore != null && CurrentSelectionItem != null)
                    playSpinSample(visiblePanelCountBetweenItems(selectionBefore, CurrentSelectionItem));
            });

            return true;
        }

        private IEnumerable<CarouselItem> shownGroupItems()
            => shownGroups.SelectMany(g => grouping.GroupItems.TryGetValue(g, out var items) ? items : Enumerable.Empty<CarouselItem>());

        private bool nextRandomBeatmap()
        {
            ICollection<GroupedBeatmap> visibleBeatmaps = shownGroups.Count > 0
                // In the case of grouping, users expect random to only operate on the open groups.
                // This is going to incur some overhead as we don't have a group-beatmapset mapping currently.
                //
                // If this becomes an issue, we could either store a mapping, or run the random algorithm many times
                // using the `SetItems` method until we get a group HIT.
                ? shownGroupItems().Select(i => i.Model).OfType<GroupedBeatmap>().ToArray()
                : GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmap>().ToArray();

            GroupedBeatmap beatmap;

            switch (randomAlgorithm.Value)
            {
                case RandomSelectAlgorithm.RandomPermutation:
                {
                    ICollection<GroupedBeatmap> notYetVisitedBeatmaps = visibleBeatmaps.ExceptBy(previouslyVisitedRandomBeatmaps, gb => gb.Beatmap).ToList();

                    if (!notYetVisitedBeatmaps.Any())
                    {
                        previouslyVisitedRandomBeatmaps.ExceptWith(visibleBeatmaps.Select(b => b.Beatmap));
                        notYetVisitedBeatmaps = visibleBeatmaps;
                        if (CurrentSelection is GroupedBeatmap groupedBeatmap)
                            notYetVisitedBeatmaps = notYetVisitedBeatmaps.Except([groupedBeatmap]).ToList();
                    }

                    if (notYetVisitedBeatmaps.Count == 0)
                        return false;

                    beatmap = notYetVisitedBeatmaps.ElementAt(RNG.Next(notYetVisitedBeatmaps.Count));
                    break;
                }

                case RandomSelectAlgorithm.Random:
                    beatmap = visibleBeatmaps.ElementAt(RNG.Next(visibleBeatmaps.Count));
                    break;

                default:
                    throw new ArgumentOutOfRangeException();
            }

            RequestSelection(beatmap);
            return true;
        }

        private bool nextRandomSet()
        {
            ICollection<GroupedBeatmapSet> visibleGroupedSets = shownGroups.Count > 0
                // In the case of grouping, users expect random to only operate on the open groups.
                // This is going to incur some overhead as we don't have a group-beatmapset mapping currently.
                //
                // If this becomes an issue, we could either store a mapping, or run the random algorithm many times
                // using the `SetItems` method until we get a group HIT.
                ? shownGroupItems().Select(i => i.Model).OfType<GroupedBeatmapSet>().ToArray()
                // This is the fastest way to retrieve sets for randomisation.
                : grouping.SetItems.Keys;

            GroupedBeatmapSet set;

            switch (randomAlgorithm.Value)
            {
                case RandomSelectAlgorithm.RandomPermutation:
                {
                    ICollection<GroupedBeatmapSet> notYetVisitedSets =
                        visibleGroupedSets.ExceptBy(previouslyVisitedRandomBeatmaps.Select(b => b.BeatmapSet!), groupedSet => groupedSet.BeatmapSet).ToList();

                    if (!notYetVisitedSets.Any())
                    {
                        previouslyVisitedRandomBeatmaps.ExceptWith(visibleGroupedSets.SelectMany(setUnderGrouping => setUnderGrouping.BeatmapSet.Beatmaps));
                        notYetVisitedSets = visibleGroupedSets;
                        if (CurrentSelection is GroupedBeatmap groupedBeatmap)
                            notYetVisitedSets = notYetVisitedSets.ExceptBy([groupedBeatmap.Beatmap.BeatmapSet!], groupedSet => groupedSet.BeatmapSet).ToList();
                    }

                    if (notYetVisitedSets.Count == 0)
                        return false;

                    set = notYetVisitedSets.ElementAt(RNG.Next(notYetVisitedSets.Count));
                    break;
                }

                case RandomSelectAlgorithm.Random:
                    set = visibleGroupedSets.ElementAt(RNG.Next(visibleGroupedSets.Count));
                    break;

                default:
                    throw new ArgumentOutOfRangeException();
            }

            selectRecommendedDifficultyForBeatmapSet(set);
            return true;
        }

        public bool PreviousRandom()
        {
            var carouselItems = GetCarouselItems();

            if (carouselItems?.Any() != true)
                return false;

            while (randomHistory.Any())
            {
                var previousBeatmap = randomHistory[^1];
                randomHistory.RemoveAt(randomHistory.Count - 1);

                // when going back through rewind history, we may no longer be in the same grouping mode.
                // the user wants to go back to the beatmap first and foremost, so the most important thing is to find a panel that corresponds to the beatmap.
                // going back to the same group is a nice-to-have, but a secondary concern.
                var previousBeatmapItem = carouselItems.Where(i => i.Model is GroupedBeatmap gb && gb.Beatmap.Equals(previousBeatmap.Beatmap))
                                                       .MaxBy(i => ((GroupedBeatmap)i.Model).Group == previousBeatmap.Group);

                if (previousBeatmapItem == null)
                    return false;

                if (CurrentSelection is GroupedBeatmap groupedBeatmap)
                {
                    if (randomAlgorithm.Value == RandomSelectAlgorithm.RandomPermutation)
                        previouslyVisitedRandomBeatmaps.Remove(groupedBeatmap.Beatmap);

                    if (CurrentSelectionItem == null)
                        playSpinSample(0);
                    else
                        playSpinSample(visiblePanelCountBetweenItems(previousBeatmapItem, CurrentSelectionItem));
                }

                RequestSelection((GroupedBeatmap)previousBeatmapItem.Model);
                return true;
            }

            return false;
        }

        private double visiblePanelCountBetweenItems(CarouselItem item1, CarouselItem item2) => Math.Ceiling(Math.Abs(item1.CarouselYPosition - item2.CarouselYPosition) / HandGeometry.SLOT_LENGTH);

        private void playSpinSample(double distance)
        {
            var chan = spinSample?.GetChannel();

            if (chan != null)
            {
                chan.Frequency.Value = 1f + Math.Clamp(distance / 200, 0, 1);
                chan.Play();
            }

            randomSelectSample?.Play();
        }

        #endregion
    }

    /// <summary>
    /// Defines a grouping header for a set of carousel items.
    /// </summary>
    public record GroupDefinition
    {
        /// <summary>
        /// The order of this group in the carousel, sorted using ascending order.
        /// </summary>
        public int Order { get; }

        /// <summary>
        /// The title of this group.
        /// </summary>
        public LocalisableString Title { get; }

        private readonly string uncasedTitle;

        public GroupDefinition(int order, LocalisableString title)
        {
            Order = order;
            Title = title;
            uncasedTitle = title.ToLower().GetLocalised(LocalisationParameters.DEFAULT);
        }

        public virtual bool Equals(GroupDefinition? other) => uncasedTitle == other?.uncasedTitle;

        public override int GetHashCode() => HashCode.Combine(uncasedTitle);
    }

    /// <summary>
    /// Defines a grouping header for a set of carousel items grouped by star difficulty.
    /// </summary>
    public record StarDifficultyGroupDefinition(int Order, LocalisableString Title, StarDifficulty Difficulty) : GroupDefinition(Order, Title);

    /// <summary>
    /// Defines a grouping header for a set of carousel items grouped by achieved rank.
    /// </summary>
    public record RankDisplayGroupDefinition(ScoreRank Rank) : GroupDefinition(-(int)Rank, Rank.GetLocalisableDescription());

    /// <summary>
    /// Defines a grouping header for a set of carousel items grouped by ranked status.
    /// </summary>
    public record RankedStatusGroupDefinition(int Order, BeatmapOnlineStatus Status) : GroupDefinition(Order, Status.GetLocalisableDescription());

    /// <summary>
    /// Used to represent a portion of a <see cref="BeatmapSetInfo"/> under a <see cref="GroupDefinition"/>.
    /// The purpose of this model is to support splitting beatmap sets apart when the active grouping mode demands it.
    /// </summary>
    public record GroupedBeatmapSet([UsedImplicitly] GroupDefinition? Group, BeatmapSetInfo BeatmapSet);

    /// <summary>
    /// Used to represent a <see cref="Beatmap"/> under a <see cref="GroupDefinition"/>.
    /// The purpose of this model is to support showing multiple copies of a beatmap, which can occur if a beatmap appears in multiple groups
    /// (most prominently, collections group mode).
    /// </summary>
    public record GroupedBeatmap(GroupDefinition? Group, BeatmapInfo Beatmap);
}
