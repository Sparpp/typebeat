// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Input;
using osu.Framework.Input.States;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Input;
using typebeat.Game.Input.Handlers;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Objects.Drawables;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Objects.Drawables;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.Danmu;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    [Cached]
    public partial class DrawableTypeBeatRuleset : DrawableRuleset<TypeBeatHitObject>, IDanmuGameplay
    {
        private TypingEngine? engine;

        /// <summary>
        /// The gameplay/judgement authority, built once from the converted beatmap's lyric
        /// lines. The engine's line order (and thus every CharJudgement.LineIndex) is the
        /// LineIndex order of the hit objects, re-normalized to 0..n-1 for consistency.
        /// </summary>
        public TypingEngine Engine => engine ??= createEngine();

        /// <summary>
        /// Flashlight mod: when &gt; 0, only this many countable characters (typeable, non-space)
        /// either side of the typing caret are lit on the active line, and the rest of the 3-line
        /// stack is hidden. 0 = mod off. Set by <see cref="Mods.TypeBeatModFlashlight"/> during
        /// <c>ApplyToDrawableRuleset</c> (before load); the <see cref="LyricStage"/> reads it each
        /// frame. Purely visual, so judgement, scoring and replays are unaffected.
        /// </summary>
        public int FlashlightVisibleRadius { get; set; }

        /// <summary>
        /// Recite mod: when true, every cell the player has not typed yet is hidden (alpha 0), so
        /// the lyric is only ever written out one keypress behind the player. Set by
        /// <see cref="Mods.TypeBeatModRecite"/> during <c>ApplyToDrawableRuleset</c> (before load);
        /// the <see cref="LyricStage"/> reads it each frame and pushes it to every line display.
        ///
        /// <para>Purely visual, exactly like <see cref="FlashlightVisibleRadius"/> and for the same
        /// reason it lives here rather than on the engine: it changes no judgement, so it is not an
        /// ERA flag, needs no CONFIG-frame bit and no <c>ReplayEngineFeed</c> arm. A stored replay
        /// re-derives the hiding from its mod list, which is why this can be applied late.</para>
        /// </summary>
        public bool HideUpcomingText { get; set; }

        /// <summary>
        /// Whether to show the lyrics alone, for a screen that has a background and counters of its own around them. To be set before
        /// this loads.
        /// </summary>
        public bool LyricsOnly { get; init; }

        public override bool AllowGameplayOffsetShortcuts
        {
            get
            {
                if (Engine.Lines.Count == 0)
                    return true;

                var firstLine = Engine.Lines[0];
                double typingStart = Engine.FirstLineLeadIn
                    ? Math.Min(firstLine.ActivationTime, firstLine.FirstVocalTime - TypingEngine.FIRST_LINE_LEAD_MS)
                    : firstLine.ActivationTime;

                // Match the key handler's timestamp, including its early first-line input window.
                // Compare against the first line so shortcuts remain blocked during later breaks.
                return Math.Round(FrameStableClock.CurrentTime) < typingStart;
            }
        }

        private IReadOnlyList<InstrumentalSkipSection>? instrumentalSkipSections;

        /// <summary>
        /// Long purely-instrumental stretches between lyric lines (see <see cref="InstrumentalGaps"/>),
        /// mapped to the shared skip-section shape <see cref="Player"/> consumes to offer a mid-song
        /// skip. The seek target keeps the same run-up before the next line that the intro skip leaves
        /// before the first line. A skip is offered only once the player is done with the line before it.
        /// </summary>
        public override IReadOnlyList<InstrumentalSkipSection> InstrumentalSkipSections =>
            instrumentalSkipSections ??= InstrumentalGaps.Compute(Engine.Lines)
                                                         .Select(g => new InstrumentalSkipSection(g.GapStartTime, g.SkipTarget, () => isDoneWithLine(g.LineIndex)))
                                                         .ToArray();

        /// <summary>
        /// Whether the player has nothing left to type on a line the song has sung: they typed it to its end or gave the rest
        /// of it up, and are neither holding its last letter nor about to retype part of it.
        /// </summary>
        private bool isDoneWithLine(int lineIndex)
        {
            // Whoever watches a replay is not the one typing it.
            if (ReplayScore != null)
                return true;

            // On another line, they have moved on from this one; on none, there is nothing to type.
            if (Engine.ActiveLineIndex != lineIndex)
                return Engine.ActiveLineIndex == -1 || Engine.ActiveLineIndex > lineIndex;

            return Engine.IsLineComplete && Engine.ActiveHold == null && ((TypeBeatPlayfield)Playfield).CurrentRetypeSelection == null;
        }

        public DrawableTypeBeatRuleset(TypeBeatRuleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod>? mods = null)
            : base(ruleset, beatmap, mods)
        {
            // Every scoring object's hit windows follow the engine's EFFECTIVE ladder rather than the
            // default one, so the hit error meter's bands (and the lifetime bounds osu derives from
            // the windows) match what the engine actually judges on once mods have rescaled it. Read
            // through the field, not Engine, so querying a window never builds the engine early.
            Func<SyncWindows> source = () => engine?.Windows ?? SyncWindows.Default;

            foreach (var line in Beatmap.HitObjects)
            {
                if (line.HitWindows is TypeBeatHitWindows lineWindows)
                    lineWindows.WindowsSource = source;

                foreach (var nested in line.NestedHitObjects)
                {
                    if (nested.HitWindows is TypeBeatHitWindows charWindows)
                        charWindows.WindowsSource = source;
                }
            }
        }

        [BackgroundDependencyLoader]
        private void load() => Overlays.Add(new LinePushWarning((TypeBeatPlayfield)Playfield));

        public override bool TypesNewlyPressedKey(InputState state) => ((TypeBeatPlayfield)Playfield).TypesNewlyPressedKey(state);

        protected override Playfield CreatePlayfield() => new TypeBeatPlayfield(Engine);

        protected override ResumeOverlay? CreateResumeOverlay()
            => Dependencies.TryGet<IOnScreenKeyboard>(out var keyboard) ? new OnScreenKeyboardResumeOverlay((TypeBeatPlayfield)Playfield, keyboard) : null;

        public override DrawableHitObject<TypeBeatHitObject> CreateDrawableRepresentation(TypeBeatHitObject h) => new DrawableTypeBeatHitObject(h);

        protected override PassThroughInputManager CreateInputManager() => new TypeBeatInputManager(Ruleset.RulesetInfo);

        protected override ReplayInputHandler CreateReplayInputHandler(Replay replay) => new TypeBeatFramedReplayInputHandler(replay);

        /// <summary>
        /// THE WATCH SEAM for a wall-stamped run (backlog 256). A Puppeteer replay stores WALL
        /// stamps, so its track times are re-derived here, before anything reads a frame.
        /// This is the right seam and the input handler is not: two consumers read these frames
        /// independently, the handler (which paces the clock through them, and re-sorts them) and
        /// <c>TypeBeatPlayfield.EngineTicker</c> (which reads <c>ReplayScore.Replay</c> straight),
        /// and both have to see the same derived stream. The base call creates the handler from what
        /// it is given, so swapping the score before it is the one point that covers both.
        ///
        /// <para>A NEW <see cref="Score"/> around the derived frames rather than a rewrite of the
        /// caller's: the <see cref="ScoreInfo"/> is shared by reference, because the results screen
        /// and submission must see the real one, while the caller's own replay keeps its stored
        /// wall stamps and stays exportable as what it is.</para>
        ///
        /// <para>Untouched for every other replay, which is handed on as it is.</para>
        /// </summary>
        [Resolved(CanBeNull = true)]
        private typebeat.Game.Rulesets.Scoring.ScoreProcessor? phaseScoreProcessor { get; set; }

        [Resolved(CanBeNull = true)]
        private GameplayClockContainer? gameplayClockContainer { get; set; }

        public override void SetReplayScore(Score replayScore)
        {
            bool characterTiming = replayScore == null || replayScore.Replay.Frames.OfType<TypeBeatReplayFrame>().FirstOrDefault(f => f.IsConfigExtended)?.JapaneseCharacterTiming == true;
            bool changed = false;
            bool inputScoring = replayScore == null || replayScore.Replay.Frames.OfType<TypeBeatReplayFrame>().FirstOrDefault(f => f.IsConfigExtended)?.JapaneseInputScoring == true;
            foreach (var cell in Beatmap.HitObjects.SelectMany(l => l.NestedHitObjects.OfType<Objects.TypeBeatCharObject>()))
                changed |= cell.ConfigureJapaneseScoring(characterTiming, inputScoring);
            if (changed)
                phaseScoreProcessor?.ApplyBeatmap(Beatmap);
            liveDerivation = null;

            if (replayScore != null)
            {
                var replay = replayScore.Replay;

                // A wall-stamped stream that is still ARRIVING (a spectated Conductor play) cannot be
                // derived once and handed over: a snapshot would never grow, and a watcher's clock
                // would wait on it forever. It is derived as it comes instead, pumped every frame
                // ahead of the clock (Update below), into the same frames a whole derivation gives.
                // A stored one takes the same way, as this is the update thread (see LiveDerivation).
                if (PuppeteerReplayTransform.IsWallClockStamped(replay))
                {
                    liveDerivation = PuppeteerReplayTransform.DerivedLive(Beatmap, Mods.ToList(), replay);
                    replayScore = new Score { ScoreInfo = replayScore.ScoreInfo, Replay = liveDerivation.Replay };
                }
            }

            // The derivation knows the tape the run was played on, so the song follows that and not a second one run on the watched keys.
            Mods.OfType<TypeBeatModPuppeteer>().FirstOrDefault()?.Watch(liveDerivation, FrameStableClock, (gameplayClockContainer as MasterGameplayClockContainer)?.UserPlaybackRate);

            if (IsEditorGameplayTest && replayScore != null)
                takeOverFromTheMapper(replayScore.Replay);

            base.SetReplayScore(replayScore);
        }

        /// <summary>
        /// Lines the editor's autoplay up with a test play it takes over part-way: drops its presses for the cells the mapper has
        /// typed or gone past, and moves the caret on to the first cell it has a press for. A press types whatever the caret stands
        /// on, so out of step every one of them would land on the wrong cell.
        /// </summary>
        private void takeOverFromTheMapper(Replay replay)
        {
            if (Engine.ActiveLineIndex == -1)
                return;

            TypeBeatAutoGenerator.AutoplayFrame? first = null;
            bool keep = false;

            replay.Frames.RemoveAll(f =>
            {
                if (f is not TypeBeatReplayFrame frame || frame.IsConfig || frame.IsConfigExtended || frame.IsConfigThird || frame.Character == TypeBeatReplayFrame.JAPANESE_ALIGNMENT)
                    return false;

                // The presses that finish a reading go with the one that began it.
                if (frame is TypeBeatAutoGenerator.AutoplayFrame press)
                {
                    keep = (press.Line > Engine.ActiveLineIndex || (press.Line == Engine.ActiveLineIndex && press.Cell >= Engine.CaretIndex))
                           && Engine.Lines[press.Line].Cells[press.Cell].State != CellState.Correct;

                    if (keep)
                        first ??= press;
                }

                return !keep;
            });

            if (first != null)
                Engine.SkipCaretTo(first.Line, first.Cell);
        }

        /// <summary>The live derivation of a wall-stamped replay, if one is attached.</summary>
        private PuppeteerReplayTransform.LiveDerivation? liveDerivation;

        protected override void Update()
        {
            // Ahead of the children, so the frame-stable clock sees every frame derived so far.
            liveDerivation?.Pump();

            base.Update();
        }

        /// <summary>
        /// The recorder is handed the Puppeteer mod when one is in the stack, because a run under it
        /// is stamped on that mod's own wall axis rather than on lyric time (see
        /// <see cref="TypeBeatReplayRecorder"/>). This is the one place that holds both the mods and
        /// the recorder, which is why the wiring lives here rather than inside the recorder.
        /// </summary>
        protected override ReplayRecorder CreateReplayRecorder(Score score) =>
            new TypeBeatReplayRecorder(score, Engine, Mods.OfType<TypeBeatModPuppeteer>().FirstOrDefault());

        /// <summary>
        /// Recording seam for the playfield's key handler: forwards one EFFECTIVE typing input
        /// (accepted char, rejected-wrong char, or erasing backspace) to the active recorder, if
        /// any. No-op while not recording (e.g. watching a replay, where the feeder drives the
        /// engine directly and must not be re-recorded). <paramref name="wallStamp"/> is the Puppeteer
        /// wall stamp of the instant the input was judged at, when that is not now (see
        /// <see cref="TypeBeatReplayRecorder.RecordInput"/>).
        /// </summary>
        internal void RecordTypingInput(char character, double time, double? wallStamp = null) =>
            activeRecorder?.RecordInput(character, time, wallStamp);

        /// <summary>
        /// Recording seam for the key handler's KEY frames (see
        /// <see cref="TypeBeatReplayRecorder.RecordKey"/>). No-op while not recording, like
        /// <see cref="RecordTypingInput"/>.
        /// </summary>
        internal void RecordKeyFrame(ReplayKeyFrames.Pending frame) =>
            activeRecorder?.RecordKey(frame.Down, frame.KeyNumber, frame.Time, frame.WallStamp);

        /// <summary>Whether the active recorder stamps this run on the Puppeteer wall axis (false while not recording).</summary>
        internal bool RecordsOnWallAxis => activeRecorder?.StampsOnWallAxis == true;

        internal void RecordDanmuFrame(DanmuFrameKind kind, int value, double time, double? wallStamp) =>
            activeRecorder?.RecordDanmu(kind, value, time, wallStamp);

        float? IDanmuGameplay.LyricStackTopScreenSpace => ((TypeBeatPlayfield)Playfield).LyricStackTopScreenSpace;

        void IDanmuGameplay.RecordDanmuFrame(DanmuFrameKind kind, int value) => ((TypeBeatPlayfield)Playfield).RecordDanmuFrame(kind, value);

        private TypeBeatReplayRecorder? activeRecorder => (KeyBindingInputManager as IHasRecordingHandler)?.Recorder as TypeBeatReplayRecorder;

        private TypingEngine createEngine()
        {
            var lineObjects = Beatmap.HitObjects.OrderBy(h => h.LineIndex).ToList();

            // Normalize indices so engine position == LineIndex == playfield registry key.
            for (int i = 0; i < lineObjects.Count; i++)
                lineObjects[i].LineIndex = i;

            TimingGranularity granularity = lineObjects.Count > 0 ? lineObjects[0].Granularity : TimingGranularity.Line;

            var lyricBeatmap = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata
                {
                    Artist = Beatmap.BeatmapInfo.Metadata.Artist,
                    Title = Beatmap.BeatmapInfo.Metadata.Title,
                    FolderPath = string.Empty,
                    AudioFileName = Beatmap.BeatmapInfo.Metadata.AudioFile,
                    HasWordTiming = granularity != TimingGranularity.Line,
                },
                Lines = lineObjects.Select(h => h.Line).ToList(),
                Granularity = granularity,
            };

            // Literate changes the cell list itself, so it must be known BEFORE the engine is built
            // (see TypingLine.FromLyricLine). Read off the mod list rather than a drawable-ruleset
            // flag, because ApplyToDrawableRuleset has no guaranteed order against the first Engine
            // read; TypeBeatModLiterate stamps the same value onto the hit objects, so the engine's
            // cells and the nested scoring objects are flattened identically by construction.
            bool literate = Mods?.Any(m => m is TypeBeatModLiterate) == true;

            // Every OTHER mod's engine settings (Hard Rock's point targets and window fact, the
            // caret pin, the retired FT caret, Dyslexia, Mashing, Gatekeeper, Easy, Puppeteer and the
            // rate mods' window scales) are written by the mod itself, through
            // IApplicableToTypingEngine, once the engine below exists. That is the one place each
            // mod's settings live, and the replay scorer calls the same code, so a live play and a
            // re-judged replay cannot disagree about what a mod does. Applied at construction rather
            // than from ApplyToDrawableRuleset, which has no guaranteed order against the first
            // Engine read, so no flag the replay recorder's CONFIG frame stamps is ever momentarily
            // wrong.

            // POLYGLOT (backlog 331) changes the cell list exactly as Literate does, so it is read here for
            // the same reason; the language is asked of the same function the mod stamps the hit
            // objects with, so the engine and the nested scoring objects cut the same cells.
            bool polyglot = Mods?.Any(m => m is TypeBeatModPolyglot) == true;
            string? polyglotLanguage = polyglot ? TypeBeatModPolyglot.LanguageFor(Beatmap) : null;

            // The Japanese SPACE era (backlog 415) changes the cell list too, and is read off the
            // stamp the nested scoring objects were built from: the player set it on the mod from
            // the stored replay before this beatmap was built (TypeBeatModPolyglot.ApplyToStoredReplay).
            bool legacyJapaneseSpaces = polyglot && lineObjects.Any(h => h.LegacyJapaneseSpaces);

            // The Japanese AUTHORED READING era (bit 16 of the second CONFIG word) arrives in the replay header
            // like the other eras, but the readings also set the minimum inputs the nested scoring objects were
            // built with and the furigana the stage draws at load, so the engine starts on the stamp those
            // objects carry (TypeBeatModPolyglot.ApplyToStoredReplay): the live era for a live run, the run's
            // own era for a stored replay, which its header then confirms.
            bool legacyJapaneseReadings = polyglot && lineObjects.Any(h => h.LegacyJapaneseReadings);

            // SHORTHAND changes the cell list too, and so does SPACELESS.
            bool shorthand = Mods?.Any(m => m is TypeBeatModShorthand) == true;
            bool spaceless = Mods?.Any(m => m is TypeBeatModSpaceless) == true;

            var created = new TypingEngine(lyricBeatmap, literate, polyglot, polyglotLanguage, legacyJapaneseSpaces, shorthand, spaceless,
                legacyJapaneseAlignment: polyglot && lineObjects.Any(h => h.LegacyJapaneseAlignment),
                legacyJapaneseSyllables: polyglot && lineObjects.Any(h => h.LegacyJapaneseSyllables))
            {
                // THE live judgement rule since backlog 179, for every player and (since backlog
                // 180) every mod stack but Hard Rock, which turns it back off from its own
                // ApplyToEngine: a character typed while its syllable is being sung is perfectly
                // timed. Backlog 174 shipped this as a debug-only experiment and
                // this seam was its gate; there is no build gate any more, and the flag doubles as
                // the ERA arm every stored replay needs (TypeBeatReplayScorer re-derives on the
                // CONFIG frame's bit 2, and a replay written before backlog 179, or any HR replay,
                // re-derives on point targets forever, with no mod inspection in the scorer).
                // The syllable marks are unconditional rendering off TypingLine.Syllables (backlog
                // 177) and this flag does not gate them. The press-now highlight asks the engine for
                // each cell's judged span (TypingEngine.JudgedSpanOf), so under HR it lights each
                // character on its own target, exactly as it is graded.
                SyllableTiming = true,

                // THE LIVE HARD ROCK WINDOW SINCE BACKLOG 264: normal width. Backlog 150 halved
                // every window under HR and backlog 180 then took the syllable's shelter away on top
                // of it; stacked, the pair was unplayable for nearly everyone, so the user dropped
                // the halving and kept the judgement revert alone.
                //
                // Set UNCONDITIONALLY, exactly as bits 3, 4, 6, 8 and 10 to 12 are, and INERT
                // without Hard Rock in the stack (HardRockFromMod, set by the mod, gates it) the way
                // bits 6 and 8 are inert under Hard Rock. Recording it regardless keeps re-derivation
                // uniform and means no reader has to work out which stacks stamped it.
                //
                // An ERA flag on CONFIG frame bit 13, because every HR replay recorded before this
                // holds presses that WERE graded against halved windows, and that ladder is in the
                // accuracy, the total_score and the rank those runs were submitted with.
                UnhalvedHardRockWindows = true,

                // THE live input model since backlog 181, for every player and EVERY mod stack,
                // Hard Rock included: a wrong letter pressed on a word gap is typed through exactly
                // as one pressed on a lyric character is. Unconditional on purpose, and the
                // contrast with the line above is the argument: HR reverts a judgement rule because
                // it halves the judgement WINDOWS, and this is not a window, it is which cells the
                // wrong-input model reaches. HR runs already type wrong letters through everywhere
                // else, so gating this on it would leave the word gap as the one cell in the map
                // behaving differently under one mod, for no reason the mod is about.
                //
                // It is still an ERA flag, because every replay recorded before this shipped holds
                // rejected wrong-key-on-gap frames that must stay rejected forever
                // (TypeBeatReplayScorer re-derives on the CONFIG frame's bit 3, with no mod
                // inspection anywhere in the scorer).
                WrongInputOnWordGaps = true,

                // THE live space rule since backlog 184, and unconditional for the same reason the
                // line above is: it is the input model, not a window, so no mod has an opinion about
                // it. A gap typo parks the caret on the gap it spoiled (the space is still owed, and
                // without the park the next space fed the skip gate a spoiled gap and gave up a whole
                // word), and with word skipping off a mid-word space is a typo rather than a
                // rejection. Deliberately NOT a user setting: it is what the spacebar MEANS here.
                //
                // An ERA flag as well, on CONFIG frame bit 4, because every replay recorded before it
                // holds spaces whose caret consequence was the other one, and re-deriving those under
                // this rule would shift every keystroke after the first of them.
                StrictSpaces = true,

                // THE narrowing of the judgement rule since backlog 209, unconditional for every
                // mod stack: a freestyle slot and a run of three or more identical characters
                // inside one syllable are judged on their own character targets, because the span
                // rule paid a whole mashed run a delta of zero (a field report had accuracy going UP
                // for spamming a freestyle section ahead of the vocal).
                //
                // Set even under Hard Rock, where it is INERT: HR turns SyllableTiming off, so its
                // cells are already point-timed and this flag changes nothing it does. Recording it
                // regardless is what keeps re-derivation uniform, the same convention bits 3 and 4
                // follow, and it means no reader ever has to work out which stacks stamped it.
                //
                // An ERA flag on CONFIG frame bit 6, because every replay recorded before it holds
                // presses that WERE paid across the whole span, and re-deriving those on character
                // targets would invent a worse score than the one the player was shown.
                CharTimedStretch = true,

                // THE SECOND narrowing since backlog 247, unconditional for every mod stack: the
                // FIRST character of a syllable is judged on its distance from the syllable's
                // start, so pacing a syllable out beats bursting its characters at the window's
                // edge, while every other character keeps the span rule above.
                //
                // Set even under Hard Rock, where it is INERT for the same reason CharTimedStretch
                // is: HR turns SyllableTiming off, and this arm lives inside the grouped branch.
                // Recording it regardless keeps re-derivation uniform, the same convention bits 3,
                // 4, 6 and 7 follow.
                //
                // An ERA flag on CONFIG frame bit 8, because every replay recorded before it holds
                // first-character presses that WERE paid across the whole span, and re-deriving
                // those on the span's start would invent a worse score than the one the player was
                // shown.
                FirstCharTiming = true,

                // THE SEAL'S BREAK IS BACK-DATED SINCE BACKLOG 259, unconditional for every mod
                // stack: a line's misses only exist at its seal, which under the unpinned caret can
                // land long after the player has moved on, and the break was landing on the run they
                // had rebuilt since. It now destroys only what was earned up to the last missed cell.
                //
                // No mod has an opinion about WHEN a break lands (it is not a window, an input model
                // or a caret), so there is nothing to scope it to, and recording it unconditionally
                // is what keeps re-derivation uniform.
                //
                // An ERA flag on CONFIG frame bit 10, because every replay recorded before it holds
                // seals that wiped a run outright, and that wipe is in the max_combo and the
                // total_score those runs were submitted with.
                BackDatedSealBreak = true,

                // AN ACCIDENTAL WORD SKIP, FULLY CORRECTED, COSTS NOTHING SINCE BACKLOG 260,
                // unconditional for every mod stack: the skipping space was being charged the rush
                // budget of the word it gave up, and a passive break was dropping the run it stood
                // on, so a player who typed every cell of a map and corrected one stray space
                // finished a combo short of the clean run.
                //
                // No mod has an opinion about what a skip costs (it is not a window, an input model
                // or a caret), so there is nothing to scope it to, and recording it unconditionally
                // is what keeps re-derivation uniform, the same convention bit 10 follows.
                //
                // An ERA flag on CONFIG frame bit 11, because every replay recorded before it holds
                // skips that dropped that increment, and the drop is in the max_combo and the
                // total_score those runs were submitted with.
                LosslessSkipReclaim = true,

                // TWO ACCIDENTS, BOTH FULLY CORRECTED, ALSO COST NOTHING SINCE BACKLOG 262,
                // unconditional for every mod stack: a break that took the claim off an older break
                // was discarding it, so a player 477 combo deep who typo'd a letter, typed the next
                // one correctly and then typo'd the word gap got back 1 for a perfect retype of both.
                // The displaced claim now folds into the new one and the chain redeems together.
                //
                // No mod has an opinion about what a second accident costs, so there is nothing to
                // scope it to, and recording it unconditionally is what keeps re-derivation uniform,
                // the same convention bits 10 and 11 follow.
                //
                // An ERA flag on CONFIG frame bit 12, because every replay recorded before it holds
                // breaks that dropped the older claim, and the drop is in the max_combo and the
                // total_score those runs were submitted with.
                FoldsDisplacedClaim = true,

                // AN UNCORRECTED ACCIDENT IS NOT REFUNDED BY CORRECTING A LATER ONE (backlog 422),
                // unconditional for every mod stack: the fold above credited the displaced claim
                // whether or not its cell was ever fixed, so a typo left wrong on a sealed line came
                // back with the next line's correction. Displaced claims are now stacked and each
                // waits for its own cell; both corrected still cost nothing. An ERA flag on bit 14
                // of the second CONFIG word, because every replay recorded before it holds folds.
                StacksDisplacedClaims = true,

                // A HELD LETTER IS DUE AT ITS HOLD'S START (backlog 494), unconditional for every mod
                // stack: the even spread could put it well after the hold opened, so an on-time press
                // opened the hold late. The letters leading into it are re-spread to meet it. An ERA
                // flag on bit 15 of the second CONFIG word, because Hard Rock, FirstCharTiming and
                // CharTimedStretch judge those targets and replays of hold maps already exist.
                HoldLeadIn = true,

                // THE LIVE CARET SINCE BACKLOG 208, for every stack except the pinning mod's. The
                // three freedoms that shipped as the "FT" mod (open the next line the moment you
                // finish one, keep a line the song has left, character distance instead of a timing
                // lock) are what the game does now, and TypeBeatModFletcher is what takes them back.
                //
                // The two flags are separate because the SNAP is new with 208 and no older run has
                // it: a caret sitting past the end of its line is handed to the next line when that
                // line starts, which is what keeps the unpinned default feeling like the pinned game
                // it replaced. An "FT" replay must re-derive WITHOUT it, so it is its own era bit
                // (CONFIG frame bit 5) rather than something FletcherEnabled implies. The pinning
                // mod clears both from its own ApplyToEngine.
                FletcherEnabled = true,
                FlexibleLineSnap = true,

                // THE RUSH BOUND SINCE BACKLOG 218, and the symmetry the unpinned caret shipped
                // without: drag borrows 1500 ms past a line's end, so rush may enter a line 1500 ms
                // before its cue and not a beat earlier. Unbounded, the roll was transitive and a
                // fast player could type the whole map at the top of the song.
                //
                // Set UNCONDITIONALLY, the pinning mod included, where it is INERT (FletcherEnabled
                // gates every roll it bounds, and that flag is false there): the same convention
                // bits 3, 4 and 6 follow, and it means no reader has to work out which stacks
                // stamped it. Not folded into FlexibleLineSnap, because the two answer different
                // questions about the same era and every "FT" and pre-218 run on disk answers them
                // differently: a stored run's rushed keystrokes LANDED, and re-deriving them under
                // the bound would refuse them outright, so this is CONFIG frame bit 7 of its own.
                BoundedRush = true,

                // THE FIRST LINE'S HEAD START: a press up to FIRST_LINE_LEAD_MS before the map's
                // first vocal opens the first line, which has no line before it to rush from and
                // whose boundary normally sits ON that vocal.
                //
                // Set UNCONDITIONALLY, because where the first line opens is not a mod's business,
                // the same convention bits 3, 4 and 7 follow.
                //
                // An ERA flag on CONFIG frame bit 16, because it decides whether a keystroke is
                // ACCEPTED, and every replay recorded before it re-derives under the old gate, which
                // refused a press made before the line's own activation.
                FirstLineLeadIn = true,

                // THE RUSH CAP COSTS ACCURACY, NOT COMBO (backlog 347): a press out past the cap
                // (loosened to six characters by the same change) is awarded Meh and credits combo,
                // where it used to land on the timing ladder and break the run.
                //
                // Set UNCONDITIONALLY, inert under the pinning mod (no cap without FletcherEnabled)
                // and under Puppeteer (RushCapExempt, applied later by the mod), the same convention
                // bits 3, 4 and 7 follow.
                //
                // An ERA flag, and the first bit of the SECOND CONFIG flags word
                // (TypeBeatReplayFrame.CONFIG_EXTENDED), because the first word's carrier was full:
                // every replay recorded before it re-derives with the combo break at five.
                RushCapCostsAccuracy = true,

                // THE SECOND INPUT ERA (bit 1 of the second CONFIG word): no rush cap at all, a
                // backspace that undoes a word skip in one press, Space to Skip only under wrong
                // input, and the refined retype anchor (TypingEngine.InputEra2 lists them). Set
                // UNCONDITIONALLY like every era flag here; every replay recorded before it
                // re-derives on the rules it was played with.
                InputEra2 = true,

                // AUTHORED SYLLABLES ONLY (bit 2 of the second CONFIG word, backlog 363): a word the
                // mapper did not subdivide is one group over its unit, not the automatic
                // syllabifier's natural cut. Set UNCONDITIONALLY like every era flag here; every
                // replay recorded before it re-derives on the natural groups it was played against.
                AuthoredSyllablesOnly = true,

                // Character targets and the caret use the same cuts as the editor subdivisions.
                AlignSubdivisionTargets = true,

                // EARLY FINISH (bit 4 of the second CONFIG word): the final line seals the moment it
                // is fully typed correctly instead of at its own end. Set UNCONDITIONALLY like every
                // era flag here; every replay recorded before it seals the final line at its end.
                EarlyFinish = true,

                // THE JAPANESE ERAS (bits 6 to 8 of the second CONFIG word): whole-word timing for
                // Japanese Polyglot words, and the second and third Japanese input eras. Set
                // UNCONDITIONALLY like every era flag here, inert on any map that does not use the
                // internal romaji processor, and to the values the engine already defaults to, so
                // naming them here changes nothing; it only stops this factory relying on defaults.
                JapaneseWordTiming = true,
                JapaneseInputEra2 = true,
                JapaneseInputEra3 = true,

                // THE AUTHORED READING ERA (bit 16 of the second CONFIG word): a Japanese word's reading spells the
                // mapper's romaji. Set for every live run; a stored replay starts on its own era (see above).
                JapaneseAuthoredReadings = !legacyJapaneseReadings,

                // KEY-TIME JUDGEMENT (bit 9 of the second CONFIG word): a Latin or Japanese-romaji
                // press is judged at its key's time even when the OS commits its text frames later,
                // or commits no space for the spacebar at all (an IME commit has no key, and is
                // judged when it arrives). Set UNCONDITIONALLY like every era flag here; the
                // key handler is its only reader, and every replay recorded before it carries the
                // pairing-time stamps it was judged at.
                KeyTimeJudgement = true,

                // THE THIRD INPUT ERA (bit 0 of the third CONFIG word): a held letter's release slack in
                // real time, a backspace into a finished line that stays there, and a hold that opens a
                // syllable late judged at its own start (TypingEngine.InputEra3 lists them). Set
                // UNCONDITIONALLY like every era flag here; every replay recorded before it
                // re-derives on the rules it was played with.
                InputEra3 = true,
            };

            // The fourth Japanese era (bit 5 of the second CONFIG word) is NOT unconditional: romaji
            // input is on exactly where the engine uses the internal romaji processor, which is the
            // value its constructor already gives it. Named here for the same reason as the three
            // above.
            created.JapaneseRomajiInput = created.UsesJapaneseRomaji;

            // POLYGLOT KEYS (bit 1 of the third CONFIG word), on the same terms: on exactly where the map's language is
            // typed on plain keys.
            created.PolyglotKeys = created.UsesPolyglotKeys;

            if (Mods != null)
                TypingEngineMods.Apply(created, Mods);

            return created;
        }
    }
}
