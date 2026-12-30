// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// What the tutorial says and has the player do, in order.
    /// </summary>
    internal static class TutorialScript
    {
        /// <summary>Shown as the player gets to type a line for the first time.</summary>
        public const string YOUR_TURN = "Your turn";

        /// <summary>Shown as they get to do it again, after getting it wrong.</summary>
        public const string TRY_AGAIN = "Try again";

        public static IReadOnlyList<TutorialSection> Sections { get; } = new[]
        {
            new TutorialSection(new[]
            {
                new TutorialCaption("Hello! Welcome to type!beat.", "welcome") { Alone = true },
                new TutorialCaption("type!beat is a rhythm typing game where you type out the lyrics to a song as they're sung.", "game"),
                new TutorialCaption("You earn score by building a high combo and following the singing closely, which puts you up on the leaderboards.", "score") { Focus = TutorialFocus.Score },
                new TutorialCaption("pp (performance points) is awarded by a different formula, based on how difficult your play was to type, and it decides your ranking compared to other players!", "pp") { Focus = TutorialFocus.PerformancePoints },
                new TutorialCaption("As you play, you're judged on how well your typing matches the timing of the singer. This is your \"Accuracy\".", "accuracy") { Focus = TutorialFocus.Accuracy },
                new TutorialCaption("It's checked on the first character of each syllable (±150ms for a Great). The rest of that syllable only needs to be typed while it's still being sung.", "timing"),
                new TutorialCaption("The Hard Rock mod checks every character instead, and the Easy mod makes the timing window wider. You can find mods here.", "mods")
                {
                    Focus = TutorialFocus.Mods,
                    Mods = new Mod[] { new TypeBeatModHardRock(), new TypeBeatModEasy() },
                },
                new TutorialCaption("These are all the mods!", "all-mods") { Focus = TutorialFocus.AllMods },
            }, new TutorialPractice
            {
                Words = new[]
                {
                    word("now", 0, 1400),
                    word("type", 1600, 3000),
                    word("along", 3200, 5400, (1, 4000)),
                    word("with", 5600, 7000),
                    word("me", 7200, 8800),
                },
                GreatsNeeded = 4,
            }),
            new TutorialSection(new[]
            {
                new TutorialCaption("Hold notes are marked with a dash after them. Press and hold the character until the dash fills to the end.", "holds"),
                new TutorialCaption("Letting go early, pressing another key or missing the timing can break your combo.", "hold-mistakes"),
            }, new TutorialPractice
            {
                Words = new[]
                {
                    word("now", 0, 1400),
                    held("hold", 1600, 4600, 1, 1900, 3700),
                    word("on", 4800, 6200),
                    held("tight", 6400, 9400, 1, 6700, 8500),
                },
            }),
            new TutorialSection(new[]
            {
                new TutorialCaption("Freestyle characters let you type anything for them. They generally make a map easier, or allow more free expression.", "freestyle"),
                new TutorialCaption("If you find the glitching animation distracting, you can turn it off in settings.", "freestyle-animation"),
            }, new TutorialPractice
            {
                Words = new[]
                {
                    word("type", 0, 1400),
                    word("anything", 1600, 4200, (2, 2200), (3, 2800)),
                    word(new string(Typeability.FREESTYLE_MARKER, 4), 4400, 6400, (1, 4900), (2, 5400), (3, 5900)),
                },
            }),
            new TutorialSection(new[]
            {
                new TutorialCaption("You can go back and fix a typo with Backspace, Ctrl+Backspace or Ctrl+A.", "typos"),
                new TutorialCaption("Fixing it brings back your combo and erases the miss. It still costs some accuracy, but less than leaving the typo uncorrected.", "typo-cost"),
            }, new TutorialPractice
            {
                Words = new[]
                {
                    word("everyone", 0, 1600, (2, 500), (5, 1000)),
                    word("makes", 1800, 3200),
                    word("mistakes", 6800, 9000, (3, 7600)),
                },
                Typo = ("everyone makes".Length - 1, 'z'),
                ExtraTime = 1500,
            }),
            new TutorialSection(new[]
            {
                new TutorialCaption("Thank you for checking out type!beat! We're on Discord if you have any questions or need help.", "thanks")
                {
                    Alone = true,
                    Link = ("Discord", MenuTipDisplay.DISCORD_URL),
                },
            }),
        };

        private static TimedUnit word(string text, double start, double end, params (int Char, double Time)[] syllables) => new TimedUnit
        {
            Text = text,
            StartTime = start,
            EndTime = end,
            Source = TimingSource.Explicit,
            SyllableSplits = syllables.Select(s => s.Char).ToArray(),
            SyllableBoundaries = syllables.Select(s => s.Time).ToArray(),
        };

        private static TimedUnit held(string text, double start, double end, int heldChar, double holdStart, double holdEnd)
            => word(text, start, end).WithObjects(new WordObjects { Holds = new[] { new WordHold(heldChar, holdStart, holdEnd) } });
    }

    /// <summary>
    /// One thing the tutorial teaches.
    /// </summary>
    /// <param name="Captions">What is said about it, one after the other.</param>
    /// <param name="Practice">The line the game plays meanwhile and the player after that, until they get it right.</param>
    internal sealed record TutorialSection(IReadOnlyList<TutorialCaption> Captions, TutorialPractice? Practice = null);

    /// <summary>
    /// Something the tutorial says, on the screen for as long as that takes.
    /// </summary>
    /// <param name="Text">What it says.</param>
    /// <param name="Voice">The name of the clip in which it is spoken.</param>
    internal sealed record TutorialCaption(string Text, string Voice)
    {
        /// <summary>
        /// What of the game it is about.
        /// </summary>
        public TutorialFocus Focus { get; init; }

        /// <summary>
        /// Whether it is in the middle of the screen, with nothing played.
        /// </summary>
        public bool Alone { get; init; }

        /// <summary>
        /// Mods the text names, in the order it does, which are shown as their icons.
        /// </summary>
        public IReadOnlyList<Mod> Mods { get; init; } = Array.Empty<Mod>();

        /// <summary>
        /// A part of the text that opens a website.
        /// </summary>
        public (string Text, string Url)? Link { get; init; }

        /// <summary>
        /// How long it stays (ms).
        /// </summary>
        /// <param name="voiceLength">How long the clip is (ms), 0 without one. Then it stays for as long as it takes to read.</param>
        public double TimeShown(double voiceLength)
            => (voiceLength > 0 ? voiceLength + 700 : Math.Max(2500, 700 + Text.Length * 62)) + (Link == null ? 0 : 4000);
    }

    internal enum TutorialFocus
    {
        None,
        Score,
        PerformancePoints,
        Accuracy,

        /// <summary>
        /// Song select's button for them, which the player has to click to go on.
        /// </summary>
        Mods,

        /// <summary>
        /// The mods that button opens, for the player to look at until they click.
        /// </summary>
        AllMods,
    }
}
