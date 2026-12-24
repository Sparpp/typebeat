// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// End-to-end behavioural invariants for the difficulty v20 and v21 reworks:
    /// holds (short fast holds > long static holds), freestyle (anti-cheese vs patterned/interleaved),
    /// unified rhythm (no cross-break stitching, hold-release syncopation), and typability-based
    /// local repetition (asymmetric credit without global proportion distortion).
    /// </summary>
    [TestFixture]
    public class DifficultyReworkTest
    {
        private static LyricLine makeLine(double start, params (string text, double durMs, double stepMs, WordHold? hold)[] words)
        {
            var units = new List<TimedUnit>(words.Length);
            double t = start;

            foreach (var (text, dur, step, hold) in words)
            {
                var objects = hold.HasValue ? new WordObjects { Holds = new[] { hold.Value } } : WordObjects.None;
                units.Add(new TimedUnit { Text = text, StartTime = t, EndTime = t + dur, Objects = objects });
                t += step;
            }

            return new LyricLine
            {
                RawText = string.Join(' ', words.Select(w => w.text)),
                StartTime = start,
                EndTime = t,
                SingEndTime = t,
                Units = units,
            };
        }

        [Test]
        public void ShortFastHoldsAddMoreDifficultyThanLongSlowStaticHold()
        {
            string[] pool = { "flame", "river", "cider", "amber", "otter", "nudge", "vivid", "query" };

            var fastPlain = new List<LyricLine>();
            var fastShortHolds = new List<LyricLine>();

            for (int l = 0; l < 4; l++)
            {
                double s = l * 2000;
                var plainWords = new (string, double, double, WordHold?)[4];
                var heldWords = new (string, double, double, WordHold?)[4];

                for (int w = 0; w < 4; w++)
                {
                    string txt = pool[(l * 4 + w) % pool.Length];
                    double ws = s + w * 450;
                    plainWords[w] = (txt, 450, 450, null);
                    heldWords[w] = (txt, 450, 450, new WordHold(txt.Length - 1, ws + 310, ws + 410));
                }

                fastPlain.Add(makeLine(s, plainWords));
                fastShortHolds.Add(makeLine(s, heldWords));
            }

            // A slow line with a single 6-second static hold should gain very little over the same line without a hold.
            var slowPlain = new[] { makeLine(0, ("hold", 6000, 6000, null)) };
            var slowLongHold = new[] { makeLine(0, ("hold", 6000, 6000, new WordHold(3, 0, 6000))) };

            double fastGain = LyricDifficulty.Compute(fastShortHolds) - LyricDifficulty.Compute(fastPlain);
            double slowGain = LyricDifficulty.Compute(slowLongHold) - LyricDifficulty.Compute(slowPlain);

            Assert.Multiple(() =>
            {
                Assert.That(fastGain, Is.GreaterThan(0.10), "short fast holds must add meaningful difficulty");
                Assert.That(slowGain, Is.LessThan(0.10), "a single long static hold in a slow section must not inflate SR");
                Assert.That(fastGain, Is.GreaterThan(slowGain), "short fast holds must outweigh a slow static hold");
            });
        }

        [Test]
        public void PatternedAndHoldFreestyleOutratesUniformFreestyleSpam()
        {
            // Steady uniform freestyle spam (160ms/key, no holds, no rhythm changes).
            var spamUnits = new List<TimedUnit>();
            for (int i = 0; i < 48; i++)
                spamUnits.Add(new TimedUnit { Text = "&", StartTime = i * 160, EndTime = i * 160 + 140 });

            var spamMap = new[]
            {
                new LyricLine
                {
                    RawText = string.Join(' ', Enumerable.Repeat("&", 48)),
                    StartTime = 0,
                    EndTime = 48 * 160,
                    SingEndTime = 48 * 160,
                    Units = spamUnits,
                },
            };

            // Syncopated freestyle pattern with short holds over the same total span.
            var patternUnits = new List<TimedUnit>();
            double t = 0;
            double[] iois = { 120, 120, 260, 110, 150, 220 };
            for (int i = 0; i < 48; i++)
            {
                double dt = iois[i % iois.Length];
                bool held = i % 3 == 2;
                var objs = held
                    ? new WordObjects { Holds = new[] { new WordHold(0, t, t + dt - 40) } }
                    : WordObjects.None;
                patternUnits.Add(new TimedUnit { Text = "&", StartTime = t, EndTime = t + dt - 10, Objects = objs });
                t += dt;
            }

            var patternMap = new[]
            {
                new LyricLine
                {
                    RawText = string.Join(' ', Enumerable.Repeat("&", 48)),
                    StartTime = 0,
                    EndTime = t,
                    SingEndTime = t,
                    Units = patternUnits,
                },
            };

            var spamRes = LyricDifficulty.ComputeDetail(spamMap);
            var patRes = LyricDifficulty.ComputeDetail(patternMap);

            Assert.Multiple(() =>
            {
                Assert.That(spamRes.ComplexityLoad, Is.LessThan(0.01), "uniform freestyle spam should carry near-zero rhythm load");
                Assert.That(patRes.ComplexityLoad, Is.GreaterThan(1.0), "syncopated freestyle with holds should register real rhythm load");
                Assert.That(patRes.Stars, Is.GreaterThan(spamRes.Stars + 0.5), "syncopated freestyle + holds must rate clearly above uniform spam");
            });
        }

        [Test]
        public void CrossBreakSilenceDoesNotCreatePhantomRhythmLoad()
        {
            static LyricLine[] buildWithGap(double lineGapMs)
            {
                var lines = new List<LyricLine>();
                double t = 0;

                for (int l = 0; l < 6; l++)
                {
                    lines.Add(makeLine(t,
                        ("alpha", 300, 300, null),
                        ("bravo", 300, 300, null),
                        ("delta", 300, 300, null),
                        ("omega", 300, 300, null)));
                    t += 1200 + lineGapMs;
                }

                return lines.ToArray();
            }

            var smallBreak = LyricDifficulty.ComputeDetail(buildWithGap(1500));
            var hugeBreak = LyricDifficulty.ComputeDetail(buildWithGap(15000));

            Assert.Multiple(() =>
            {
                Assert.That(smallBreak.ComplexityLoad, Is.LessThan(1e-6), "uniform lines separated by a break > 900ms have zero rhythm load");
                Assert.That(hugeBreak.ComplexityLoad, Is.LessThan(1e-6), "a 15-second instrumental break must not stitch rhythm across lines");
            });
        }

        [Test]
        public void RepetitionNerfsRepeatedHardSectionWithoutNerfingUniqueHardSectionBehindEasyFiller()
        {
            string[] hardUniqueLines =
            {
                "zephyr quartz sphinx jukebox",
                "awkward fjord nymph rhythm",
                "oxygen kayak glyph wizard",
                "sphinx quartz zephyr jukebox",
                "cryptic waltz pixel banquet",
                "myriad quartz velvet cipher",
            };

            static LyricLine[] makeSeq(IEnumerable<(string text, double wordMs)> seq)
            {
                var result = new List<LyricLine>();
                double t = 0;

                foreach (var (text, wordMs) in seq)
                {
                    string[] toks = text.Split(' ');
                    var units = toks.Select((tok, i) => new TimedUnit
                    {
                        Text = tok,
                        StartTime = t + i * wordMs,
                        EndTime = t + (i + 1) * wordMs,
                    }).ToArray();

                    double span = toks.Length * wordMs;
                    result.Add(new LyricLine { RawText = text, StartTime = t, EndTime = t + span, SingEndTime = t + span, Units = units });
                    t += span + 100;
                }

                return result.ToArray();
            }

            // Map A: 6 unique fast hard lines.
            var uniqueHard = makeSeq(hardUniqueLines.Select(s => (s, 260.0)));
            // Map B: the SAME single hard line repeated 6 times at identical speed.
            var repeatedHard = makeSeq(Enumerable.Repeat((hardUniqueLines[0], 260.0), 6));
            // Map C1: 24 slow REPEATED easy filler lines + the 6 unique fast hard lines.
            var repeatedEasyFillerThenHard = makeSeq(
                Enumerable.Repeat(("the cat sat on", 900.0), 24)
                          .Concat(hardUniqueLines.Select(s => (s, 260.0))));
            // Map C2: 24 slow UNIQUE easy filler lines at identical speed + the same 6 unique fast hard lines.
            string[] uniqueEasyFillers =
            {
                "the cat sat on", "one day we ran", "she had a red", "his dog can run",
                "our sun is hot", "all men are new", "big car on road", "old hat in box",
                "new pen on bed", "two cups of tea", "far out at sea", "low wind in sky",
                "ten boys in row", "any man can see", "top hill by bay", "dry oak and ash",
                "wet mud on mat", "fun day at zoo", "sad owl at eve", "hot pie on pan",
                "dim sun at end", "shy fox in den", "raw nut in pod", "mad ant on log",
            };
            var uniqueEasyFillerThenHard = makeSeq(
                uniqueEasyFillers.Select(s => (s, 900.0))
                                 .Concat(hardUniqueLines.Select(s => (s, 260.0))));

            double srUniqueHard = LyricDifficulty.Compute(uniqueHard);
            double srRepeatedHard = LyricDifficulty.Compute(repeatedHard);
            double srRepFillerAndHard = LyricDifficulty.Compute(repeatedEasyFillerThenHard);
            double srUniqFillerAndHard = LyricDifficulty.Compute(uniqueEasyFillerThenHard);

            // The same six lines with the repetition rules switched off, so only the repeats can differ.
            static double withoutRepetition(LyricLine[] map) => LyricDifficulty.RateChunked(map, 1, false, LyricDifficulty.ShippedScores,
                ChunkedEndurance.Live with { rep_typ_strength = 0, rep_typ_loop_strength = 0, rep_grace = 1e9 }).Report.Stars;

            Assert.Multiple(() =>
            {
                Assert.That(srRepeatedHard, Is.LessThan(withoutRepetition(repeatedHard)), "repeating the hard section 6 times must reduce SR via typability relief & length credit");
                Assert.That(srUniqueHard, Is.EqualTo(withoutRepetition(uniqueHard)).Within(srUniqueHard * 0.005), "lines that barely repeat must keep their rating");
                Assert.That(srRepFillerAndHard, Is.EqualTo(srUniqFillerAndHard).Within(srUniqFillerAndHard * 0.05),
                    "repeating slow easy filler must not slash a unique hard section's SR the way a global proportion cut did");
            });
        }

        [Test]
        public void FreestyleCharactersAreExcludedFromTypabilityAndRepetition()
        {
            // Repeating the same freestyle pattern 12 times must have zero typability applied and no repetition penalty.
            var repeatedFs = Enumerable.Range(0, 12).Select(i =>
            {
                double s = i * 800;
                return makeLine(s, ("&", 180, 200, null), ("&", 180, 200, null), ("&", 180, 200, null), ("&", 180, 200, null));
            }).ToArray();

            var fsDetail = LyricDifficulty.ComputeDetail(repeatedFs);

            // Adding freestyle tokens to a hard-text map must not change TypabilityMeanZ or TypabilityScoredFraction.
            var textOnly = new[] { makeLine(0, ("zephyr", 600, 600, null), ("quartz", 600, 600, null)) };
            var textPlusFs = new[] { makeLine(0, ("zephyr", 600, 600, null), ("quartz", 600, 600, null), ("&&&&", 600, 600, null)) };

            var textDetail = LyricDifficulty.ComputeDetail(textOnly);
            var mixedDetail = LyricDifficulty.ComputeDetail(textPlusFs);

            Assert.Multiple(() =>
            {
                Assert.That(fsDetail.TypabilityApplied, Is.False, "pure freestyle maps must not score typability");
                Assert.That(fsDetail.TypabilityMeanZ, Is.EqualTo(0).Within(1e-12));
                Assert.That(fsDetail.UniqueMemorizableCharacters, Is.EqualTo(0).Within(1e-12));
                Assert.That(mixedDetail.TypabilityMeanZ, Is.EqualTo(textDetail.TypabilityMeanZ).Within(1e-9),
                    "freestyle tokens on a mixed line must not dilute or alter text typability mean Z");
                Assert.That(mixedDetail.TypabilityScoredFraction, Is.EqualTo(textDetail.TypabilityScoredFraction).Within(1e-9),
                    "freestyle tokens must not dilute typability scored fraction");
            });
        }

        [Test]
        public void PolyglotTypabilityHandlesJapaneseShortestRomajiAccentedLatinAndCyrillic()
        {
            Mod[] pg = { new TypeBeatModPolyglot() };

            // 1. Japanese Polyglot scores the actual continuous spaceless keystroke stream (harder than
            //    artificially spaced text due to cross-word bigrams and no spacebar resets) while avoiding
            //    a naive single-super-word jargon cliff.
            var jpLine = new LyricLine
            {
                RawText = "Anata no koe ga michishirube",
                Original = "あなたの声が道しるべ",
                StartTime = 1000,
                EndTime = 5000,
                SingEndTime = 4500,
                Units = new[]
                {
                    new TimedUnit { Text = "Anata", Original = "あなた", StartTime = 1000, EndTime = 1800 },
                    new TimedUnit { Text = "no", Original = "の", StartTime = 1800, EndTime = 2200 },
                    new TimedUnit { Text = "koe", Original = "声", StartTime = 2200, EndTime = 2800 },
                    new TimedUnit { Text = "ga", Original = "が", StartTime = 2800, EndTime = 3200 },
                    new TimedUnit { Text = "michishirube", Original = "道しるべ", StartTime = 3200, EndTime = 4500 },
                },
            };
            var jpPg = PolyglotDifficulty.LinesFor(new[] { jpLine }, pg, "japanese");
            var jpPgDetail = LyricDifficulty.ComputeDetail(jpPg);
            TypabilityIndex.TryScore("anatanokoegamitisirube", out var rawSpacelessScore);
            TypabilityIndex.TryScore("anata no koe ga mitisirube", out var spacedScore);
            Assert.Multiple(() =>
            {
                Assert.That(jpPgDetail.TypabilityMeanZ, Is.GreaterThan(TypabilityIndex.SoftClampZ(rawSpacelessScore.Z)),
                    "continuous Japanese PG must not collapse all the way into the raw spaceless super-word cliff");
                Assert.That(jpPgDetail.TypabilityMeanZ, Is.LessThan(TypabilityIndex.SoftClampZ(spacedScore.Z)),
                    "continuous Japanese PG must rate less typable than artificially spaced romaji");
            });

            // 2. Accented Latin (and combining marks) scores identical typability z to its unaccented ASCII equivalent.
            var plainLatin = new LyricLine
            {
                RawText = "corazon cafe uber tsit",
                StartTime = 1000,
                EndTime = 5000,
                SingEndTime = 4500,
                Units = new[]
                {
                    new TimedUnit { Text = "corazon", StartTime = 1000, EndTime = 2000 },
                    new TimedUnit { Text = "cafe", StartTime = 2000, EndTime = 2800 },
                    new TimedUnit { Text = "uber", StartTime = 2800, EndTime = 3600 },
                    new TimedUnit { Text = "tsit", StartTime = 3600, EndTime = 4500 },
                },
            };
            var accentedLatin = new LyricLine
            {
                RawText = "corazon cafe uber tsit",
                Original = "corazón café über tsi\u030Dt",
                StartTime = 1000,
                EndTime = 5000,
                SingEndTime = 4500,
                Units = new[]
                {
                    new TimedUnit { Text = "corazon", Original = "corazón", StartTime = 1000, EndTime = 2000 },
                    new TimedUnit { Text = "cafe", Original = "café", StartTime = 2000, EndTime = 2800 },
                    new TimedUnit { Text = "uber", Original = "über", StartTime = 2800, EndTime = 3600 },
                    new TimedUnit { Text = "tsit", Original = "tsi\u030Dt", StartTime = 3600, EndTime = 4500 },
                },
            };
            var plainDetail = LyricDifficulty.ComputeDetail(new[] { plainLatin });
            var accentedPg = PolyglotDifficulty.LinesFor(new[] { accentedLatin }, pg, "spanish");
            var accentedDetail = LyricDifficulty.ComputeDetail(accentedPg);
            Assert.That(accentedDetail.TypabilityMeanZ, Is.EqualTo(plainDetail.TypabilityMeanZ).Within(1e-9),
                "accented Latin characters must score identical typability to their unaccented equivalents");

            // 3. Cyrillic Polyglot uses physical JCUKEN biomechanics with Cyrillic vowels and neutral bigram baseline.
            var ruEasy = new LyricLine
            {
                RawText = "a ty pomnish kak my",
                Original = "а ты помнишь как мы",
                StartTime = 1000,
                EndTime = 4000,
                SingEndTime = 3800,
                Units = new[]
                {
                    new TimedUnit { Text = "a", Original = "а", StartTime = 1000, EndTime = 1300 },
                    new TimedUnit { Text = "ty", Original = "ты", StartTime = 1300, EndTime = 1800 },
                    new TimedUnit { Text = "pomnish", Original = "помнишь", StartTime = 1800, EndTime = 2800 },
                    new TimedUnit { Text = "kak", Original = "как", StartTime = 2800, EndTime = 3300 },
                    new TimedUnit { Text = "my", Original = "мы", StartTime = 3300, EndTime = 3800 },
                },
            };
            var ruHard = new LyricLine
            {
                RawText = "vstrechay rassvet otkroy glaza",
                Original = "встречай рассвет открой глаза",
                StartTime = 1000,
                EndTime = 4000,
                SingEndTime = 3800,
                Units = new[]
                {
                    new TimedUnit { Text = "vstrechay", Original = "встречай", StartTime = 1000, EndTime = 1800 },
                    new TimedUnit { Text = "rassvet", Original = "рассвет", StartTime = 1800, EndTime = 2500 },
                    new TimedUnit { Text = "otkroy", Original = "открой", StartTime = 2500, EndTime = 3200 },
                    new TimedUnit { Text = "glaza", Original = "глаза", StartTime = 3200, EndTime = 3800 },
                },
            };
            var ruEasyPg = LyricDifficulty.ComputeDetail(PolyglotDifficulty.LinesFor(new[] { ruEasy }, pg, "russian"));
            var ruHardPg = LyricDifficulty.ComputeDetail(PolyglotDifficulty.LinesFor(new[] { ruHard }, pg, "russian"));
            Assert.Multiple(() =>
            {
                Assert.That(ruEasyPg.TypabilityApplied, Is.True);
                Assert.That(ruHardPg.TypabilityApplied, Is.True);
                Assert.That(ruEasyPg.TypabilityMeanZ, Is.GreaterThan(ruHardPg.TypabilityMeanZ),
                    "fluid alternating Cyrillic must score more typable on JCUKEN than consonant-heavy Cyrillic");
                Assert.That(ruEasyPg.TypabilityMeanZ, Is.InRange(-0.5, 1.0));
            });

            // 4. Song select Complexity bar reflects Polyglot text when the mod is applied.
            var map = new TypeBeatBeatmap { BeatmapInfo = new BeatmapInfo { Status = BeatmapOnlineStatus.Ranked } };
            map.Metadata.Language = BeatmapLanguage.Russian;
            map.HitObjects.Add(new TypeBeatHitObject { Line = ruEasy, StartTime = 1000 });
            string nomodComplexity = map.GetStatistics().Single(s => s.Name.ToString() == "Complexity").Content;
            new TypeBeatModPolyglot().ApplyToBeatmap(map);
            string polyglotComplexity = map.GetStatistics().Single(s => s.Name.ToString() == "Complexity").Content;
            Assert.That(polyglotComplexity, Is.Not.EqualTo(nomodComplexity),
                "Song select Complexity bar must update when Polyglot changes the typed script");
        }

        [Test]
        public void FastSameKeyDoubleTapsRetainPhysicalDemandUnderRepetition()
        {
            // Compare fast repeated "doo doo doo doo" (50% same-key double taps) against fast repeated
            // alternating "don don don don" (0% double taps) at the same character rate.
            LyricLine[] makeRepeated(string word, double wordMs) => Enumerable.Range(0, 16).Select(i =>
            {
                double s = i * (wordMs * 4 + 100);
                return makeLine(s, (word, wordMs, wordMs, null), (word, wordMs, wordMs, null),
                    (word, wordMs, wordMs, null), (word, wordMs, wordMs, null));
            }).ToArray();

            // Fast (~75ms/char): same-key double-taps hit the physical single-finger reset ceiling.
            double fastDouble = LyricDifficulty.Compute(makeRepeated("doo", 225));
            double fastAlt = LyricDifficulty.Compute(makeRepeated("don", 225));

            // Slow (~250ms/char): same-key double-tap surcharge decays away.
            double slowDouble = LyricDifficulty.Compute(makeRepeated("doo", 750));
            double slowAlt = LyricDifficulty.Compute(makeRepeated("don", 750));

            Assert.Multiple(() =>
            {
                Assert.That(fastDouble, Is.GreaterThan(fastAlt), "fast same-key double taps must rate harder than alternating strokes at the same speed");
                Assert.That(fastDouble / fastAlt, Is.GreaterThan(slowDouble / slowAlt),
                    "the double-tap speed limit must matter proportionally more at high speed than slow speed");
            });
        }

        [Test]
        public void AHeldFreestyleSlotTouchesNeitherTypabilityNorRepetition()
        {
            var plain = LyricDifficulty.ComputeDetail(new[] { makeLine(0, ("rhythm", 600, 600, null), ("&", 400, 400, null), ("me", 400, 400, null)) });
            var held = LyricDifficulty.ComputeDetail(new[] { makeLine(0, ("rhythm", 600, 600, null), ("&", 400, 400, new WordHold(0, 600, 900)), ("me", 400, 400, null)) });

            Assert.Multiple(() =>
            {
                Assert.That(held.Stars, Is.GreaterThan(plain.Stars), "the hold itself counts");
                Assert.That(held.TypabilityMeanZ, Is.EqualTo(plain.TypabilityMeanZ).Within(1e-12));
                Assert.That(held.TypabilityScoredFraction, Is.EqualTo(plain.TypabilityScoredFraction).Within(1e-12));
                Assert.That(held.UniqueMemorizableCharacters, Is.EqualTo(plain.UniqueMemorizableCharacters));
            });
        }

        [Test]
        public void JapanesePolyglotDoesNotInflateRhythmWindowsOrEmbeddedEnglish()
        {
            var pg = new Mod[] { new TypeBeatModPolyglot() };

            // 1. Pure Japanese line: PG has fewer keypresses (no spaces + shorter romaji like "si"/"tu")
            //    and must rate lower than romanized NM without inflating rhythm or giving free HR SR.
            var jpLine = new LyricLine
            {
                RawText = "boku o tsuretette shimikonde shimau mae ni",
                Original = "僕を連れてって浸み込んでしまう前に",
                StartTime = 1000,
                EndTime = 4200,
                SingEndTime = 4000,
                Units = new[]
                {
                    new TimedUnit { Text = "boku", Original = "僕", StartTime = 1000, EndTime = 1300 },
                    new TimedUnit { Text = "o", Original = "を", StartTime = 1350, EndTime = 1600 },
                    new TimedUnit { Text = "tsuretette", Original = "連れてって", StartTime = 1700, EndTime = 2300 },
                    new TimedUnit { Text = "shimikonde", Original = "浸み込んで", StartTime = 2350, EndTime = 3150 },
                    new TimedUnit { Text = "shimau", Original = "しまう", StartTime = 3200, EndTime = 3650 },
                    new TimedUnit { Text = "mae", Original = "前", StartTime = 3700, EndTime = 3900 },
                    new TimedUnit { Text = "ni", Original = "に", StartTime = 3900, EndTime = 4000 },
                },
            };

            var nm = LyricDifficulty.ComputeDetail(new[] { jpLine });
            var pgLines = PolyglotDifficulty.LinesFor(new[] { jpLine }, pg, "japanese");
            var pgRes = LyricDifficulty.ComputeDetail(pgLines);
            var pgHrRes = LyricDifficulty.ComputeDetail(pgLines, 1.0, false, LyricDifficulty.Live, LyricDifficulty.JudgementArm.HardRock);

            Assert.Multiple(() =>
            {
                Assert.That(pgRes.Cells, Is.LessThan(nm.Cells), "Japanese PG needs fewer keypresses than romanized NM");
                Assert.That(pgRes.Stars, Is.LessThan(nm.Stars), "fewer keypresses on Japanese PG must not inflate SR above NM");
                Assert.That(pgRes.ComplexityMultiplier, Is.LessThan(nm.ComplexityMultiplier + 0.05),
                    "Japanese PG must not create phantom per-keystroke rhythm inflation");
                Assert.That(pgHrRes.Stars, Is.EqualTo(pgRes.Stars).Within(1e-9),
                    "HR does not tighten Japanese kana timing windows in gameplay, so pure-Japanese PG HR adds no SR");
            });

            // 2. Embedded English line on a Japanese map must stay coalesced as whole words (not 1-char segments).
            var mixedLine = new LyricLine
            {
                RawText = "doryoku mirai a beautiful star",
                Original = "努力未来 a beautiful star",
                StartTime = 1000,
                EndTime = 4000,
                SingEndTime = 3800,
                Units = new[]
                {
                    new TimedUnit { Text = "doryoku", Original = "努力", StartTime = 1000, EndTime = 1600 },
                    new TimedUnit { Text = "mirai", Original = "未来", StartTime = 1600, EndTime = 2100 },
                    new TimedUnit { Text = "a", StartTime = 2200, EndTime = 2400 },
                    new TimedUnit { Text = "beautiful", StartTime = 2400, EndTime = 3200 },
                    new TimedUnit { Text = "star", StartTime = 3200, EndTime = 3800 },
                },
            };
            var mixedPg = PolyglotDifficulty.LinesFor(new[] { mixedLine }, pg, "japanese");
            var mixedWords = LyricDifficulty.BuildWords(mixedPg, 1.0, false);
            Assert.That(mixedWords.Any(w => w.Token == "beautiful"), Is.True,
                "embedded English words in a Japanese map must remain whole words rather than single-character segments");
        }

        [Test]
        public void HardRockScalesWithProportionOfAddedTimingWindows()
        {
            // Fully subdivided (1-char words -> 100% point-timed on NM -> 0 added HR timing windows).
            var allPoint = new[]
            {
                makeLine(0, ("a", 200, 250, null), ("b", 200, 250, null), ("c", 200, 250, null),
                    ("d", 200, 250, null), ("e", 200, 250, null), ("f", 200, 250, null),
                    ("g", 200, 250, null), ("h", 200, 250, null)),
            };

            // Un-subdivided long words (~17% NM window density -> ~83% added HR timing windows).
            var unsubdivided = new[]
            {
                makeLine(0, ("wonderful", 900, 1000, null), ("mountains", 900, 1000, null),
                    ("whispered", 900, 1000, null), ("something", 900, 1000, null)),
            };

            double allPointNm = LyricDifficulty.Compute(allPoint, 1.0, false, LyricDifficulty.Live, LyricDifficulty.JudgementArm.None);
            double allPointHr = LyricDifficulty.Compute(allPoint, 1.0, false, LyricDifficulty.Live, LyricDifficulty.JudgementArm.HardRock);

            double unsubNm = LyricDifficulty.Compute(unsubdivided, 1.0, false, LyricDifficulty.Live, LyricDifficulty.JudgementArm.None);
            double unsubHr = LyricDifficulty.Compute(unsubdivided, 1.0, false, LyricDifficulty.Live, LyricDifficulty.JudgementArm.HardRock);

            Assert.Multiple(() =>
            {
                Assert.That(allPointHr, Is.EqualTo(allPointNm).Within(1e-9),
                    "a map already 100% point-timed on NM gains zero HR boost");
                Assert.That(unsubHr / unsubNm, Is.GreaterThan(1.07),
                    "an un-subdivided map gains a substantial proportional HR SR boost");
            });
        }

        [Test]
        public void LocalTypabilityRepetitionSoftensRepeatedLines()
        {
            string[] repeatedTexts = Enumerable.Repeat("zephyr quartz sphinx jukebox", 12).ToArray();
            string[] uniqueTexts =
            {
                "zephyr quartz sphinx jukebox",
                "bright velvet harbor lantern",
                "silver canyon meadow bridge",
                "crimson kettle orchard shadow",
                "marble compass winter signal",
                "golden pebble cedar mirror",
                "purple anchor thunder willow",
                "copper kettle forest canyon",
                "velvet ribbon summer harbor",
                "amber lantern crystal valley",
                "scarlet feather mountain river",
                "cobalt whistle autumn meadow",
            };

            var repeatedMap = lyrics(repeatedTexts);
            var uniqueMap = lyrics(uniqueTexts);

            var repDetail = LyricDifficulty.ComputeDetail(repeatedMap);
            var uniqDetail = LyricDifficulty.ComputeDetail(uniqueMap);

            // Repeated passages lift local typability z and discount length-bonus credit. Nothing is cut from the
            // finished rating.
            double rateChunkedStars = LyricDifficulty.RateChunked(repeatedMap, 1, false, LyricDifficulty.ShippedScores, ChunkedEndurance.Live).Report.Stars;

            Assert.Multiple(() =>
            {
                Assert.That(repDetail.Stars, Is.EqualTo(rateChunkedStars).Within(1e-12), "ComputeDetail matches RateChunked");
                Assert.That(repDetail.TypabilityMeanZ, Is.GreaterThan(LyricDifficulty.ComputeDetail(lyrics(new[] { repeatedTexts[0] })).TypabilityMeanZ),
                    "repeated occurrences lift local typability z (cognitive relief)");
                Assert.That(repDetail.UniqueMemorizableCharacters, Is.LessThan(uniqDetail.UniqueMemorizableCharacters),
                    "repeated map carries far fewer unique memorizable characters for FL/RE");
            });
        }

        [TestCase("japanese", "kodoku", "孤独", "michishirube", "道しるべ")]
        [TestCase("spanish", "corazon", "corazón", "jamas", "jamás")]
        public void RepeatedLinesAreEasedUnderPolyglotToo(string language, string first, string firstOriginal, string second, string secondOriginal)
        {
            LyricLine[] repeated(int count) => Enumerable.Range(0, count).Select(l => new LyricLine
            {
                RawText = $"{first} {second}",
                Original = $"{firstOriginal} {secondOriginal}",
                StartTime = l * 2000,
                EndTime = l * 2000 + 1900,
                SingEndTime = l * 2000 + 1900,
                Units = new[]
                {
                    new TimedUnit { Text = first, Original = firstOriginal, StartTime = l * 2000, EndTime = l * 2000 + 900 },
                    new TimedUnit { Text = second, Original = secondOriginal, StartTime = l * 2000 + 950, EndTime = l * 2000 + 1900 },
                },
            }).ToArray();

            double meanZ(double strength) => LyricDifficulty.RateChunked(PolyglotDifficulty.LinesFor(repeated(30), new Mod[] { new TypeBeatModPolyglot() }, language), 1, false,
                LyricDifficulty.ShippedScores, ChunkedEndurance.Live with { rep_typ_strength = strength, rep_typ_loop_strength = strength }).TypabilityMeanZ;

            Assert.That(meanZ(0.5), Is.GreaterThan(meanZ(0) + 0.05));
        }

        [Test]
        public void SplittingALyricOverMoreLinesDoesNotChangeItsRating()
        {
            string[] words = { "never", "gonna", "give", "you", "up", "never", "gonna", "let", "you", "down", "making", "every", "single", "line", "break", "fast" };

            LyricLine[] buildSplit(int wordsPerLine, double gapMs)
            {
                var lines = new List<LyricLine>();
                double t = 0;

                for (int i = 0; i < words.Length; i += wordsPerLine)
                {
                    var slice = words.Skip(i).Take(wordsPerLine).ToArray();
                    var units = new List<TimedUnit>();
                    double ls = t;

                    for (int w = 0; w < slice.Length; w++)
                    {
                        units.Add(new TimedUnit { Text = slice[w], StartTime = t, EndTime = t + 350 });
                        t += 350 + (w == slice.Length - 1 ? gapMs : 100);
                    }

                    lines.Add(new LyricLine { RawText = string.Join(" ", slice), Units = units, StartTime = ls, EndTime = units[^1].EndTime, SingEndTime = units[^1].EndTime });
                }

                return lines.ToArray();
            }

            var oneLine = LyricDifficulty.ComputeDetail(buildSplit(words.Length, 100));

            Assert.Multiple(() =>
            {
                foreach (int wordsPerLine in new[] { 1, 2, 4, 8 })
                {
                    var split = LyricDifficulty.ComputeDetail(buildSplit(wordsPerLine, 100));
                    Assert.That(split.Stars, Is.EqualTo(oneLine.Stars).Within(1e-9), $"{wordsPerLine} words a line: the line break costs what the space did");
                    Assert.That(split.TypabilityMeanZ, Is.EqualTo(oneLine.TypabilityMeanZ).Within(1e-9), $"{wordsPerLine} words a line: typability reads across the break");
                }

                Assert.That(LyricDifficulty.Compute(buildSplit(1, 2500)), Is.LessThan(oneLine.Stars), "a real pause between lines still makes the map easier");
            });
        }

        [Test]
        public void TextThatIsNearlyAllOneLoopIsEasedMoreThanOrdinaryRepetition()
        {
            string[] verse =
            {
                "bright velvet harbor lantern", "silver canyon meadow bridge", "crimson kettle orchard shadow", "marble compass winter signal",
                "golden pebble cedar mirror", "purple anchor thunder willow", "copper whistle forest canyon", "scarlet feather mountain river",
            };
            string[] chorus = Enumerable.Repeat("dancing under neon lights", 30).ToArray();

            static double eased(string[] texts, double loopStrength) => LyricDifficulty.Compute(lyrics(texts))
                                                                        / LyricDifficulty.RateChunked(lyrics(texts), 1, false, LyricDifficulty.ShippedScores,
                                                                            ChunkedEndurance.Live with { rep_typ_loop_strength = loopStrength }).Report.Stars;

            double ordinary = ChunkedEndurance.Live.rep_typ_strength;

            Assert.Multiple(() =>
            {
                Assert.That(eased(chorus, ordinary), Is.LessThan(0.999), "a map that is nothing but one loop gets extra relief");
                Assert.That(eased(verse.Concat(chorus).ToArray(), ordinary), Is.EqualTo(1).Within(1e-9), "a repeated chorus between verses does not");
            });
        }

        [Test]
        public void SpeedingUpAHoldMapNeverSuddenlyMakesItEasier()
        {
            string[] pool = { "flame", "river", "cider", "amber", "otter", "nudge", "vivid", "query" };

            // Each word's last letter is held until 80 ms before the next word, so its release passes from a separate
            // action to part of the next press somewhere between 1.0x and 1.8x.
            var map = Enumerable.Range(0, 12).Select(l => makeLine(l * 1800, Enumerable.Range(0, 4).Select(w =>
            {
                string text = pool[(l * 4 + w) % pool.Length];
                double start = l * 1800 + w * 450;
                return (text, 450.0, 450.0, (WordHold?)new WordHold(text.Length - 1, start + 250, start + 370));
            }).ToArray())).ToArray();

            // With a single cut-off between the two cases this map lost 11% of its rating between 1.23x and 1.24x.
            double highest = 0;

            for (int percent = 80; percent <= 180; percent++)
            {
                double stars = LyricDifficulty.Compute(map, percent / 100.0);
                Assert.That(stars, Is.GreaterThan(highest * 0.99), $"the rating fell by {percent}% speed");
                highest = Math.Max(highest, stars);
            }
        }

        [Test]
        public void EmptyMapsRateZeroWithoutDifficultCharacters()
        {
            foreach (var map in new[] { Array.Empty<LyricLine>(), new[] { new LyricLine { RawText = "", StartTime = 0, EndTime = 1000, SingEndTime = 1000, Units = Array.Empty<TimedUnit>() } } })
            {
                var rating = LyricDifficulty.ComputeDetail(map);
                Assert.That(rating.Stars, Is.Zero);
                Assert.That(rating.DifficultCharacters, Is.Zero);
            }
        }

        [Test]
        public void AnEasyIntroAddsFewDifficultCharacters()
        {
            string[] hard = { "cryptic rhythm sprints", "jagged quartz glyphs", "swirling phantom sparks", "bright velvet harbor", "marble compass winter", "copper whistle forest" };
            string[] easy = { "slow walk home", "warm rain falls", "soft wind blows", "calm sky turns", "long road leads", "quiet night rests" };

            static LyricLine[] build(IEnumerable<(string text, double wordMs)> items)
            {
                var lines = new List<LyricLine>();
                double t = 0;

                foreach (var (text, wordMs) in items)
                {
                    lines.Add(makeLine(t, text.Split(' ').Select(w => (w, wordMs, wordMs, (WordHold?)null)).ToArray()));
                    t += 3 * wordMs + 100;
                }

                return lines.ToArray();
            }

            var hardPart = Enumerable.Range(0, 60).Select(i => (hard[i % hard.Length], 350.0)).ToList();
            var hardOnly = LyricDifficulty.ComputeDetail(build(hardPart));
            var withIntro = LyricDifficulty.ComputeDetail(build(Enumerable.Range(0, 20).Select(i => (easy[i % easy.Length], 1500.0)).Concat(hardPart)));

            Assert.That(withIntro.DifficultCharacters - hardOnly.DifficultCharacters, Is.LessThan(0.3 * (withIntro.Cells - hardOnly.Cells)));
        }

        [Test]
        public void PriorEffortNervesWeightsLateBurstAboveOpeningBurstAndStaysMonotonic()
        {
            string[] burstTexts =
            {
                "cryptic rhythm sprints across keyboard",
                "jagged quartz glyphs blaze through",
                "swirling phantom sparks collide fast",
            };

            string[] fillerPool =
            {
                "slow walk home today", "warm rain falls down", "soft wind blows near", "calm sky turns blue",
                "long road leads back", "quiet night rests now", "bright moon shines on", "deep sea sleeps still",
                "sweet song plays low", "old clock ticks slow", "green hill stands tall", "white cloud drifts past",
            };

            static LyricLine[] buildSequence(IEnumerable<(string text, double wordMs)> items, double startOffsetMs = 0)
            {
                var lines = new List<LyricLine>();
                double t = startOffsetMs;

                foreach (var (text, wordMs) in items)
                {
                    string[] toks = text.Split(' ');
                    var units = toks.Select((tok, i) => new TimedUnit
                    {
                        Text = tok,
                        StartTime = t + i * wordMs,
                        EndTime = t + (i + 1) * wordMs,
                    }).ToArray();

                    double span = toks.Length * wordMs;
                    lines.Add(new LyricLine { RawText = text, StartTime = t, EndTime = t + span, SingEndTime = t + span, Units = units });
                    t += span + 200;
                }

                return lines.ToArray();
            }

            var fillerItems = Enumerable.Range(0, 60).Select(i => (fillerPool[i % fillerPool.Length], 500.0)).ToList();
            var burstItems = burstTexts.Select(b => (b, 200.0)).ToList();

            var burstAtStart = buildSequence(burstItems.Concat(fillerItems));
            var burstAtEnd = buildSequence(fillerItems.Concat(burstItems));
            var burstAfterSilence = buildSequence(burstItems.Concat(fillerItems), startOffsetMs: 120000);
            var steadyBase = buildSequence(fillerItems.Take(20));
            var steadyExtended = buildSequence(fillerItems.Take(40));

            double srStart = LyricDifficulty.Compute(burstAtStart);
            double srEnd = LyricDifficulty.Compute(burstAtEnd);
            double srSilence = LyricDifficulty.Compute(burstAfterSilence);
            double srSteadyBase = LyricDifficulty.RateChunked(steadyBase, 1, false, LyricDifficulty.NoScores, ChunkedEndurance.Live).Report.Stars;
            double srSteadyExt = LyricDifficulty.RateChunked(steadyExtended, 1, false, LyricDifficulty.NoScores, ChunkedEndurance.Live).Report.Stars;

            Assert.Multiple(() =>
            {
                Assert.That(srEnd, Is.GreaterThan(srStart * 1.03),
                    "a burst reached after 1,200+ chars of prior material must rate noticeably higher than the same burst at the start");
                Assert.That(srSilence, Is.EqualTo(srStart).Within(1e-9),
                    "leading instrumental silence must not add prior-effort nerves credit");
                Assert.That(srSteadyExt, Is.GreaterThan(srSteadyBase),
                    "continuing at the same pace must strictly raise star rating under causal prior-effort weighting");
            });
        }

        private static LyricLine[] lyrics(IEnumerable<string> texts) => texts.Select((text, l) =>
        {
            string[] words = text.Split(' ');
            double start = l * 2000, step = 2000.0 / words.Length;

            return new LyricLine
            {
                RawText = text,
                StartTime = start,
                EndTime = start + 2000,
                SingEndTime = start + 2000,
                Units = words.Select((word, i) => new TimedUnit { Text = word, StartTime = start + i * step, EndTime = start + (i + 1) * step }).ToArray(),
            };
        }).ToArray();
    }
}
