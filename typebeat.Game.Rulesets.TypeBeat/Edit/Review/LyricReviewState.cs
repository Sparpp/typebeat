// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The compose screen's view of the editor's review session: the shown flags resolved against the lines as they
    /// are now, for the line list, the banner and the flag popover, and the places here of the question it asks. It sits
    /// ahead of the panels in the screen, so both are current by the time they read them each frame, and it does nothing
    /// on a frame where neither the flags, the lines nor the question changed.
    /// </summary>
    public partial class LyricReviewState : Component
    {
        [Resolved(canBeNull: true)]
        private EditorReviewSession? session { get; set; }

        [Resolved(canBeNull: true)]
        private IAPIProvider? api { get; set; }

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        /// <summary>The editor's review session; null only where an editor was built without one.</summary>
        public EditorReviewSession? Session => session;

        /// <summary>The shown flags, resolved. Read it again after each frame; see <see cref="ReviewFlagIndex"/>.</summary>
        public ReviewFlagIndex Index { get; } = new ReviewFlagIndex();

        /// <summary>The difficulty the open one is compared with, whose flags are shown too, or null.</summary>
        public BeatmapInfo? ComparedDifficulty { get; private set; }

        /// <summary>The lines of <see cref="ComparedDifficulty"/>, in order.</summary>
        public IReadOnlyList<LyricLine> ComparedLines { get; private set; } = Array.Empty<LyricLine>();

        /// <summary>The flags on <see cref="ComparedDifficulty"/>, resolved against its lines.</summary>
        public ReviewFlagIndex ComparedIndex { get; } = new ReviewFlagIndex();

        private readonly List<APIMapReviewFlag> comparedFlags = new List<APIMapReviewFlag>();
        private int comparedLinesRevision;
        private (int Flags, int Lines) comparedAt = (-1, -1);

        /// <summary>
        /// The places the player is asked about (see <see cref="EditorReviewSession.Repeats"/>) that are on this difficulty, in order.
        /// </summary>
        public IReadOnlyList<ReviewRepeatPlace> Repeats { get; private set; } = Array.Empty<ReviewRepeatPlace>();

        /// <summary>Those that are on <see cref="ComparedDifficulty"/>.</summary>
        public IReadOnlyList<ReviewRepeatPlace> ComparedRepeats { get; private set; } = Array.Empty<ReviewRepeatPlace>();

        /// <summary>Changes whenever <see cref="Repeats"/> or <see cref="ComparedRepeats"/>, or anything in them, may have.</summary>
        public int RepeatsRevision { get; private set; } = -1;

        private (int Repeats, int Lines) repeatsAt = (-1, -1);

        /// <summary>
        /// The flag's mark the pointer came onto last, which may have left it since. Null once it was pressed, which opens or moves the flag.
        /// </summary>
        public ReviewFlagMarker? HoveredMarker;

        /// <summary>The signed-in player's online id, or 0 when there is none.</summary>
        public long LocalUserId => api?.LocalUser.Value.OnlineID ?? 0;

        private readonly Dictionary<Spot, TypedFlag> typedFlags = new Dictionary<Spot, TypedFlag>();
        private readonly IBindable<ReviewSessionMode> mode = new Bindable<ReviewSessionMode>();

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (session == null)
                return;

            mode.BindTo(session.Mode);
            mode.BindValueChanged(_ => typedFlags.Clear());
        }

        /// <summary>Shows the flags on <paramref name="difficulty"/> along with the open one's, or no longer when it is null.</summary>
        /// <param name="difficulty">The difficulty the open one is compared with.</param>
        /// <param name="lines">Its lines, in order.</param>
        public void Compare(BeatmapInfo? difficulty, IReadOnlyList<LyricLine> lines)
        {
            ComparedDifficulty = difficulty;
            ComparedLines = lines;
            comparedLinesRevision++;

            Refresh();
        }

        /// <summary>
        /// What was typed for a new flag on <paramref name="place"/> that was not added, or null.
        /// </summary>
        /// <param name="place">Where the flag goes.</param>
        /// <param name="difficulty">The difficulty it goes on, or null for the open one.</param>
        public TypedFlag? TypedFor(APIMapReviewFlag place, BeatmapInfo? difficulty = null) => typedFlags.GetValueOrDefault(Spot.Of(place, difficulty));

        /// <summary>
        /// Keeps what was typed for a new flag on <paramref name="place"/> until that spot is flagged again, or the review is no longer
        /// being placed. Null forgets it.
        /// </summary>
        public void KeepTyped(APIMapReviewFlag place, TypedFlag? typed, BeatmapInfo? difficulty = null)
        {
            if (typed == null || session?.Mode.Value != ReviewSessionMode.Placing)
                typedFlags.Remove(Spot.Of(place, difficulty));
            else
                typedFlags[Spot.Of(place, difficulty)] = typed;
        }

        /// <summary>
        /// A new flag as it was set up, with what was typed for each kind of detail, and whether its edge had been dragged
        /// (see <see cref="ReviewFlagTarget.DraggedTime"/>).
        /// </summary>
        public sealed record TypedFlag(ReviewFlagKind Kind, ReviewFlagSeverity Severity, bool WholeSet, bool Dragged, IReadOnlyDictionary<ReviewDetailInput, string> Texts);

        /// <summary>What a flag is on. The lines do not change while a review is placed.</summary>
        private readonly record struct Spot(Guid? Difficulty, string? Scope, int? LineIndex, int? LineCount, int? UnitIndex, string? Part, int? BoundaryIndex, string? SettingScreen,
                                            string? SettingKey)
        {
            public static Spot Of(APIMapReviewFlag place, BeatmapInfo? difficulty)
                => new Spot(difficulty?.ID, place.Scope, place.LineIndex, place.LineCount, place.UnitIndex, place.Part, place.BoundaryIndex, place.SettingScreen, place.SettingKey);
        }

        protected override void Update()
        {
            base.Update();
            Refresh();
        }

        /// <summary>
        /// Brings the flags and the places on both difficulties up to date. Free when nothing changed since the last call.
        /// </summary>
        public void Refresh()
        {
            if (session == null)
                return;

            var snapshot = EditorLineSnapshot.For(editorBeatmap);
            Index.Update(session.VisibleFlags, session.Revision, snapshot.Lines, snapshot.Revision);
            refreshCompared();

            if (repeatsAt != (session.RepeatsRevision, comparedLinesRevision))
                refreshRepeats(session);
        }

        // On its own, as what it captures is created where it is declared, on every frame.
        private void refreshRepeats(EditorReviewSession session)
        {
            repeatsAt = (session.RepeatsRevision, comparedLinesRevision);
            RepeatsRevision++;

            Repeats = on(editorBeatmap.BeatmapInfo);
            ComparedRepeats = ComparedDifficulty == null ? Array.Empty<ReviewRepeatPlace>() : on(ComparedDifficulty);

            ReviewRepeatPlace[] on(BeatmapInfo difficulty) => session.Repeats?.Places.Where(p => p.Flag.BeatmapId == difficulty.OnlineID).ToArray() ?? Array.Empty<ReviewRepeatPlace>();
        }

        private void refreshCompared()
        {
            if (session == null || comparedAt == (session.Revision, comparedLinesRevision))
                return;

            comparedAt = (session.Revision, comparedLinesRevision);
            comparedFlags.Clear();

            if (ComparedDifficulty != null)
                session.CollectFlagsOn(ComparedDifficulty, comparedFlags);

            ComparedIndex.Update(comparedFlags, session.Revision, ComparedLines, comparedLinesRevision);
        }

        /// <summary>
        /// The shown flag with <paramref name="key"/> (see <see cref="APIMapReviewFlag.Key"/>) as it is now, or null when
        /// it is no longer shown. Never keep the result past the session's next revision.
        /// </summary>
        public APIMapReviewFlag? Find(long key)
        {
            if (session == null || key == 0)
                return null;

            refreshCompared();
            return find(session.VisibleFlags, key) ?? find(comparedFlags, key);
        }

        private static APIMapReviewFlag? find(IReadOnlyList<APIMapReviewFlag> flags, long key)
        {
            for (int i = 0; i < flags.Count; i++)
            {
                if (flags[i].Key == key)
                    return flags[i];
            }

            return null;
        }

        /// <summary>
        /// Whether the player is offered copying a flag. Not the map's owner or a collaborator: a copied flag is only good for
        /// pasting into a review, and nobody reviews their own map.
        /// </summary>
        public bool CanCopyFlag => session?.WorksOnMap != true;

        /// <summary>
        /// Whether <paramref name="flag"/>, a sent flag being shown, is one the player may still take back: their own,
        /// in a review of the current version, and not yet answered by the owner.
        /// </summary>
        public bool CanWithdraw(APIMapReviewFlag flag)
        {
            var selected = session?.Selected;

            return !flag.IsDraft && selected != null && selected.Current && LocalUserId > 0 && selected.UserId == LocalUserId
                   && ReviewFlags.StatusOf(flag) == ReviewFlagStatus.Open;
        }
    }
}
