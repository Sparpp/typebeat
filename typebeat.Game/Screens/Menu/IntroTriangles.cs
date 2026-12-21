// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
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
            private IntroLogoOutline logoOutline;

            private readonly IntroKeyPicker keyPicker = new IntroKeyPicker(RNG.Next);

            /// <summary>
            /// The keycaps lit up so far, in order.
            /// </summary>
            private readonly List<int> keysLit = new List<int>();

            public Action LoadMenu;

            public TrianglesIntroSequence(OsuLogo logo, Action showBackgroundAction)
            {
                this.logo = logo;
                this.showBackgroundAction = showBackgroundAction;
            }

            [Resolved]
            private OsuGameBase game { get; set; }

            [BackgroundDependencyLoader]
            private void load()
            {
                InternalChildren = new Drawable[]
                {
                    keyboard = new IntroKeyboard { Alpha = 0 },
                    logoOutline = new IntroLogoOutline { Alpha = 0 },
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
            /// The keyboard lands in pose 2 (frame 79.5), and its keycaps start lighting up.
            /// </summary>
            private const double keyboard_rest = keyboard_spin + IntroKeyboard.SPIN_DURATION;

            /// <summary>
            /// A new keycap lights up this often, each for <see cref="key_light"/> with no fade, so one or two are lit at a time.
            /// Which ones is random: see <see cref="IntroKeyPicker"/>.
            /// </summary>
            private const double key_interval = 44;

            private const double key_light = 66;

            /// <summary>
            /// The logo's outline starts drawing itself in round the keyboard (frame 124.8), closing in until it is the logo at the
            /// reveal. It collapses over the last 17 frames.
            /// </summary>
            private const double outline_start = 2080;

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

                    using (BeginDelayedSequence(outline_start))
                    {
                        logoOutline.FadeIn();
                        logoOutline.Converge(MENU_LOAD_TIME - outline_start);
                    }

                    using (BeginDelayedSequence(MENU_LOAD_TIME))
                    {
                        logoOutline.FadeOut().Expire();
                        keyboard.FadeOut().OnComplete(_ =>
                        {
                            keyboard.Expire();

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
                    keyboard.LitKeys = keysLitAt(now - keyboard_rest);
            }

            /// <summary>
            /// The keycaps lit <paramref name="time"/> ms after the first one lights up.
            /// </summary>
            private List<int> keysLitAt(double time)
            {
                int first = Math.Max(0, (int)Math.Floor((time - key_light) / key_interval) + 1);
                int last = (int)(time / key_interval);

                // One that lights up while others are still lit is never one of those.
                while (keysLit.Count <= last)
                    keysLit.Add(keyPicker.Pick(keysLit.TakeLast((int)Math.Ceiling(key_light / key_interval) - 1).ToList()));

                return keysLit.GetRange(first, last - first + 1);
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
