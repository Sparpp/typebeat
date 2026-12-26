// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Import;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The Apple Music TTML converter: the &lt;p&gt;/&lt;span&gt; reading, the three time formats,
    /// backing vocals kept off the typed line, and the round trip through the synthesized timing.json into the
    /// loader the editor and the decoder both go through.
    /// </summary>
    [TestFixture]
    public class TtmlParserTest
    {
        /// <summary>An "Abracadabra"-shaped line: five spans with no space between them is ONE word.</summary>
        private const string syllable_timed =
            """
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:itunes="http://music.apple.com/lyric-ttml-internal"
                xmlns:ttm="http://www.w3.org/ns/ttml#metadata" itunes:timing="Word" xml:lang="en">
              <head><metadata>
                <ttm:agent type="person" xml:id="v1"/>
                <iTunesMetadata xmlns="http://music.apple.com/lyric-ttml-internal" leadingSilence="0.140">
                  <audio lyricOffset="0.046" role="spatial"/>
                </iTunesMetadata>
              </metadata></head>
              <body dur="3:43.398">
                <div begin="0.155" end="7.878" itunes:songPart="Intro">
                  <p begin="0.155" end="3.899" itunes:key="L1" ttm:agent="v1"><span begin="0.155" end="0.587">Ab</span><span begin="0.587" end="0.720">ra</span><span begin="0.720" end="0.960">ca</span><span begin="0.960" end="1.176">dab</span><span begin="1.176" end="1.414">ra,</span> <span begin="1.414" end="1.688">ab</span><span begin="1.688" end="1.926">ra</span><span begin="1.926" end="2.144">ca</span><span begin="2.144" end="2.987">dab</span><span begin="2.987" end="3.899">ra</span></p>
                  <p begin="3.985" end="7.878" itunes:key="L2" ttm:agent="v1"><span begin="3.985" end="4.385">Ab</span><span begin="4.385" end="4.518">ra</span></p>
                </div>
              </body>
            </tt>
            """;

        /// <summary>
        /// The line walk recurses once per level of nesting and a stack overflow cannot be caught: a
        /// 14 KB lyrics file of 2,000 nested elements ended the process that read it.
        /// </summary>
        [TestCase("p")]
        [TestCase("span")]
        public void ADeeplyNestedLineDoesNotOverflowTheStack(string element)
        {
            // A small stack instead of a deeper file: the XML reader's own time grows with the square of the depth.
            const int depth = 10000;
            const int stack_size = 256 * 1024;

            string nested = string.Concat(Enumerable.Repeat($"<{element}>", depth)) + "deep" + string.Concat(Enumerable.Repeat($"</{element}>", depth));
            string ttml = line_timed.Replace("So the bar is where I go", "So the bar " + nested);

            bool parsed = false;
            IReadOnlyList<LyricLine> lines = Array.Empty<LyricLine>();

            var thread = new Thread(() => parsed = TtmlParser.TryParse(ttml, out lines, out _), stack_size);
            thread.Start();
            thread.Join();

            Assert.That(parsed, Is.True);
            Assert.That(lines.Select(l => l.RawText), Does.Contain("The club isn't the best place to find a lover"), "the rest of the file is still read");
        }

        /// <summary>A "Shape of You"-shaped document: line timing, no spans, and mm:ss stamps.</summary>
        private const string line_timed =
            """
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:itunes="http://music.apple.com/lyric-ttml-internal"
                xmlns:ttm="http://www.w3.org/ns/ttml#metadata" itunes:timing="Line" xml:lang="en">
              <head><metadata><audio lyricOffset="0.046" role="spatial"/></metadata></head>
              <body dur="3:53.713">
                <div begin="9.731" end="29.942" itunes:songPart="Verse">
                  <p begin="9.731" end="12.105" itunes:key="L1" ttm:agent="v1">The club isn't the best place to find a lover</p>
                  <p begin="12.105" end="14.063" itunes:key="L2" ttm:agent="v1">So the bar is where I go</p>
                </div>
                <div begin="1:10.131" end="1:30.208" itunes:songPart="Chorus">
                  <p begin="1:10.131" end="1:12.610" itunes:key="L3" ttm:agent="v1">Oh I, oh I, oh I, oh I</p>
                </div>
              </body>
            </tt>
            """;

        #region Parsing

        [Test]
        public void AdjacentSpansAreOneWordAndSpacesSeparateWords()
        {
            Assert.That(TtmlParser.TryParse(syllable_timed, out IReadOnlyList<LyricLine> lines, out _), Is.True);
            Assert.That(lines.Count, Is.EqualTo(2));

            LyricLine first = lines[0];

            // Five spans, one word; the literal space between the two runs is the word boundary.
            Assert.That(first.RawText, Is.EqualTo("Abracadabra, abracadabra"));
            Assert.That(first.StartTime, Is.EqualTo(155).Within(0.001));
            Assert.That(first.SingEndTime, Is.EqualTo(3899).Within(0.001));
            Assert.That(first.Units.Count, Is.EqualTo(2), "one unit per whitespace token of the stored lyric");

            var word = first.Units[0];

            Assert.That(word.Text, Is.EqualTo("Abracadabra,"));
            Assert.That(word.Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(word.StartTime, Is.EqualTo(155).Within(0.001));
            Assert.That(word.EndTime, Is.EqualTo(1414).Within(0.001));

            // Four internal syllable starts, cut at the character each syllable begins.
            Assert.That(word.SyllableBoundaries, Is.EqualTo(new[] { 587d, 720d, 960d, 1176d }));
            Assert.That(word.SyllableSplits, Is.EqualTo(new[] { 2, 4, 6, 9 }));
        }

        [Test]
        public void EverySpanLinesUpWithItsUnitText()
        {
            // The split is only meaningful if it is a real cut of the word it is attached to, so the
            // segments the engine will derive from it are pinned to the source syllables.
            TtmlParser.TryParse(syllable_timed, out IReadOnlyList<LyricLine> lines, out _);

            TimedUnit word = lines[0].Units[0];
            IReadOnlyList<string> segments = Gameplay.SyllableSegments.SegmentTexts(word.Text, word.SyllableSplits);

            Assert.That(segments, Is.EqualTo(new[] { "Ab", "ra", "ca", "dab", "ra," }));
        }

        [Test]
        public void BackingVocalsAreNeverTypedAndAreKeptAsBackingVocals()
        {
            const string withBackingVocal =
                """
                <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata"><body><div>
                  <p begin="2:19.958" end="2:23.336"><span begin="2:19.958" end="2:20.489">You</span> <span begin="2:20.489" end="2:20.806">made</span> <span begin="2:20.806" end="2:21.838">heart</span> <span begin="2:21.838" end="2:22.686">ache</span> <span ttm:role="x-bg"><span begin="2:20.363" end="2:20.763">(I</span> <span begin="2:20.763" end="2:21.080">still</span> <span begin="2:21.080" end="2:23.336">see</span></span></p>
                </div></body></tt>
                """;

            // Without the bracket too: the x-bg role alone must keep these words out of the line.
            foreach (string document in new[] { withBackingVocal, withBackingVocal.Replace("(I", "I") })
            {
                Assert.That(TtmlParser.TryParse(document, out IReadOnlyList<LyricLine> lines, out _), Is.True);
                Assert.That(lines.Single().RawText, Is.EqualTo("You made heart ache"));
                Assert.That(lines.Single().Units.Count, Is.EqualTo(4), "a backing vocal never becomes a word the player types");
                Assert.That(lines.Single().BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "I", "still", "see" }), "it is the line's backing vocals (backlog 445)");
            }
        }

        /// <summary>A translation or a romanisation written inside its line is never lyric text, in the line or in its backing vocals.</summary>
        [Test]
        public void TranslationsAndRomanisationsInsideALineAreLeftOut()
        {
            const string annotated =
                """
                <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata"><body><div>
                  <p begin="1.000" end="4.000"><span begin="1.000" end="2.000">hello</span> <span begin="2.000" end="3.000">world</span><span ttm:role="x-bg"><span begin="3.000" end="3.500">(ooh)</span><span ttm:role="x-translation" xml:lang="fr">oh</span></span><span ttm:role="x-translation" xml:lang="fr">bonjour le monde</span><span ttm:role="x-roman">harou</span></p>
                  <p begin="4.000" end="8.000">good night<span ttm:role="x-translation" xml:lang="fr">bonne nuit</span></p>
                </div></body></tt>
                """;

            Assert.That(TtmlParser.TryParse(annotated, out IReadOnlyList<LyricLine> lines, out _), Is.True);
            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { "hello world", "good night" }));
            Assert.That(lines[0].BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "ooh" }));
        }

        [Test]
        public void LineTimedDocumentIsLeftLineLevelAndInterpolated()
        {
            Assert.That(TtmlParser.TryParse(line_timed, out IReadOnlyList<LyricLine> lines, out TtmlParser.TtmlMetadata metadata), Is.True);

            Assert.That(metadata.Timing, Is.EqualTo("Line"));
            Assert.That(lines.Count, Is.EqualTo(3));
            Assert.That(lines[0].RawText, Is.EqualTo("The club isn't the best place to find a lover"));

            // No spans carry times, so there is no word reading to record: the words are the
            // loader's own interpolation across the line, one per token, so the map stays at Line
            // granularity instead of every word after the first collapsing onto a point. The
            // apostrophe survives as a stored mark.
            Assert.That(lines[0].Units.Count, Is.EqualTo(10));
            Assert.That(lines[0].Units[0].StartTime, Is.EqualTo(9731).Within(0.001));
            Assert.That(lines[0].Units.All(u => u.Source == TimingSource.Interpolated), Is.True);
            Assert.That(lines[0].Units.All(u => u.SyllableBoundaries.Count == 0), Is.True);
            Assert.That(lines[0].Units.All(u => u.EndTime > u.StartTime), Is.True, "interpolated words keep a real span each");
            Assert.That(TypeBeatEditorOperations.InferGranularity(lines), Is.EqualTo(TimingGranularity.Line));

            // A mm:ss stamp is the same instant as its seconds form: 1:10.131 == 70131 ms.
            Assert.That(lines[2].StartTime, Is.EqualTo(70131).Within(0.001));
        }

        [Test]
        public void TimesParseInAllThreeForms()
        {
            Assert.That(TtmlParser.TryParseTimestamp("0.155", out double seconds), Is.True);
            Assert.That(TtmlParser.TryParseTimestamp("1:00.331", out double minutes), Is.True);
            Assert.That(TtmlParser.TryParseTimestamp("1:02:03.500", out double hours), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(seconds, Is.EqualTo(155).Within(0.001));
                Assert.That(minutes, Is.EqualTo(60331).Within(0.001));
                Assert.That(hours, Is.EqualTo(3723500).Within(0.001));
                Assert.That(TtmlParser.TryParseTimestamp("", out _), Is.False);
                Assert.That(TtmlParser.TryParseTimestamp("garbage", out _), Is.False);
                Assert.That(TtmlParser.TryParseTimestamp("-1", out _), Is.False);
            });
        }

        [Test]
        public void MetadataIsReportedAndNotBakedIn()
        {
            TtmlParser.TryParse(syllable_timed, out IReadOnlyList<LyricLine> lines, out TtmlParser.TtmlMetadata metadata);

            Assert.Multiple(() =>
            {
                Assert.That(metadata.Timing, Is.EqualTo("Word"));
                Assert.That(metadata.LeadingSilenceMs, Is.EqualTo(140).Within(0.001));
                Assert.That(metadata.LyricOffsetMs, Is.EqualTo(46).Within(0.001));
                Assert.That(metadata.SongEndMs, Is.EqualTo(223398).Within(0.001));

                // The document's own timeline is what the lines carry: neither the leading silence
                // nor the lyric offset is silently added to it.
                Assert.That(lines[0].StartTime, Is.EqualTo(155).Within(0.001));
            });
        }

        [Test]
        public void OffsetMovesLinesWordsAndBoundariesTogether()
        {
            TtmlParser.TryParse(syllable_timed, out IReadOnlyList<LyricLine> lines, out _, offsetMs: -140);

            Assert.That(lines[0].StartTime, Is.EqualTo(15).Within(0.001));
            Assert.That(lines[0].EndTime, Is.EqualTo(lines[1].StartTime).Within(0.001));
            Assert.That(lines[0].Units[0].StartTime, Is.EqualTo(15).Within(0.001));
            Assert.That(lines[0].Units[0].SyllableBoundaries, Is.EqualTo(new[] { 447d, 580d, 820d, 1036d }));

            // Char splits are indices: a shift cannot invalidate one.
            Assert.That(lines[0].Units[0].SyllableSplits, Is.EqualTo(new[] { 2, 4, 6, 9 }));
        }

        [Test]
        public void LinesAreSealedAgainstTheNextStart()
        {
            TtmlParser.TryParse(syllable_timed, out IReadOnlyList<LyricLine> lines, out _);

            Assert.That(lines[0].EndTime, Is.EqualTo(lines[1].StartTime).Within(0.001));

            // The last line runs to the document's stated end (or a bounded tail past its own sung
            // end), exactly as the timing.json loader would seal it. Its sung end is the <p>'s own
            // end (7.878s), which is what the tail is measured from.
            Assert.That(lines[^1].SingEndTime, Is.EqualTo(7878).Within(0.001));
            Assert.That(lines[^1].EndTime, Is.EqualTo(7878 + TimingJsonLoader.LAST_LINE_TAIL_MS).Within(0.001));
        }

        [Test]
        public void ContentlessLinesAreDroppedAndSpannedOver()
        {
            const string withPunctuationOnlyLine =
                """
                <tt><body><div>
                  <p begin="1.0" end="2.0">real one</p>
                  <p begin="2.0" end="3.0">...</p>
                  <p begin="3.0" end="4.0">real two</p>
                </div></body></tt>
                """;

            TtmlParser.TryParse(withPunctuationOnlyLine, out IReadOnlyList<LyricLine> lines, out _);

            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { "real one", "real two" }));
            Assert.That(lines[0].EndTime, Is.EqualTo(3000).Within(0.001), "the dropped line's span belongs to the line before it");
        }

        [Test]
        public void NonTtmlIsRejectedRatherThanThrowing()
        {
            Assert.Multiple(() =>
            {
                Assert.That(TtmlParser.TryParse("<html><body>hi</body></html>", out _, out _), Is.False);
                Assert.That(TtmlParser.TryParse("not xml at all", out _, out _), Is.False);
                Assert.That(TtmlParser.TryParse("<tt><body>", out _, out _), Is.False, "malformed XML");
                Assert.That(TtmlParser.TryParse("<tt><body><div><p>no stamps at all here</p></div></body></tt>", out _, out _), Is.False,
                    "a line nothing can place in time is not lyric timing");
                Assert.That(TtmlParser.TryParse("<tt><body><div><p>fine</p></div></body></tt>", out _, out _), Is.False);
                Assert.That(TtmlParser.TryParse("", out _, out _), Is.False);
            });
        }

        [Test]
        public void LooksLikeTtmlRecognisesTheRootAndNotAMereNamespaceHit()
        {
            Assert.Multiple(() =>
            {
                Assert.That(TtmlParser.LooksLikeTtml(syllable_timed), Is.True);
                Assert.That(TtmlParser.LooksLikeTtml("<?xml version=\"1.0\"?><tt xmlns=\"http://www.w3.org/ns/ttml\"/>"), Is.True);
                Assert.That(TtmlParser.LooksLikeTtml("<?xml version=\"1.0\"?>\n<!-- subtitles -->\n<tt:tt xmlns:tt=\"http://www.w3.org/ns/ttml\"/>"), Is.True);
                Assert.That(TtmlParser.LooksLikeTtml("<ttm:agent/>"), Is.False);
                Assert.That(TtmlParser.LooksLikeTtml("<html><tt:tt/></html>"), Is.False);
                Assert.That(TtmlParser.LooksLikeTtml("[00:01.00] hello\n[00:03.00] world"), Is.False);
                Assert.That(TtmlParser.LooksLikeTtml("hello world"), Is.False);
                Assert.That(TtmlParser.LooksLikeTtml("<html xmlns=\"http://www.w3.org/ns/ttml\"/>"), Is.False, "the namespace alone is not a tt root");
                Assert.That(TtmlParser.LooksLikeTtml(""), Is.False);
                Assert.That(TtmlParser.IsTtmlFile("song.ttml"), Is.True);
                Assert.That(TtmlParser.IsTtmlFile("song.TTML"), Is.True);
                Assert.That(TtmlParser.IsTtmlFile("song.lrc"), Is.False);
            });
        }

        /// <summary>A file that states no end, or one that is only where the singing ends, still gives its last line a tail to be typed in.</summary>
        [TestCase("")]
        [TestCase(" dur=\"14.063\"")]
        public void TheLastLineKeepsItsTailWhenTheFileEndsWithTheSinging(string dur)
        {
            string ttml = $"<tt><body{dur}><p begin=\"9.731\" end=\"12.105\">one two</p><p begin=\"12.105\" end=\"14.063\">three four</p></body></tt>";

            Assert.That(TtmlParser.TryParse(ttml, out var lines, out _), Is.True);
            Assert.That(lines[^1].EndTime, Is.EqualTo(14063 + TimingJsonLoader.LAST_LINE_TAIL_MS).Within(0.001));

            Assert.That(TimingJsonLoader.TryParse(LyricMapImporter.SynthesizeTimingJsonFromTtml(ttml)!, out var imported), Is.True);
            Assert.That(imported[^1].EndTime, Is.EqualTo(lines[^1].EndTime));
        }

        [Test]
        public void LinesGroupedBySingerComeOutInTimeOrder()
        {
            const string ttml = "<tt><body dur=\"20\"><div><p begin=\"1\" end=\"2\">one</p><p begin=\"5\" end=\"6\">three</p></div>"
                                + "<div><p begin=\"3\" end=\"4\">two</p><p begin=\"7\" end=\"8\">four</p></div></body></tt>";

            Assert.That(TtmlParser.TryParse(ttml, out var lines, out _), Is.True);
            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { "one", "two", "three", "four" }));
            Assert.That(lines.All(l => l.EndTime > l.StartTime), Is.True);
        }

        /// <summary>The other times TTML allows: a number with its unit, and a length instead of an end.</summary>
        [Test]
        public void TimesWithAUnitAndLengthsAreRead()
        {
            Assert.That(new[] { "12.5s", "1500ms", "2m", "1h" }.Select(t => TtmlParser.TryParseTimestamp(t, out double ms) ? ms : -1), Is.EqualTo(new[] { 12500.0, 1500, 120000, 3600000 }));
            Assert.That(new[] { "s", "12.5x", "-1s", "1:2s" }.Any(t => TtmlParser.TryParseTimestamp(t, out _)), Is.False);

            const string ttml = "<tt><body><p begin=\"1s\" dur=\"2.5s\">one two</p><p begin=\"4\" end=\"6\"><span begin=\"4\" dur=\"500ms\">three</span> <span begin=\"5\" end=\"6\">four</span></p></body></tt>";

            Assert.That(TtmlParser.TryParse(ttml, out var lines, out _), Is.True);
            Assert.That(lines[0].SingEndTime, Is.EqualTo(3500));
            Assert.That(lines[1].Units[0].EndTime, Is.EqualTo(4500));
        }

        /// <summary>A word outside the spans takes the room between its neighbours, rather than the whole line, which pushed every later word to the line's end.</summary>
        [Test]
        public void AnUntimedWordLeavesTheTimedOnesWhereTheyAre()
        {
            static IEnumerable<(string, double, double)> unitsOf(string line)
            {
                Assert.That(TtmlParser.TryParse($"<tt><body><p begin=\"1\" end=\"5\">{line}</p></body></tt>", out var lines, out _), Is.True);
                return lines.Single().Units.Select(u => (u.Text, u.StartTime, u.EndTime));
            }

            Assert.That(unitsOf("<span begin=\"1\" end=\"1.5\">Hello</span> - big <span begin=\"3.5\" end=\"4\">world</span> now"), Is.EqualTo(new[]
            {
                ("Hello", 1000.0, 1500.0), ("-", 1500, 2000), ("big", 2000, 3500), ("world", 3500, 4000), ("now", 4000, 5000),
            }));

            // The same for a word that states only where it starts.
            Assert.That(unitsOf("<span begin=\"1\">Hello</span> <span begin=\"3\">world</span>"), Is.EqualTo(new[] { ("Hello", 1000.0, 3000.0), ("world", 3000, 5000) }));
        }

        /// <summary>The words of one timed span share its time by their letters. With the whole span each, all but the first ended up on its end.</summary>
        [Test]
        public void TheWordsOfOneSpanShareItsTime()
        {
            foreach (string text in new[] { "big world go", "big world<br/>go", " big <span>world</span> go" })
            {
                Assert.That(unitsOf($"<p begin=\"1\" end=\"5\"><span begin=\"1\" end=\"5\">{text}</span></p>"), Is.EqualTo(new[]
                {
                    ("big", 1000.0, 2200.0), ("world", 2200, 4200), ("go", 4200, 5000),
                }), text);
            }

            // The end of a word and the word after it.
            Assert.That(unitsOf("<p begin=\"1\" end=\"4\"><span begin=\"1\" end=\"2\">hel</span><span begin=\"2\" end=\"4\">lo my</span></p>"),
                Is.EqualTo(new[] { ("hello", 1000.0, 3000.0), ("my", 3000, 4000) }));
        }

        [Test]
        public void ALineWithoutTimesEndsWithItsLastWord()
        {
            Assert.That(unitsOf("<p><span begin=\"1\" end=\"2\">one</span> <span begin=\"6\" end=\"7\">two</span> <span begin=\"8\" end=\"9\">three</span></p>"),
                Is.EqualTo(new[] { ("one", 1000.0, 2000.0), ("two", 6000, 7000), ("three", 8000, 9000) }));
        }

        private static IEnumerable<(string, double, double)> unitsOf(string paragraph)
        {
            Assert.That(TtmlParser.TryParse($"<tt><body>{paragraph}</body></tt>", out var lines, out _), Is.True);
            return lines.Single().Units.Select(u => (u.Text, u.StartTime, u.EndTime));
        }

        [TestCase("hello there<br/>my friend")]
        [TestCase("<span begin=\"1\" end=\"4\">hello there<br/>my friend</span>")]
        public void ALineBreakSeparatesWords(string line)
        {
            string ttml = $"<tt xmlns:ttm=\"http://www.w3.org/ns/ttml#metadata\"><body><p begin=\"1\" end=\"4\">{line}<span ttm:role=\"x-bg\">oh<br/>yeah</span></p></body></tt>";

            Assert.That(TtmlParser.TryParse(ttml, out var lines, out _), Is.True);
            Assert.That(lines.Single().RawText, Is.EqualTo("hello there my friend"));
            Assert.That(lines.Single().BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "oh", "yeah" }));
        }

        #endregion

        #region Through the timing.json the map is actually built from

        [Test]
        public void SynthesizedTimingJsonSurvivesTheLoaderRoundTrip()
        {
            string? timing = LyricMapImporter.SynthesizeTimingJsonFromTtml(syllable_timed);
            Assert.That(timing, Is.Not.Null);

            Assert.That(TimingJsonLoader.TryParse(timing!, out IReadOnlyList<LyricLine> lines), Is.True);

            Assert.That(lines.Count, Is.EqualTo(2));
            Assert.That(lines[0].RawText, Is.EqualTo("Abracadabra, abracadabra"));
            Assert.That(lines[0].Units[0].SyllableSplits, Is.EqualTo(new[] { 2, 4, 6, 9 }));
            Assert.That(lines[0].Units[0].SyllableBoundaries, Is.EqualTo(new[] { 587d, 720d, 960d, 1176d }));
            Assert.That(TypeBeatEditorOperations.InferGranularity(lines), Is.EqualTo(TimingGranularity.Syllable));
        }

        /// <summary>
        /// A line-timed TTML states no word times, so its words are interpolated exactly as an
        /// LRC's are, and since backlog 363 (CHOICE B) the import syllabifies them the same way: a
        /// line with a polysyllabic word writes words[] with that word's natural syllables, which
        /// moves the map to Syllable granularity. The interpolated word spans themselves are what
        /// the line-shaped document would have decoded to.
        /// </summary>
        [Test]
        public void LineTimedTtmlIsSyllabifiedLikeAnLrc()
        {
            string? timing = LyricMapImporter.SynthesizeTimingJsonFromTtml(line_timed);
            Assert.That(timing, Is.Not.Null);
            Assert.That(TimingJsonLoader.TryParse(timing!, out IReadOnlyList<LyricLine> lines), Is.True);
            Assert.That(TtmlParser.TryParseRaw(line_timed, out IReadOnlyList<LyricLine> raw, out _), Is.True);

            Assert.That(lines[0].Units.Count, Is.EqualTo(10));
            Assert.That(lines[0].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(raw[0].Units.Select(u => (u.StartTime, u.EndTime))));

            bool anySubdivided = lines.Any(l => l.Units.Any(u => u.SyllableBoundaries.Count > 0));
            Assert.That(anySubdivided, Is.True, "the fixture has a polysyllabic word");
            Assert.That(TypeBeatEditorOperations.InferGranularity(lines), Is.EqualTo(TimingGranularity.Syllable));

            foreach (var unit in lines.SelectMany(l => l.Units))
            {
                var expected = ImportSyllables.NaturalSubdivision(unit.Text, unit.StartTime, unit.EndTime);
                Assert.That(unit.SyllableSplits, Is.EqualTo(expected?.Splits ?? Array.Empty<int>()), unit.Text);
            }
        }

        [Test]
        public void SynthesizedDocumentCarriesTheSplitChars()
        {
            string timing = LyricMapImporter.SynthesizeTimingJsonFromTtml(syllable_timed)!;

            using var document = JsonDocument.Parse(timing);
            JsonElement firstWord = document.RootElement.GetProperty("lines")[0].GetProperty("words")[0];

            Assert.That(firstWord.GetProperty("text").GetString(), Is.EqualTo("Abracadabra,"));
            Assert.That(firstWord.GetProperty("split_chars").EnumerateArray().Select(e => e.GetInt32()), Is.EqualTo(new[] { 2, 4, 6, 9 }));
            Assert.That(firstWord.GetProperty("syllables").GetArrayLength(), Is.EqualTo(5));
            Assert.That(firstWord.GetProperty("syllables")[0].GetProperty("text").GetString(), Is.EqualTo("Ab"));
        }

        [Test]
        public void UnusableTtmlSynthesizesNothing()
        {
            Assert.That(LyricMapImporter.SynthesizeTimingJsonFromTtml("<html><body/></html>"), Is.Null);
            Assert.That(LyricMapImporter.SynthesizeTimingJsonFromTtml(""), Is.Null);
        }

        [Test]
        public void ImportPipelineUsesTtmlTimingWithoutAnAligner()
        {
            string audio = Path.Combine(Path.GetTempPath(), $"tb_ttml_audio_{Guid.NewGuid():N}.mp3");
            File.WriteAllBytes(audio, new byte[16]);

            try
            {
                (var result, string? timing) = LyricMapImporter.ProduceTimingJsonAsync(
                    audio, syllable_timed, "Lady Gaga", "Abracadabra",
                    configuredLyricLabPath: null,
                    startDirectories: new[] { Path.GetTempPath() },
                    progress: _ => { },
                    token: System.Threading.CancellationToken.None).GetAwaiter().GetResult();

                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(timing, Is.Not.Null);

                Assert.That(TimingJsonLoader.TryParse(timing!, out IReadOnlyList<LyricLine> lines), Is.True);
                Assert.That(lines[0].Units[0].SyllableSplits, Is.EqualTo(new[] { 2, 4, 6, 9 }));
                Assert.That(TypeBeatEditorOperations.InferGranularity(lines), Is.EqualTo(TimingGranularity.Syllable),
                    "the TTML's own word timing is used instead of the LRC fallback");
            }
            finally
            {
                File.Delete(audio);
            }
        }

        #endregion

        #region The shipped examples

        [Test]
        public void ShippedTtmlExamplesConvert()
        {
            string? dir = ttmlDirectory();

            if (dir == null)
                StandaloneMaps.MissingFixture("No ttml/ examples directory found (set TYPEBEAT_TTML_DIR); skipping the real-file pin.");

            foreach (string file in Directory.EnumerateFiles(dir, "*.ttml"))
            {
                string content = File.ReadAllText(file);
                string? timing = LyricMapImporter.SynthesizeTimingJsonFromTtml(content);
                string name = Path.GetFileName(file);

                Assert.That(timing, Is.Not.Null, $"{name} converted");
                Assert.That(TimingJsonLoader.TryParse(timing!, out IReadOnlyList<LyricLine> lines), Is.True, $"{name} parsed back");
                Assert.That(lines.Count, Is.GreaterThan(10), $"{name} produced lines");
                Assert.That(lines.All(l => l.Units.Count > 0), Is.True, $"{name} gave every line its words");
                Assert.That(lines.All(l => l.Units.All(u => u.EndTime > u.StartTime)), Is.True,
                    $"{name}: no word collapsed onto a point");

                // The parser's own reading and the document an import stores must agree line for
                // line, because the editor applies the former and a saved map stores the latter.
                TtmlParser.TryParse(content, out IReadOnlyList<LyricLine> direct, out _);
                Assert.That(direct.Count, Is.EqualTo(lines.Count), $"{name}: same line count both ways");

                // Non-decreasing in time and never inside out.
                Assert.That(lines.Zip(lines.Skip(1)).All(p => p.First.EndTime <= p.Second.StartTime + 0.001), Is.True, name);
                Assert.That(lines.All(l => l.SingEndTime >= l.StartTime), Is.True, name);

                // A word-timed document must keep its granularity; a line-timed one has none to
                // keep, and lands on the loader's line shape (the same as an .lrc import).
                TtmlParser.TryParse(content, out _, out TtmlParser.TtmlMetadata metadata);

                bool wordTimed = metadata.Timing is "Word" or "Syllable";

                if (wordTimed)
                {
                    Assert.That(TypeBeatEditorOperations.InferGranularity(lines), Is.Not.EqualTo(TimingGranularity.Line), name);
                    Assert.That(lines.SelectMany(l => l.Units).All(u => u.Source == TimingSource.Explicit), Is.True, name);
                }
            }
        }

        /// <summary>
        /// The examples directory: an explicit override first (mirroring <c>StandaloneMaps</c>),
        /// otherwise the repo's own ttml/ folder found by walking up from the test assembly.
        /// </summary>
        private static string? ttmlDirectory()
        {
            string? configured = Environment.GetEnvironmentVariable("TYPEBEAT_TTML_DIR");

            if (!string.IsNullOrEmpty(configured))
                return Directory.Exists(configured) ? configured : null;

            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "ttml");

                if (Directory.Exists(candidate) && Directory.EnumerateFiles(candidate, "*.ttml").Any())
                    return candidate;
            }

            return null;
        }

        #endregion
    }
}
