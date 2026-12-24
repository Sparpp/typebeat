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

        private bool reloading;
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

            ArtistTextBox.Current.BindValueChanged(artist => transferIfRomanised(artist.NewValue, RomanisedArtistTextBox));
            TitleTextBox.Current.BindValueChanged(title => transferIfRomanised(title.NewValue, RomanisedTitleTextBox));

            foreach (var item in Children.OfType<FormTextBox>())
            {
                // Apply immediately on any change to ensure that if the user hits Ctrl+S after making a change (without committing)
                // it will still apply to the beatmap.
                item.Current.BindValueChanged(_ => applyMetadata());
                item.OnCommit += (_, newText) =>
                {
                    if (newText && dirty)
                        Beatmap.SaveState();
                };
            }

            // The loop above only reaches FormTextBoxes, so the dropdown needs its own hookup. It
            // has no "commit" concept (picking an item IS the commit), so it saves state straight
            // away rather than waiting for a return key.
            languageDropdown.SelectedValues.BindValueChanged(_ =>
            {
                if (reloading)
                    return;

                applyMetadata();
                Beatmap.SaveState();
            });

            if (editor != null)
                editor.Saved += () => dirty = false;

            updateReadOnlyState();

            reviewsRead = reviewSession?.FetchState.GetBoundCopy();
            reviewsRead?.BindValueChanged(_ => updateReadOnlyState());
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
        }

        private void transferIfRomanised(string value, FormTextBox target)
        {
            if (MetadataUtils.IsRomanised(value))
                target.Current.Value = value;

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
            RomanisedArtistTextBox.Current.Value = !string.IsNullOrEmpty(metadata.Artist) ? metadata.Artist : MetadataUtils.StripNonRomanisedCharacters(metadata.ArtistUnicode);
            TitleTextBox.Current.Value = !string.IsNullOrEmpty(metadata.TitleUnicode) ? metadata.TitleUnicode : metadata.Title;
            RomanisedTitleTextBox.Current.Value = !string.IsNullOrEmpty(metadata.Title) ? metadata.Title : MetadataUtils.StripNonRomanisedCharacters(metadata.TitleUnicode);
            creatorTextBox.Current.Value = metadata.Author.Username;
            difficultyTextBox.Current.Value = Beatmap.BeatmapInfo.DifficultyName;
            sourceTextBox.Current.Value = metadata.Source;
            tagsTextBox.Current.Value = metadata.Tags;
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

            Beatmap.Metadata.ArtistUnicode = ArtistTextBox.Current.Value;
            Beatmap.Metadata.Artist = RomanisedArtistTextBox.Current.Value;
            Beatmap.Metadata.TitleUnicode = TitleTextBox.Current.Value;
            Beatmap.Metadata.Title = RomanisedTitleTextBox.Current.Value;
            Beatmap.Metadata.Author.Username = creatorTextBox.Current.Value;
            Beatmap.BeatmapInfo.DifficultyName = difficultyTextBox.Current.Value;
            Beatmap.Metadata.Source = sourceTextBox.Current.Value;
            Beatmap.Metadata.Tags = tagsTextBox.Current.Value;
            Beatmap.Metadata.Languages = languageDropdown.SelectedValues.Value;
            shownLanguageIDs = Beatmap.Metadata.LanguageIDs;

            dirty = true;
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
