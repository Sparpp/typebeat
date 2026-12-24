// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Threading;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Submission
{
    /// <summary>
    /// The choice of the song a map is of: lists the songs the server offers for it, and typing in the search box asks the
    /// server for others. Hidden while there is nothing to choose from (<see cref="BeatmapSubmissionSettings.SongOffer"/>).
    /// </summary>
    public partial class SongDropdown : FormDropdown<APISong?>
    {
        /// <summary>
        /// How long typing has to pause before the server is asked, in milliseconds.
        /// </summary>
        public const double SEARCH_DELAY = 300;

        /// <summary>
        /// How long the mapper waits for the offered songs at most, in milliseconds.
        /// </summary>
        public double OfferTimeout { get; init; } = 10000;

        [Resolved]
        private BeatmapSubmissionSettings settings { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private readonly IBindable<SongOfferState> offer = new Bindable<SongOfferState>();

        private SongMenu menu = null!;

        /// <summary>What is typed in the search box.</summary>
        private string query = string.Empty;

        private ScheduledDelegate? searchDelay;

        /// <summary>The search for <see cref="query"/> while it is under way. The answer to any other one is ignored.</summary>
        private FindSongsRequest? searchRequest;

        /// <summary>Whether the list still shows the songs from before <see cref="query"/> was typed.</summary>
        private bool searching;

        public SongDropdown()
        {
            Caption = BeatmapSubmissionStrings.Song;
            AlwaysShowSearchBar = true;

            // Both run after the framework's own handlers, which would filter the list by what is typed.
            Header.SearchTerm.ValueChanged += term =>
            {
                Menu.SearchTerm = string.Empty;
                updateQuery(term.NewValue?.Trim() ?? string.Empty);
            };
            Menu.FilterCompleted += () =>
            {
                if (query.Length > 0 && !searching)
                    menu.PreselectFirstSong();
            };
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Current = settings.Song;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            offer.BindTo(settings.SongOffer);
            offer.BindValueChanged(state =>
            {
                Alpha = state.NewValue == SongOfferState.None ? 0 : 1;
                showOffer();
            }, true);

            if (offer.Value == SongOfferState.Waiting)
                Scheduler.AddDelayed(settings.AbandonSongOffer, OfferTimeout);
        }

        private void updateQuery(string newQuery)
        {
            if (newQuery == query)
                return;

            query = newQuery;
            stopSearching();

            // Scheduled as picking a song empties the search box, and the picked row has to outlive its own click.
            if (query.Length == 0)
                Scheduler.AddOnce(showOffer);
            else
            {
                searching = true;
                searchDelay = Scheduler.AddDelayed(search, SEARCH_DELAY);
            }
        }

        private void search()
        {
            var request = searchRequest = FindSongsRequest.ForSearch(settings.SongOfferRequest?.BeatmapSetID, query);

            request.Success += response =>
            {
                if (searchRequest != request)
                    return;

                stopSearching();
                showSongs(response.Songs);
            };
            request.Failure += _ =>
            {
                if (searchRequest == request)
                    stopSearching();
            };

            api.Queue(request);
        }

        private void stopSearching()
        {
            var request = searchRequest;

            searching = false;
            searchRequest = null;

            searchDelay?.Cancel();
            request?.Cancel();
        }

        /// <summary>
        /// Lists the offered songs, headed by the picked one when that came from a search.
        /// </summary>
        private void showOffer()
        {
            if (query.Length > 0)
                return;

            var picked = settings.Song.Value;

            showSongs(picked == null || settings.OfferedSongs.Contains(picked) ? settings.OfferedSongs : settings.OfferedSongs.Prepend(picked));
        }

        private void showSongs(IEnumerable<APISong>? songs)
        {
            // Not through Items, which picks the first song when none is picked. A search does not find the entry for a new song.
            ClearItems();

            foreach (var song in BeatmapSubmissionSettings.InOrder((songs ?? []).Concat(settings.OfferedSongs.Where(s => s.IsNew))))
                AddDropdownItem(song);

            if (MenuItems.FirstOrDefault(i => i.Value!.Equals(settings.Song.Value)) is not { } picked)
                return;

            SelectedItem = picked;
            Menu.SelectItem(picked);
        }

        protected override bool KeepsEmptyHeaderLine => true;

        protected override LocalisableString GenerateItemText(APISong? song)
        {
            if (song == null)
                return string.Empty;

            return song.IsNew ? BeatmapSubmissionStrings.NewSong : $"{song.Artist} - {song.Title}";
        }

        /// <summary>
        /// Enter picks nothing while the list is not the one for the typed search, and the framework's own handling cannot
        /// deal with a list that has no song picked.
        /// </summary>
        protected override bool CommitPreselectionInPlace()
        {
            if (searching)
                return true;

            if (Menu.PreselectedItem != null)
                return false;

            Menu.Close();
            return true;
        }

        protected override DropdownMenu CreateMenu() => menu = new SongMenu
        {
            MaxHeight = MaxHeight,
        };

        protected override void Dispose(bool isDisposing)
        {
            stopSearching();
            base.Dispose(isDisposing);
        }

        private partial class SongMenu : FormDropdownMenu
        {
            public void PreselectFirstSong()
            {
                if (VisibleMenuItems.FirstOrDefault()?.Item is DropdownMenuItem<APISong?> { Value.IsNew: false } first)
                    PreselectItem(first);
            }

            protected override DrawableDropdownMenuItem CreateDrawableDropdownMenuItem(MenuItem item) => new DrawableSongMenuItem(item)
            {
                BackgroundColourHover = HoverColour,
                BackgroundColourSelected = SelectionColour,
            };
        }

        /// <summary>
        /// A song, with how many maps of it the game has on the right.
        /// </summary>
        private partial class DrawableSongMenuItem : OsuDropdownMenu.DrawableOsuDropdownMenuItem
        {
            private SongContent content = null!;

            public DrawableSongMenuItem(MenuItem item)
                : base(item)
            {
                if (((DropdownMenuItem<APISong?>)item).Value is { Maps: > 0 } song)
                    content.Maps.Text = BeatmapSubmissionStrings.SongMapsCount(song.Maps);
            }

            protected override Drawable CreateContent() => content = new SongContent();

            private partial class SongContent : Content
            {
                public readonly OsuSpriteText Maps;

                public SongContent()
                {
                    AddInternal(Maps = new OsuSpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        Margin = new MarginPadding { Right = 5 },
                        Font = OsuFont.Style.Caption1,
                    });
                }

                protected override void Update()
                {
                    base.Update();

                    // A long name ends before the count rather than under it.
                    Label.Padding = new MarginPadding { Left = 15, Right = Maps.LayoutSize.X + 10 };
                }
            }
        }
    }
}
