// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Compare
{
    /// <summary>
    /// The strip across the top of the lyric area while two difficulties are compared: which two, each in its own colour, what
    /// is compared, and the way through the changes.
    /// </summary>
    public partial class CompareBar : CompositeDrawable
    {
        public const float HEIGHT = 36;

        private const float side_padding = 12;
        private const float name_spacing = 8;

        [Resolved]
        private LyricCompareState compare { get; set; } = null!;

        private TruncatingSpriteText openName = null!;
        private TruncatingSpriteText otherName = null!;
        private OsuSpriteText versus = null!;
        private FillFlowContainer controls = null!;
        private Drawable hideFreestyle = null!;
        private LyricSearchBar.BarButton previous = null!;
        private LyricSearchBar.BarButton next = null!;

        public CompareBar()
        {
            RelativeSizeAxes = Axes.X;
            Height = 0;
            Alpha = 0;
            Masking = true;

            // Kept present while hidden so it can notice a comparison starting; it then takes no room and no input.
            AlwaysPresent = true;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.PanelBackground,
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Y,
                    AutoSizeAxes = Axes.X,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(name_spacing, 0),
                    Padding = new MarginPadding { Left = side_padding },
                    Children = new Drawable[]
                    {
                        openName = name(TypeBeatStyle.ComparedOpen),
                        versus = new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Font = TypeBeatStyle.Mono(13),
                            Colour = TypeBeatStyle.UntypedChar,
                            Text = "vs",
                        },
                        otherName = name(TypeBeatStyle.ComparedOther),
                    },
                },
                controls = new FillFlowContainer
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    AutoSizeAxes = Axes.X,
                    Height = LyricSearchBar.ICON_SIZE,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(18, 0),
                    Padding = new MarginPadding { Right = side_padding - 4 },
                    Children = new[]
                    {
                        hideFreestyle = new LabelledSwitch("Hide freestyle", compare.HideFreestyle),
                        new LabelledSwitch("Backing vocals", compare.BackingVocals),
                        new FillFlowContainer
                        {
                            RelativeSizeAxes = Axes.Y,
                            AutoSizeAxes = Axes.X,
                            Direction = FillDirection.Horizontal,
                            Children = new Drawable[]
                            {
                                previous = new LyricSearchBar.BarButton("Previous change")
                                {
                                    Icon = FontAwesome.Solid.ChevronLeft,
                                    Action = () => compare.Step(-1),
                                },
                                next = new LyricSearchBar.BarButton("Next change")
                                {
                                    Icon = FontAwesome.Solid.ChevronRight,
                                    Action = () => compare.Step(1),
                                },
                                new LyricSearchBar.BarButton("Close")
                                {
                                    Icon = FontAwesome.Solid.Times,
                                    Action = compare.Close,
                                },
                            },
                        },
                    },
                },
            };

            static TruncatingSpriteText name(Colour4 colour) => new TruncatingSpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Font = TypeBeatStyle.Mono(13),
                Colour = colour,
            };
        }

        protected override void Update()
        {
            base.Update();

            bool shown = compare.Current != null && compare.Other != null;

            Alpha = shown ? 1 : 0;
            Height = shown ? HEIGHT : 0;

            if (!shown)
                return;

            openName.Text = EditorComparison.NameOf(compare.Open);
            otherName.Text = EditorComparison.NameOf(compare.Other!);
            openName.MaxWidth = otherName.MaxWidth = Math.Max(1, (DrawWidth - side_padding * 2 - controls.DrawWidth - versus.DrawWidth - name_spacing * 2) / 2);

            previous.Enabled.Value = next.Enabled.Value = compare.Stops.Count > 0;

            // No backing vocal is ever swapped for freestyle characters.
            hideFreestyle.Alpha = compare.BackingVocals.Value ? 0 : 1;
        }

        /// <summary>A switch with its name in front of it, which flips it too.</summary>
        private partial class LabelledSwitch : ClickableContainer
        {
            public LabelledSwitch(string label, BindableBool current)
            {
                SwitchButton button;

                RelativeSizeAxes = Axes.Y;
                AutoSizeAxes = Axes.X;

                Child = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Y,
                    AutoSizeAxes = Axes.X,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(8, 0),
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Font = OsuFont.Default.With(size: 14),
                            Text = label,
                        },
                        button = new SwitchButton
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Current = current,
                        },
                    },
                };

                Action = () => button.TriggerClick();
            }
        }
    }
}
