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
using typebeat.Game.Beatmaps;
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
                    SungWords = BeatdropWords(TrianglesIntroSequence.MENU_LOAD_TIME),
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

            /// <summary>
            /// The line being typed, as far as it has got.
            /// </summary>
            private OsuSpriteText lyricText;

            /// <summary>
            /// The same line as it ends up. Never shown: the line is placed by its width.
            /// </summary>
            private OsuSpriteText lyricWhole;

            private IReadOnlyList<IntroLyrics.TypedLine> lyrics;
            private IReadOnlyList<(double Time, int Key)> keyLights;

            public Action LoadMenu;

            /// <summary>
            /// The words sung in the beatdrop map, on this sequence's clock (see <see cref="IntroScreen.BeatdropWords"/>).
            /// </summary>
            public IReadOnlyList<SungWord> SungWords = Array.Empty<SungWord>();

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
                lyrics = IntroLyrics.Lines(SungWords, keyboard_rest, MENU_LOAD_TIME, typing_gaps);
                keyLights = lightKeys(lyrics);

                InternalChildren = new Drawable[]
                {
                    keyboard = new IntroKeyboard { Alpha = 0 },
                    lyricText = new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.CentreLeft,
                        Y = -5,
                        Font = OsuFont.GetFont(weight: FontWeight.Light, size: 42),
                        Spacing = new Vector2(5),
                    },
                    lyricWhole = new OsuSpriteText
                    {
                        Font = OsuFont.GetFont(weight: FontWeight.Light, size: 42),
                        Alpha = 0,
                        Spacing = new Vector2(5),
                    },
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
            /// The time from each letter of "type!beat" to the next. The lyrics are typed with the same gaps.
            /// </summary>
            private static readonly double[] typing_gaps = typing_rhythm.Zip(typing_rhythm.Skip(1), (letter, next) => (next - letter) / typing_rhythm[^1] * (typing_end - typing_start)).ToArray();

            /// <summary>
            /// The text goes and the keyboard spins in (frame 54 at 60 fps), and stays to the reveal.
            /// </summary>
            private const double keyboard_spin = 900;

            /// <summary>
            /// The keyboard lands in pose 2 (frame 79.5). From here to the reveal the beatdrop map's lyrics are typed out as they
            /// are sung, a line at a time, where "type!beat" was and in the same way (see <see cref="IntroLyrics"/>). The keyboard
            /// moves down to make room as the first line starts. With nothing sung it stays in the middle.
            /// </summary>
            private const double keyboard_rest = keyboard_spin + IntroKeyboard.SPIN_DURATION;

            /// <summary>
            /// How far down the keyboard moves for the lyrics, and how long it takes.
            /// </summary>
            private const float keyboard_bump = 80;

            private const double keyboard_bump_duration = 200;

            /// <summary>
            /// How long a keycap stays lit for a character typed, with no fade.
            /// </summary>
            private const double key_light = 66;

            /// <summary>
            /// The most of the screen's width a line of the lyrics takes up: a longer one is shrunk to fit.
            /// </summary>
            private const float line_width = 0.9f;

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

                    if (lyrics.Count > 0)
                    {
                        using (BeginDelayedSequence(lyrics[0].Start))
                            keyboard.MoveToY(keyboard_bump, keyboard_bump_duration, Easing.OutQuint);
                    }

                    using (BeginDelayedSequence(MENU_LOAD_TIME))
                    {
                        lyricText.FadeOut().Expire();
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
                else if (now < MENU_LOAD_TIME && lyrics.LastOrDefault(l => l.Start <= now) is IntroLyrics.TypedLine line)
                    typeLyrics(line, now);
                else
                    caret.Alpha = 0;
            }

            private void typeLyrics(IntroLyrics.TypedLine line, double now)
            {
                int typed = line.TypedBy(now);

                lyricText.Text = line.Text[..typed];
                lyricWhole.Text = line.Text;

                // The whole line is centred from its first character on, so what is typed stays where it is as more comes.
                float scale = Math.Min(1, DrawWidth * line_width / lyricWhole.DrawWidth);

                lyricText.Scale = caret.Scale = new Vector2(scale);
                lyricText.X = -lyricWhole.DrawWidth * scale / 2;
                caret.X = lyricText.X + (lyricText.DrawWidth + 6) * scale;

                // On while typing, then blinking, as after "type!beat".
                caret.Alpha = (now - line.Times[typed - 1]) % (caret_blink * 2) < caret_blink ? 1 : 0;

                keyboard.LitKeys = keyLights.Where(l => l.Time <= now && now < l.Time + key_light).Select(l => l.Key).ToList();
            }

            /// <summary>
            /// Which keycap lights up for each character of the lyrics, and when: as it lands.
            /// </summary>
            private static List<(double Time, int Key)> lightKeys(IEnumerable<IntroLyrics.TypedLine> lines)
            {
                var picker = new IntroKeyPicker(RNG.Next);
                var lights = new List<(double Time, int Key)>();

                foreach (var line in lines)
                {
                    for (int i = 0; i < line.Text.Length; i++)
                    {
                        double time = line.Times[i];
                        lights.Add((time, picker.Pick(line.Text[i], lights.Where(l => l.Time + key_light > time).Select(l => l.Key).ToHashSet())));
                    }
                }

                return lights;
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
