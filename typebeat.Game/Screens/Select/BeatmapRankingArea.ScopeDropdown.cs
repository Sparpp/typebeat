// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Play.Leaderboards;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapRankingArea
    {
        /// <summary>
        /// Switches between the leaderboard's scopes: the current one as a word in a line of text, which opens the list when clicked.
        /// </summary>
        public partial class ScopeDropdown : OsuDropdown<BeatmapLeaderboardScope>
        {
            /// <summary>
            /// The space above and below the word, which takes clicks too.
            /// </summary>
            public const float TEXT_MARGIN = 3;

            /// <summary>
            /// Where the word is on the screen. The dropdown itself is as wide as its list.
            /// </summary>
            public Quad WordQuad => Header.ScreenSpaceDrawQuad;

            protected override LocalisableString GenerateItemText(BeatmapLeaderboardScope item) => item.GetLocalisableDescription();

            protected override DropdownHeader CreateHeader() => new TextHeader();

            public partial class TextHeader : DropdownHeader
            {
                private readonly OsuSpriteText text;

                private LocalisableString label;

                protected override LocalisableString Label
                {
                    get => label;
                    set
                    {
                        label = value;
                        text.Text = LocalisableString.Format("{0}...", value);
                    }
                }

                [Resolved]
                private OverlayColourProvider colourProvider { get; set; } = null!;

                [Resolved]
                private OsuColour colours { get; set; } = null!;

                public TextHeader()
                {
                    // As large as the word, and not as wide as the list, so only the word takes clicks.
                    RelativeSizeAxes = Axes.None;
                    AutoSizeAxes = Axes.Both;
                    Foreground.RelativeSizeAxes = Axes.None;
                    Foreground.AutoSizeAxes = Axes.Both;

                    Background.Alpha = 0;

                    Foreground.Child = text = new OsuSpriteText
                    {
                        Margin = new MarginPadding { Vertical = TEXT_MARGIN },
                        Font = OsuFont.Style.Body.With(weight: FontWeight.SemiBold),
                    };

                    AddInternal(new HoverClickSounds());
                }

                protected override void LoadComplete()
                {
                    base.LoadComplete();
                    text.Colour = colourProvider.Light2;
                }

                protected override bool OnHover(HoverEvent e)
                {
                    text.FadeColour(colours.Yellow, 500, Easing.OutQuint);
                    return false;
                }

                protected override void OnHoverLost(HoverLostEvent e) => text.FadeColour(colourProvider.Light2, 500, Easing.OutQuint);

                protected override DropdownSearchBar CreateSearchBar() => new ScopeSearchBar();

                private partial class ScopeSearchBar : DropdownSearchBar
                {
                    protected override void PopIn() => this.FadeIn();

                    protected override void PopOut() => this.FadeOut();

                    protected override TextBox CreateTextBox() => new OsuTextBox { FontSize = OsuFont.Style.Body.Size };
                }
            }
        }
    }
}
