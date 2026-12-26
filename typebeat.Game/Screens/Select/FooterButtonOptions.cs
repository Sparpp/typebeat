// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Footer;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class FooterButtonOptions : ScreenFooterButton
    {
        /// <summary>
        /// What the list opens from: the button as it is seen, upright. The footer turns the button a quarter turn (see
        /// <see cref="ScreenFooterButtonRow"/>), and a popover takes the sides of its target in the target's own turn, so with the
        /// button itself as the target "right" would be the button's bottom end.
        /// </summary>
        private readonly UprightTarget popoverTarget;

        public FooterButtonOptions()
        {
            Add(popoverTarget = new UprightTarget(this)
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Rotation = -90,
            });
        }

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> workingBeatmap { get; set; } = null!;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private Live<BeatmapInfo>? beatmap;

        [BackgroundDependencyLoader]
        private void load(OsuColour colour)
        {
            Text = SongSelectStrings.Options;
            Icon = FontAwesome.Solid.Cog;
            AccentColour = colour.Purple1;
            Hotkey = GlobalAction.ToggleBeatmapOptions;

            Action = () =>
            {
                if (this.FindClosestParent<PopoverContainer>()?.CurrentTarget == popoverTarget)
                    this.HidePopover();
                else
                    popoverTarget.ShowPopover();
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            workingBeatmap.BindValueChanged(_ => beatmapChanged(), true);
        }

        private void beatmapChanged()
        {
            this.HidePopover();

            // null with no map selected, and right after an update that replaced its row.
            beatmap = realm.Run(r => r.Find<BeatmapInfo>(workingBeatmap.Value.BeatmapInfo.ID)?.ToLive(realm));
            Enabled.Value = beatmap != null;
        }

        protected override void Update()
        {
            base.Update();
            popoverTarget.Size = new Vector2(DrawHeight, DrawWidth);
            popoverTarget.Scale = ReadableScale;
        }

        // no list in the moment between an update removing the row and song select choosing another map.
        private osu.Framework.Graphics.UserInterface.Popover? createPopover() => beatmap!.Value is not { IsValid: true } row ? null : new Popover(this, row.Detach())
        {
            ColourProvider = colourProvider,
            SongSelect = songSelect,
            // Beside the column of buttons at the edge of the screen, not over it.
            AllowableAnchors = Mirrored
                ? new[] { Anchor.CentreLeft, Anchor.TopLeft, Anchor.BottomLeft }
                : new[] { Anchor.CentreRight, Anchor.TopRight, Anchor.BottomRight },
        };

        private partial class UprightTarget : Drawable, IHasPopover
        {
            private readonly FooterButtonOptions button;

            public UprightTarget(FooterButtonOptions button)
            {
                this.button = button;
            }

            public osu.Framework.Graphics.UserInterface.Popover? GetPopover() => button.createPopover();
        }
    }
}
