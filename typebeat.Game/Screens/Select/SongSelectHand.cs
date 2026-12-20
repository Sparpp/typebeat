// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation.SkinComponents;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Skinning;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// What a skin can change about song select's hand of cards, which is its size. Draws nothing: it lies over the cards in the middle
    /// of the hand for the skin editor to select and scale, and song select sizes the hand to match.
    /// </summary>
    /// <remarks>
    /// Song select adds one itself where the skin has none, so it is always there to select. Not public, which keeps it off the skin
    /// editor's list of components to add: a second one would do nothing.
    /// </remarks>
    internal partial class SongSelectHand : CompositeDrawable, ISerialisableDrawable
    {
        public bool UsesFixedAnchor { get; set; }

        [SettingSource(typeof(SkinnableComponentStrings), nameof(SkinnableComponentStrings.Size), SettingControlType = typeof(SettingsPercentageSlider<float>))]
        public BindableFloat HandSize { get; } = new BindableFloat(HandGeometry.DEFAULT_SCALE)
        {
            MinValue = HandGeometry.MIN_SCALE,
            MaxValue = HandGeometry.MAX_SCALE,
            Precision = 0.01f,
        };

        public SongSelectHand()
        {
            // Sizing itself leaves the skin editor only the corners to scale it by, which keep its proportions.
            AutoSizeAxes = Axes.Both;
            InternalChild = new Container { Size = new Vector2(HandGeometry.SLOT_LENGTH * 4 + HandGeometry.CARD_WIDTH, HandGeometry.TOP_FROM_BOTTOM) };

            HandSize.BindValueChanged(size => Scale = new Vector2(size.NewValue), true);
            keepInPlace();
        }

        protected override void Update()
        {
            base.Update();

            // Scaled in the skin editor. The size may not go that far, or not that exactly.
            if (Scale != new Vector2(HandSize.Value))
            {
                HandSize.Value = Math.Abs(Scale.X);
                Scale = new Vector2(HandSize.Value);
            }

            keepInPlace();
        }

        /// <summary>
        /// The hand can be neither moved nor turned.
        /// </summary>
        private void keepInPlace()
        {
            UsesFixedAnchor = true;
            Anchor = Anchor.BottomCentre;
            Origin = Anchor.BottomCentre;
            Position = Vector2.Zero;
            Rotation = 0;
        }
    }
}
