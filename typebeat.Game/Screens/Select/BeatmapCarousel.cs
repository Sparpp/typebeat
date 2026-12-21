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

        private readonly HandGroupTabs groupTabs;
        private readonly Container loadingBand;

        /// <summary>
        /// Total number of beatmap difficulties displayed with the filter.
        /// </summary>
        public int MatchedBeatmapsCount => Filters.Last().BeatmapItemsCount;

        /// <summary>
        /// The horizontal span, in this carousel's space, the group tabs are drawn in (see <see cref="HandGroupTabs.VisibleSpan"/>).
        /// </summary>
        /// <summary>
        /// The size the hand is drawn at, compared to what it lies in. It fills that at any scale.
        /// </summary>
        public float HandScale
        {
            get => groupTabs.HandScale;
            set
            {
                if (HandScale == value)
                    return;

                Scale = new Vector2(value);
                Size = new Vector2(1 / value);
                groupTabs.HandScale = value;
                groupLabel.HandScale = value;
            }
        }

        /// <summary>
        /// Whether there are group tabs above the hand.
        /// </summary>
        public bool GroupTabsShown => groupTabs.Tabs.Count > 0 && !packsInUse;

        public (float Left, float Right) GroupTabsSpan
        {
            get => groupTabs.VisibleSpan;
            set => groupTabs.VisibleSpan = value;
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

            AddInternal(groupTabs = new HandGroupTabs
            {
                TabClicked = activateGroupTab,
            });

            AddInternal(groupLabel = new HandGroupLabel());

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
            config.BindWith(OsuSetting.SongSelectRing, ring);
            config.BindWith(OsuSetting.SongSelectRingDifficultiesBehind, difficultiesBehind);
        }

        /// <summary>
        /// Experimental: whether the cards stand in a ring around the selected one rather than in a row (see <see cref="HandGeometry.Ring"/>).
        /// </summary>
        private readonly Bindable<bool> ring = new Bindable<bool>();

        /// <summary>
        /// Experimental, with <see cref="ring"/>: whether the selected mapset stays one card, with its difficulties in a second ring
        /// behind it (see <see cref="difficultyTabs"/>), rather than spreading out into the first.
        /// </summary>
        private readonly Bindable<bool> difficultiesBehind = new Bindable<bool>();

        private bool difficultiesBehindInUse => ring.Value && difficultiesBehind.Value;

        /// <summary>
        /// Whether each group is a pack of cards in the ring (see <see cref="HandCardGroup"/>), standing before its songs, which come out of
        /// it while it is open, rather than the hand showing one group at a time picked from tabs above it (see <see cref="HandGroupTabs"/>).
        /// </summary>
        private bool packsInUse => ring.Value && grouping.GroupItems.Count > 0;

        /// <summary>
        /// Whether the open pack was closed, so that no group is open (see <see cref="packsInUse"/>). Selecting something opens its group again.
        /// </summary>
        private bool groupsClosed;

        /// <summary>
        /// The name of the group of the card in the middle of the ring, above the cards, while the groups are packs.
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

            // The ring keeps the selected card in the middle, which the row does not always do (see GetScrollTarget).
            ring.BindValueChanged(_ =>
            {
                // The groups become packs in the ring, or stop being.
                groupsClosed = false;

                if (GetCarouselItems() != null && shuffle == null)
                    applyShownState(resolveGroup(desiredGroup));

                ScrollToSelection();
            });
            difficultiesBehind.BindValueChanged(_ => ScrollToSelection());

            ring.BindValueChanged(r =>
            {
                double halfTime = r.NewValue ? HandGeometry.RING_TURN_HALF_TIME : HandGeometry.TURN_HALF_TIME;
                Scroll.DistanceDecayScroll = Scroll.DistanceDecayJump = Math.Log(2) / halfTime;

                // The ring's first and last cards come round to the middle like any other; the row stops with them at the screen's edges.
                EndsReachTheMiddle = r.NewValue;
            }, true);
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
        /// The group whose items the hand shows, or <see langword="null"/> when not grouping.
        /// </summary>
        protected GroupDefinition? ExpandedGroup { get; private set; }

        /// <summary>
        /// The mapset holding the current selection.
        /// </summary>
        protected GroupedBeatmapSet? ExpandedBeatmapSet { get; private set; }

        /// <summary>
        /// The mapset whose difficulties lie spread out in the hand, in the place of its stack: the selected one, if it is in the group
        /// the hand shows and has more than one difficulty there. Every other mapset is a single card.
        /// </summary>
        public GroupedBeatmapSet? SpreadBeatmapSet { get; private set; }

        /// <summary>
        /// The difficulties of <see cref="SpreadBeatmapSet"/>, from left to right.
        /// </summary>
        private readonly List<CarouselItem> spreadItems = new List<CarouselItem>();

        /// <summary>
        /// Where the first and the last of <see cref="spreadItems"/> are in <see cref="Carousel{T}.GetCarouselItems"/>.
        /// </summary>
        private (int First, int Last) spreadIndices;

        /// <summary>
        /// The group the hand should show. The hand changes over to it (with a shuffle) when it can, see <see cref="syncShownState"/>.
        /// </summary>
        private GroupDefinition? desiredGroup;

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
                        // A pack opens its group, and closes it again while it is open. It stays in the middle either way.
                        if (packsInUse)
                        {
                            groupsClosed = group.Equals(ExpandedGroup);
                            desiredGroup = groupsClosed ? null : group;
                            return;
                        }

                        // Group headers never get a card, so the hand always shows one group: activating the one already
                        // shown keeps it (rather than collapsing it to an empty hand).
                        desiredGroup = group;

                        // If the active selection is within this group, it should get keyboard focus immediately.
                        if (CurrentSelection is GroupedBeatmap gb && group.Equals(gb.Group))
                            RequestSelection(gb);

                        return;

                    case GroupedBeatmapSet groupedSet:
                        // Selecting a mapset spreads its difficulties out, so the selected one only still has this card when it has a
                        // single map. As with a difficulty, the click after the one that selected it starts it.
                        if (CurrentSelection is GroupedBeatmap selected && groupedSet.Equals(ExpandedBeatmapSet) && grouping.ItemMap.ContainsKey(selected))
                        {
                            RequestPresentBeatmap?.Invoke(selected.Beatmap);
                            return;
                        }

                        if (ring.Value)
                            selectNearDifficultyForBeatmapSet(groupedSet, item);
                        else
                            selectRecommendedDifficultyForBeatmapSet(groupedSet);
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
                        desiredGroup = groupedBeatmap.Group;

                    groupsClosed = false;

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
        /// The model whose card stands for <paramref name="model"/> in the hand. A difficulty gathered in its mapset's stack is stood for
        /// by the stack, and a mapset that is spread out by the selected one of its difficulties.
        /// </summary>
        private object cardModelFor(object model)
        {
            switch (model)
            {
                case GroupedBeatmap groupedBeatmap when grouping.BeatmapSetsGroupedTogether:
                    var set = setOf(groupedBeatmap);
                    return set.Equals(SpreadBeatmapSet) ? groupedBeatmap : set;

                case GroupedBeatmapSet groupedSet when groupedSet.Equals(SpreadBeatmapSet) && CurrentSelection is GroupedBeatmap selected:
                    return selected;

                default:
                    return model;
            }
        }

        private static GroupedBeatmapSet setOf(GroupedBeatmap groupedBeatmap) => new GroupedBeatmapSet(groupedBeatmap.Group, groupedBeatmap.Beatmap.BeatmapSet!);

        protected override void HandleFilterCompleted()
        {
            base.HandleFilterCompleted();

            lastFilterCompletedTime = Time.Current;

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

            // A filter result applies at once, without a shuffle.
            if (shuffle == null)
            {
                desiredGroup = resolveGroup(desiredGroup);
                applyShownState(desiredGroup);
            }
            else
            {
                ExpandedGroup = resolveGroup(ExpandedGroup);
                SpreadBeatmapSet = resolveSpreadSet(ExpandedGroup);
                applyVisibility();
            }

            foreach (var card in Scroll.Panels.OfType<HandCardMapset>().Where(p => p.Item != null))
                updateVisibleBeatmaps((GroupedBeatmapSet)card.Item!.Model, card);

            groupTabs.SetGroups(grouping.GroupItems.Count == 0
                ? Array.Empty<(GroupDefinition, int)>()
                : GetCarouselItems()!.Where(i => i.Model is GroupDefinition).Select(i => ((GroupDefinition)i.Model, i.NestedItemCount)).ToList());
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
        /// In the ring, left and right turn it by one card: through the difficulties of the spread out mapset first, and then on to the
        /// next mapset, which is entered at its nearer end (see <see cref="selectNearDifficultyForBeatmapSet"/>).
        /// </summary>
        /// <summary>
        /// With the selected mapset's difficulties in a ring behind it (see <see cref="difficultyTabs"/>), up selects the difficulty to
        /// the right of the selected one and down the one to its left. Past the last one either way, the keyboard moves on to the songs
        /// beside it, as it does along the ring, marking them without selecting them; coming back to the selected mapset, it is back on
        /// the selected difficulty.
        /// </summary>
        protected override bool HandleKeyboardTraversal(int direction)
        {
            if (!difficultiesBehindInUse || !grouping.BeatmapSetsGroupedTogether || CurrentSelection is not GroupedBeatmap selected
                || CurrentSelectionItem == null)
                return false;

            // Up is to the right, down to the left.
            int side = -Math.Sign(direction);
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

        protected override bool HandleSetTraversal(int direction)
        {
            // Left and right stop at a pack on the way, marking it; another press goes on into it if it is open, or on to the next.
            if (packsInUse && CurrentKeyboardSelectionItem is CarouselItem from && GetCarouselItems() is IList<CarouselItem> all)
            {
                int step = Math.Sign(direction);

                for (int i = all.IndexOf(from) + step; i >= 0 && i < all.Count && all.IndexOf(from) >= 0; i += step)
                {
                    if (!all[i].IsVisible)
                        continue;

                    if (all[i].Model is GroupDefinition)
                    {
                        SetKeyboardSelection(all[i].Model);
                        return true;
                    }

                    break;
                }
            }

            if (!ring.Value || CurrentKeyboardSelectionItem is not CarouselItem current || current != CurrentSelectionItem)
                return false;

            int index = spreadItems.IndexOf(current);

            if (index < 0)
                return false;

            int next = index + Math.Sign(direction);

            if (next < 0 || next >= spreadItems.Count)
                return false;

            Activate(spreadItems[next]);
            return true;
        }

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
        /// The group to show, given the one wanted: when grouping, always one that exists (so the hand is never empty
        /// for want of a group), else none.
        /// </summary>
        private GroupDefinition? resolveGroup(GroupDefinition? wanted)
        {
            if (grouping.GroupItems.Count == 0)
                return null;

            // Every pack closed.
            if (packsInUse && groupsClosed)
                return null;

            if (wanted != null && grouping.GroupItems.ContainsKey(wanted))
                return wanted;

            if (ExpandedGroup != null && grouping.GroupItems.ContainsKey(ExpandedGroup))
                return ExpandedGroup;

            return GetCarouselItems()?.Select(i => i.Model).OfType<GroupDefinition>().FirstOrDefault();
        }

        /// <summary>
        /// The mapset to spread out while the hand shows <paramref name="group"/>: the selected one, unless there is nothing to spread.
        /// </summary>
        private GroupedBeatmapSet? resolveSpreadSet(GroupDefinition? group)
        {
            // Its difficulties are in a ring of their own instead.
            if (difficultiesBehindInUse)
                return null;

            if (ExpandedBeatmapSet == null || !grouping.BeatmapSetsGroupedTogether || !isInShownGroup(ExpandedBeatmapSet.Group, group))
                return null;

            if (!grouping.SetItems.TryGetValue(ExpandedBeatmapSet, out var items))
                return null;

            int difficulties = 0;

            foreach (var item in items)
            {
                if (item.Model is GroupedBeatmap && ++difficulties > 1)
                    return ExpandedBeatmapSet;
            }

            return null;
        }

        private bool isInShownGroup(GroupDefinition? group, GroupDefinition? shownGroup)
            => grouping.GroupItems.Count == 0 || (group != null && shownGroup != null && group.Equals(shownGroup));

        /// <summary>
        /// Makes the hand show <paramref name="group"/>, with the selected mapset spread out if it is in there.
        /// </summary>
        private void applyShownState(GroupDefinition? group)
        {
            bool groupChanged = !EqualityComparer<GroupDefinition>.Default.Equals(ExpandedGroup, group);

            ExpandedGroup = group;
            SpreadBeatmapSet = resolveSpreadSet(group);

            if (groupChanged && packsInUse && group != null)
                packOpened = (group, Time.Current);

            applyVisibility();

            if (groupChanged && CurrentSelection is GroupedBeatmap gb && group != null && group.Equals(gb.Group))
                ResetKeyboardSelection();
        }

        /// <summary>
        /// Gives every item its visibility for the shown state: one card per mapset of the shown group, but for the one that is spread
        /// out, which has one per difficulty instead. Group headers never get a card.
        /// </summary>
        private void applyVisibility()
        {
            spreadItems.Clear();

            var items = GetCarouselItems();

            if (items == null)
                return;

            bool setsTogether = grouping.BeatmapSetsGroupedTogether;
            var group = ExpandedGroup;

            foreach (var item in items)
            {
                switch (item.Model)
                {
                    case GroupDefinition g:
                        // A pack in the ring, else no card at all.
                        item.IsVisible = packsInUse;
                        item.IsExpanded = group != null && g.Equals(group);
                        break;

                    case GroupedBeatmapSet s:
                        item.IsVisible = isInShownGroup(s.Group, group) && !s.Equals(SpreadBeatmapSet);
                        item.IsExpanded = s.Equals(ExpandedBeatmapSet);
                        break;

                    case GroupedBeatmap b:
                        item.IsVisible = !setsTogether && isInShownGroup(b.Group, group);
                        break;
                }
            }

            if (SpreadBeatmapSet != null && grouping.SetItems.TryGetValue(SpreadBeatmapSet, out var setItems))
            {
                spreadItems.AddRange(setItems.Where(i => i.Model is GroupedBeatmap).OrderBy(i => grouping.ItemMap[i.Model].index));

                spreadIndices = (grouping.ItemMap[spreadItems[0].Model].index, grouping.ItemMap[spreadItems[^1].Model].index);

                foreach (var item in spreadItems)
                    item.IsVisible = true;
            }

            InvalidateLayout();
        }

        // All of a stack's cards come out of it together, also those that end up beyond the edge of the screen until the hand has turned.
        protected override (int First, int Last) ExtendDisplayRange(int first, int last)
        {
            if (spreadItems.Count == 0 || spreadIndices.Last < first || spreadIndices.First > last)
                return (first, last);

            return (Math.Min(first, spreadIndices.First), Math.Max(last, spreadIndices.Last));
        }

        protected override double? GetScrollTarget()
        {
            // The difficulties rest with the middle one of them in the middle, in the same place whichever is selected. So selecting one
            // leaves it under the mouse, for the next click to start it. When there are more than fit on screen, the hand turns just as
            // far as it takes to show the selected one.
            if (spreadItems.Count > 0 && CurrentKeyboardSelectionItem is CarouselItem keyboardItem && spreadItems.Contains(keyboardItem))
            {
                // In the ring the selected card is always the one at the front.
                if (ring.Value)
                    return middleOf(keyboardItem);

                double selectedMiddle = middleOf(keyboardItem);
                float reach = HandGeometry.SelectedDifficultyReach(DrawWidth);

                return Math.Clamp((middleOf(spreadItems[0]) + middleOf(spreadItems[^1])) / 2, selectedMiddle - reach, selectedMiddle + reach);
            }

            double? target = base.GetScrollTarget();

            // if the base implementation returned null, it means that the keyboard selection has been filtered out and is no longer visible
            // attempt a fallback to other possibly expanded items (set first, then group)
            if (target == null)
            {
                CarouselItem? targetItem = null;

                if (ExpandedBeatmapSet != null && grouping.ItemMap.TryGetValue(ExpandedBeatmapSet, out var setItem) && (setItem.item.IsVisible || !packsInUse))
                    targetItem = setItem.item;

                // With the selection's pack closed, the pack.
                var group = ExpandedGroup ?? (packsInUse ? ExpandedBeatmapSet?.Group : null);

                if (targetItem == null && group != null && grouping.ItemMap.TryGetValue(group, out var groupItem))
                    targetItem = groupItem.item;

                if (targetItem != null)
                    target = middleOf(targetItem);
            }

            return target;
        }

        private static double middleOf(CarouselItem item) => item.CarouselYPosition + item.DrawHeight / 2;

        // As far as the cards themselves, so that the first and the last one stop right at the edge of the screen.
        protected override (float Before, float After) GetPanelExtent(CarouselItem item)
        {
            const float half_card = HandGeometry.CARD_WIDTH / 2;

            int stackSize = item.Model is GroupedBeatmapSet set && grouping.SetItems.TryGetValue(set, out var items) ? items.Count(i => i.Model is GroupedBeatmap) : 1;

            return (half_card, half_card + HandGeometry.StackWidth(stackSize));
        }

        // Some card always comes to rest in the middle, except at the ends of the hand.
        protected override double? GetSettleTarget(double targetMiddle) => GetNearestVisibleMiddle(targetMiddle);

        /// <summary>
        /// A group tab was clicked: its group becomes the wanted one, as if its header were activated. Clicking the tab
        /// of the group the hand already shows does nothing.
        /// </summary>
        private void activateGroupTab(GroupDefinition group)
        {
            if (shuffle != null || !grouping.ItemMap.TryGetValue(group, out var groupItem))
                return;

            if (group.Equals(desiredGroup))
                return;

            Activate(groupItem.item);
        }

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

        private Shuffle? shuffle;

        /// <summary>
        /// Whether the hand is shuffling from one group to another.
        /// </summary>
        public bool IsShuffling => shuffle != null;

        protected override bool BlocksInput => shuffle != null;

        public override bool PropagatePositionalInputSubTree => base.PropagatePositionalInputSubTree && shuffle == null;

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
            DisplayHalfExtent = (ring.Value ? ringShape.VisibleSlots : HandGeometry.VisibleSlots(DrawWidth)) * HandGeometry.SLOT_LENGTH;

            if (shuffle == null)
                syncShownState();

            base.Update();

            selectionFocusOffset = (float)Interpolation.DampContinuously(selectionFocusOffset,
                VisuallyFocusSelected ? HandGeometry.TOP_FROM_BOTTOM + HandGeometry.CARD_HEIGHT : 0, 100, Time.Elapsed);

            // The tab of the wanted group lights up at once, without waiting for the shuffle; the strip fades away
            // as the cards sink out of view.
            groupTabs.Highlighted = desiredGroup ?? ExpandedGroup;
            groupTabs.Alpha = packsInUse ? 0 : 1 - selectionFocusOffset / (HandGeometry.TOP_FROM_BOTTOM + HandGeometry.CARD_HEIGHT);

            updateGroupLabel();

            updateDifficultyRing();


            if (shuffle != null)
                updateShuffle();
        }

        /// <summary>
        /// Shows the selected mapset's difficulties in the second ring, behind the first, turned so the selected one is at the front, or
        /// fades the ring away when there is no mapset selected (see <see cref="difficultiesBehind"/>).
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

            if (difficultiesBehindInUse && shuffle == null && grouping.BeatmapSetsGroupedTogether && CurrentSelection is GroupedBeatmap
                && ExpandedBeatmapSet != null && isInShownGroup(ExpandedBeatmapSet.Group, ExpandedGroup)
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
        /// Names the group of the card in the middle of the ring (or, between groups, the open one) while the groups are packs, and
        /// stands clear of the selected mapset's difficulties when they stand behind it.
        /// </summary>
        private void updateGroupLabel()
        {
            GroupDefinition? group = null;

            if (packsInUse)
            {
                group = (CurrentKeyboardSelectionItem?.Model switch
                {
                    GroupDefinition g => g,
                    GroupedBeatmapSet s => s.Group,
                    GroupedBeatmap b => b.Group,
                    _ => null,
                }) ?? ExpandedGroup;
            }

            int count = group != null && grouping.ItemMap.TryGetValue(group, out var groupItem) ? groupItem.item.NestedItemCount : 0;

            groupLabel.Show(group, count);
            groupLabel.Alpha = packsInUse ? 1 - selectionFocusOffset / (HandGeometry.TOP_FROM_BOTTOM + HandGeometry.CARD_HEIGHT) : 0;
            groupLabel.Raise = (float)Interpolation.DampContinuously(groupLabel.Raise,
                difficultiesBehindInUse ? HandGeometry.GROUP_LABEL_RING_CLEARANCE * HandScale : 0, HandGeometry.SETTLE_HALF_TIME, Time.Elapsed);
        }

        /// <summary>
        /// A pack stands a little apart from the cards either side of it, as a divider, and further from the card after it while it is
        /// closed, for the edges of its cards poking out from under it.
        /// </summary>
        protected override float GetSpacingBetweenPanels(CarouselItem top, CarouselItem bottom)
        {
            if (!packsInUse || (top.Model is not GroupDefinition && bottom.Model is not GroupDefinition))
                return 0;

            bool closedBefore = top.Model is GroupDefinition group && !group.Equals(ExpandedGroup);
            return HandGeometry.PACK_SPACING + (closedBefore ? HandCardGroup.PEEKING_CARDS * HandCardGroup.PEEK_STEP : 0);
        }

        /// <summary>
        /// The mapsets whose cards poke out from under a group's pack: its first few, in the list's order.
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

        private HandCardGroup? packOf(GroupDefinition group)
            => Scroll.Panels.OfType<HandCardGroup>().FirstOrDefault(p => p.Item != null && p.Group.Equals(group));

        /// <summary>
        /// The pack last opened, and when: the cards that come into view right then come out of it.
        /// </summary>
        private (GroupDefinition Group, double Time)? packOpened;

        /// <summary>
        /// When the last filter result was presented. A change of group requested in that same frame (for instance by the
        /// selection song select makes once items arrive) is part of the filter result, so it applies at once.
        /// </summary>
        private double lastFilterCompletedTime = double.MinValue;

        /// <summary>
        /// When the hand shows another group than it should, starts a shuffle to change over (or changes over at once when there are no
        /// cards on screen to shuffle). When only the selected mapset changed, the hand stays as it is but for that one spreading out and
        /// the one before it gathering.
        /// </summary>
        private void syncShownState()
        {
            if (GetCarouselItems() == null || IsFiltering)
                return;

            var group = resolveGroup(desiredGroup);

            desiredGroup = group;

            if (!EqualityComparer<GroupDefinition>.Default.Equals(group, ExpandedGroup))
            {
                // A pack opens (and the one open before closes) in place, without a shuffle.
                if (!packsInUse && Time.Current != lastFilterCompletedTime && Scroll.Panels.OfType<HandCard>().Any(c => c.Item != null))
                    startShuffle();
                else
                    applyShownState(group);
            }
            else if (!EqualityComparer<GroupedBeatmapSet>.Default.Equals(SpreadBeatmapSet, resolveSpreadSet(group)))
                applyShownState(group);
        }

        private void startShuffle()
        {
            shuffle = new Shuffle();
            DisplaySuspended = true;

            var cards = Scroll.Panels.OfType<HandCard>()
                              .Where(c => c.Item != null)
                              .OrderBy(c => GetDistanceFromMiddle(c))
                              .ToList();

            int n = 0;

            foreach (var card in cards)
            {
                card.StackIndex = n++;
                shuffle.Gathered.Add(card);
            }

            for (; n < HandGeometry.STACK_SIZE; n++)
            {
                var filler = new HandCardFiller();
                filler.PrepareDeal(n, 0, HandGeometry.StackPose(n, DrawSize));
                filler.Alpha = 0;

                AddUnmanagedPanel(filler);
                shuffle.Gathered.Add(filler);
                shuffle.Fillers.Add(filler);
            }
        }

        private void updateShuffle()
        {
            Debug.Assert(shuffle != null);

            shuffle.Time += Time.Elapsed;

            switch (shuffle.Phase)
            {
                case ShufflePhase.Collapse:
                    if (shuffle.Time > collapse_duration)
                    {
                        shuffle.Phase = ShufflePhase.Riffle;
                        shuffle.Time = 0;
                    }

                    break;

                case ShufflePhase.Riffle:
                    if (shuffle.Time > riffle_duration)
                        deal();

                    break;

                case ShufflePhase.Deal:
                    if (shuffle.Time > deal_duration)
                    {
                        foreach (var card in Scroll.Panels.OfType<HandCard>())
                        {
                            card.StackIndex = -1;
                            card.DealDelay = 0;
                        }

                        shuffle = null;
                    }

                    break;
            }
        }

        /// <summary>
        /// The middle of the shuffle: the gathered cards make way for the new group's, dealt from the same stack.
        /// </summary>
        private void deal()
        {
            Debug.Assert(shuffle != null);

            foreach (var filler in shuffle.Fillers)
            {
                filler.Alpha = 0;
                filler.Expire();
            }

            foreach (var card in shuffle.Gathered)
                card.StackIndex = -1;

            shuffle.Gathered.Clear();
            shuffle.Fillers.Clear();

            applyShownState(resolveGroup(desiredGroup));

            DisplaySuspended = false;

            var dealt = RelayoutImmediately()
                        .OfType<HandCard>()
                        .Where(c => Math.Abs(GetDistanceFromMiddle(c)) <= DisplayHalfExtent)
                        .OrderBy(c => GetDistanceFromMiddle(c))
                        .ToList();

            double stagger = deal_duration * HandGeometry.DEAL_SPREAD / Math.Max(1, dealt.Count - 1);

            for (int n = 0; n < dealt.Count; n++)
                dealt[n].PrepareDeal(n, n * stagger, HandGeometry.StackPose(n, DrawSize));

            shuffle.Phase = ShufflePhase.Deal;
            shuffle.Time = 0;
        }

        /// <summary>
        /// The stack of a mapset that gets selected turns into its difficulties, which spread out from it; and they gather back into it when
        /// another is selected. Everything else comes and goes as the hand turns.
        /// </summary>
        protected override void HandlePanelsChanged(IReadOnlyList<Drawable> added, IReadOnlyList<(Drawable Panel, CarouselItem Item)> removed)
        {
            base.HandlePanelsChanged(added, removed);

            // The cards of a pack just opened come out of it.
            if (packsInUse && packOpened is var (openedGroup, openedAt) && Time.Current - openedAt < 250 && packOf(openedGroup) is HandCardGroup openedPack)
            {
                double packMiddle = openedPack.DrawYPosition + openedPack.Item!.DrawHeight / 2;

                foreach (var card in added.OfType<HandCard>().Where(c => c is not HandCardGroup && c.Item != null && openedGroup.Equals(groupOf(c.Item.Model))))
                {
                    card.DrawYPosition = packMiddle - card.Item!.DrawHeight / 2;
                    card.TakePlaceOf(openedPack, atOnce: false);
                }
            }

            foreach (var (panel, item) in removed)
            {
                // The cards of a pack just closed go back into it.
                if (packsInUse && panel is HandCard leaving and not HandCardGroup && groupOf(item.Model) is GroupDefinition group && !group.Equals(ExpandedGroup)
                    && grouping.ItemMap.TryGetValue(group, out var packEntry) && packEntry.item.IsVisible)
                {
                    leaving.Leave(leaving.DrawYPosition + item.DrawHeight / 2, packEntry.item, 0);
                    continue;
                }

                if (panel is HandCardMapset stack && CheckModelEquality(item.Model, SpreadBeatmapSet))
                    spreadOut(stack, item, added.OfType<HandCardDifficulty>());
                // Pushed or turned out of view: it goes there rather than to stop where it is.
                else if (panel is HandCard card && grouping.ItemMap.TryGetValue(item.Model, out var current) && current.item.IsVisible)
                    card.Leave(card.DrawYPosition + item.DrawHeight / 2, current.item, 0);
            }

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
        /// Where in a mapset's stack its <paramref name="index"/>th difficulty lies. A mapset in the ring has no stack to show past its
        /// card, so they all come out of it and go back into it right behind it.
        /// </summary>
        private float stackOffset(int index, int cards) => ring.Value ? 0 : HandGeometry.StackOffset(index, cards);

        private void spreadOut(HandCardMapset stack, CarouselItem stackItem, IEnumerable<HandCardDifficulty> difficulties)
        {
            double middle = stack.DrawYPosition + stackItem.DrawHeight / 2;

            foreach (var card in difficulties)
            {
                card.DrawYPosition = middle + stackOffset(spreadItems.IndexOf(card.Item!), spreadItems.Count) - card.Item!.DrawHeight / 2;
                card.TakePlaceOf(stack, atOnce: true);
            }

            // It fades away in front of them, going where its first difficulty does.
            stack.Leave(middle, spreadItems[0], 0);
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

                card.Leave(card.DrawYPosition + item.DrawHeight / 2, stackItem, stackOffset(i, difficulties.Count));
                card.StayBeforeLeaving(HandGeometry.GATHERED_AFTER, HandGeometry.GATHERED_FADE);
            }
        }

        protected override void UpdatePanelLayout(Drawable panel)
        {
            // The second ring's cards are placed by updateDifficultyRing.
            if (panel is not HandCard card)
                return;

            double elapsed = Time.Elapsed;

            if (shuffle != null && shuffle.Phase != ShufflePhase.Deal && card.StackIndex >= 0)
            {
                int n = card.StackIndex;
                float z;
                HandPose stackTarget;

                card.FaceDown = true;

                if (shuffle.Phase == ShufflePhase.Collapse)
                {
                    stackTarget = HandGeometry.StackPose(n, DrawSize);
                    z = n;

                    if (card is HandCardFiller)
                        card.Alpha = (float)Math.Min(1, shuffle.Time / (collapse_duration * 0.8));
                }
                else
                {
                    bool split = shuffle.Time < riffle_duration * 0.5;
                    stackTarget = HandGeometry.RifflePose(n, split, DrawSize);
                    z = split || n % 2 == 1 ? n : HandGeometry.STACK_SIZE - n;

                    if (card is HandCardFiller)
                        card.Alpha = 1;
                }

                card.MoveTowards(stackTarget, HandGeometry.GATHER_HALF_TIME, elapsed);
                SetPanelDepth(card, -100 - z);
                return;
            }

            if (card.Item == null)
            {
                // Fading away: it stays where it was, unless it is on its way to another card's place.
                if (card.LeavingTo is CarouselItem destination)
                    updateLeavingCard(card, destination);

                return;
            }

            float slot = (float)(GetDistanceFromMiddle(card) / HandGeometry.SLOT_LENGTH);

            if (shuffle?.Phase == ShufflePhase.Deal && card.StackIndex >= 0 && shuffle.Time < card.DealDelay)
            {
                card.FaceDown = true;
                card.MoveTowards(HandGeometry.StackPose(card.StackIndex, DrawSize), HandGeometry.GATHER_HALF_TIME, elapsed);
                SetPanelDepth(card, -(200 - card.StackIndex));
                return;
            }

            bool hovered = card.IsHovered && shuffle == null && !IsUserDragging;
            bool selected = card.Selected.Value;

            // With the difficulties behind it, the selected mapset's card shows the selected one's star rating.
            if (card is HandCardMapset mapsetCard)
            {
                mapsetCard.ShownDifficulty = difficultiesBehindInUse && grouping.BeatmapSetsGroupedTogether && CurrentSelection is GroupedBeatmap gb
                                             && card.Item.Model is GroupedBeatmapSet set && set.Equals(setOf(gb))
                    ? gb.Beatmap
                    : null;
            }

            // The card sits in the row at its slot every frame (the view itself is what animates); only its lift, its sink
            // and whatever still separates it from the row (a card being dealt, or sliding in) are eased.
            card.PlaceInRow(slot,
                selected ? HandGeometry.SELECTED_LIFT : hovered ? HandGeometry.HOVER_LIFT : 0,
                selected ? 0 : selectionFocusOffset,
                HandGeometry.SETTLE_HALF_TIME, elapsed, DrawSize, ring.Value ? ringShape : null);

            card.FaceDown = false;

            if (ring.Value)
                // Front to back round the ring, so a card behind is never drawn over one in front of it, hovered or not.
                SetPanelDepth(card, depthAt(slot) - (hovered ? 1 : 0) - (selected ? 2 : 0));
            else
                // Front to back: the hovered card, the selected card, then by distance from the middle of the hand.
                SetPanelDepth(card, hovered ? -3000 : selected ? -2000 : depthAt(slot));
        }

        private float depthAt(float slot) => ring.Value ? HandGeometry.RingDepth(slot, ringShape) : -1000 + Math.Abs(slot) * 10;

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
                HandGeometry.SETTLE_HALF_TIME, Time.Elapsed, DrawSize, ring.Value ? ringShape : null);

            float depth = depthAt((float)((middleOf(destination) - ViewMiddle) / HandGeometry.SLOT_LENGTH));

            if (card is HandCardMapset && spreadItems.Contains(destination))
                // A stack, in front of the difficulties coming out of it, the hovered one included.
                depth = -3001;
            else
                // Mostly difficulties, behind the stack they go into, in the order they lay in.
                depth += 2 - card.LeavingOffset * 0.01f;

            SetPanelDepth(card, depth);
        }

        private static double collapse_duration => HandGeometry.SHUFFLE_DURATION * HandGeometry.COLLAPSE_SHARE;
        private static double riffle_duration => HandGeometry.SHUFFLE_DURATION * HandGeometry.RIFFLE_SHARE;
        private static double deal_duration => HandGeometry.SHUFFLE_DURATION * HandGeometry.DEAL_SHARE;

        private enum ShufflePhase
        {
            /// <summary>
            /// The cards on screen turn face down and gather into a stack at the middle of the hand.
            /// </summary>
            Collapse,

            /// <summary>
            /// The stack riffles once.
            /// </summary>
            Riffle,

            /// <summary>
            /// The new cards are dealt from the stack and turn face up.
            /// </summary>
            Deal,
        }

        private class Shuffle
        {
            public ShufflePhase Phase;

            /// <summary>
            /// Time spent in the current phase.
            /// </summary>
            public double Time;

            /// <summary>
            /// The cards gathered into the stack (including <see cref="Fillers"/>), by their place in it.
            /// </summary>
            public readonly List<HandCard> Gathered = new List<HandCard>();

            public readonly List<HandCardFiller> Fillers = new List<HandCardFiller>();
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

                // A pack, in the ring.
                case GroupDefinition group:
                    var pack = groupCardPool.Get();
                    pack.PeekingSets = peekingSetsOf(group);
                    return pack;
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

        private bool nextRandomBeatmap()
        {
            ICollection<GroupedBeatmap> visibleBeatmaps = ExpandedGroup != null && grouping.GroupItems.TryGetValue(ExpandedGroup, out var groupItems)
                // In the case of grouping, users expect random to only operate on the expanded group.
                // This is going to incur some overhead as we don't have a group-beatmapset mapping currently.
                //
                // If this becomes an issue, we could either store a mapping, or run the random algorithm many times
                // using the `SetItems` method until we get a group HIT.
                ? groupItems.Select(i => i.Model).OfType<GroupedBeatmap>().ToArray()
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
            ICollection<GroupedBeatmapSet> visibleGroupedSets = ExpandedGroup != null && grouping.GroupItems.TryGetValue(ExpandedGroup, out var groupItems)
                // In the case of grouping, users expect random to only operate on the expanded group.
                // This is going to incur some overhead as we don't have a group-beatmapset mapping currently.
                //
                // If this becomes an issue, we could either store a mapping, or run the random algorithm many times
                // using the `SetItems` method until we get a group HIT.
                ? groupItems.Select(i => i.Model).OfType<GroupedBeatmapSet>().ToArray()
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
