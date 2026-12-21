// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Experimental, with song select's ring of cards and its groups as packs (see <see cref="HandCardGroup"/>): the name of the group
    /// you are in, centred above the cards, with how many songs it holds and a short underline of the group's colour. A click on it
    /// opens or closes that group's pack, as a click on the pack does (see <see cref="Clicked"/>).
    /// </summary>
    public partial class HandGroupLabel : CompositeDrawable
    {
        private readonly FillFlowContainer flow;
        private readonly OsuSpriteText title;
        private readonly OsuSpriteText count;
        private readonly Box underline;
        private readonly Container underlineContainer;

        private const float underline_width = 36;

        private const float underline_hover_width = 56;

        /// <summary>
        /// How far past its text the label takes a click, so the gap between the name and its underline counts too.
        /// </summary>
        private const float click_leniency = 6;

        /// <summary>
        /// The label was clicked while naming this group.
        /// </summary>
        public Action<GroupDefinition>? Clicked { get; init; }

        private GroupDefinition? shown;
        private int shownCount = -1;

        /// <summary>
        /// The group named, if any.
        /// </summary>
        public GroupDefinition? ShownGroup => shown;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        public HandGroupLabel()
        {
            RelativeSizeAxes = Axes.Both;

            InternalChild = flow = new FillFlowContainer
            {
                Origin = Anchor.BottomCentre,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 5),
                Alpha = 0,
                Children = new Drawable[]
                {
                    new FillFlowContainer
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(8, 0),
                        Children = new Drawable[]
                        {
                            title = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                Font = OsuFont.TorusAlternate.With(size: 20, weight: FontWeight.Bold),
                                Colour = Color4Extensions.FromHex(@"eef0f6"),
                            },
                            count = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                Margin = new MarginPadding { Bottom = 2 },
                                Font = OsuFont.GetFont(size: 12, weight: FontWeight.SemiBold),
                                Colour = Color4Extensions.FromHex(@"eef0f6"),
                                Alpha = 0.6f,
                            },
                        },
                    },
                    underlineContainer = new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Size = new Vector2(underline_width, 3),
                        Masking = true,
                        CornerRadius = 1.5f,
                        Child = underline = new Box { RelativeSizeAxes = Axes.Both },
                    },
                },
            };
        }

        private float handScale = 1;

        /// <summary>
        /// The scale of the hand this sits above. The label itself is not drawn at it.
        /// </summary>
        public float HandScale
        {
            get => handScale;
            set
            {
                handScale = value;
                Scale = new Vector2(1 / value);
                Size = new Vector2(value);
            }
        }

        /// <summary>
        /// How much higher than the group tabs' place (see <see cref="HandGeometry.TabPosition"/>) the label stands.
        /// </summary>
        public float Raise { get; set; }

        /// <summary>
        /// Names <paramref name="group"/>, holding <paramref name="songs"/> songs, or nothing.
        /// </summary>
        public void Show(GroupDefinition? group, int songs)
        {
            if (EqualityComparer<GroupDefinition>.Default.Equals(shown, group) && songs == shownCount)
                return;

            bool changed = !EqualityComparer<GroupDefinition>.Default.Equals(shown, group);

            shown = group;
            shownCount = songs;

            if (group == null)
            {
                flow.FadeOut(150, Easing.OutQuint);
                return;
            }

            title.Text = group.Title;
            count.Text = songs == 1 ? new LocalisableString("1 song") : new LocalisableString($"{songs:N0} songs");
            underline.Colour = HandCardGroup.ColourFor(group, colours);

            if (changed)
                flow.FadeTo(0.4f).FadeIn(250, Easing.OutQuint);
        }

        /// <summary>
        /// Only the label itself takes input, and only while it names a group and can be seen.
        /// </summary>
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
        {
            if (shown == null || Alpha < 0.5f || flow.Alpha < 0.3f)
                return false;

            var local = flow.ToLocalSpace(screenSpacePos);

            return local.X >= -click_leniency && local.X <= flow.DrawWidth + click_leniency
                                              && local.Y >= -click_leniency && local.Y <= flow.DrawHeight + click_leniency;
        }

        protected override bool OnHover(HoverEvent e)
        {
            updateHover();
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e) => updateHover();

        // Taken so a press on the label does not start turning the hand behind it.
        protected override bool OnMouseDown(MouseDownEvent e) => e.Button == MouseButton.Left;

        protected override bool OnClick(ClickEvent e)
        {
            if (shown == null)
                return false;

            Clicked?.Invoke(shown);
            underlineContainer.FlashColour(Color4.White, 400, Easing.OutQuint);
            return true;
        }

        private void updateHover()
        {
            underlineContainer.ResizeWidthTo(IsHovered ? underline_hover_width : underline_width, 250, Easing.OutQuint);
            title.FadeColour(IsHovered ? Color4.White : Color4Extensions.FromHex(@"eef0f6"), 150, Easing.OutQuint);
        }

        protected override void Update()
        {
            base.Update();
            flow.Position = HandGeometry.TabPosition(0, DrawSize, HandScale) - new Vector2(0, Raise);
        }
    }
}
