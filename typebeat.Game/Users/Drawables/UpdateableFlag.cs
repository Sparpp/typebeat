// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Configuration;

namespace typebeat.Game.Users.Drawables
{
    public partial class UpdateableFlag : ModelBackedDrawable<CountryCode>
    {
        private CountryCode countryCode;

        public CountryCode CountryCode
        {
            get => countryCode;
            set
            {
                countryCode = value;
                updateModel();
            }
        }

        private bool hideWhenUnknown;

        /// <summary>
        /// Whether to show nothing for a player without a country, or while flags are hidden, instead of the '?' tile.
        /// </summary>
        public bool HideWhenUnknown
        {
            get => hideWhenUnknown;
            set
            {
                hideWhenUnknown = value;
                updateModel();
            }
        }

        private readonly Bindable<bool> hideFlags = new BindableBool();

        public UpdateableFlag(CountryCode countryCode = CountryCode.Unknown)
        {
            CountryCode = countryCode;
            hideFlags.BindValueChanged(_ => updateModel());
        }

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            config.BindWith(OsuSetting.HideCountryFlags, hideFlags);
        }

        protected override Drawable CreateDrawable(CountryCode countryCode)
        {
            return new DrawableFlag(countryCode)
            {
                RelativeSizeAxes = Axes.Both
            };
        }

        private void updateModel()
        {
            Model = hideFlags.Value ? CountryCode.Unknown : countryCode;

            if (hideWhenUnknown)
                Alpha = Model == CountryCode.Unknown ? 0 : 1;
        }
    }
}
