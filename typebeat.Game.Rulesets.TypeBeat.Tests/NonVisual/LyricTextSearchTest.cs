// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class LyricTextSearchTest
    {
        [TestCase("love", false, false, false, new[] { 2, 10 })]
        [TestCase("love", true, false, false, new[] { 10 })]
        [TestCase("love", false, true, false, new[] { 2 })]
        [TestCase("lo.e", false, false, false, new int[0])]
        [TestCase("lo.e", false, false, true, new[] { 2, 10 })]
        [TestCase("^i|s$", false, false, true, new[] { 0, 15 })]
        // An empty match is nothing to go to.
        [TestCase("x*", false, false, true, new int[0])]
        public void TestMatches(string query, bool matchCase, bool wholeWord, bool useRegex, int[] expected)
            => Assert.That(LyricTextSearch.MatchesIn(LyricTextSearch.Compile(query, matchCase, wholeWord, useRegex)!, "I Love my lovers").Select(m => m.Index),
                Is.EqualTo(expected));

        [Test]
        public void TestWholeWordEndsAtPunctuation()
            => Assert.That(LyricTextSearch.MatchesIn(LyricTextSearch.Compile("oh", false, true, false)!, "oh, ohh (oh)").Select(m => m.Index), Is.EqualTo(new[] { 0, 9 }));

        // Without a pipe, however a word is divided.
        [TestCase("dont", false, new[] { 2, 7, 12, 17 })]
        // With one, only as it is.
        [TestCase("do|nt", false, new[] { 7, 17 })]
        [TestCase("DON|T", false, new[] { 12 })]
        [TestCase("d|ont", false, new int[0])]
        [TestCase("do|nt", true, new[] { 7, 17 })]
        // Next to the match there may be others, unless they are searched for.
        [TestCase("on", false, new[] { 3, 8, 13, 18 })]
        [TestCase("o|n", false, new[] { 8, 18 })]
        [TestCase("do|", false, new[] { 7, 17 })]
        [TestCase("|nt", false, new[] { 9, 19 })]
        [TestCase("|", false, new int[0])]
        // In an expression it means "or".
        [TestCase("I|you", false, new[] { 0 }, true)]
        public void TestSearchingWithPipes(string query, bool wholeWord, int[] expected, bool useRegex = false)
            => Assert.That(LyricTextSearch.MatchesIn(LyricTextSearch.Compile(query, false, wholeWord, useRegex)!, "I dont do|nt don|t do=**|nt").Select(m => m.Index), Is.EqualTo(expected));

        [Test]
        public void TestSearchingWithPipesFindsAMatchBehindOneDividedElsewhere()
            => Assert.That(LyricTextSearch.MatchesIn(LyricTextSearch.Compile("na|na", false, false, false)!, "nana|na").Select(m => m.Index), Is.EqualTo(new[] { 2 }));

        [Test]
        public void TestAnEscapedPipeIsACharacter()
            => Assert.That(LyricTextSearch.MatchesIn(LyricTextSearch.Compile(@"a\|b|c", false, false, false)!, @"a\|bc a\|b|c").Select(m => m.Index), Is.EqualTo(new[] { 6 }));

        [TestCase("")]
        [TestCase("(")]
        [TestCase("a)(b")]
        public void TestNothingToSearchFor(string query) => Assert.That(LyricTextSearch.Compile(query, false, true, true), Is.Null);

        // Kept: the pipes outside the match, and those where the old and the new text are alike.
        [TestCase("I di|sap|pear", 0, 1, "We", "We di|sap|pear")]
        [TestCase("col|or me", 0, 5, "colour", "col|our me")]
        [TestCase("wait|ing on", 0, 7, "waitin", "wait|in on")]
        [TestCase("be|cause of", 0, 7, "'cause", "'cause of")]
        // As long as each other: kept by place.
        [TestCase("ba|by", 0, 4, "honk", "ho|nk")]
        // Never a piece with nothing to type.
        [TestCase("so|rry be|cause", 8, 5, "'em", "so|rry be|'em")]
        [TestCase("a|way", 0, 1, "'", "'way")]
        // Inside one piece.
        [TestCase("fri|ed eggs", 3, 2, "day", "fri|day eggs")]
        // A pipe whose letters are gone goes too.
        [TestCase("fri|ed eggs", 3, 2, "", "fri eggs")]
        [TestCase("fri|ed eggs", 0, 3, "", "ed eggs")]
        [TestCase("a|b|c d", 1, 1, "", "a|c d")]
        // Pipes in the replacement say where the cuts are.
        [TestCase("fri|ed eggs", 0, 5, "f|ried", "f|ried eggs")]
        [TestCase("any-more", 3, 1, "|", "any|more")]
        [TestCase("because", 0, 2, "be|", "be|cause")]
        // And the holds stay, unless it has some too.
        [TestCase("do=**|nt", 0, 4, "don|t", "do=**n|t")]
        [TestCase("dont=", 0, 4, "don|t", "don|t=")]
        [TestCase("do=*|nt", 0, 4, "do=**n|t", "do=**n|t")]
        // Hold marks stay with their letter, and go with it.
        [TestCase("lo=**ve you", 0, 4, "Love", "Lo=**ve you")]
        [TestCase("lo=**ve you", 5, 3, "me", "lo=**ve me")]
        [TestCase("lo=**ve you", 1, 1, "i", "li=**ve you")]
        [TestCase("lo=**ve you", 0, 4, "hate it", "hate it you")]
        // Across words, and into the backing vocals.
        [TestCase("a|way now (oh oh)", 2, 5, "y no", "a|wy now (oh oh)")]
        [TestCase("now (oh oh)", 5, 2, "ah", "now (ah oh)")]
        public void TestReplace(string boxText, int start, int length, string replacement, string expected)
            => Assert.That(LyricTextSearch.Replace(boxText, start, length, replacement), Is.EqualTo(expected));

        [TestCase("do|nt", "don|t", "I don|t")]
        [TestCase("do|nt", "dont", "I dont")]
        [TestCase("do|nt", "did not", "I did not")]
        [TestCase("do|", "don|", "I don|nt")]
        [TestCase("|nt", "|es", "I do|es")]
        [TestCase("o|n", "on|", "I don|t")]
        public void TestReplacingASearchWithPipes(string query, string replacement, string expected)
        {
            var search = LyricTextSearch.Compile(query, false, false, false)!;
            Assert.That(LyricTextSearch.ReplaceMatches("I do|nt", search, LyricTextSearch.MatchesIn(search, "I do|nt"), _ => replacement), Is.EqualTo(expected));
        }

        [TestCase("love", "hate", "hate")]
        [TestCase("Love", "hate", "Hate")]
        [TestCase("LOVE", "hate", "HATE")]
        [TestCase("lOVE", "Hate", "hate")]
        [TestCase("12", "Hate", "Hate")]
        public void TestPreserveCase(string match, string replacement, string expected)
            => Assert.That(LyricTextSearch.ReplacementFor(LyricTextSearch.Compile(match, true, false, false)!.Expression.Match(match), replacement, false, true), Is.EqualTo(expected));

        [TestCase(true, "you and me")]
        [TestCase(false, "$2 and $1")]
        public void TestGroupsAreForExpressions(bool useRegex, string expected)
            => Assert.That(LyricTextSearch.ReplacementFor(LyricTextSearch.Compile("(me) and (you)", false, false, true)!.Expression.Match("me and you"), "$2 and $1", useRegex, false), Is.EqualTo(expected));
    }
}
