// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using JetBrains.Annotations;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osu.Framework.Timing;
using osu.Framework.Utils;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    public partial class IntroTriangles : IntroScreen
    {
        private TrianglesIntroSequence intro;

        public IntroTriangles([CanBeNull] Func<MainMenu> createNextScreen = null)
            : base(createNextScreen)
        {
        }

        protected override void LogoArriving(OsuLogo logo, bool resuming)
        {
            base.LogoArriving(logo, resuming);

            if (!resuming)
            {
                PrepareMenuLoad();

                var decouplingClock = new DecouplingFramedClock(null);

                LoadComponentAsync(intro = new TrianglesIntroSequence(logo, () => FadeInBackground())
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new InterpolatingFramedClock(decouplingClock),
                    LoadMenu = LoadMenu,
                }, _ =>
                {
                    AddInternal(intro);

                    // There is a chance that the intro timed out before being displayed, and this scheduled callback could
                    // happen during the outro rather than intro.
                    // In such a scenario, we don't want to start the intro track
                    // (that may have already been since disposed by MusicController).
                    if (DidLoadMenu)
                        return;

                    // Time the beatdrop track so its drop lands exactly on the menu reveal.
                    // With no beatdrop map selected, the intro animation runs silent.
                    StartBeatdropTrack(TrianglesIntroSequence.MENU_LOAD_TIME);

                    decouplingClock.Start();
                });
            }
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            base.OnSuspending(e);

            // important as there is a clock attached to a track which will likely be disposed before returning to this screen.
            intro.Expire();
        }

        private partial class TrianglesIntroSequence : CompositeDrawable
        {
            private readonly OsuLogo logo;
            private readonly Action showBackgroundAction;
            private OsuSpriteText welcomeText;
            private Box caret;

            private IntroKeyboard keyboard;

            private bool classicMenu;

            private readonly IntroKeyLights keyLights = new IntroKeyLights(MENU_LOAD_TIME - keyboard_rest, RNG.Next);

            public Action LoadMenu;

            public TrianglesIntroSequence(OsuLogo logo, Action showBackgroundAction)
            {
                this.logo = logo;
                this.showBackgroundAction = showBackgroundAction;
            }

            [Resolved]
            private OsuGameBase game { get; set; }

            [BackgroundDependencyLoader]
            private void load(OsuConfigManager config)
            {
                classicMenu = config.Get<bool>(OsuSetting.ClassicMainMenu);

                InternalChildren = new Drawable[]
                {
                    keyboard = new IntroKeyboard { Alpha = 0 },
                    welcomeText = new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Padding = new MarginPadding { Bottom = 10 },
                        Font = OsuFont.GetFont(weight: FontWeight.Light, size: 42),
                        Alpha = 1,
                        Spacing = new Vector2(5),
                    },
                    caret = new Box
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.CentreLeft,
                        Y = -5,
                        Size = new Vector2(3, 34),
                        Alpha = 0,
                    },
                };
            }

            /// <summary>
            /// "type!beat" types out one letter at a time from frame 12 to frame 27, in the owner's own typing rhythm, then
            /// holds until the keyboard spins in. A caret after the text stays on while it types and then blinks.
            /// </summary>
            private const double typing_start = 200;

            private const double typing_end = 450;

            /// <summary>
            /// Once the typing stops, the caret is on for this long, then off for this long, and so on.
            /// </summary>
            private const double caret_blink = 200;

            private const string typed_word = "type!beat";

            /// <summary>
            /// When each letter landed in the owner's recorded take of typing "type!beat", in ms from the first letter.
            /// Scaled to run from <see cref="typing_start"/> to <see cref="typing_end"/>.
            /// </summary>
            private static readonly double[] typing_rhythm = { 0, 165, 268, 355, 585, 782, 870, 942, 959 };

            /// <summary>
            /// The text goes and the keyboard spins in (frame 54 at 60 fps), and stays to the reveal.
            /// </summary>
            private const double keyboard_spin = 900;

            /// <summary>
            /// The keyboard lands in pose 2 (frame 79.5) and starts to grow, and its keycaps start lighting up as lines come in and reach it: a few at
            /// first, building up to the reveal.
            /// </summary>
            private const double keyboard_rest = keyboard_spin + IntroKeyboard.SPIN_DURATION;

            /// <summary>
            /// Time (ms from sequence start) at which <see cref="LoadMenu"/> fires, the menu
            /// reveal. The intro beatdrop is timed to land exactly here.
            /// </summary>
            public const double MENU_LOAD_TIME = 3000;

            protected override void LoadComplete()
            {
                base.LoadComplete();

                // Waits over the game, hidden, from the start. Added at the reveal itself it would first be drawn a frame late,
                // and the logo would show on its own for that frame.
                var flash = new GameWideFlash { Alpha = 0 };
                game.Add(flash);

                using (BeginAbsoluteSequence(0))
                {
                    for (int i = 1; i <= typed_word.Length; i++)
                    {
                        string shown = typed_word[..i];
                        double landed = typing_start + typing_rhythm[i - 1] / typing_rhythm[^1] * (typing_end - typing_start);

                        using (BeginDelayedSequence(landed))
                            welcomeText.FadeIn().OnComplete(t => t.Text = shown);
                    }

                    using (BeginDelayedSequence(keyboard_spin))
                    {
                        welcomeText.FadeOut().Expire();
                        keyboard.FadeIn();
                        keyboard.SpinIn();
                    }

                    using (BeginDelayedSequence(MENU_LOAD_TIME))
                    {
                        keyboard.FadeOut().OnComplete(_ =>
                        {
                            keyboard.Expire();

                            // The classic menu starts with the logo in the middle. The other one brings it up itself, in its place.
                            if (classicMenu)
                                logo.FadeIn();

                            showBackgroundAction();

                            flash.Flash();

                            LoadMenu();
                        });
                    }
                }
            }

            protected override void Update()
            {
                base.Update();

                double now = Time.Current;

                if (now < keyboard_spin)
                {
                    caret.Alpha = now >= typing_start && (now < typing_end || (now - typing_end) % (caret_blink * 2) < caret_blink) ? 1 : 0;
                    caret.X = welcomeText.DrawWidth / 2 + 6;
                }
                else
                    caret.Alpha = 0;

                if (now >= keyboard_rest && now < MENU_LOAD_TIME)
                {
                    double time = now - keyboard_rest;

                    keyboard.KeyboardWidth = IntroKeyboard.WidthAt(time / (MENU_LOAD_TIME - keyboard_rest));
                    keyboard.LitKeys = keyLights.LitAt(time);
                }

                // The first lines come in while the keyboard is still landing.
                if (now >= keyboard_rest - IntroKeyLights.TRAVEL && now < MENU_LOAD_TIME)
                    keyboard.Lines.ShowLines(keyLights.LinesAt(now - keyboard_rest));
            }

            private partial class GameWideFlash : Box
            {
                private const double flash_length = 1000;

                public GameWideFlash()
                {
                    Colour = Color4.White;
                    RelativeSizeAxes = Axes.Both;
                    Blending = BlendingParameters.Additive;
                }

                public void Flash() => this.FadeOutFromOne(flash_length, Easing.Out);
            }
        }
    }
}
