// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using typebeat.Game.Audio;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Skinning
{
    /// <summary>
    /// A container which overrides existing skin options with beatmap-local values.
    /// </summary>
    public partial class BeatmapSkinProvidingContainer : SkinProvidingContainer
    {
        public BindableWithCurrent<bool> BeatmapSkins = new BindableWithCurrent<bool>(true);
        public BindableWithCurrent<bool> BeatmapColours = new BindableWithCurrent<bool>(true);
        public BindableWithCurrent<bool> BeatmapHitsounds = new BindableWithCurrent<bool>(true);

        protected override bool AllowConfigurationLookup => BeatmapSkins.Value;

        protected override bool AllowColourLookup => BeatmapColours.Value;

        protected override bool AllowDrawableLookup(ISkinComponentLookup lookup) => BeatmapSkins.Value;

        protected override bool AllowTextureLookup(string componentName) => BeatmapSkins.Value;

        protected override bool AllowSampleLookup(ISampleInfo sampleInfo) => sampleInfo is StoryboardSampleInfo || BeatmapHitsounds.Value;

        public BeatmapSkinProvidingContainer(ISkin skin)
            : base(skin)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            BeatmapSkins.BindValueChanged(_ => TriggerSourceChanged());
            BeatmapColours.BindValueChanged(_ => TriggerSourceChanged());
            BeatmapHitsounds.BindValueChanged(_ => TriggerSourceChanged());
        }
    }
}
