// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Models;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.ImportLyrics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>The checks before a submission cover every difficulty of the set, and name the one they are about.</summary>
    [TestFixture]
    public class SubmissionSetCheckTest
    {
        private const string uploader = "Some Mapper";

        [Test]
        public void ASetWithoutAProblemPasses()
            => Assert.That(check(difficulty("Easy"), difficulty("Hard")), Is.Null);

        [Test]
        public void EveryDifficultyIsCheckedForItself()
        {
            var empty = difficulty("Hard", lyrics: string.Empty);
            var noLanguage = difficulty("Hard", m => m.Language = BeatmapLanguage.Unspecified);
            var unromanised = difficulty("Hard", lyrics: "[00:01.00]\u9FFF\n", language: BeatmapLanguage.Chinese);
            string refusal = new TypeBeatRuleset().GetSubmissionRefusal(unromanised)!;

            Assert.That(refusal, Is.Not.Null);

            foreach (bool open in new[] { false, true })
            {
                Assert.That(checkBeside(empty, open), Is.EqualTo("Hard: Empty beatmaps cannot be submitted"));
                Assert.That(checkBeside(noLanguage, open), Is.EqualTo("Hard: Set the song's language in Setup first"));
                Assert.That(checkBeside(unromanised, open), Is.EqualTo($"Hard: {refusal}"));
            }

            Assert.That(check(difficulty(string.Empty, lyrics: string.Empty)), Is.EqualTo("Empty beatmaps cannot be submitted"), "a difficulty without a name");
        }

        [Test]
        public void TheSongIsTheSameInEveryDifficulty()
        {
            differs("Title", m => m.Title = "Another");
            differs("Artist", m => m.Artist = "Another");
            differs("Source", m => m.Source = "Another");
            differs("Tags", m => m.Tags = "another");
            differs("Creator", m => m.Author = new RealmUser { Username = "Guest" });
            differs("Language", m => m.Languages = new[] { BeatmapLanguage.English, BeatmapLanguage.Japanese });

            // Neither reaches the server: it trims what it reads, and the names in their own letters are not compared.
            Assert.That(checkBeside(difficulty("Hard", m => m.Title += " "), false), Is.Null);
            Assert.That(checkBeside(difficulty("Hard", m => m.TitleUnicode = "Another"), false), Is.Null);

            static void differs(string field, Action<BeatmapMetadata> change)
                => Assert.That(checkBeside(difficulty("Hard", change), false), Is.EqualTo($"Hard: {field} differs between difficulties; it must be identical across the whole set"));
        }

        [Test]
        public void SomebodyElsesMapIsOnlyCheckedForThePlayersOwnDifficulties()
        {
            // The song is the owner's, and so is its language, which older maps do not state.
            var open = difficulty("Mine", m => (m.Language, m.Author) = (BeatmapLanguage.Unspecified, new RealmUser { Username = "Owner" }));
            var emptyOfOwner = difficulty("Theirs", m => m.Title = "Another", lyrics: string.Empty);
            var emptyOwn = difficulty("Mine too", lyrics: string.Empty);

            Assert.That(checkOwn(open, new[] { open }, emptyOfOwner), Is.Null);
            Assert.That(checkOwn(emptyOfOwner, new[] { open }, open), Is.Null, "with a difficulty of the owner's open");
            Assert.That(checkOwn(open, new[] { open, emptyOwn }, emptyOwn), Is.EqualTo("Mine too: Empty beatmaps cannot be submitted"));
            Assert.That(checkOwn(emptyOwn, Array.Empty<IBeatmap>()), Is.EqualTo("Mine too: Empty beatmaps cannot be submitted"), "before the game knows whose they are");
        }

        [TestCase(uploader, null)]
        [TestCase("some mapper", null)]
        [TestCase(LyricImportExtensions.PLACEHOLDER_CREATOR, null)]
        [TestCase("Somebody Else", "Beatmap creator \"Somebody Else\" does not match the uploader \"Some Mapper\".")]
        [TestCase("", "Beatmap creator \"\" does not match the uploader \"Some Mapper\".")]
        public void TheCreatorIsTheUploader(string creator, string? expected)
        {
            Assert.That(check(by("Easy"), by("Hard")), Is.EqualTo(expected));

            Beatmap by(string name) => difficulty(name, m => m.Author = new RealmUser { Username = creator });
        }

        /// <summary>A new difficulty beside one that is still under the import's placeholder has the uploader's own name already.</summary>
        [Test]
        public void ThePlaceholderCreatorIsTheUploader()
            => Assert.That(checkBeside(difficulty("Hard", m => m.Author = new RealmUser { Username = LyricImportExtensions.PLACEHOLDER_CREATOR }), false), Is.Null);

        private static string? checkBeside(Beatmap changed, bool open)
            => open ? check(changed, difficulty("Easy")) : check(difficulty("Easy"), changed);

        /// <summary>Checks a set with the first difficulty open.</summary>
        private static string? check(params Beatmap[] difficulties)
        {
            var set = new BeatmapSetInfo(difficulties.Select(d => d.BeatmapInfo));
            return SubmissionSetCheck.Check(difficulties[0], set, info => difficulties.Single(d => d.BeatmapInfo.Equals(info)), uploader)?.ToString();
        }

        /// <summary>Checks somebody else's set, of which <paramref name="own"/> are the player's.</summary>
        private static string? checkOwn(Beatmap open, IBeatmap[] own, params Beatmap[] others)
        {
            var difficulties = others.Prepend(open).Distinct().ToArray();
            var set = new BeatmapSetInfo(difficulties.Select(d => d.BeatmapInfo));
            return SubmissionSetCheck.CheckOwn(open, set, info => difficulties.Single(d => d.BeatmapInfo.Equals(info)), info => own.Any(d => d.BeatmapInfo.Equals(info)))?.ToString();
        }

        private static Beatmap difficulty(string name, Action<BeatmapMetadata>? change = null, string lyrics = "[00:01.00]hello world\n",
                                          BeatmapLanguage language = BeatmapLanguage.English)
        {
            var info = new BeatmapInfo(new TypeBeatRuleset().RulesetInfo, new BeatmapDifficulty(), new BeatmapMetadata(new RealmUser { Username = uploader })
            {
                Title = "A Song",
                Artist = "An Artist",
                Language = language,
            }) { DifficultyName = name };

            change?.Invoke(info.Metadata);

            var lines = lyrics.Length > 0 ? LrcParser.Parse(lyrics, language.ToCanonicalName()) : Array.Empty<LyricLine>();

            return new Beatmap
            {
                BeatmapInfo = info,
                HitObjects = lines.Select((line, i) => (Rulesets.Objects.HitObject)new Objects.TypeBeatHitObject { StartTime = line.StartTime, LineIndex = i, Line = line }).ToList(),
            };
        }
    }
}
