// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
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
    /// With the list grouped, in song select's ring of cards (see <see cref="HandCardGroup"/>): the name of the group in the
    /// middle of it, centred above the cards, with how many songs it holds and a short underline of the group's colour. A click on it opens
    /// or closes that group, as a click on its divider does (see <see cref="Clicked"/>).
    /// </summary>
    public partial class HandGroupLabel : CompositeDrawable
    {
        private readonly FillFlowContainer flow;

        /// <summary>
        /// A soft shadow in the shape of the text, under it, so it can be read on a light background too.
        /// </summary>
        private readonly BufferedContainer shadow;

        private readonly OsuSpriteText shadowTitle;
        private readonly OsuSpriteText shadowCount;

        private const float shadow_blur = 6;
        private const float shadow_padding = 24;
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

            AddInternal(shadow = new BufferedContainer(cachedFrameBuffer: true)
            {
                Origin = Anchor.TopCentre,
                AutoSizeAxes = Axes.Both,
                BlurSigma = new Vector2(shadow_blur),
                Alpha = 0,
                // Laid over itself, as it gets faint where it is blurred.
                EffectColour = Color4.White.Opacity(2.2f),
                Child = new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(8, 0),
                    Margin = new MarginPadding(shadow_padding),
                    Colour = Color4.Black,
                    Children = new Drawable[]
                    {
                        shadowTitle = createTitle(),
                        shadowCount = createCount(),
                    },
                },
            });

            AddInternal(flow = new FillFlowContainer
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
                            title = createTitle(),
                            count = createCount(),
                        },
                    },
                    underlineContainer = new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Size = new Vector2(underline_width, 3),
                        Masking = true,
                        CornerRadius = 1.5f,
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Shadow,
                            Colour = Color4.Black.Opacity(0.55f),
                            Radius = 6,
                            Offset = new Vector2(0, 1),
                        },
                        Child = underline = new Box { RelativeSizeAxes = Axes.Both },
                    },
                },
            });

            title.Colour = count.Colour = Color4Extensions.FromHex(@"eef0f6");
            count.Alpha = 0.92f;
        }

        private static OsuSpriteText createTitle() => new OsuSpriteText
        {
            Anchor = Anchor.BottomLeft,
            Origin = Anchor.BottomLeft,
            Font = OsuFont.TorusAlternate.With(size: 20, weight: FontWeight.Bold),
        };

        private static OsuSpriteText createCount() => new OsuSpriteText
        {
            Anchor = Anchor.BottomLeft,
            Origin = Anchor.BottomLeft,
            Margin = new MarginPadding { Bottom = 2 },
            Font = OsuFont.GetFont(size: 12, weight: FontWeight.SemiBold),
        };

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

        public static LocalisableString CountText(int songs) => songs == 1 ? new LocalisableString("1 song") : new LocalisableString($"{songs:N0} songs");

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

            title.Text = shadowTitle.Text = group.Title;
            count.Text = shadowCount.Text = CountText(songs);
            shadow.ForceRedraw();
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

            // A little below the text it is the shadow of.
            shadow.Position = flow.Position + new Vector2(0, 2 - flow.DrawHeight - shadow_padding);
            shadow.Alpha = flow.Alpha;
        }
    }
}
