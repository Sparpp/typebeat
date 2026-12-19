// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using JetBrains.Annotations;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Backgrounds;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Screens.Ranking;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Play
{
    public partial class SkipOverlay : Container, IKeyBindingHandler<GlobalAction>
    {
        /// <summary>
        /// The total number of successful skips performed by this overlay.
        /// </summary>
        public int SkipCount { get; private set; }

        private readonly double startTime;

        /// <summary>
        /// For a deferred (mid-song) skip: the time at which the skip period begins. Before it the
        /// overlay stays fully hidden; the button is only offered from here until <see cref="fadeOutBeginTime"/>.
        /// <c>null</c> for the intro/outro overlays, which begin their skip period at load.
        /// </summary>
        private readonly double? skipStartTime;

        /// <summary>
        /// For a deferred skip: whether the player is finished with what came before it, or <c>null</c> when there is nothing
        /// to wait for.
        /// </summary>
        private readonly Func<bool> previousContentFinished;

        /// <summary>
        /// How long after a player finishes late their skip is offered, the same moment one who finished on time gets: the
        /// press that follows their last letter out of habit (Space, which is also the skip key) is not meant as a skip.
        /// </summary>
        private const double late_finish_settle = 1000;

        /// <summary>When a deferred skip's period opens, as far as is known yet (see <see cref="deferredPeriodOpen"/>).</summary>
        private double deferredOpenTime;

        private bool skipPeriodEntered;

        public Action RequestSkip;

        protected FadeContainer FadingContent { get; private set; }

        private OsuClickableContainer button;

        private ButtonContainer buttonContainer;
        protected Circle RemainingTimeBox { get; private set; }

        private double displayTime;

        /// <summary>
        /// Whether the gameplay clock is currently at the skippable period, and running (see Update).
        /// </summary>
        private readonly BindableBool inSkipPeriod = new BindableBool();

        private bool skipQueued;

        [Resolved]
        private IGameplayClock gameplayClock { get; set; }

        internal bool IsButtonVisible => FadingContent.State == Visibility.Visible && buttonContainer.State.Value == Visibility.Visible;

        /// <summary>Whether this is a deferred (mid-song instrumental) overlay rather than the intro/outro one. Test hook.</summary>
        internal bool IsDeferred => skipStartTime != null;

        /// <summary>Whether the skip period is currently open (button enabled), independent of the auto-hiding fade. Test hook.</summary>
        internal bool InSkipPeriod => inSkipPeriod.Value;
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => true;

        /// <summary>
        /// Displays a skip overlay, giving the user the ability to skip forward.
        /// </summary>
        /// <param name="startTime">The time at which gameplay begins to appear.</param>
        /// <param name="skipStartTime">
        /// For a deferred (mid-song) skip, the time at which the skip period begins; the overlay stays
        /// hidden until then. <c>null</c> (default) for the intro/outro overlays, whose skip period
        /// begins at load.
        /// </param>
        /// <param name="previousContentFinished">
        /// For a deferred skip, whether the player is finished with what came before it. The overlay stays hidden while they
        /// are not, and for a moment after. <c>null</c> when there is nothing to wait for.
        /// </param>
        public SkipOverlay(double startTime, double? skipStartTime = null, Func<bool> previousContentFinished = null)
        {
            this.startTime = startTime;
            this.skipStartTime = skipStartTime;
            this.previousContentFinished = previousContentFinished;

            deferredOpenTime = skipStartTime ?? 0;

            RelativePositionAxes = Axes.Both;
            RelativeSizeAxes = Axes.X;

            Position = new Vector2(0.5f, 0.7f);
            Size = new Vector2(1, 100);

            Origin = Anchor.Centre;
        }

        [BackgroundDependencyLoader(true)]
        private void load(OsuColour colours)
        {
            InternalChild = buttonContainer = new ButtonContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = FadingContent = new FadeContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        button = CreateButton(inSkipPeriod),
                        RemainingTimeBox = new Circle
                        {
                            Height = 5,
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.BottomCentre,
                            Colour = colours.Orange3,
                            RelativeSizeAxes = Axes.X
                        }
                    }
                }
            };
        }

        /// <summary>
        /// Creates a skip button.
        /// </summary>
        /// <param name="inSkipPeriod">Whether the gameplay clock is currently at the skippable period.</param>
        protected virtual OsuClickableContainer CreateButton(IBindable<bool> inSkipPeriod) => new Button
        {
            Anchor = Anchor.Centre,
            Origin = Anchor.Centre,
            Enabled = { BindTarget = inSkipPeriod },
        };

        private const double fade_time = 300;

        private double fadeOutBeginTime => startTime - MasterGameplayClockContainer.MINIMUM_SKIP_TIME;

        public override void Hide()
        {
            base.Hide();
            FadingContent.Hide();
        }

        public override void Show()
        {
            base.Show();
            FadingContent.TriggerShow();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // A deferred (mid-song) skip's period begins at its explicit start time; the intro/outro
            // overlays begin theirs at load.
            displayTime = skipStartTime ?? gameplayClock.CurrentTime;

            // skip is not required if there is no extra "empty" time to skip.
            // we may need to remove this if rewinding before the initial player load position becomes a thing.
            if (fadeOutBeginTime <= displayTime)
            {
                Expire();
                return;
            }

            button.Action = () =>
            {
                SkipCount++;
                RequestSkip?.Invoke();
            };

            // A deferred skip shows itself when its period is reached (see Update); load-time skips show now.
            if (skipStartTime == null)
                FadingContent.TriggerShow();
        }

        /// <summary>
        /// Triggers an "automated" skip to happen as soon as available.
        /// </summary>
        public void SkipWhenReady()
        {
            if (skipQueued) return;

            skipQueued = true;
            attemptNextSkip();

            void attemptNextSkip() => Scheduler.AddDelayed(() =>
            {
                if (!button.Enabled.Value)
                {
                    skipQueued = false;
                    return;
                }

                button.TriggerClick();
                attemptNextSkip();
            }, 200);
        }

        protected override void Update()
        {
            base.Update();

            // This case causes an immediate expire in `LoadComplete`, but `Update` may run once after that.
            // Avoid div-by-zero below.
            if (fadeOutBeginTime <= displayTime)
                return;

            // A deferred (mid-song) skip stays fully hidden until its skip period begins, then fades
            // its button in, the same entrance the intro overlay gets at load.
            if (skipStartTime != null && !deferredPeriodOpen())
            {
                inSkipPeriod.Value = false;
                buttonContainer.State.Value = Visibility.Hidden;
                skipPeriodEntered = false;
                return;
            }

            if (skipStartTime != null && !skipPeriodEntered)
            {
                skipPeriodEntered = true;
                FadingContent.TriggerShow();
            }

            double progress = Math.Max(0, 1 - (gameplayClock.CurrentTime - displayTime) / (fadeOutBeginTime - displayTime));

            RemainingTimeBox.Width = (float)Interpolation.DampContinuously(RemainingTimeBox.Width, progress, 40, Math.Abs(Time.Elapsed));

            // Never while the gameplay clock is paused, whatever paused it (the pause menu, the editor's
            // quick pause, a replay's pause): a skip seeks the running song, and the mid-song one cannot
            // be taken on a paused clock at all (Player.PerformSkipTo says why). The button hides and the
            // skip key falls through until the clock runs again, and then the skip is offered as before.
            inSkipPeriod.Value = progress > 0 && !gameplayClock.IsPaused.Value;
            buttonContainer.State.Value = inSkipPeriod.Value ? Visibility.Visible : Visibility.Hidden;
        }

        private bool deferredPeriodOpen()
        {
            double time = gameplayClock.CurrentTime;

            // Pushed back for as long as the player is not finished, so it ends up a moment after they are.
            if (previousContentFinished?.Invoke() == false)
                deferredOpenTime = Math.Max(skipStartTime ?? 0, time + late_finish_settle);

            return time >= deferredOpenTime;
        }

        protected override bool OnMouseMove(MouseMoveEvent e)
        {
            if (inSkipPeriod.Value && !e.HasAnyButtonPressed)
                FadingContent.TriggerShow();

            return base.OnMouseMove(e);
        }

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Repeat)
                return false;

            switch (e.Action)
            {
                case GlobalAction.SkipCutscene:
                    if (!button.Enabled.Value)
                        return false;

                    button.TriggerClick();
                    return true;
            }

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        public partial class FadeContainer : Container, IStateful<Visibility>
        {
            [CanBeNull]
            public event Action<Visibility> StateChanged;

            private Visibility state;
            private double? nextHideTime;

            public override bool IsPresent => true;

            public void TriggerShow()
            {
                Show();

                if (!IsHovered && !IsDragged)
                    nextHideTime = Time.Current + 1000;
                else
                    nextHideTime = null;
            }

            protected override void Update()
            {
                base.Update();

                if (nextHideTime != null && nextHideTime <= Time.Current)
                {
                    Hide();
                    nextHideTime = null;
                }
            }

            public Visibility State
            {
                get => state;
                set
                {
                    if (value == state)
                        return;

                    state = value;

                    switch (state)
                    {
                        case Visibility.Visible:
                            this.FadeIn(500, Easing.OutExpo);
                            break;

                        case Visibility.Hidden:
                            this.FadeOut(1000, Easing.OutExpo);
                            break;
                    }

                    StateChanged?.Invoke(State);
                }
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                Show();
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                Show();
                nextHideTime = null;
                return true;
            }

            protected override void OnMouseUp(MouseUpEvent e)
            {
                Show();
            }

            public override void Hide() => State = Visibility.Hidden;

            public override void Show() => State = Visibility.Visible;
        }

        private partial class ButtonContainer : VisibilityContainer
        {
            protected override void PopIn() => this.FadeIn(fade_time);

            protected override void PopOut() => this.FadeOut(fade_time);
        }

        private partial class Button : OsuClickableContainer
        {
            private Color4 colourNormal;
            private Color4 colourHover;
            private Box box;
            private FillFlowContainer flow;
            private Box background;
            private AspectContainer aspect;

            private Sample sampleConfirm;

            public Button()
            {
                RelativeSizeAxes = Axes.Both;
            }

            [BackgroundDependencyLoader]
            private void load(OsuColour colours, AudioManager audio)
            {
                colourNormal = colours.Orange3;
                colourHover = colours.Orange3.Lighten(0.2f);

                sampleConfirm = audio.Samples.Get(@"UI/submit-select");

                Children = new Drawable[]
                {
                    background = new Box
                    {
                        Alpha = 0.2f,
                        Colour = Color4.Black,
                        RelativeSizeAxes = Axes.Both,
                    },
                    aspect = new AspectContainer
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.Y,
                        Height = 0.6f,
                        Masking = true,
                        CornerRadius = 15,
                        Children = new Drawable[]
                        {
                            box = new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = colourNormal,
                            },
                            new TrianglesV2
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = ColourInfo.GradientVertical(colourNormal.Lighten(0.2f), colourNormal)
                            },
                            flow = new FillFlowContainer
                            {
                                Anchor = Anchor.TopCentre,
                                RelativePositionAxes = Axes.Y,
                                Y = 0.4f,
                                AutoSizeAxes = Axes.Both,
                                Origin = Anchor.Centre,
                                Direction = FillDirection.Horizontal,
                                Children = new[]
                                {
                                    new SpriteIcon { Size = new Vector2(15), Shadow = true, Icon = FontAwesome.Solid.ChevronRight },
                                    new SpriteIcon { Size = new Vector2(15), Shadow = true, Icon = FontAwesome.Solid.ChevronRight },
                                    new SpriteIcon { Size = new Vector2(15), Shadow = true, Icon = FontAwesome.Solid.ChevronRight },
                                }
                            },
                            new OsuSpriteText
                            {
                                Anchor = Anchor.TopCentre,
                                RelativePositionAxes = Axes.Y,
                                Y = 0.7f,
                                Font = OsuFont.GetFont(weight: FontWeight.Bold, size: 12),
                                Origin = Anchor.Centre,
                                Text = @"SKIP",
                            },
                        }
                    }
                };
            }

            protected override bool OnHover(HoverEvent e)
            {
                flow.TransformSpacingTo(new Vector2(5), 500, Easing.OutQuint);
                box.FadeColour(colourHover, 500, Easing.OutQuint);
                background.FadeTo(0.4f, 500, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                flow.TransformSpacingTo(new Vector2(0), 500, Easing.OutQuint);
                box.FadeColour(colourNormal, 500, Easing.OutQuint);
                background.FadeTo(0.2f, 500, Easing.OutQuint);
                base.OnHoverLost(e);
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                aspect.ScaleTo(0.75f, 2000, Easing.OutQuint);
                return base.OnMouseDown(e);
            }

            protected override void OnMouseUp(MouseUpEvent e)
            {
                aspect.ScaleTo(1, 1000, Easing.OutElastic);
                base.OnMouseUp(e);
            }

            protected override bool OnClick(ClickEvent e)
            {
                if (!Enabled.Value)
                    return false;

                sampleConfirm.Play();

                box.FlashColour(Color4.White, 500, Easing.OutQuint);
                aspect.ScaleTo(1.2f, 2000, Easing.OutQuint);

                return base.OnClick(e);
            }
        }
    }
}
