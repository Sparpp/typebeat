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
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Logging;
using osu.Framework.Platform;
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

        /// <summary>
        /// The beatdrop map's lyrics, laid out round the keyboard and drawn while this screen loads, so that the intro itself
        /// starts without a wait.
        /// </summary>
        private readonly List<TrianglesIntroSequence.LyricLetter> lyricLetters = new List<TrianglesIntroSequence.LyricLetter>();

        public IntroTriangles([CanBeNull] Func<MainMenu> createNextScreen = null)
            : base(createNextScreen)
        {
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, GameHost host)
        {
            try
            {
                prepareLyrics(renderer, host);
            }
            catch (Exception e)
            {
                // The intro then plays with its keyboard alone rather than holding up startup.
                Logger.Log($"The intro's lyrics could not be laid out, so it plays without them: {e.Message}");
                freeLyrics();
            }
        }

        /// <summary>
        /// Lays out the words sung from the keyboard's landing to the reveal as one block of type round the keyboard (see
        /// <see cref="IntroLockup"/>), and draws each letter at the size it lands on screen.
        /// </summary>
        private void prepareLyrics(IRenderer renderer, GameHost host)
        {
            var words = IntroLyrics.Words(BeatdropWords(TrianglesIntroSequence.MENU_LOAD_TIME), TrianglesIntroSequence.LYRICS_START, TrianglesIntroSequence.MENU_LOAD_TIME);

            if (words.Count == 0)
                return;

            var font = IntroLockupFont.Load();

            if (font == null)
                return;

            var stage = new Vector2(IntroLockup.STAGE_WIDTH, IntroLockup.STAGE_HEIGHT);
            var outline = IntroKeyboard.RestOutline(TrianglesIntroSequence.KEYBOARD_WIDTH, stage);
            var letters = IntroLockup.Layout(words.Select(w => string.Concat(w.Select(p => p.Text))).ToList(), font.Glyph, outline, RNG.Next());

            // Drawn at the size they land in this window, up to twice the stage's own size: past that the letters are so large
            // that scaling them up loses nothing, and their pictures would take a lot of memory.
            var window = host.Window?.ClientSize ?? new System.Drawing.Size(1920, 1080);
            float pixelsPerUnit = Math.Clamp(Math.Min(window.Width / stage.X, window.Height / stage.Y), 0.75f, 2);

            foreach (var letter in letters)
            {
                // The upload takes the picture over and frees it once it is on the graphics card.
                var image = font.Draw(letter, pixelsPerUnit, out float x, out float y, out float width, out float height);
                var texture = renderer.CreateTexture(image.Width, image.Height);
                texture.SetData(new TextureUpload(image));

                lyricLetters.Add(new TrianglesIntroSequence.LyricLetter(texture, new RectangleF(x / stage.X, y / stage.Y, width / stage.X, height / stage.Y), startOf(words[letter.Word], letter.Character)));
            }
        }

        /// <summary>
        /// When the piece of <paramref name="word"/> that holds its <paramref name="character"/>th character starts being sung.
        /// </summary>
        private static double startOf(IReadOnlyList<SungWord> word, int character)
        {
            int reached = 0;

            foreach (var piece in word)
            {
                reached += piece.Text.Length;

                if (character < reached)
                    return piece.StartTime;
            }

            return word[^1].StartTime;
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
                    Lyrics = lyricLetters.ToArray(),
                    FreeLyrics = freeLyrics,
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

        /// <summary>
        /// Frees the letters' pictures. The sequence does this as it goes, which is when the menu comes up: this screen stays
        /// under the menu for as long as the game runs, so they cannot wait for it.
        /// </summary>
        private void freeLyrics()
        {
            foreach (var letter in lyricLetters)
                letter.Texture.Dispose();

            lyricLetters.Clear();
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);
            freeLyrics();
        }

        private partial class TrianglesIntroSequence : CompositeDrawable
        {
            private readonly OsuLogo logo;
            private readonly Action showBackgroundAction;
            private OsuSpriteText welcomeText;
            private Box caret;

            private Container stage;
            private IntroKeyboard keyboard;
            private IntroLyricLetter[] lyricLetters;

            public Action LoadMenu;

            /// <summary>
            /// One letter of the lyrics, already drawn.
            /// </summary>
            /// <param name="Texture">The letter, white on clear.</param>
            /// <param name="Area">Where it goes, as fractions of the stage.</param>
            /// <param name="Time">When it appears, on this sequence's clock: when its word, or its syllable of the word, starts
            /// being sung. It then stays to the reveal.</param>
            public readonly record struct LyricLetter(Texture Texture, RectangleF Area, double Time);

            /// <summary>
            /// The beatdrop map's lyrics from <see cref="LYRICS_START"/> to the reveal, laid out round the keyboard.
            /// </summary>
            public IReadOnlyList<LyricLetter> Lyrics = Array.Empty<LyricLetter>();

            /// <summary>
            /// Frees the pictures of <see cref="Lyrics"/>, called once this sequence is gone and nothing draws them any more.
            /// </summary>
            public Action FreeLyrics;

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
                lyricLetters = Lyrics.Select(letter => new IntroLyricLetter
                {
                    Texture = letter.Texture,
                    RelativePositionAxes = Axes.Both,
                    RelativeSizeAxes = Axes.Both,
                    Position = letter.Area.TopLeft,
                    Size = letter.Area.Size,
                    Alpha = 0,
                    AppearsAt = letter.Time,
                }).ToArray();

                InternalChildren = new Drawable[]
                {
                    // The keyboard and the lyrics round it share one 16:9 stage, the shape the lyrics are laid out for, so the
                    // two keep their places against each other in a window of any shape.
                    stage = new Container
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.Both,
                        FillMode = FillMode.Fit,
                        FillAspectRatio = IntroLockup.STAGE_WIDTH / IntroLockup.STAGE_HEIGHT,
                        Children = new Drawable[]
                        {
                            new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Children = lyricLetters,
                            },
                            keyboard = new IntroKeyboard { Alpha = 0, KeyboardWidth = KEYBOARD_WIDTH },
                        },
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
            /// The text goes and the keyboard spins in (frame 54 at 60 fps), and stays to the reveal.
            /// </summary>
            private const double keyboard_spin = 900;

            /// <summary>
            /// How wide the keyboard is in pose 2, as a fraction of the stage.
            /// </summary>
            public const float KEYBOARD_WIDTH = 0.25f;

            /// <summary>
            /// The keyboard lands in pose 2 (frame 79.5). From here to the reveal the beatdrop map's lyrics build up round it:
            /// each word appears when it starts being sung, a word the map splits into syllables one syllable at a time, and
            /// stays. They are laid out beforehand as one block of type that fills the stage and keeps clear of the keyboard
            /// (see <see cref="IntroLockup"/>). With nothing sung, the keyboard is alone.
            /// </summary>
            public const double LYRICS_START = keyboard_spin + IntroKeyboard.SPIN_DURATION;

            /// <summary>
            /// Time (ms from sequence start) at which <see cref="LoadMenu"/> fires, the menu
            /// reveal (frame 180). The intro beatdrop is timed to land exactly here.
            /// </summary>
            public const double MENU_LOAD_TIME = 3000;

            protected override void LoadComplete()
            {
                base.LoadComplete();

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

                    foreach (var letter in lyricLetters)
                    {
                        using (BeginDelayedSequence(letter.AppearsAt))
                            letter.FadeIn();
                    }

                    using (BeginDelayedSequence(MENU_LOAD_TIME))
                    {
                        stage.FadeOut().OnComplete(_ =>
                        {
                            stage.Expire();

                            logo.FadeIn();

                            showBackgroundAction();

                            game.Add(new GameWideFlash());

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
            }

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);
                FreeLyrics?.Invoke();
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
        }
    }
}
