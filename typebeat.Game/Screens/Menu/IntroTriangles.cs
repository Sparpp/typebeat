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
using osu.Framework.Graphics.Textures;
using osu.Framework.Screens;
using osu.Framework.Timing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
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
            private IntroKeycapFall fall;
            private OsuSpriteText lyricText;
            private IReadOnlyList<SungWord> lyricWords;
            private Container logoContainerSecondary;
            private LazerLogo lazerLogo;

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
                lyricWords = IntroLyrics.Between(SungWords, keyboard_rest, logo_1);

                InternalChildren = new Drawable[]
                {
                    keyboard = new IntroKeyboard { Alpha = 0 },
                    lyricWords != null
                        ? (Drawable)(lyricText = new OsuSpriteText
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Padding = new MarginPadding { Bottom = 10 },
                            Font = OsuFont.GetFont(weight: FontWeight.Light, size: 42),
                            Alpha = 0,
                            Spacing = new Vector2(5),
                        })
                        : fall = new IntroKeycapFall { Alpha = 0 },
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
                    logoContainerSecondary = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Child = lazerLogo = new LazerLogo
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre
                        }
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
            /// The text goes and the keyboard spins in (frame 54 at 60 fps).
            /// </summary>
            private const double keyboard_spin = 900;

            /// <summary>
            /// The keyboard lands in pose 2 and goes (frame 79.5). Until <see cref="logo_1"/> the beatdrop map's lyrics show
            /// there, each word in the middle of the screen from when it starts being sung until the next one does, when a word
            /// shows for at least half that stretch (see <see cref="IntroLyrics"/>). Otherwise the keycaps start flashing into view: they wait behind the scene,
            /// hidden and held still at the first moment of their fall, and each flash lights up one of them.
            /// </summary>
            private const double keyboard_rest = keyboard_spin + IntroKeyboard.SPIN_DURATION;

            /// <summary>
            /// A new flash every 44 ms, half the rate the old intro's glitch squares appeared at. Each lights up one keycap for
            /// 66 ms with no fade, so one or two are lit at a time.
            /// Which keycap, and how bright, follows the square: see <see cref="flashKeycap"/>.
            /// </summary>
            private const double flash_interval = 44;

            private const double flash_length = 66;

            private const double logo_scale_duration = 920;
            private const double logo_1 = 2080;
            private const double logo_2 = logo_1 + logo_scale_duration;

            /// <summary>
            /// Time (ms from sequence start) at which <see cref="LoadMenu"/> fires, the menu
            /// reveal. The intro beatdrop is timed to land exactly here.
            /// </summary>
            public const double MENU_LOAD_TIME = logo_2;

            protected override void LoadComplete()
            {
                base.LoadComplete();

                const float scale_start = 1.2f;
                const float scale_adjust = 0.8f;

                lazerLogo.Hide();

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

                    Drawable flashes = (Drawable)fall ?? lyricText;

                    using (BeginDelayedSequence(keyboard_rest))
                    {
                        keyboard.FadeOut().Expire();
                        flashes.FadeIn();
                    }

                    using (BeginDelayedSequence(logo_1))
                    {
                        flashes.FadeOut().Expire();

                        // matching flyte curve y = 0.25x^2 + (max(0, x - 0.7) / 0.3) ^ 5
                        lazerLogo.FadeIn().ScaleTo(scale_start).Then().Delay(logo_scale_duration * 0.7f).ScaleTo(scale_start - scale_adjust, logo_scale_duration * 0.3f, Easing.InQuint);

                        lazerLogo.TransformTo(nameof(LazerLogo.Progress), 1f, logo_scale_duration);

                        logoContainerSecondary.ScaleTo(scale_start).Then().ScaleTo(scale_start - scale_adjust * 0.25f, logo_scale_duration, Easing.InQuad);
                    }

                    using (BeginDelayedSequence(logo_2))
                    {
                        lazerLogo.FadeOut().OnComplete(_ =>
                        {
                            logoContainerSecondary.Remove(lazerLogo, true);

                            logo.FadeIn();

                            showBackgroundAction();

                            game.Add(new GameWideFlash());

                            LoadMenu();
                        });
                    }
                }
            }

            private static readonly float[] flash_columns = { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f };
            private static readonly float[] flash_rows = { 0.2f, 0.5f, 0.8f };

            private readonly List<int> flashCells = new List<int>();
            private readonly List<int> flashBag = new List<int>();
            private readonly List<IntroKeycapFall.LitKeycap> flashKeycaps = new List<IntroKeycapFall.LitKeycap>();
            private readonly List<IntroKeycapFall.LitKeycap> litKeycaps = new List<IntroKeycapFall.LitKeycap>();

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

                if (now < keyboard_rest || now >= logo_1)
                    return;

                if (lyricWords != null)
                {
                    lyricText.Text = IntroLyrics.SungAt(lyricWords, now) ?? string.Empty;
                    return;
                }

                litKeycaps.Clear();

                for (int n = Math.Max(0, (int)Math.Floor((now - keyboard_rest - flash_length) / flash_interval)); n <= (int)((now - keyboard_rest) / flash_interval); n++)
                {
                    double shown = keyboard_rest + n * flash_interval;

                    if (now < shown || now >= shown + flash_length || shown >= logo_1)
                        continue;

                    litKeycaps.Add(flashKeycap(n));
                }

                fall.Shown = litKeycaps;
            }

            /// <summary>
            /// The keycap the <paramref name="n"/>th flash lights up, standing for a glitch square like the old intro's. Like
            /// those squares, it is (random + 0.2) * 80 units wide, so 16 to 96, and an outline or
            /// filled at even odds, so the flashes keep the squares' even mix of big and small, bright and dim. It lights the
            /// keycap nearest the spot of its cell that no flash has lit yet and that keeps clear of the keycaps still lit,
            /// drawn at the point of the comp's range of keycap sizes (a quarter of full size to full) that the square's size
            /// sits at in 16 to 96. A filled square lights it white and an outline a faded grey, the tones of the comp's
            /// nearest and farthest keycaps.
            /// </summary>
            private IntroKeycapFall.LitKeycap flashKeycap(int n)
            {
                int stillShowing = Math.Max(1, (int)Math.Ceiling(flash_length / flash_interval) - 1);

                while (flashKeycaps.Count <= n)
                {
                    int cell = flashCell(flashKeycaps.Count);
                    bool outline = RNG.NextBool();
                    float size = (RNG.NextSingle() + 0.2f) * 80;

                    float near = 0.25f + 0.75f * (size - 16) / 80;
                    float tone = outline ? 0.45f : 1;
                    var stillLit = flashKeycaps.TakeLast(stillShowing).ToList();
                    var lit = new IntroKeycapFall.LitKeycap(-1, near, tone);

                    foreach (int keycap in fall.KeycapsNearest(new Vector2(flash_columns[cell % 5], flash_rows[cell / 5]), fall.FallTime))
                    {
                        var candidate = new IntroKeycapFall.LitKeycap(keycap, near, tone);

                        if (flashKeycaps.Any(k => k.Index == keycap) || stillLit.Any(k => k.Index >= 0 && fall.CouldTouch(candidate, k, fall.FallTime)))
                            continue;

                        lit = candidate;
                        break;
                    }

                    flashKeycaps.Add(lit);
                }

                return flashKeycaps[n];
            }

            /// <summary>
            /// The cell of the <paramref name="n"/>th flash in the 5 by 3 grid. Fake random, balanced around the centre: no cell
            /// repeats before every cell has shown, none lands where an earlier one still shows, and each is one of the three
            /// cells that best centre the last few flashes on the screen, with a lean towards cells far from the last one. Runs
            /// no longer drift to one side.
            /// </summary>
            private int flashCell(int n)
            {
                const int cells = 15;
                int busyCount = Math.Max(1, (int)Math.Ceiling(flash_length / flash_interval) - 1);

                // A cell's offset from the middle of the screen, in proportion to a 16:9 screen.
                static double x(int c) => (c % 5 - 2) * 0.2 * 16 / 9;
                static double y(int c) => (c / 5 - 1) * 0.3;

                while (flashCells.Count <= n)
                {
                    if (flashBag.Count == 0)
                        flashBag.AddRange(Enumerable.Range(0, cells));

                    var busy = flashCells.TakeLast(busyCount).ToList();

                    var candidates = flashBag.Where(c => !busy.Contains(c)).ToList();
                    if (candidates.Count == 0)
                        candidates = Enumerable.Range(0, cells).Where(c => !busy.Contains(c)).ToList();

                    int pick;

                    if (flashCells.Count == 0)
                        pick = candidates[RNG.Next(candidates.Count)];
                    else
                    {
                        var recent = flashCells.TakeLast(3).ToList();
                        double sumX = recent.Sum(x), sumY = recent.Sum(y);
                        int last = flashCells[^1];

                        double score(int c) => Math.Sqrt(Math.Pow(sumX + x(c), 2) + Math.Pow(sumY + y(c), 2))
                                               - 0.35 * Math.Sqrt(Math.Pow(x(c) - x(last), 2) + Math.Pow(y(c) - y(last), 2));

                        var ordered = candidates.OrderBy(score).ThenBy(c => c).ToList();
                        pick = ordered[RNG.Next(Math.Min(3, ordered.Count))];
                    }

                    flashCells.Add(pick);
                    flashBag.Remove(pick);
                }

                return flashCells[n];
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

                protected override void LoadComplete()
                {
                    base.LoadComplete();
                    this.FadeOutFromOne(flash_length, Easing.Out);
                }
            }

            private partial class LazerLogo : CompositeDrawable
            {
                private LogoAnimation highlight, background;

                public float Progress
                {
                    get => background.AnimationProgress;
                    set
                    {
                        background.AnimationProgress = value;
                        highlight.AnimationProgress = value;
                    }
                }

                public LazerLogo()
                {
                    Size = new Vector2(960);
                }

                [BackgroundDependencyLoader]
                private void load(LargeTextureStore textures)
                {
                    InternalChildren = new Drawable[]
                    {
                        highlight = new LogoAnimation
                        {
                            RelativeSizeAxes = Axes.Both,
                            Texture = textures.Get(@"Intro/Triangles/logo-highlight"),
                            Colour = Color4.White,
                        },
                        background = new LogoAnimation
                        {
                            RelativeSizeAxes = Axes.Both,
                            Texture = textures.Get(@"Intro/Triangles/logo-background"),
                            Colour = OsuColour.Gray(0.6f),
                        },
                    };
                }
            }
        }
    }
}
