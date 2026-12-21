// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The random button as a wedge (see <see cref="HandWedge"/>). As the random button, a click picks
    /// a map at random, and a click with shift held or a right click goes back to the one before.
    /// </summary>
    public partial class HandWedgeRandom : HandWedge
    {
        public Action? NextRandom { get; init; }
        public Action? PreviousRandom { get; init; }

        private OsuSpriteText randomText = null!;
        private OsuSpriteText rewindText = null!;

        private bool rewind;

        public HandWedgeRandom()
            : base(HandWedgeEntry.Right)
        {
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            Icon = FontAwesome.Solid.Random;
            AccentColour = colours.Blue1;

            TextContainer.Add(new Container
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                AutoSizeAxes = Axes.Both,
                Children = new Drawable[]
                {
                    randomText = new OsuSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Font = OsuFont.TorusAlternate.With(size: 14),
                        AlwaysPresent = true,
                        Text = SongSelectStrings.Random,
                    },
                    rewindText = new OsuSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Font = OsuFont.TorusAlternate.With(size: 14),
                        AlwaysPresent = true,
                        Text = SongSelectStrings.Rewind,
                        Alpha = 0,
                    },
                },
            });

            Action = () =>
            {
                if (rewind)
                    PreviousRandom?.Invoke();
                else
                    NextRandom?.Invoke();
            };
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            updateText(e.ShiftPressed);
            return base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyUpEvent e)
        {
            updateText(e.ShiftPressed);
            base.OnKeyUp(e);
        }

        protected override bool OnClick(ClickEvent e)
        {
            try
            {
                // Or, for a click a right press triggers (see OnMouseUp).
                rewind |= e.ShiftPressed;
                return base.OnClick(e);
            }
            finally
            {
                rewind = false;
            }
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            if (e.Button == MouseButton.Right && IsHovered)
            {
                rewind = true;
                TriggerClick();
                return;
            }

            base.OnMouseUp(e);
        }

        public override bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (!Shown || (e.Action != GlobalAction.SelectNextRandom && e.Action != GlobalAction.SelectPreviousRandom))
                return false;

            if (!e.Repeat)
            {
                rewind = e.Action == GlobalAction.SelectPreviousRandom;
                TriggerClick();
                rewind = false;
            }

            return true;
        }

        private void updateText(bool shift)
        {
            randomText.Alpha = shift ? 0 : 1;
            rewindText.Alpha = shift ? 1 : 0;
        }
    }
}
