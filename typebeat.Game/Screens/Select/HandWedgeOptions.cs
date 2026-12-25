// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The old options button, as a wedge (see <see cref="HandWedge"/>): opens a list of what can be done with the selected map and
    /// its mapset, as the button did.
    /// </summary>
    public partial class HandWedgeOptions : HandWedge, IHasPopover
    {
        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> workingBeatmap { get; set; } = null!;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        [Resolved]
        private ManageCollectionsDialog? collectionsDialog { get; set; }

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private Live<BeatmapInfo>? beatmap;

        public HandWedgeOptions()
            : base(HandWedgeEntry.Right)
        {
            Hotkey = GlobalAction.ToggleBeatmapOptions;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            Text = SongSelectStrings.Options;
            Icon = FontAwesome.Solid.Cog;
            AccentColour = colours.Purple1;

            Action = () =>
            {
                if (this.FindClosestParent<PopoverContainer>()?.CurrentTarget == this)
                    this.HidePopover();
                else if (beatmap != null)
                    this.ShowPopover();
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            workingBeatmap.BindValueChanged(_ => beatmapChanged(), true);
        }

        protected override void Update()
        {
            base.Update();

            if (!Shown && this.FindClosestParent<PopoverContainer>()?.CurrentTarget == this)
                this.HidePopover();
        }

        private void beatmapChanged()
        {
            this.HidePopover();

            beatmap = workingBeatmap.IsDefault
                ? null
                : realm.Run(r => r.Find<BeatmapInfo>(workingBeatmap.Value.BeatmapInfo.ID)?.ToLive(realm));
        }

        public osu.Framework.Graphics.UserInterface.Popover GetPopover() => new OptionsPopover(beatmap!.Value.Detach())
        {
            ColourProvider = colourProvider,
            SongSelect = songSelect,
            ManageCollections = () => collectionsDialog?.Show(),
        };

        /// <summary>
        /// The options button's list, as it was.
        /// </summary>
        public partial class OptionsPopover : OsuPopover
        {
            private const float width = 265;

            private OsuScrollContainer scroll = null!;
            private FillFlowContainer buttonFlow = null!;

            private readonly BeatmapInfo beatmap;

            public ISongSelect? SongSelect { get; init; }
            public Action? ManageCollections { get; init; }
            public required OverlayColourProvider ColourProvider { get; init; }

            public OptionsPopover(BeatmapInfo beatmap)
            {
                this.beatmap = beatmap;
            }

            [BackgroundDependencyLoader]
            private void load(OsuColour colours)
            {
                Content.Padding = new MarginPadding(5);

                Child = scroll = new OsuScrollContainer
                {
                    Width = width,
                    Child = buttonFlow = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(3),
                    },
                };

                addHeader(CommonStrings.General);
                addButton(CollectionsStrings.ManageCollections, FontAwesome.Solid.Book, ManageCollections);

                Debug.Assert(beatmap.BeatmapSet != null);
                addHeader(SongSelectStrings.ForAllDifficulties, beatmap.BeatmapSet.ToString());
                addButton(CommonStrings.DeleteWithConfirmation, FontAwesome.Solid.Trash, () => SongSelect?.Delete(beatmap.BeatmapSet), colours.Red1);

                addHeader(SongSelectStrings.ForSelectedDifficulty, beatmap.DifficultyName);

                if (SongSelect == null) return;

                foreach (OsuMenuItem item in SongSelect.GetForwardActions(beatmap))
                {
                    // Menus with items of their own cannot be shown here.
                    if (item.Items.Any())
                        continue;

                    if (item is OsuMenuItemSpacer)
                    {
                        buttonFlow.Add(new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 10,
                        });
                        continue;
                    }

                    addButton(item.Text.Value, item.Icon, item.Action.Value, item.Type == MenuItemType.Destructive ? colours.Red1 : null);
                }
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                ScheduleAfterChildren(() => GetContainingFocusManager()!.ChangeFocus(this));
            }

            protected override void Update()
            {
                base.Update();

                // All of the list where the screen has the height for it, which it does not with a larger interface.
                scroll.Height = Math.Min(buttonFlow.DrawHeight, Parent!.ChildSize.Y - Body.Margin.TotalVertical - Content.Padding.TotalVertical);
            }

            private void addHeader(LocalisableString text, string? context = null)
            {
                var textFlow = new OsuTextFlowContainer
                {
                    AutoSizeAxes = Axes.Y,
                    RelativeSizeAxes = Axes.X,
                    Padding = new MarginPadding(10),
                };

                textFlow.AddText(text, t => t.Font = OsuFont.Default.With(weight: FontWeight.SemiBold));

                if (context != null)
                {
                    textFlow.NewLine();
                    textFlow.AddText(context, t =>
                    {
                        t.Colour = ColourProvider.Content2;
                        t.Font = t.Font.With(size: 13);
                    });
                }

                buttonFlow.Add(textFlow);
            }

            private void addButton(LocalisableString text, IconUsage? icon, Action? action, Color4? colour = null)
            {
                buttonFlow.Add(new OptionButton
                {
                    Text = text,
                    Icon = icon ?? new IconUsage(),
                    BackgroundColour = ColourProvider.Background3,
                    TextColour = colour,
                    Action = () =>
                    {
                        Scheduler.AddDelayed(Hide, 50);
                        action?.Invoke();
                    },
                });
            }

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                // Control with a number is left to the other hotkeys that use it.
                if (e.ControlPressed) return false;

                if (!e.Repeat && e.Key >= Key.Number1 && e.Key <= Key.Number9)
                {
                    OptionButton? found = buttonFlow.Children.OfType<OptionButton>().ElementAtOrDefault(e.Key - Key.Number1);

                    if (found != null)
                    {
                        found.TriggerClick();
                        return true;
                    }
                }

                return base.OnKeyDown(e);
            }

            private partial class OptionButton : OsuButton
            {
                public IconUsage Icon { get; init; }
                public Color4? TextColour { get; init; }

                public OptionButton()
                {
                    Size = new Vector2(width, 50);
                }

                [BackgroundDependencyLoader]
                private void load()
                {
                    SpriteText.Colour = TextColour ?? Color4.White;
                    Content.CornerRadius = 10;

                    Add(new SpriteIcon
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Size = new Vector2(17),
                        X = 15,
                        Icon = Icon,
                        Colour = TextColour ?? Color4.White,
                    });
                }

                protected override SpriteText CreateText() => new OsuSpriteText
                {
                    Depth = -1,
                    Origin = Anchor.CentreLeft,
                    Anchor = Anchor.CentreLeft,
                    X = 40
                };
            }
        }
    }
}
