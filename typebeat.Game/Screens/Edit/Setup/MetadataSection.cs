// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Input;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.Setup
{
    public partial class MetadataSection : SetupSection
    {
        protected FormTextBox ArtistTextBox = null!;
        protected FormTextBox RomanisedArtistTextBox = null!;

        protected FormTextBox TitleTextBox = null!;
        protected FormTextBox RomanisedTitleTextBox = null!;

        private FormTextBox creatorTextBox = null!;
        private FormTextBox difficultyTextBox = null!;
        private FormTextBox sourceTextBox = null!;
        private FormTextBox tagsTextBox = null!;
        private FormMultiEnumDropdown<BeatmapLanguage> languageDropdown = null!;
        private RoundedButton syncButton = null!;

        /// <summary>
        /// The stored language text (<see cref="BeatmapMetadata.LanguageIDs"/>) the dropdown last showed, so the per-frame
        /// undo follow in <see cref="UpdateAfterChildren"/> compares one string reference and allocates nothing.
        /// </summary>
        private string shownLanguageIDs = string.Empty;

        /// <summary>The map's texts as the boxes last read or wrote them, so the per-frame undo follow notices a change made elsewhere.</summary>
        private MetadataTexts shownTexts;

        private bool reloading;

        /// <summary>Whether the boxes changed the map since it was last saved as an undo state.</summary>
        private bool dirty;

        public override LocalisableString Title => EditorSetupStrings.MetadataHeader;

        [Resolved]
        private Editor? editor { get; set; }

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> working { get; set; } = null!;

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Resolved]
        private EditorReviewSession? reviewSession { get; set; }

        // whose difficulty it is, is known only once the reviews are read.
        private IBindable<ReviewFetchState>? reviewsRead;

        [BackgroundDependencyLoader]
        private void load(SetupScreen? setupScreen)
        {
            Children = new Drawable[]
            {
                ArtistTextBox = createTextBox<FormTextBox>(EditorSetupStrings.Artist),
                RomanisedArtistTextBox = createTextBox<FormRomanisedTextBox>(EditorSetupStrings.RomanisedArtist),
                TitleTextBox = createTextBox<FormTextBox>(EditorSetupStrings.Title),
                RomanisedTitleTextBox = createTextBox<FormRomanisedTextBox>(EditorSetupStrings.RomanisedTitle),
                creatorTextBox = createTextBox<FormTextBox>(EditorSetupStrings.Creator),
                difficultyTextBox = createTextBox<FormTextBox>(EditorSetupStrings.DifficultyName),
                sourceTextBox = createTextBox<FormTextBox>(BeatmapsetsStrings.ShowInfoSource),
                tagsTextBox = createTextBox<FormTextBox>(BeatmapsetsStrings.ShowInfoMapperTags),
                // A song may be in several languages (backlog 472), so this picks a SET: clicking a language toggles
                // it, highlighted with a tick while picked, and the menu stays open for the next pick. Unspecified is
                // the empty selection rather than an item (the header reads "Unspecified" then), and Instrumental
                // excludes every language and vice versa (BeatmapLanguageExtensions.Toggle).
                languageDropdown = new FormMultiEnumDropdown<BeatmapLanguage>
                {
                    Caption = EditorSetupStrings.Language,
                    Items = BeatmapLanguageExtensions.DisplayOrder,
                    EmptyText = BeatmapLanguage.Unspecified.GetLocalisableDescription(),
                    SelectionText = languages => languages.ToDisplayText(),
                    ToggleRule = BeatmapLanguageExtensions.Toggle,
                    SelectedValues = { Value = Beatmap.Metadata.Languages },
                },
                syncButton = new RoundedButton
                {
                    RelativeSizeAxes = Axes.X,
                    Text = EditorSetupStrings.SyncMetadataWithAllDifficulties,
                    TooltipText = EditorSetupStrings.SyncMetadataWithAllDifficultiesTooltip,
                    Margin = new MarginPadding { Top = 10 },
                    Action = () => dialogOverlay?.Push(new SyncMetadataConfirmationDialog(syncMetadataToAllOtherDifficulties)),
                }
            };

            setupScreen?.MetadataChanged += reloadMetadata;

            reloadMetadata();
        }

        private void syncMetadataToAllOtherDifficulties()
        {
            if (working.Value.BeatmapSetInfo.Beatmaps.Count <= 1)
                return;

            ResourcesSection.FinishSiblingGainSaves();
            applyMetadata();

            var set = working.Value.BeatmapSetInfo;
            var current = Beatmap.BeatmapInfo;
            var source = Beatmap.Metadata;

            foreach (var b in set.Beatmaps)
            {
                if (b.Equals(current))
                    continue;

                b.Metadata.ArtistUnicode = source.ArtistUnicode;
                b.Metadata.Artist = source.Artist;
                b.Metadata.TitleUnicode = source.TitleUnicode;
                b.Metadata.Title = source.Title;
                b.Metadata.Source = source.Source;
                b.Metadata.Tags = source.Tags;
                // The server takes a set only when every difficulty names the same creator.
                b.Metadata.Author = source.Author.DeepClone();
                // Language is a property of the SONG, so it can never legitimately differ between
                // difficulties of one set (and the website reads it off the primary difficulty
                // only), which makes it a natural member of this sync.
                b.Metadata.Languages = source.Languages;

                try
                {
                    var targetWorking = beatmaps.GetWorkingBeatmap(b);
                    beatmaps.Save(b, targetWorking.GetPlayableBeatmap(b.Ruleset), targetWorking.GetSkin(), targetWorking.Storyboard);
                }
                catch (Exception e)
                {
                    Logger.Error(e, $@"Failed to sync metadata to {b.GetDisplayTitle()}");
                    return;
                }
            }

            // Persist the current difficulty and align with how resource changes re-save the current beatmap.
            // The reload is a crude measure to ensure places like the verify tab do not continue showing problems with mismatching metadata.
            editor?.SaveAndReload(withDialog: false);
        }

        private TTextBox createTextBox<TTextBox>(LocalisableString label)
            where TTextBox : FormTextBox, new()
            => new TTextBox
            {
                Caption = label,
                TabbableContentContainer = this
            };

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (string.IsNullOrEmpty(ArtistTextBox.Current.Value))
                ScheduleAfterChildren(() => GetContainingFocusManager()!.ChangeFocus(ArtistTextBox));

            ArtistTextBox.Current.BindValueChanged(artist => transferRomanised(artist, RomanisedArtistTextBox));
            TitleTextBox.Current.BindValueChanged(title => transferRomanised(title, RomanisedTitleTextBox));

            foreach (var item in Children.OfType<FormTextBox>())
            {
                // Apply immediately on any change to ensure that if the user hits Ctrl+S after making a change (without committing)
                // it will still apply to the beatmap.
                item.Current.BindValueChanged(_ => applyMetadata());
                item.OnCommit += (_, _) => CommitPendingText();
            }

            // The loop above only reaches FormTextBoxes, so the dropdown needs its own hookup. It
            // has no "commit" concept (picking an item IS the commit), so it saves state straight
            // away rather than waiting for a return key.
            languageDropdown.SelectedValues.BindValueChanged(_ =>
            {
                if (reloading)
                    return;

                applyMetadata();
                CommitPendingText();
            });

            updateReadOnlyState();

            reviewsRead = reviewSession?.FetchState.GetBoundCopy();
            reviewsRead?.BindValueChanged(_ => updateReadOnlyState());
        }

        /// <summary>
        /// Makes what was typed an undo state, which leaves the box focused. Without one, undoing a later edit goes back to
        /// before the text was typed, even when it has been saved to the file since.
        /// </summary>
        public void CommitPendingText()
        {
            if (!dirty)
                return;

            dirty = false;
            Beatmap.SaveState();
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // Native-format undo restores metadata in place. Follow its language without
            // committing another metadata edit or adding an undo state.
            if (shownLanguageIDs != Beatmap.Metadata.LanguageIDs)
            {
                reloading = true;
                showLanguages();
                reloading = false;
            }

            // The texts follow it too, the box being typed in included: the map no longer has what it shows, and the next
            // change to any box writes all of them back.
            if (shownTexts != currentTexts())
                reloadMetadata();
        }

        /// <summary>The romanised box follows the original until the mapper types a romanisation of their own into it.</summary>
        private void transferRomanised(ValueChangedEvent<string> original, FormTextBox target)
        {
            if (MetadataUtils.IsRomanised(original.NewValue) || string.IsNullOrEmpty(target.Current.Value) || target.Current.Value == romanised(original.OldValue))
                target.Current.Value = romanised(original.NewValue);

            updateReadOnlyState();
        }

        private void updateReadOnlyState()
        {
            // all but the difficulty's name belongs to the whole set, which only the map's owner changes.
            bool given = reviewSession?.IsGivenDifficulty(Beatmap.BeatmapInfo.OnlineID) == true;

            foreach (var box in new[] { ArtistTextBox, TitleTextBox, creatorTextBox, sourceTextBox, tagsTextBox })
                box.ReadOnly = given;

            RomanisedArtistTextBox.ReadOnly = given || MetadataUtils.IsRomanised(ArtistTextBox.Current.Value);
            RomanisedTitleTextBox.ReadOnly = given || MetadataUtils.IsRomanised(TitleTextBox.Current.Value);
            languageDropdown.Current.Disabled = given;
            syncButton.Enabled.Value = !given && working.Value.BeatmapSetInfo.Beatmaps.Count > 1;
        }

        private void reloadMetadata()
        {
            reloading = true;

            var metadata = Beatmap.Metadata;

            RomanisedArtistTextBox.ReadOnly = false;
            RomanisedTitleTextBox.ReadOnly = false;

            ArtistTextBox.Current.Value = !string.IsNullOrEmpty(metadata.ArtistUnicode) ? metadata.ArtistUnicode : metadata.Artist;
            RomanisedArtistTextBox.Current.Value = romanised(!string.IsNullOrEmpty(metadata.Artist) ? metadata.Artist : metadata.ArtistUnicode);
            TitleTextBox.Current.Value = !string.IsNullOrEmpty(metadata.TitleUnicode) ? metadata.TitleUnicode : metadata.Title;
            RomanisedTitleTextBox.Current.Value = romanised(!string.IsNullOrEmpty(metadata.Title) ? metadata.Title : metadata.TitleUnicode);
            creatorTextBox.Current.Value = metadata.Author.Username;
            difficultyTextBox.Current.Value = Beatmap.BeatmapInfo.DifficultyName;
            sourceTextBox.Current.Value = metadata.Source;
            tagsTextBox.Current.Value = metadata.Tags;
            shownTexts = currentTexts();
            showLanguages();

            updateReadOnlyState();

            reloading = false;
        }

        private void showLanguages()
        {
            shownLanguageIDs = Beatmap.Metadata.LanguageIDs;
            languageDropdown.SelectedValues.Value = Beatmap.Metadata.Languages;
        }

        private void applyMetadata()
        {
            if (reloading)
                return;

            Beatmap.Metadata.Artist = romanisedName(RomanisedArtistTextBox, ArtistTextBox, Beatmap.Metadata.Artist, Beatmap.Metadata.ArtistUnicode);
            Beatmap.Metadata.ArtistUnicode = ArtistTextBox.Current.Value;
            Beatmap.Metadata.Title = romanisedName(RomanisedTitleTextBox, TitleTextBox, Beatmap.Metadata.Title, Beatmap.Metadata.TitleUnicode);
            Beatmap.Metadata.TitleUnicode = TitleTextBox.Current.Value;
            Beatmap.Metadata.Author.Username = creatorTextBox.Current.Value;
            Beatmap.BeatmapInfo.DifficultyName = difficultyTextBox.Current.Value;
            Beatmap.Metadata.Source = sourceTextBox.Current.Value;
            Beatmap.Metadata.Tags = tagsTextBox.Current.Value;
            Beatmap.Metadata.Languages = languageDropdown.SelectedValues.Value;
            shownLanguageIDs = Beatmap.Metadata.LanguageIDs;
            shownTexts = currentTexts();

            dirty = true;
        }

        private MetadataTexts currentTexts() => new MetadataTexts(Beatmap.Metadata.ArtistUnicode, Beatmap.Metadata.Artist, Beatmap.Metadata.TitleUnicode, Beatmap.Metadata.Title,
            Beatmap.Metadata.Author.Username, Beatmap.BeatmapInfo.DifficultyName, Beatmap.Metadata.Source, Beatmap.Metadata.Tags);

        private readonly record struct MetadataTexts(string ArtistUnicode, string Artist, string TitleUnicode, string Title, string Creator, string DifficultyName, string Source, string Tags);

        /// <summary>
        /// What a romanised box shows for <paramref name="name"/>. The box takes ASCII only and would drop the other letters, so a name
        /// that has no romanised spelling leaves it empty.
        /// </summary>
        private static string romanised(string name)
        {
            string text = MetadataUtils.Romanise(name);
            return MetadataUtils.IsRomanised(text) ? text : string.Empty;
        }

        /// <summary>
        /// The romanised name to store. An import can store one that is not romanised: while both boxes are left alone it stays as it is,
        /// the same in every difficulty, and an empty box means the original name.
        /// </summary>
        private static string romanisedName(FormTextBox box, FormTextBox original, string stored, string storedOriginal)
        {
            if (string.IsNullOrWhiteSpace(box.Current.Value))
                return original.Current.Value;

            bool untouched = box.Current.Value == romanised(stored) && original.Current.Value == (string.IsNullOrEmpty(storedOriginal) ? stored : storedOriginal);
            return untouched ? stored : box.Current.Value;
        }

        private partial class FormRomanisedTextBox : FormTextBox
        {
            internal override InnerTextBox CreateTextBox() => new RomanisedTextBox();

            private partial class RomanisedTextBox : InnerTextBox
            {
                public RomanisedTextBox()
                {
                    InputProperties = new TextInputProperties(TextInputType.Text, false);
                }

                protected override bool CanAddCharacter(char character)
                    => MetadataUtils.IsRomanised(character);
            }
        }
    }
}
