// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Select;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// The player's own song select, to look at. All but its button for the mods is darkened, and that button is all there is to click.
    /// The mods it opens are to look at too.
    /// </summary>
    internal partial class TutorialSongSelect : CompositeDrawable
    {
        /// <summary>
        /// How long the button has to have stayed in its place before it is shown (ms). It changes places while song select comes in.
        /// </summary>
        private const double still_time = 400;

        /// <summary>
        /// The button for the mods was clicked.
        /// </summary>
        public Action? ModsClicked { get; init; }

        private readonly Preview preview;
        private readonly Container aroundButton;
        private readonly Box[] shade;
        private readonly ModsTarget target;
        private readonly Container<TutorialHint> hintPlace;

        private bool hintShown;
        private bool modsShown;

        // Where the button is, and for how long it has been there (ms).
        private RectangleF buttonPlace;
        private double buttonStillFor;

        /// <param name="beatmap">What the player has selected.</param>
        /// <param name="ruleset">The ruleset song select is for.</param>
        public TutorialSongSelect(IBindable<WorkingBeatmap> beatmap, RulesetInfo ruleset)
        {
            RelativeSizeAxes = Axes.Both;

            InternalChildren = new Drawable[]
            {
                preview = new Preview(beatmap, ruleset),
                aroundButton = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            // Above, below, left and right of the button.
                            Children = shade = Enumerable.Range(0, 4).Select(_ => new Box { Colour = Color4.Black.Opacity(0.7f) }).ToArray(),
                        },
                        target = new ModsTarget
                        {
                            Alpha = 0,
                            Action = () => ModsClicked?.Invoke(),
                        },
                        hintPlace = new Container<TutorialHint> { RelativeSizeAxes = Axes.Both },
                    }
                },
            };
        }

        /// <summary>
        /// Tells the player to click the button.
        /// </summary>
        public void ShowHint() => hintShown = true;

        /// <summary>
        /// Whether the button for the mods is there, for them to be opened.
        /// </summary>
        public bool CanShowMods => target.Alpha > 0;

        /// <summary>
        /// Opens the mods.
        /// </summary>
        /// <returns>How far from the top of the screen there is room for a line of text, beside their search box.</returns>
        public float ShowMods()
        {
            modsShown = true;
            aroundButton.FadeOut(200, Easing.OutQuint);

            return preview.ShowMods();
        }

        /// <summary>
        /// Closes the mods, for their button to be clicked again.
        /// </summary>
        public void HideMods()
        {
            if (!modsShown)
                return;

            modsShown = false;
            aroundButton.FadeIn(200, Easing.OutQuint);
            preview.HideMods();
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (modsShown)
                return;

            var button = findButton();

            target.Alpha = button.IsEmpty ? 0 : 1;
            place(target, button);

            if (hintShown && target.Alpha > 0)
            {
                // On the side of the button with room for it. The button changes sides with what song select shows.
                bool fromTheLeft = button.Centre.X > DrawWidth / 2;
                var corner = fromTheLeft ? Anchor.BottomRight : Anchor.BottomLeft;

                if (hintPlace.Children.FirstOrDefault()?.PointsTo != corner)
                {
                    hintPlace.Child = new TutorialHint(corner) { Colour = TypeBeatStyle.Caret };
                    hintPlace.Child.FadeInFromZero(300, Easing.OutQuint);
                }

                hintPlace.Child.Position = new Vector2(fromTheLeft ? button.Left - 18 : button.Right + 18, button.Centre.Y);
            }

            place(shade[0], new RectangleF(0, 0, DrawWidth, button.Top));
            place(shade[1], new RectangleF(0, button.Bottom, DrawWidth, DrawHeight - button.Bottom));
            place(shade[2], new RectangleF(0, button.Top, button.Left, button.Height));
            place(shade[3], new RectangleF(button.Right, button.Top, DrawWidth - button.Right, button.Height));
        }

        /// <summary>
        /// Where the button for the mods is, once it is there to stay.
        /// </summary>
        private RectangleF findButton()
        {
            if (preview.ModsButton is not { IsLoaded: true } modsButton)
                return RectangleF.Empty;

            var button = RectangleF.Intersect(ToLocalSpace(modsButton.ScreenSpaceDrawQuad).AABBFloat, DrawRectangle);

            if (Precision.AlmostEquals(button.TopLeft, buttonPlace.TopLeft, 0.5f) && Precision.AlmostEquals(button.BottomRight, buttonPlace.BottomRight, 0.5f))
                buttonStillFor += Time.Elapsed;
            else
            {
                buttonPlace = button;
                buttonStillFor = 0;
            }

            return buttonStillFor >= still_time ? button : RectangleF.Empty;
        }

        private static void place(Drawable drawable, RectangleF area)
        {
            drawable.Position = area.Location;
            drawable.Size = area.Size;
        }

        /// <summary>
        /// Where the button for the mods is.
        /// </summary>
        private partial class ModsTarget : OsuClickableContainer
        {
            private readonly Box light;

            public ModsTarget()
            {
                Children = new Drawable[]
                {
                    light = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.White.Opacity(0.15f),
                        Alpha = 0,
                    },
                    new TutorialOutline { Shown = true },
                };
            }

            protected override bool OnHover(HoverEvent e)
            {
                light.FadeIn(200, Easing.OutQuint);
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                light.FadeOut(200, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }

        /// <summary>
        /// Song select itself. What it does stays in here: the map, the mods and the footer are its own, and it takes no input.
        /// </summary>
        private partial class Preview : CompositeDrawable, IFocusManager
        {
            [Cached]
            [Cached(typeof(IBindable<RulesetInfo>))]
            private readonly Bindable<RulesetInfo> ruleset;

            [Cached]
            [Cached(typeof(IBindable<WorkingBeatmap>))]
            private readonly Bindable<WorkingBeatmap> beatmap;

            [Cached]
            [Cached(typeof(IBindable<IReadOnlyList<Mod>>))]
            private readonly Bindable<IReadOnlyList<Mod>> mods = new Bindable<IReadOnlyList<Mod>>(Array.Empty<Mod>());

            private readonly SongSelectToLookAt songSelect = new SongSelectToLookAt();
            private readonly Container modsPlace = new Container();

            /// <summary>
            /// Its button for the mods, once there is one.
            /// </summary>
            public Drawable? ModsButton => songSelect.ModsButton;

            public override bool PropagatePositionalInputSubTree => false;
            public override bool PropagateNonPositionalInputSubTree => false;

            private DependencyContainer dependencies = null!;

            public Preview(IBindable<WorkingBeatmap> beatmap, RulesetInfo ruleset)
            {
                this.beatmap = new Bindable<WorkingBeatmap>(beatmap.Default) { Value = beatmap.Value };
                this.ruleset = new Bindable<RulesetInfo>(ruleset);

                RelativeSizeAxes = Axes.Both;
            }

            protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
                => dependencies = new DependencyContainer(new WithoutTheGame(base.CreateChildDependencies(parent)));

            [BackgroundDependencyLoader]
            private void load()
            {
                var stack = new OsuScreenStack { RelativeSizeAxes = Axes.Both };
                var footer = new ScreenStackFooter(stack);

                footer.Footer.ButtonsStayOut = true;

                dependencies.Cache(footer.Footer);
                dependencies.CacheAs<IScreenFooter>(footer.Footer);
                dependencies.Cache(footer.ClassicFooter);

                InternalChildren = new Drawable[]
                {
                    stack,
                    modsPlace,
                    new PopoverContainer { RelativeSizeAxes = Axes.Both, Child = footer },
                };

                songSelect.OnLoadComplete += _ => modsPlace.Add(songSelect.ModSelect);
                stack.PushSynchronously(songSelect);
            }

            public void HideMods() => songSelect.ModSelect.Hide();

            public float ShowMods()
            {
                fitMods();
                songSelect.ModSelect.Show();

                return modsPlace.Scale.Y * (ShearedOverlayHeader.HEIGHT + songSelect.ModSelect.SearchTextBox.DrawHeight / 2);
            }

            protected override void Update()
            {
                base.Update();
                fitMods();
            }

            /// <summary>
            /// Makes the mods as small as it takes to have all of them on the screen, as they cannot be scrolled here.
            /// </summary>
            private void fitMods()
            {
                float scale = Math.Clamp((DrawWidth - ScreenFooterButtonRow.UP_DEPTH) / Math.Max(1, songSelect.ModSelect.FullWidth), 0.4f, 1);

                modsPlace.Scale = new Vector2(scale);
                // What they leave free for the footer has to stay as high as it is.
                modsPlace.Size = new Vector2(DrawWidth, DrawHeight - ScreenFooter.HEIGHT * (1 - scale)) / scale;
            }

            // The search box of the mods would take the keyboard.
            bool IFocusManager.ChangeFocus(Drawable? potentialFocusTarget) => false;

            void IFocusManager.TriggerFocusContention(Drawable? triggerSource)
            {
            }
        }

        private partial class SongSelectToLookAt : SoloSongSelect
        {
            public override bool? ApplyModTrackAdjustments => null;

            public readonly ModsToLookAt ModSelect = new ModsToLookAt();

            public SongSelectToLookAt()
            {
                ControlGlobalMusic = false;
                UsesTopBar = false;
            }

            protected override ModSelectOverlay CreateModSelectOverlay() => ModSelect;
        }

        private partial class ModsToLookAt : UserModSelectOverlay
        {
            private readonly List<ModColumn> columns = new List<ModColumn>();

            /// <summary>
            /// How wide all of its columns are together, with the space before them.
            /// </summary>
            public float FullWidth => 70 + columns.Where(c => c.IsPresent).Sum(c => c.DrawWidth + c.Margin.Right);

            protected override ModColumn CreateModColumn(ModType modType)
            {
                var column = base.CreateModColumn(modType);
                columns.Add(column);
                return column;
            }
        }

        /// <summary>
        /// Everything a screen has around it but the game, its logo and its overlays, which it would change.
        /// </summary>
        private class WithoutTheGame : IReadOnlyDependencyContainer
        {
            private readonly IReadOnlyDependencyContainer parent;

            public WithoutTheGame(IReadOnlyDependencyContainer parent)
            {
                this.parent = parent;
            }

            private static bool kept(Type type) => type != typeof(OsuGame) && type != typeof(OsuLogo) && type != typeof(IOverlayManager);

            public object? Get(Type type) => kept(type) ? parent.Get(type) : null;

            public object? Get(Type type, CacheInfo info) => kept(type) ? parent.Get(type, info) : null;

            public void Inject<T>(T instance) where T : class, IDependencyInjectionCandidate => parent.Inject(instance);
        }
    }
}
