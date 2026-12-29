// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Polyglot through a real Player: supported languages request a submission token, while
    /// Chinese and Korean stay local. Each completed play is still imported with its mod and replay.
    /// </summary>
    public partial class TestSceneTypeBeatPolyglot : PlayerTestScene
    {
        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new ImportRecordingPlayer();

        private ImportRecordingPlayer player => (ImportRecordingPlayer)Player;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Test";
            beatmap.BeatmapInfo.Metadata.Title = "Song";
            beatmap.BeatmapInfo.Metadata.Language = language;

            if (finishedLineMap)
                return createFinishedLineBeatmap(beatmap);

            if (koreanMap)
                return createKoreanBeatmap(beatmap);

            if (plainWord is var (plainText, plainOriginal))
                return createHeldBeatmap(beatmap, plainText, plainOriginal, holds: false);

            if (heldWord is var (heldText, heldOriginal))
                return createHeldBeatmap(beatmap, heldText, heldOriginal);

            var line = new LyricLine
            {
                RawText = "ab",
                StartTime = 0,
                EndTime = 1200,
                SingEndTime = 1200,
                Units = new[] { new TimedUnit { Text = "ab", StartTime = 0, EndTime = 1200, Original = "αβ" } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 0, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        [TestCase(BeatmapLanguage.Russian, false)]
        [TestCase(BeatmapLanguage.Chinese, true)]
        public void TestPolyglotSubmissionFollowsTheMapLanguage(BeatmapLanguage mapLanguage, bool localOnly)
        {
            AddStep("set map language", () => language = mapLanguage);
            loadWith(new TypeBeatModPolyglot());

            AddAssert("the engine plays the language-specific cells", () => ((TypeBeatPlayfield)Player.DrawableRuleset.Playfield).Engine.Lines[0].DisplayText == (mapLanguage == BeatmapLanguage.Chinese ? "ab" : "αβ"));
            AddAssert("submission token follows the language policy", () => Player.TokenCreationRequested == !localOnly);

            AddUntilStep("the play completes", () => Player.ScoreProcessor.HasCompleted.Value);
            AddUntilStep("the play was saved locally", () => player.ImportedScore != null);
            AddAssert("with the mod on it", () => player.ImportedScore!.ScoreInfo.Mods.Any(m => m is TypeBeatModPolyglot));
            if (localOnly)
                AddAssert("and nothing was submitted", () => Player.SubmittedScore == null);
        }

        /// <summary>
        /// Backlog 383 moved Latin plays onto text input too, with the IME OFF; a Polyglot play keeps
        /// the activation it always had, plain text with the IME allowed, and its committed text is
        /// still typed in its own script, composition and all.
        /// </summary>
        [Test]
        public void TestPolyglotKeepsItsImeActivationAndItsScript()
        {
            loadWith(new TypeBeatModPolyglot());

            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddAssert("text input is active as plain text with the IME allowed", () =>
                os.ActiveProperties, () => Is.EqualTo(new TextInputProperties(TextInputType.Text, true)));

            AddStep("compose, then commit 'α' through the IME", () =>
            {
                os.TriggerImeComposition("α", 1, 0);
                os.TriggerImeResult("α");
            });
            AddUntilStep("the original-script cell took it", () => engine.CaretIndex == 1);
        }

        /// <summary>
        /// The key left of the 1 is the quick retry's. On a layout with a letter there (the Russian 'ё') it types on an open
        /// line and nothing else; on one with a mark there it still starts the retry.
        /// </summary>
        [TestCase("Ё", "ё", false)]
        [TestCase("'", "'", false)]
        [TestCase("`", "`", true)]
        public void TestALetterLeftOfTheOneIsNoQuickRetry(string name, string commit, bool retries)
        {
            AddStep("the finished-line map", () => finishedLineMap = true);
            AddStep($"a layout with {name} left of the 1", () => layout.LeftOfTheOne = name);
            loadWith(new TypeBeatModPolyglot());

            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddStep("no restart, please", () => Player.PrepareLoaderForRestart = _ => { });
            AddStep("hold the key", () =>
            {
                os.CommitOnNextPress(null);
                InputManager.PressKey(Key.Tilde);
                os.Text(commit);
            });

            double progress = 0;
            AddWaitStep("hold on", 5);
            AddStep("release it", () =>
            {
                progress = retryProgress;
                InputManager.ReleaseKey(Key.Tilde);
            });

            AddAssert(retries ? "the retry was on its way" : "no retry was on its way", () => progress, () => retries ? Is.GreaterThan(0) : Is.Zero);
        }

        /// <summary>
        /// A key held down types its letter once, though the OS commits it again and again, and its next press types it again. The
        /// scene's "late" text arrives a frame after its key, "early" text a frame before it.
        /// </summary>
        [TestCase("with its key")]
        [TestCase("late")]
        [TestCase("early")]
        public void TestAHeldLetterIsTypedOnce(string arrives)
        {
            // Finding a system font for a script can take longer than a load is waited for, on its first map.
            AddStep("find a hangul font", () => Dependencies.Get<LyricFontManager>().EnsureCoverage("가나ㄱㅏㄴ"));
            AddStep("the Korean map", () => (koreanMap, language) = (true, through_the_os));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddStep("hold the pairing's real-time grace", () => playfield.FreezePairingClock(true));

            press("ㄱ", Key.R);
            repeat("ㄱ");
            AddAssert("typed once", () => typed, () => Is.EqualTo("ㄱ"));

            // The last repeat and the release arrive together.
            AddStep("the last repeat, and let go", () =>
            {
                os.Text("ㄱ");
                InputManager.ReleaseKey(Key.R);
            });
            AddWaitStep("let an update pass", 3);
            AddAssert("still once", () => typed, () => Is.EqualTo("ㄱ"));

            letTheGracePass();
            press("ㄱ", Key.R);
            AddAssert("the next press types it again", () => typed, () => Is.EqualTo("ㄱㄱ"));
            repeat("ㄱ");

            // Another key while the first one is still down, and its own repeats.
            press("ㅏ", Key.K);
            repeat("ㅏ");
            AddAssert("another key types its own, once", () => typed, () => Is.EqualTo("ㄱㄱㅏ"));

            AddStep("release them", () =>
            {
                InputManager.ReleaseKey(Key.R);
                InputManager.ReleaseKey(Key.K);
            });

            void letTheGracePass()
            {
                AddStep("let the grace run", () => playfield.FreezePairingClock(false));
                System.Diagnostics.Stopwatch running = null!;
                AddStep("measure it", () => running = System.Diagnostics.Stopwatch.StartNew());
                AddUntilStep("it is over", () => running.Elapsed.TotalMilliseconds > 2 * TypeBeatPlayfield.PAIRING_GRACE_MS);
                AddStep("hold it again", () => playfield.FreezePairingClock(true));
            }

            void press(string letter, Key key)
            {
                AddStep($"press {key}, text {arrives}", () =>
                {
                    os.CommitOnNextPress(null);

                    if (arrives == "early")
                        os.Text(letter);
                    else
                        InputManager.PressKey(key);

                    if (arrives == "with its key")
                        os.Text(letter);
                });
                AddWaitStep("let an update pass", 1);
                AddStep("the other half", () =>
                {
                    if (arrives == "early")
                        InputManager.PressKey(key);
                    else if (arrives == "late")
                        os.Text(letter);
                });
                AddWaitStep("let an update pass", 3);
            }

            void repeat(string letter) => AddRepeatStep($"the OS repeats {letter}", () => os.Text(letter), 3);
        }

        /// <summary>A letter typed twice in a row, the second text a frame ahead of its key while the key still seems to be down.</summary>
        [Test]
        public void TestADoubledLetterIsTypedTwice()
        {
            // Finding a system font for a script can take longer than a load is waited for, on its first map.
            AddStep("find a hangul font", () => Dependencies.Get<LyricFontManager>().EnsureCoverage("가나ㄱㅏㄴ"));
            AddStep("the Korean map", () => (koreanMap, language) = (true, through_the_os));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddStep("hold the pairing's real-time grace", () => playfield.FreezePairingClock(true));

            AddStep("press R", () =>
            {
                os.CommitOnNextPress("ㄱ");
                InputManager.PressKey(Key.R);
            });
            AddUntilStep("typed", () => typed, () => Is.EqualTo("ㄱ"));
            AddStep("the second text", () => os.Text("ㄱ"));
            AddWaitStep("let an update pass", 1);
            AddStep("release R and press it again", () =>
            {
                os.CommitOnNextPress(null);
                InputManager.ReleaseKey(Key.R);
                InputManager.PressKey(Key.R);
            });
            AddUntilStep("typed twice", () => typed, () => Is.EqualTo("ㄱㄱ"));
            AddStep("release R", () => InputManager.ReleaseKey(Key.R));
        }

        /// <summary>A marked hold ends when its key goes up, whichever of the key and its text comes first.</summary>
        [TestCase("with its key")]
        [TestCase("late")]
        [TestCase("early")]
        public void TestLettingGoOfAHeldLetterEndsItsHold(string arrives)
        {
            AddStep("a map with a held и", () => heldWord = ("ia", "иа"));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddStep("hold the pairing's real-time grace", () => playfield.FreezePairingClock(true));

            AddStep($"press B, text {arrives}", () =>
            {
                os.CommitOnNextPress(null);

                if (arrives == "early")
                    os.Text("и");
                else
                    InputManager.PressKey(Key.B);

                if (arrives == "with its key")
                    os.Text("и");
            });
            AddWaitStep("let an update pass", 1);
            AddStep("the other half", () =>
            {
                if (arrives == "early")
                    InputManager.PressKey(Key.B);
                else if (arrives == "late")
                    os.Text("и");
            });
            AddWaitStep("let an update pass", 5);
            AddAssert("typed", () => typed, () => Is.EqualTo("и"));
            AddAssert("held", () => engine.ActiveHold != null);

            AddStep("let go", () => InputManager.ReleaseKey(Key.B));
            AddUntilStep("no longer held", () => engine.ActiveHold == null);
        }

        [Test]
        public void TestTheNextLetterEndsAHeldOne()
        {
            AddStep("a map with a held и", () => heldWord = ("ia", "иа"));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);

            pressWithText("и", Key.B);
            AddUntilStep("held", () => engine.ActiveHold != null);
            pressWithText("а", Key.F);
            AddUntilStep("no longer held", () => engine.ActiveHold == null);
            AddAssert("both typed", () => typed, () => Is.EqualTo("иа"));
            AddStep("let go", () =>
            {
                InputManager.ReleaseKey(Key.B);
                InputManager.ReleaseKey(Key.F);
            });
        }

        /// <summary>The block of a held vowel is still being composed while the key is down, and is typed once.</summary>
        [Test]
        public void TestAHeldKoreanVowelIsHeldWhileItsBlockIsComposed()
        {
            AddStep("find a hangul font", () => Dependencies.Get<LyricFontManager>().EnsureCoverage("간다ㄱㅏㄴㄷ"));
            AddStep("a map with a held 가", () => (heldWord, language) = (("ganda", "간다"), through_the_os));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);

            compose("ㄱ", Key.R);
            AddAssert("nothing typed yet", () => typed, () => Is.Empty);
            release(Key.R);
            compose("가", Key.K);
            AddUntilStep("typed as the vowel goes down", () => typed, () => Is.EqualTo("ㄱㅏ"));
            AddAssert("held", () => engine.ActiveHold != null);
            AddAssert("not shown a second time", () => shownComposition, () => Is.Empty);

            release(Key.K);
            AddUntilStep("no longer held", () => engine.ActiveHold == null);

            compose("간", Key.S);
            AddAssert("the rest is still composed", () => typed, () => Is.EqualTo("ㄱㅏ"));
            release(Key.S);
            AddStep("the next block commits it", () =>
            {
                os.TriggerImeResult("간");
                os.TriggerImeComposition("ㄷ", 1, 0);
            });
            AddUntilStep("the rest of the block is typed", () => typed, () => Is.EqualTo("ㄱㅏㄴ"));
            AddStep("the last block", () =>
            {
                os.TriggerImeComposition("다", 1, 0);
                os.TriggerImeResult("다");
            });
            AddUntilStep("all typed once", () => typed, () => Is.EqualTo("ㄱㅏㄴㄷㅏ"));

            void compose(string text, Key key) => AddStep($"press {key}, composing {text}", () =>
            {
                os.CommitOnNextPress(null);
                InputManager.PressKey(key);
                os.TriggerImeComposition(text, text.Length, 0);
            });

            void release(Key key)
            {
                AddWaitStep("let an update pass", 3);
                AddStep($"release {key}", () => InputManager.ReleaseKey(key));
                AddWaitStep("let an update pass", 3);
            }
        }

        /// <summary>
        /// A Vietnamese map is typed on plain keys with no input method, and the text of a tool that rewrites what was typed
        /// (UniKey) counts as well: it takes the key of a mark for itself, and sends Backspace and the letter with no key behind it.
        /// </summary>
        [Test]
        public void TestVietnameseIsTypedWithOrWithoutARewritingTool([Values] bool rewritten)
        {
            AddStep("the Vietnamese map", () => (plainWord, language) = (("tieng", "tiếng"), BeatmapLanguage.Vietnamese));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddAssert("no input method", () => os.ActiveProperties, () => Is.EqualTo(new TextInputProperties(TextInputType.Code, false)));

            press("t", Key.T);
            press("i", Key.I);
            press("e", Key.E);

            if (rewritten)
            {
                rewrite("ê", 1);
                press("n", Key.N);
                press("g", Key.G);
                rewrite("ếng", 3);
            }
            else
            {
                press("e", Key.E);
                press("n", Key.N);
                press("g", Key.G);
                press("s", Key.S);
            }

            AddUntilStep("the word is right", () => engine.Lines[0].Cells.Select(c => c.State), () => Is.All.EqualTo(CellState.Correct));

            void press(string text, Key key)
            {
                AddStep($"type {text}", () =>
                {
                    os.CommitOnNextPress(text);
                    InputManager.Key(key);
                });
                AddWaitStep("let an update pass", 2);
            }

            void rewrite(string text, int erased)
            {
                AddStep($"{erased} backspaces and {text}", () =>
                {
                    for (int i = 0; i < erased; i++)
                        InputManager.Key(Key.BackSpace);

                    foreach (char c in text)
                        os.Text(c.ToString());
                });
                AddWaitStep("let an update pass", 2);
            }
        }

        private void pressWithText(string text, Key key) => AddStep($"press {key} for {text}", () =>
        {
            os.CommitOnNextPress(text);
            InputManager.PressKey(key);
        });

        private double retryProgress => Player.ChildrenOfType<HotkeyRetryOverlay>().Single().Progress.Value;

        private readonly TestLayout layout = new TestLayout();

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.CacheAs<ReadableKeyCombinationProvider>(layout);
            return dependencies;
        }

        /// <summary>Stands in for the names the OS layout gives the keys.</summary>
        private class TestLayout : ReadableKeyCombinationProvider
        {
            public string? LeftOfTheOne;

            protected override string GetReadableKey(InputKey key) => key == InputKey.Tilde && LeftOfTheOne != null ? LeftOfTheOne : base.GetReadableKey(key);
        }

        /// <summary>
        /// A Korean input method takes Space as the end of the syllable being composed and as the space after it. The space is
        /// typed once, whichever of the press, the syllable and the space's own text comes first, and with or without the press.
        /// </summary>
        [TestCase("key,result,space")]
        [TestCase("result,key,space")]
        [TestCase("result,space")]
        [TestCase("key,result with space")]
        [TestCase("result with space")]
        [TestCase("result,later,key,space")]
        [TestCase("result,space,later,key")]
        public void TestASpaceThatEndsAKoreanSyllableIsTypedOnce(string order)
        {
            loadKorean();

            AddStep("compose 가", () => os.TriggerImeComposition("가", 1, 0));
            AddUntilStep("the composition is shown", () => shownComposition == "가");

            sendInOrder(order.Split(','));
            AddUntilStep("the syllable and one space", () => typed, () => Is.EqualTo("ㄱㅏ "));
            AddWaitStep("let an update pass", 3);

            AddStep("release the pairing's grace", () => playfield.FreezePairingClock(false));
            AddStep("compose 나 and commit it", () =>
            {
                os.TriggerImeComposition("나", 1, 0);
                os.TriggerImeResult("나");
            });
            AddUntilStep("the next word lands on its own cells", () => typed, () => Is.EqualTo("ㄱㅏ ㄴㅏ"));
            AddAssert("no mistake", () => engine.Mistypes, () => Is.Zero);
        }

        /// <summary>A Space that converts, and commits no space, types none; nor does the text of an ordinary Space type a second one.</summary>
        [Test]
        public void TestASpaceTheImeConvertsWithTypesNone()
        {
            loadKorean();

            AddStep("compose 가", () => os.TriggerImeComposition("가", 1, 0));
            AddUntilStep("the composition is shown", () => shownComposition == "가");
            sendInOrder("key", "result");
            AddUntilStep("the syllable is typed", () => typed, () => Is.EqualTo("ㄱㅏ"));
            AddWaitStep("let an update pass", 3);
            AddAssert("no space", () => typed, () => Is.EqualTo("ㄱㅏ"));

            sendInOrder("key", "space");
            AddUntilStep("a Space with nothing composed is typed", () => typed, () => Is.EqualTo("ㄱㅏ "));
            AddWaitStep("let an update pass", 3);
            AddAssert("once", () => typed, () => Is.EqualTo("ㄱㅏ "));
        }

        [Resolved]
        private LyricFontManager lyricFonts { get; set; } = null!;

        private void loadKorean()
        {
            AddStep("the Korean map", () =>
            {
                koreanMap = true;
                language = through_the_os;
            });
            // Finding a system font for a script can take longer than a load is waited for, on its first map.
            AddStep("find a hangul font", () => lyricFonts.EnsureCoverage("가나ㄱㅏㄴ"));
            loadWith(new TypeBeatModPolyglot());
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddStep("hold the pairing's real-time grace", () => playfield.FreezePairingClock(true));
        }

        /// <summary>What the input method sends for one press of Space, in the order given; "later" lets updates run in between.</summary>
        private void sendInOrder(params string[] events)
        {
            int later = Array.IndexOf(events, "later");

            if (later >= 0)
            {
                sendInOrder(events[..later]);
                AddWaitStep("a moment later", 3);
                sendInOrder(events[(later + 1)..]);
                return;
            }

            AddStep(string.Join(", ", events), () =>
            {
                foreach (string e in events)
                {
                    switch (e)
                    {
                        case "key":
                            os.CommitOnNextPress(null);
                            InputManager.Key(Key.Space);
                            break;

                        case "result":
                            os.TriggerImeResult("가");
                            break;

                        case "result with space":
                            os.TriggerImeResult("가 ");
                            break;

                        case "space":
                            os.Text(" ");
                            break;
                    }
                }
            });
        }

        private string shownComposition => playfield.ChildrenOfType<LyricStage>().Single().ImeComposition;

        private string typed => string.Concat(keystrokes.Select(f => f.Character).Where(c => !char.IsControl(c)));

        /// <summary>
        /// The finished-line gate the Latin path has always had, on the IME path (G2-007): a commit on
        /// a typed-out line is a letter only as the typed-through newline, which rides the manual
        /// newline setting. With it on the commit hands the line on (the next line awaits its window,
        /// so the move is kept and the letter dropped, as on the Latin path); with it off the commit
        /// is inert and records nothing.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestAnImeCommitOnAFinishedLineIsOnlyTheTypedThroughNewline(bool manualNewlines)
        {
            AddStep("the finished-line map", () => finishedLineMap = true);
            AddStep($"manual newlines {(manualNewlines ? "on" : "off")}", () => config.SetValue(TypeBeatRulesetSetting.ManualNewlines, manualNewlines));
            loadWith(new TypeBeatModPolyglot());

            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
            AddStep("commit 'αβ' through the IME", () => os.TriggerImeResult("αβ"));
            AddUntilStep("line 0 is typed out", () => engine.IsLineComplete);

            AddStep("commit 'γ' through the IME", () => os.TriggerImeResult("γ"));

            if (manualNewlines)
            {
                AddUntilStep("the commit handed the line on", () => engine.ActiveLineIndex == 1);
                AddAssert("the next line's first cell took nothing yet", () => engine.CaretIndex == 0 && engine.Lines[1].Cells[0].State == CellState.Untyped);
                AddAssert("the newline was recorded as the letter", () => keystrokes.Count == 3 && keystrokes[2].Character == 'γ');
            }
            else
            {
                AddWaitStep("let the commit land", 5);
                AddAssert("the line was not handed on", () => engine.ActiveLineIndex == 0 && engine.IsLineComplete);
                AddAssert("nothing was recorded for it", () => keystrokes.Count == 2);
            }
        }

        /// <summary>Whether the next load uses <see cref="createFinishedLineBeatmap"/> rather than the default map.</summary>
        private bool finishedLineMap;

        /// <summary>Whether the next load uses <see cref="createKoreanBeatmap"/> rather than the default map.</summary>
        private bool koreanMap;

        /// <summary>The word of the map the next load uses, typed and original, or null for another map: its first vowel is held.</summary>
        private (string Text, string Original)? heldWord;

        /// <summary>The same with nothing held.</summary>
        private (string Text, string Original)? plainWord;

        private BeatmapLanguage language;

        /// <summary>A map in Korean is typed on plain keys. Hangul in a map of another language still comes from the OS input method.</summary>
        private const BeatmapLanguage through_the_os = BeatmapLanguage.English;

        public override void SetUpSteps()
        {
            AddStep("the default map", () =>
            {
                finishedLineMap = false;
                koreanMap = false;
                heldWord = null;
                plainWord = null;
                layout.LeftOfTheOne = null;
                language = BeatmapLanguage.Unspecified;
            });
            AddStep("manual newlines at their default", () => config.GetBindable<bool>(TypeBeatRulesetSetting.ManualNewlines).SetDefault());
            base.SetUpSteps();
        }

        /// <summary>"ab" (played as "αβ") with a window long enough to type it out, and a far-away "cd" ("γδ") whose entry stays shut through the test.</summary>
        private static IBeatmap createFinishedLineBeatmap(Beatmap beatmap)
        {
            var line = new LyricLine
            {
                RawText = "ab",
                StartTime = 0,
                EndTime = 300000,
                SingEndTime = 200000,
                Units = new[] { new TimedUnit { Text = "ab", StartTime = 0, EndTime = 200000, Original = "αβ" } },
            };

            var trailing = new LyricLine
            {
                RawText = "cd",
                StartTime = 600000,
                EndTime = 900000,
                SingEndTime = 800000,
                Units = new[] { new TimedUnit { Text = "cd", StartTime = 700000, EndTime = 800000, Original = "γδ" } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = trailing.StartTime, LineIndex = 1, Line = trailing, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        /// <summary>"ga na" (played as "가 나") with a window long enough to type it out.</summary>
        private static IBeatmap createKoreanBeatmap(Beatmap beatmap)
        {
            var line = new LyricLine
            {
                RawText = "ga na",
                StartTime = 0,
                EndTime = 600000,
                SingEndTime = 300000,
                Units = new[]
                {
                    new TimedUnit { Text = "ga", StartTime = 0, EndTime = 150000, Original = "가" },
                    new TimedUnit { Text = "na", StartTime = 150000, EndTime = 300000, Original = "나" },
                },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 0, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        /// <summary>One word with a window long enough to type it out, its first character held for most of it.</summary>
        private static IBeatmap createHeldBeatmap(Beatmap beatmap, string text, string original, bool holds = true)
        {
            var unit = new TimedUnit { Text = text, StartTime = 0, EndTime = 300000, Original = original, Source = TimingSource.Explicit };

            if (holds)
                unit = unit.WithObjects(new WordObjects { Holds = new[] { TypeBeatEditorOperations.DefaultHold(unit, text.ToList().FindIndex(c => c is 'a' or 'i'), 0)!.Value with { OriginalChar = 0 } } });

            var line = new LyricLine
            {
                RawText = text,
                StartTime = 0,
                EndTime = 600000,
                SingEndTime = 300000,
                Units = new[] { unit },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 0, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        /// <summary>The recorded keystrokes, without the CONFIG header frames the recorder stamps ahead of the first one.</summary>
        private List<TypeBeatReplayFrame> keystrokes => Player.GameplayState.Score.Replay.Frames.OfType<TypeBeatReplayFrame>().Where(f => !f.IsConfig && !f.IsConfigExtended && !f.IsConfigThird && !f.IsKeyEvent).ToList();

        private EmulatedTextInput os => ((KeycapManualInputManager)InputManager).TextInput;

        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;

        private TypingEngine engine => ((TypeBeatPlayfield)Player.DrawableRuleset.Playfield).Engine;

        private void loadWith(params Mod[] mods)
        {
            AddStep($"load with [{string.Join(' ', mods.Select(m => m.Acronym))}]", () => LoadPlayer(mods));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
        }

        /// <summary>A player that shows results (so the completed play is imported) and records the import instead of writing the realm.</summary>
        private partial class ImportRecordingPlayer : TestPlayer
        {
            public Score? ImportedScore { get; private set; }

            public ImportRecordingPlayer()
                : base(false, true)
            {
            }

            protected override Task ImportScore(Score score)
            {
                ImportedScore = score;
                return Task.CompletedTask;
            }
        }
    }
}
