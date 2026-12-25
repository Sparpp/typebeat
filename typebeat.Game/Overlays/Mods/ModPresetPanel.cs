// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets.Mods;
using osuTK;

namespace typebeat.Game.Overlays.Mods
{
    public partial class ModPresetPanel : ModSelectPanel, IHasCustomTooltip<ModPreset>, IHasContextMenu, IHasPopover
    {
        public readonly Live<ModPreset> Preset;

        public int? Index { get; init; }

        public override BindableBool Active { get; } = new BindableBool();

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Resolved]
        private Bindable<IReadOnlyList<Mod>> selectedMods { get; set; } = null!;

        private ModSettingChangeTracker? settingChangeTracker;

        private OsuSpriteText? shortcutKeyText;

        /// <summary>
        /// The preset's mods without those that left the game since it was saved, which are system mods or an <see cref="UnknownMod"/> now:
        /// a play with one is not submitted, and the mod screen has no button that turns it off.
        /// </summary>
        private IEnumerable<Mod> presetMods => Preset.Value.Mods.Where(mod => mod.Type != ModType.System);

        public ModPresetPanel(Live<ModPreset> preset)
        {
            Preset = preset;
            Title = preset.Value.Name;
            Description = preset.Value.Description;
        }

        protected override float IdleSwitchWidth => 24;
        protected override float ExpandedSwitchWidth => 40;

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            AccentColour = colours.Orange1;

            if (Index != null)
            {
                SwitchContainer.Child = shortcutKeyText = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Shear = StraightEdges ? Vector2.Zero : -OsuGame.SHEAR,
                    Text = Index.Value.ToString(),
                    Font = OsuFont.Style.Heading2,
                    Alpha = 0,
                    Margin = new MarginPadding(10),
                };
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            selectedMods.BindValueChanged(_ => selectedModsChanged(), true);

            Active.BindValueChanged(active =>
            {
                shortcutKeyText?.FadeTo(active.NewValue ? 1 : 0.4f, TRANSITION_DURATION, Easing.OutQuint);
            }, true);
        }

        public void Toggle()
        {
            if (!Active.Value)
                Select();
            else
                Deselect();
        }

        protected override void Select()
        {
            // this implicitly presumes that if a system mod declares incompatibility with a non-system mod,
            // the non-system mod should take precedence.
            // if this assumption is ever broken, this should be reconsidered.
            var selectedSystemMods = selectedMods.Value.Where(mod => mod.Type == ModType.System &&
                                                                     !mod.IncompatibleMods.Any(t => presetMods.Any(t.IsInstanceOfType)));

            // will also have the side effect of activating the preset (see `updateActiveState()`).
            selectedMods.Value = presetMods.Concat(selectedSystemMods).ToArray();
        }

        protected override void Deselect()
        {
            selectedMods.Value = selectedMods.Value.Except(presetMods).ToArray();
        }

        private void selectedModsChanged()
        {
            settingChangeTracker?.Dispose();
            settingChangeTracker = new ModSettingChangeTracker(selectedMods.Value);
            settingChangeTracker.SettingChanged = _ => updateActiveState();
            updateActiveState();
        }

        private void updateActiveState()
        {
            var mods = new HashSet<Mod>(presetMods);
            Active.Value = mods.Count > 0 && mods.SetEquals(selectedMods.Value.Where(mod => mod.Type != ModType.System));
        }

        #region Filtering support

        public override IEnumerable<LocalisableString> FilterTerms => getFilterTerms();

        private IEnumerable<LocalisableString> getFilterTerms()
        {
            var preset = Preset.Value;

            yield return preset.Name;
            yield return preset.Description;

            foreach (Mod mod in preset.Mods)
            {
                yield return mod.Name;
                yield return mod.Acronym;
                yield return mod.Description;
            }
        }

        #endregion

        #region IHasCustomTooltip

        public ModPreset TooltipContent => Preset.Value;
        public ITooltip<ModPreset> GetCustomTooltip() => new ModPresetTooltip(ColourProvider);

        #endregion

        #region IHasContextMenu

        public MenuItem[] ContextMenuItems => new MenuItem[]
        {
            new OsuMenuItem(CommonStrings.ButtonsEdit, MenuItemType.Highlighted, this.ShowPopover),
            new OsuMenuItem(CommonStrings.ButtonsDelete, MenuItemType.Destructive, () => dialogOverlay?.Push(new DeleteModPresetDialog(Preset))),
        };

        #endregion

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            settingChangeTracker?.Dispose();
        }

        public Popover GetPopover() => new EditPresetPopover(Preset);
    }
}
