// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Judgements;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Scoring
{
    /// <summary>
    /// The submitted account a run produces: exactly the quantities a client puts on the wire
    /// (SoloScoreInfo.ForSubmission) and the server stores, plus the derived values the results
    /// screen shows. Every one of them comes out of a real <see cref="TypeBeatScoreProcessor"/>.
    /// </summary>
    public sealed class TypeBeatReplayAccount
    {
        public required IReadOnlyDictionary<HitResult, int> Statistics { get; init; }
        public required IReadOnlyDictionary<HitResult, int> MaximumStatistics { get; init; }
        public required int MaxCombo { get; init; }
        public required long TotalScore { get; init; }
        public required long TotalScoreWithoutMods { get; init; }
        public required double Accuracy { get; init; }
        public required double Completion { get; init; }
        public required ScoreRank Rank { get; init; }

        /// <summary>Wrong keypresses (<see cref="TypeBeatScoreProcessor.MISTYPE_RESULT"/>).</summary>
        public int Mistypes => Statistics.GetValueOrDefault(TypeBeatScoreProcessor.MISTYPE_RESULT);

        /// <summary>Frames the replay held that were never fed, i.e. the engine was inert for them.
        /// Always 0 for a replay of a completed run; anything else means the harness and the run
        /// disagree about the map, and the account must not be trusted.</summary>
        public required int UnconsumedFrames { get; init; }
    }

    /// <summary>
    /// Re-derives the SUBMITTED account of a stored score from its replay, headlessly.
    ///
    /// <para><b>Why this is not just "run the TypingEngine".</b> The engine's own counters are not
    /// what a client submits. The submitted <c>statistics</c> / <c>max_combo</c> / <c>total_score</c>
    /// come out of osu's <see cref="ScoreProcessor"/>, fed by the DRAWABLE layer
    /// (<see cref="Objects.Drawables.DrawableTypeBeatHitObject"/> and <c>TypeBeatPlayfield</c>),
    /// and backlog 109's change lives entirely in that layer. So this drives the REAL
    /// <see cref="TypeBeatScoreProcessor"/> with the REAL <see cref="TypingEngine"/> and reproduces
    /// the drawable layer's seams exactly. Every hand-written combo write among them is
    /// <see cref="TypeBeatComboFeed"/>'s, attached here through the same call the playfield makes,
    /// so only the RESULTS are applied by this file:</para>
    ///
    /// <list type="number">
    /// <item><c>CharJudged</c> resolves the cell with
    /// <see cref="TypeBeatResultMapping.CellResult"/>, the same call the drawable makes, and the
    /// FIRST result on a cell wins (<c>DrawableTypeBeatCharObject.ApplyEngineResult</c> drops every
    /// later one). A typed-through wrong char resolves nothing.</item>
    /// <item><c>LineSealed</c> resolves every still-unresolved cell of the line, in ascending cell
    /// order, through <see cref="TypeBeatResultMapping.UnresolvedCellResult"/>: a Miss for a cell
    /// nobody typed, an unfixed typo (applied combo-neutral) for one left sitting wrong. Then it
    /// resolves the line itself scoring-inert (<c>ApplySealResults</c>). Under
    /// <see cref="Gameplay.TypingEngine.BackDatedSealBreak"/> (backlog 259) it ALSO mirrors the
    /// seal's one combo break by hand, before those results, and marks the Misses combo-neutral so
    /// they cannot take it again.</item>
    /// <item><c>Mistyped</c> counts the mistype and, under <see cref="TypoRule.Deferred"/>, mirrors
    /// the combo break by hand (<see cref="TypeBeatComboFeed.OnMistyped"/>).</item>
    /// <item>Fletcher's rush cap breaks combo on a judgement that is still a hit
    /// (<see cref="TypeBeatComboFeed.OnCharJudged"/>), and under <see cref="TypoRule.ImmediateMiss"/>
    /// a REJECTED key breaks it (<see cref="TypeBeatComboFeed.OnWrongKeyRejected"/>, which is where
    /// the break lived before backlog 109).</item>
    /// <item><c>ComboRestored</c> puts back the streak a CORRECTED typo's keypress broke, under
    /// <see cref="ComboRestoreRule.OnFix"/> only (<see cref="TypeBeatComboFeed.OnComboRestored"/>, backlog 140), and WHICH
    /// break's streak that is follows <see cref="ComboClaimRule"/> (backlog 176).</item>
    /// <item><c>WordAbandoned</c> carries a word skip's one combo break by hand, and
    /// <c>AbandonSealed</c> marks the cells it gave up combo-neutral so the Misses they finally take
    /// cannot take that break a second time, under <see cref="WordSkipRule.Reclaimable"/> only
    /// (<see cref="TypeBeatComboFeed.OnWordAbandoned"/> / <see cref="TypeBeatComboFeed.OnAbandonSealed"/>,
    /// backlog 167). <c>AbandonReclaimed</c> is
    /// deliberately not wired: it carries health alone, and health is not simulated.</item>
    /// <item>An OFF-TIME press needs no seam at all under the live rule (backlog 199,
    /// <see cref="OffTimeRule"/>): it raises no <c>Mistyped</c> and no <c>ComboBroken</c>, and the
    /// <see cref="HitResult.Meh"/> its cell resolves with extends osu's combo by itself, exactly as
    /// the engine extends its own. Nothing is mirrored by hand, so nothing can double-count.</item>
    /// <item>A CORRECTED typo needs no seam either (backlog 210,
    /// <see cref="CorrectionCreditRule"/>): the cap is applied to the TIER inside the engine, so a
    /// corrected cell announces itself as an Ok and <see cref="TypeBeatResultMapping.CellResult"/>,
    /// which is the identity on the quality tiers, resolves it as one. Selecting the era is one
    /// assignment on the engine and nothing else.</item>
    /// <item>An UNCORRECTED typo needs no seam either (backlog 213,
    /// <see cref="UnfixedTypoWorthRule"/>), and it is the one axis the ENGINE knows nothing about:
    /// the seal path is unchanged, the key it writes is unchanged, and only what that key is WORTH
    /// moved. Selecting the era is one assignment on the score processor.</item>
    /// </list>
    ///
    /// <para><b>What it does not do.</b> No health, so PASS/FAIL is not re-derived: a replay ends
    /// where the run ended, and a run that would have survived longer under a different rule left no
    /// record of what it would have typed. Callers must recalculate PASSED runs only.</para>
    ///
    /// <para>The engine is fed exactly as <c>TypeBeatPlayfield.EngineTicker</c> feeds it: a
    /// display-cadence <c>Update</c> loop with each due frame applied as
    /// <c>Update(frameTime)</c> + the keystroke. <see cref="TypingEngine.Update"/> is monotonic and
    /// idempotent, so the cadence cannot change any judgement; it only decides when a seal lands
    /// relative to the next keystroke, which the recorded times already fix.</para>
    /// </summary>
    public static class TypeBeatReplayScorer
    {
        /// <summary>The display-frame cadence the engine ticker runs at; keystrokes interleave.</summary>
        private const double frame_ms = ReplayEngineFeed.FRAME_MS;

        /// <summary>
        /// How far past the last line's end the engine is ticked so every line seals. The engine
        /// seals a line once the clock passes its end plus its grace, and a play's final line has
        /// to seal for the account to be complete.
        /// </summary>
        private const double tail_ms = 10000;

        /// <summary>
        /// Re-derive the account for one run.
        /// </summary>
        /// <param name="playable">The playable beatmap the run was played on: the ruleset's own
        /// converted beatmap, with mods applied and nested per-cell objects built. This is what the
        /// score processor's <c>maximum_statistics</c> comes from, so it must be the same beatmap
        /// the client had.</param>
        /// <param name="mods">The run's mods. They reach three places: the engine (Gatekeeper,
        /// Fletcher, Mashing, Literate, Dyslexia), the score multiplier, and the rank
        /// adjustment.</param>
        /// <param name="replay">The recorded frames (see <see cref="TypeBeatReplayFrame"/>).</param>
        /// <param name="rule">The typo rule to judge under. Stored scores predating backlog 109
        /// were judged under <see cref="TypoRule.ImmediateMiss"/>.</param>
        /// <param name="comboRule">The combo-restore rule to judge under. Stored scores predating
        /// backlog 140 were played under <see cref="ComboRestoreRule.Never"/>, so re-deriving one
        /// under the live rule would hand it a max_combo its fingers never earned. Independent of
        /// <paramref name="rule"/>: a score from between backlog 109 and 140 is
        /// <see cref="TypoRule.Deferred"/> with <see cref="ComboRestoreRule.Never"/>.</param>
        /// <param name="spaceRule">Whether the spacebar is inside the timing challenge. Stored scores
        /// predating backlog 148 were played under <see cref="SpaceTimingRule.Timed"/>. Defaults to
        /// the LIVE rule, like <paramref name="rateRule"/>, so a caller that has not thought about
        /// eras gets today's judgement rather than a silently different one.</param>
        /// <param name="rateRule">Whether a rate mod scales the judgement windows. Stored scores
        /// predating backlog 150 were played under <see cref="RateWindowRule.Unscaled"/>. Only
        /// reaches a run that carries a rate mod, so it is the one era axis most rows are indifferent
        /// to.</param>
        /// <param name="skipRule">Whether an abandoned word stays re-typeable. Stored scores
        /// predating backlog 167 were played under <see cref="WordSkipRule.ImmediateMiss"/>, where
        /// the skip spent each abandoned cell's one result on a Miss then and there. Narrower still
        /// than <paramref name="rateRule"/>: it only reaches a run played with the space-skip setting
        /// on that actually skipped a word.</param>
        /// <param name="claimRule">Which break owns the streak when a redeemable one lands on an
        /// outstanding claim. Stored scores predating backlog 176 were played under
        /// <see cref="ComboClaimRule.LatestBreakWins"/>, where a break that cost nothing took the
        /// claim anyway, so re-deriving one under the live rule would hand it combo its fingers
        /// never earned. Reaches only a run that fumbled twice before correcting, but that is a
        /// max_combo difference wherever it lands, which is one of the quantities the
        /// recalculation tool reproduces.</param>
        /// <param name="offTimeRule">What an off-time press (the right character, outside the
        /// outermost Meh window) costs. Stored scores predating backlog 199 were played under
        /// <see cref="OffTimeRule.BreaksCombo"/>, where such a press zeroed the run and resolved its
        /// cell as a Miss. As wide an axis as <paramref name="spaceRule"/> and wider than the rest:
        /// it reaches every row that ever fumbled a beat, and the two arms disagree on
        /// <c>statistics</c>, on <c>max_combo</c>, on accuracy, on completion and on rank.</param>
        /// <param name="creditRule">What a CORRECTED typo's cell is worth. Stored scores predating
        /// backlog 210 were played under <see cref="CorrectionCreditRule.Full"/>, where a fix struck
        /// inside the Great window was worth a full 300 and the typo cost the play no accuracy at
        /// all. It reaches every row that ever fixed a typo, so it is one of the wide axes, but it
        /// moves fewer quantities than <paramref name="offTimeRule"/> does: <c>statistics</c>,
        /// accuracy and <c>total_score</c> only, with <c>max_combo</c>, the miss count, completion
        /// and rank identical under both arms.</param>
        /// <param name="worthRule">What an UNCORRECTED typo's cell is worth in accuracy. Stored
        /// scores predating backlog 213 were played under
        /// <see cref="UnfixedTypoWorthRule.MehCredit"/>, where such a cell was re-weighted to Meh's
        /// 50 of 300 rather than to a miss's 0. It reaches every row that ever left a typo standing,
        /// and it moves the same two quantities <paramref name="creditRule"/> does and no others:
        /// accuracy and <c>total_score</c>. <c>statistics</c> is IDENTICAL under both arms here,
        /// unlike under every other axis, because the fold is a consumer-side reclassification and
        /// the seal's key never moved.</param>
        /// <param name="skipSpaceCreditRule">Whether combo credited by the claim's OWN press counts
        /// as a streak that can take the claim away. Stored scores predating backlog 243 were played
        /// under <see cref="SkipSpaceCreditRule.AStreakLikeAnyOther"/>, where the space that skipped a
        /// word rebuilt the run to 1 on the gap it landed on and a typo on that same gap then broke a
        /// streak of 1, which was enough to overwrite the claim the skip had just taken. The narrowest
        /// axis of the set: it reaches only a row that skipped a word and broke again on that skip's
        /// own gap before earning a character back, and the only quantity it moves is
        /// <c>max_combo</c>, which it can only RAISE.</param>
        public static TypeBeatReplayAccount Score(
            IBeatmap playable,
            IReadOnlyList<Mod> mods,
            Replay replay,
            TypoRule rule,
            ComboRestoreRule comboRule,
            SpaceTimingRule spaceRule = SpaceTimingRule.Untimed,
            RateWindowRule rateRule = RateWindowRule.ScaledByRate,
            WordSkipRule skipRule = WordSkipRule.Reclaimable,
            ComboClaimRule claimRule = ComboClaimRule.StreakedBreakWins,
            OffTimeRule offTimeRule = OffTimeRule.MehHit,
            CorrectionCreditRule creditRule = CorrectionCreditRule.Capped,
            UnfixedTypoWorthRule worthRule = UnfixedTypoWorthRule.Nothing,
            SkipSpaceCreditRule skipSpaceCreditRule = SkipSpaceCreditRule.NotAStreakOfItsOwn)
        {
            ArgumentNullException.ThrowIfNull(playable);
            ArgumentNullException.ThrowIfNull(replay);

            mods ??= Array.Empty<Mod>();

            var lineObjects = playable.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ToList();

            // Normalize exactly as DrawableTypeBeatRuleset.createEngine does, so engine position ==
            // LineIndex == the key every CharJudgement is routed by.
            for (int i = 0; i < lineObjects.Count; i++)
                lineObjects[i].LineIndex = i;

            // A local rescore can reuse a playable built for the other Chinese input stream.
            if (playable.BeatmapInfo.Metadata.Language == BeatmapLanguage.Chinese && mods.Any(m => m is TypeBeatModPolyglot))
            {
                bool originalCells = TypeBeatModPolyglot.UsesOriginalChineseCells(replay);
                bool originalCells = TypeBeatModPolyglot.HasHanziInput(replay);
                foreach (var line in lineObjects)
                {
                    if (line.Polyglot == originalCells)
                        continue;

                    line.Polyglot = originalCells;
                    line.ApplyDefaults(playable.ControlPointInfo, playable.Difficulty);
                }
            }

            alignJapaneseSpaceEra(playable, lineObjects, mods, replay);

            // THE FRAME AXIS comes first, before an engine exists and before a frame is fed
            // (backlog 256). A Puppeteer run stores WALL stamps, not lyric times, and its track
            // times are re-derived by re-running the tape model; keyed on the CONFIG frame's own
            // bit 9 rather than on the mod list, so the frames describe themselves. For every other
            // replay this returns the same object and the pipeline below is untouched.
            replay = PuppeteerReplayTransform.Derived(playable, mods, replay);

            var engine = CreateEngine(playable, lineObjects, mods, rateRule);

            // The combo-restore rule is IMPLEMENTED in the engine (TypeBeatResultMapping
            // .FixRestoresTheComboBreak is read there and nowhere else), so setting it here is the
            // whole of the era gate: with it off no snapshot is ever taken, ComboRestored never
            // fires, and the feed's restore below is dead. That is deliberately the same shape the mods
            // use, and it is why live play and this cannot restore differently.
            engine.ComboRestore = comboRule;

            // The fifth axis, and ComboRestore's companion (backlog 176): who owns the streak when a
            // second break lands on an outstanding claim. Implemented in the engine's one snapshot
            // site, so selecting it here is the whole of that era gate, and it is inert under
            // ComboRestoreRule.Never, where no snapshot is ever taken.
            engine.ComboClaim = claimRule;

            // ComboClaim's own refinement (backlog 243), and set the same way: the rule is read at
            // the same single snapshot site, so selecting it here is the whole of that era gate. It
            // decides nothing under ComboClaimRule.LatestBreakWins, where no break is passive.
            engine.SkipSpaceCredit = skipSpaceCreditRule;

            // Same shape again, and set before a single frame is fed: the space exemption is
            // implemented inside ProcessKey, so selecting it here is the whole of that era gate.
            // Backlog 148 is the widest of the four axes, because every map has spaces, and it is
            // the one that decides whether a pre-148 row can be reproduced at all.
            engine.SpaceTiming = spaceRule;

            // Same shape a third time (backlog 167): the reclaim is implemented inside
            // skipCurrentWord, so selecting it here is the whole of that era gate. With it off no
            // cell ever enters the phantom state, so the feed's skip hooks are dead and the skip
            // misses its cells at the keypress exactly as a pre-167 client did.
            engine.WordSkip = skipRule;

            // Same shape a fourth time (backlog 199): what an off-time press costs the RUN is
            // implemented in the engine's one keypress arm, so selecting it here is half of that era
            // gate. The other half is the osu RESULT, which applyCellResult passes the same rule to,
            // and the two have to be the same value or the engine's combo and the score processor's
            // would part company. Passing one variable to both is what makes that structural.
            engine.OffTime = offTimeRule;

            // Same shape a fifth time (backlog 210), and the tidiest of them: the correction cap is
            // implemented in the engine's judging arms alone (EraRules.AwardedTier),
            // so selecting it here is the WHOLE of that era gate. Unlike the off-time axis it needs
            // no companion at applyCellResult, because the cap moves the TIER the engine announces and
            // CellResult is the identity on the three quality tiers: a capped cell arrives here as
            // an Ok and resolves as an Ok without this file knowing the rule exists.
            engine.CorrectionCredit = creditRule;

            var ruleset = new TypeBeatRuleset();

            var scoreProcessor = new TypeBeatScoreProcessor(ruleset);

            // The sixth axis (backlog 213), and the first that lives in the SCORE PROCESSOR rather
            // than in the engine: what an uncorrected typo's cell is worth in accuracy is decided
            // by GetBaseScoreForResult, which no engine rule can reach. So selecting it here is the
            // whole of that era gate, on the same terms as the five above, and it is set before the
            // beatmap is applied so the simulated maximum run and the real one are priced by one
            // rule. That simulation cannot contain an unfixed typo anyway (it is a run of maximum
            // results), which is exactly why the accuracy DENOMINATOR does not move with the arm.
            scoreProcessor.UnfixedTypoWorth = worthRule;

            // Mods BEFORE the beatmap: ApplyBeatmap stores MaximumTotalScore, which is computed
            // through the score multiplier (ScoreProcessor.ApplyBeatmap's own note).
            scoreProcessor.Mods.Value = mods;
            bool japaneseCharacterTiming = replay.Frames.OfType<TypeBeatReplayFrame>().FirstOrDefault(f => f.IsConfigExtended)?.JapaneseCharacterTiming == true;
            bool japaneseInputScoring = replay.Frames.OfType<TypeBeatReplayFrame>().FirstOrDefault(f => f.IsConfigExtended)?.JapaneseInputScoring == true;
            foreach (var cell in lineObjects.SelectMany(l => l.NestedHitObjects.OfType<TypeBeatCharObject>()))
                cell.ConfigureJapaneseScoring(japaneseCharacterTiming, japaneseInputScoring);
            scoreProcessor.ApplyBeatmap(playable);

            var cells = new CellRegistry(lineObjects);

            // DrawableTypeBeatHitObject.ApplyCharJudgement: the same mapping the drawable calls, and
            // the FIRST result on a cell wins.
            void applyCellResult(CharJudgement judgement)
            {
                if (TypeBeatResultMapping.CellResult(judgement.Type, rule, offTimeRule) is HitResult result)
                    cells.Resolve(scoreProcessor, judgement.LineIndex, judgement.CellIndex, result, judgement.Phase,
                        judgement.Inputs?.Select(i => TypeBeatResultMapping.CellResult(i.Type, rule, offTimeRule) ?? HitResult.Miss).ToArray(), judgement.Upgraded, judgement.Delta);
            }

            // TypeBeatPlayfield.applySealResults: every still-unresolved cell takes the result
            // TypeBeatComboFeed.SealedCellResult decides (and marks), then the line its inert one.
            // The feed has already written the seal's back-dated break when this runs.
            void applySealResults(LineSealResult sealResult) => cells.Seal(scoreProcessor, sealResult.LineIndex, engine, rule);

            // The drawable layer's seams, through the very call TypeBeatPlayfield makes: every
            // result-less combo write, the mistype count and the combo-neutral marks are
            // TypeBeatComboFeed's, so the two cannot write combo differently. What is left here is
            // the one thing the drawables own, applying the cell and line RESULTS. Health is the
            // other half of several of these seams and is not simulated.
            int consumed;

            // As TypeBeatPlayfield.onHoldTailJudged / onHoldTickJudged: a hold's tail and ticks take
            // their own results, outside TypeBeatComboFeed, and a never-opened hold's are marked
            // combo-neutral first.
            void onHoldTailJudged(HoldTailJudgement judgement)
            {
                if (judgement.AtSeal)
                    scoreProcessor.MarkTailComboNeutral(judgement.LineIndex, judgement.CellIndex);

                cells.ResolveHoldPart(scoreProcessor, judgement.LineIndex, judgement.CellIndex, -1, TypeBeatResultMapping.TailResult(judgement.Type));
            }

            void onHoldTickJudged(HoldTickJudgement judgement)
            {
                if (judgement.Neutral)
                    scoreProcessor.MarkTickComboNeutral(judgement.LineIndex, judgement.CellIndex, judgement.TickIndex);

                cells.ResolveHoldPart(scoreProcessor, judgement.LineIndex, judgement.CellIndex, judgement.TickIndex, TypeBeatResultMapping.TickResult(judgement.Hit));
            }

            engine.HoldTickJudged += onHoldTickJudged;
            engine.HoldTailJudged += onHoldTailJudged;

            try
            {
                using (TypeBeatComboFeed.Attach(engine, () => scoreProcessor, rule, applyCellResult, applySealResults))
                    consumed = feed(engine, replay);
            }
            finally
            {
                engine.HoldTickJudged -= onHoldTickJudged;
                engine.HoldTailJudged -= onHoldTailJudged;
            }

            var populated = new ScoreInfo { Ruleset = ruleset.RulesetInfo };
            scoreProcessor.PopulateScore(populated);

            var statistics = populated.Statistics.Where(kvp => kvp.Value != 0).ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
            var maximumStatistics = populated.MaximumStatistics.Where(kvp => kvp.Value != 0).ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

            return new TypeBeatReplayAccount
            {
                Statistics = statistics,
                MaximumStatistics = maximumStatistics,
                MaxCombo = populated.MaxCombo,
                TotalScore = populated.TotalScore,
                TotalScoreWithoutMods = populated.TotalScoreWithoutMods,
                Accuracy = populated.Accuracy,
                Completion = TypeBeatScoreProcessor.ComputeCompletion(populated),
                Rank = populated.Rank,
                UnconsumedFrames = replay.Frames.Count - consumed,
            };
        }

        /// <summary>
        /// THE JAPANESE SPACE ERA (backlog 415), a CELL LIST era: a Japanese Polyglot replay recorded
        /// without extended bit 8 was played on cells that kept the authored original-script spaces
        /// between words, and its line objects have to be built that way (see
        /// <see cref="TypeBeatModPolyglot.LegacyJapaneseSpaces"/>). The player builds the watched
        /// beatmap with the replay in hand; a headless caller hands this a playable built without
        /// it, so a line object stamped for the other era is restamped here and its nested objects
        /// rebuilt (<see cref="HitObject.ApplyDefaults"/>, which is what built them), before the
        /// engine, the Puppeteer transform and the score processor read them. Every playable built
        /// for the replay's own era, which is every live-era replay, is left untouched.
        ///
        /// <para>The AUTHORED READING era (extended bit 16, see
        /// <see cref="TypeBeatModPolyglot.LegacyJapaneseReadings"/>) is realigned the same way: it leaves the
        /// cells alone but sets the minimum romaji inputs the nested objects are scored on.</para>
        /// </summary>
        private static void alignJapaneseSpaceEra(IBeatmap playable, IReadOnlyList<TypeBeatHitObject> lineObjects, IReadOnlyList<Mod> mods, Replay replay)
        {
            if (!mods.Any(m => m is TypeBeatModPolyglot))
                return;

            bool legacy = TypeBeatModPolyglot.LegacyJapaneseSpacesFor(replay);
            bool legacyReadings = TypeBeatModPolyglot.LegacyJapaneseReadingsFor(replay);
            bool legacyAlignment = TypeBeatModPolyglot.LegacyJapaneseAlignmentFor(replay);
            bool legacySyllables = TypeBeatModPolyglot.LegacyJapaneseSyllablesFor(replay);

            foreach (var line in lineObjects)
            {
                if ((line.LegacyJapaneseSpaces == legacy && line.LegacyJapaneseReadings == legacyReadings && line.LegacyJapaneseAlignment == legacyAlignment
                     && line.LegacyJapaneseSyllables == legacySyllables) || !JapaneseReading.IsJapanese(line.PolyglotLanguage))
                    continue;

                line.LegacyJapaneseSpaces = legacy;
                line.LegacyJapaneseReadings = legacyReadings;
                line.LegacyJapaneseAlignment = legacyAlignment;
                line.LegacyJapaneseSyllables = legacySyllables;
                line.ApplyDefaults(playable.ControlPointInfo, playable.Difficulty);
            }
        }

        /// <summary>
        /// The engine <c>DrawableTypeBeatRuleset.createEngine</c> would build for this beatmap, with
        /// every mod's engine settings applied through the same
        /// <see cref="IApplicableToTypingEngine.ApplyToEngine"/> the live factory calls.
        /// <c>AllowWrongInput</c>, <c>SpaceSkipsWord</c>, <c>SyllableTiming</c>,
        /// <c>WrongInputOnWordGaps</c>, <c>StrictSpaces</c>, <c>CharTimedStretch</c>,
        /// <c>FlexibleLineSnap</c>, <c>BoundedRush</c>, <c>FirstCharTiming</c>,
        /// <c>BackDatedSealBreak</c>, <c>LosslessSkipReclaim</c>, <c>FoldsDisplacedClaim</c>,
        /// <c>UnhalvedHardRockWindows</c>, <c>ManualNewlines</c>, <c>NewlineOnTypedLetter</c> and
        /// <c>FirstLineLeadIn</c>, and every era on the extended frame's second word, are
        /// deliberately NOT decided by the mods or by any config: the replay's CONFIG frames carry
        /// what the run was judged under and overwrite every one of them, including the few a mod
        /// writes first, Gatekeeper's, Hard Rock's and Fletcher's (see
        /// <see cref="ReplayEngineFeed.Apply"/> and the bit table it walks,
        /// <see cref="ReplayEraBits"/>), which is the only thing that judges
        /// a pre-Gatekeeper strict run right. The one flag the frame cannot carry is which MODS the
        /// score holds, so <c>HardRockFromMod</c> (like <c>FlexibleCaretFromMod</c>) IS set here, and
        /// the engine pairs it with the frame's era bit.
        ///
        /// <para>Public because <see cref="PuppeteerReplayTransform"/> builds its scratch engine
        /// here too (backlog 256). That engine exists to produce the tape's ARMS rather than
        /// judgements, but it has to be the same engine this one is or a wall-stamped run would be
        /// re-timed against a line lifecycle it was never judged on, so the two share a builder
        /// rather than agreeing by inspection.</para>
        /// </summary>
        public static TypingEngine CreateEngine(IBeatmap playable, IReadOnlyList<TypeBeatHitObject> lineObjects, IReadOnlyList<Mod> mods, RateWindowRule rateRule)
        {
            TimingGranularity granularity = lineObjects.Count > 0 ? lineObjects[0].Granularity : TimingGranularity.Line;

            var lyricBeatmap = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata
                {
                    Artist = playable.BeatmapInfo.Metadata.Artist,
                    Title = playable.BeatmapInfo.Metadata.Title,
                    FolderPath = string.Empty,
                    AudioFileName = playable.BeatmapInfo.Metadata.AudioFile,
                    HasWordTiming = granularity != TimingGranularity.Line,
                },
                Lines = lineObjects.Select(h => h.Line).ToList(),
                Granularity = granularity,
            };

            bool literate = mods.Any(m => m is TypeBeatModLiterate);

            // POLYGLOT (backlog 331) is identified by the mod in the score, like Literate: no era bit.
            bool polyglot = mods.Any(m => m is TypeBeatModPolyglot)
                             && (playable.BeatmapInfo.Metadata.Language != BeatmapLanguage.Chinese || lineObjects.Any(h => h.Polyglot));

            // The Japanese SPACE era (backlog 415) is read off the stamp the nested objects were built
            // from, exactly as the live factory reads it (see alignJapaneseSpaceEra in Score).
            bool legacyJapaneseSpaces = polyglot && lineObjects.Any(h => h.LegacyJapaneseSpaces);

            // SHORTHAND, likewise.
            bool shorthand = mods.Any(m => m is TypeBeatModShorthand);

            // SPACELESS, likewise: the mod list is the whole of its replay contract (no CONFIG bit),
            // and the space frames a run under it could hold are refused by the engine itself.
            bool spaceless = mods.Any(m => m is TypeBeatModSpaceless);

            var engine = new TypingEngine(lyricBeatmap, literate, polyglot, polyglot ? TypeBeatModPolyglot.LanguageFor(playable) : null, legacyJapaneseSpaces, shorthand, spaceless,
                legacyJapaneseAlignment: polyglot && lineObjects.Any(h => h.LegacyJapaneseAlignment),
                legacyJapaneseSyllables: polyglot && lineObjects.Any(h => h.LegacyJapaneseSyllables))
            {
                // The Japanese authored reading era starts on the nested objects' stamp, as the live factory's does.
                JapaneseAuthoredReadings = !(polyglot && lineObjects.Any(h => h.LegacyJapaneseReadings)),
            };

            // SyllableTiming is NOT selected here, and deliberately not: it is the one era axis
            // that travels in the replay itself (CONFIG frame, bit 2), so ReplayEngineFeed.Apply
            // sets it from the run's own header before a single keystroke is judged. The engine
            // default is false, which is exactly what a replay with no CONFIG frame, and every
            // replay written before backlog 179, must re-derive under: those runs were judged on
            // point targets. A replay recorded by the live client carries the bit set and
            // re-derives on syllable spans, which is what it was played on.
            //
            // A HARD ROCK replay is the one live run that carries the bit CLEAR (backlog 180: HR
            // reverts the judgement rule, so a press is graded on its own character target). The
            // mod's own ApplyToEngine (below) writes the bit clear as well, which is the engine
            // default anyway, and the frame overwrites it, so the same run cannot get two answers
            // that disagree.
            //
            // WrongInputOnWordGaps (backlog 181) is not selected here either, for exactly the same
            // reasons: it travels in the CONFIG frame (bit 3), the engine default is the classic
            // strict word gap every pre-181 replay was played on, and HR carries the bit SET like
            // every other live stack, because it is an input-model axis and not a window one.
            //
            // StrictSpaces (backlog 184, CONFIG frame bit 4) is the third of those, on the same
            // terms: the default is the pre-184 space behaviour every stored replay was played on,
            // and the bit is set for every live stack because the spacebar's meaning is not a mod's
            // business.
            //
            // CharTimedStretch (backlog 209, CONFIG frame bit 6) is the fourth, and closest to the
            // first: it narrows SyllableTiming so a freestyle slot or a stretched identical-character
            // run is judged on its own character target. The default is the pure span rule every
            // stored replay was scored on, mashed sections included, and the bit is set for every
            // live stack (inert under Hard Rock, which has SyllableTiming clear anyway).
            //
            // FirstCharTiming (backlog 247, CONFIG frame bit 8) is the fifth, and the second
            // narrowing on the same axis: a syllable's first character is judged on its distance
            // from the syllable's start rather than paid 0 anywhere in the span. The default is
            // the whole-span rule every stored replay's first characters were scored on, and the
            // bit is set for every live stack on the same terms as bit 6.
            //
            // BackDatedSealBreak (backlog 259, CONFIG frame bit 10) is the sixth, and the only one
            // that moves no keystroke: the default is the outright wipe every stored replay's seals
            // took, and the bit is set for every live stack, because when a break lands is not a
            // mod's business either.
            //
            // LosslessSkipReclaim (backlog 260, CONFIG frame bit 11) is the seventh, and the second
            // that moves no keystroke: the default is the increment every stored replay's skips
            // dropped (the rush cap charging the skipping space for the word it gave up, and the
            // passive claim arm dropping the run it stood on), and the bit is set for every live
            // stack, because what a skip costs is not a mod's business either.
            //
            // FoldsDisplacedClaim (backlog 262, CONFIG frame bit 12) is the eighth, and the third
            // that moves no keystroke: the default is the outright discard every stored replay's
            // displacing break took, and the bit is set for every live stack, because what a second
            // accident costs is not a mod's business either.
            //
            // UnhalvedHardRockWindows (backlog 264, CONFIG frame bit 13) is the ninth, and the first
            // since bit 8 that is about WINDOWS: the default is the HALVED ladder, the bit is set for
            // every live stack, and it is inert wherever Hard Rock is not on the score. It is the one
            // era bit that IS a mod's business, which is why it takes a second source below rather
            // than standing on the frame alone. What it halves is the ladder as it ships TODAY: this
            // bit is an era for the halving and not for the constants under it, so a retune of the
            // single ladder moves both arms together.
            //
            // FirstLineLeadIn (CONFIG frame bit 16) is on the same terms as bits 3, 4 and 7: the
            // default is the gate every stored replay's first line opened on (a press before the
            // line's own activation refused), the bit is set for every live stack, and where the
            // first line opens is not a mod's business, so there is nothing to select here.
            //
            // RushCapCostsAccuracy (backlog 347) is the first era on the SECOND flags word, the
            // extended CONFIG frame, and is on the same terms again: the default is the combo break
            // at a cap of five every stored replay's rushes took, the live stack sets it, and
            // ReplayEngineFeed.Apply clears it on the CONFIG frame and sets it from the extended one,
            // so BOTH arms are selected by the replay itself and this builder chooses neither. The
            // one mod that touches the cap, Puppeteer, exempts it below for both arms alike.
            // InputEra2 is the second bit of that word and is on the same terms again: the replay
            // selects it, and this builder chooses neither arm. AuthoredSyllablesOnly (bit 2,
            // backlog 363) is the third, on the same terms: the lines carry both groupings and the
            // replay's own header picks one.
            //
            // This list stops there. The bits since (AlignSubdivisionTargets, EarlyFinish, the four
            // Japanese eras and KeyTimeJudgement on the second word, and ManualNewlines and
            // NewlineOnTypedLetter on the first) are on the same terms, and the complete set is the
            // bit table, ReplayEraBits, which ReplayEngineFeed.Apply walks.
            // KeyTimeJudgement selects nothing at all here: it says which instant the frames were
            // stamped at, and a frame is fed at its own time on either arm.

            // EVERY MOD'S ENGINE SETTINGS COME FROM THE MOD ITSELF (IApplicableToTypingEngine), the
            // same code DrawableTypeBeatRuleset.createEngine runs for a live play, so a judgement mod
            // cannot reach one factory and miss the other. A replay carries KEYSTROKES and is
            // re-judged from scratch, so a missing mod would re-grade every stored run of it on rules
            // it was never played on. What the mods write here:
            //
            // - Window scales, MULTIPLIED in so they compose in any order (see
            //   TypingEngine.WindowScale): Easy (with its word shelter), Puppeteer (with its rush-cap
            //   exemption, a mod flag and not an era) and the four rate mods. Easy and Puppeteer are
            //   not era-dependent: no stored row predates either, so there is no era in which their
            //   arm should be off.
            // - Mod facts the CONFIG frame cannot carry, because a score's mods travel on the score:
            //   HardRockFromMod (paired with the frame's bit 13 by the engine, an assignment and not a
            //   multiply, since the CONFIG frame is re-fed on every backwards seek) and
            //   FlexibleCaretFromMod for the retired FT mod (its frames carry bit 5 clear, and Apply
            //   ORs this into the caret while still taking the snap from the bit).
            // - Mod-only flags no CONFIG bit carries: Mashing and Dyslexia.
            // - Flags the CONFIG frame DOES carry (Gatekeeper's wrong-input model, Hard Rock's point
            //   targets, Fletcher's pinned caret).
            //
            // THE ORDER IS THE RULE: the mods write first, here, and a CONFIG frame, when the replay
            // has one, is fed afterwards and overwrites every era it carries, so for a recorded run
            // the frames and not the mod list decide those flags. A replay with NO CONFIG frame (a
            // bare stream, or autoplay's lone extended header) is therefore re-derived with the
            // mods' values on them rather than the engine defaults: under Gatekeeper that is
            // AllowWrongInput false where the default is true (Hard Rock's and Fletcher's writes
            // equal the defaults). No recorded run lacks the frame, because the recorder writes it
            // before the first keystroke, so this decides only synthetic and autoplay streams;
            // EngineModWiringTest pins it.
            //
            // The rate mods are the one arm with an era switch: DT / NC / HT / DC have been ranked
            // for the whole life of the score table, so every stored rate row was judged on windows
            // fixed in beatmap milliseconds. Under RateWindowRule.Unscaled they are skipped, which is
            // exactly what a pre-150 client did. The rate is the mod's own user-adjustable
            // SpeedChange, and Wind Up / Wind Down are deliberately not among them: a ramp's rate is
            // a function of time, which one scale set before the first keypress cannot express.
            //
            // PuppeteerReplayTransform's scratch engine is built by THIS method, so its
            // co-simulation picks every arm up with no line of its own.
            //
            // BoundedRush (backlog 218, CONFIG frame bit 7) is another of the frame-selected eras
            // above (left out of their count when it was written), and it is a CARET era rather
            // than a judgement one: the default is the unbounded roll every stored replay was played
            // with, and the bit is set for every live stack, inert wherever the caret is pinned.
            TypingEngineMods.Apply(engine, mods, TypeBeatResultMapping.RateScalesTheWindows(rateRule));

            return engine;
        }

        /// <summary>
        /// <c>TypeBeatPlayfield.EngineTicker</c>, headless. Returns how many frames were applied.
        /// </summary>
        private static int feed(TypingEngine engine, Replay replay)
        {
            var frames = replay.Frames.OfType<TypeBeatReplayFrame>().ToList();

            double end = engine.Lines.Count > 0
                ? engine.Lines[^1].EndTime + engine.Lines[^1].SealGraceMs + tail_ms
                : tail_ms;

            // The last frame the engine is fed, so a key that came up after it (a key frame never
            // reaches the engine) does not run the ticks on past where the same replay without key
            // frames stops.
            var lastFed = frames.LastOrDefault(f => !f.IsKeyEvent);

            if (lastFed != null)
                end = Math.Max(end, lastFed.Time + tail_ms);

            // The ticks cost a pass each up to the last stamp, and the stamps come from a score file:
            // unbounded, one frame stamped years out held a caller for days. 24 hours is the bound the
            // Puppeteer derivation has, which no run reaches; frames past it are applied where the
            // engine stands at it, so every real replay scores as before.
            end = Math.Min(end, PuppeteerReplayTransform.MAX_WALL_TICKS);

            int next = 0;

            for (double now = 0; now <= end; now += frame_ms)
            {
                while (next < frames.Count && frames[next].Time <= now)
                {
                    apply(engine, frames[next]);
                    next++;
                }

                engine.Update(now);
            }

            while (next < frames.Count)
            {
                apply(engine, frames[next]);
                next++;
            }

            engine.Update(end);

            return next;
        }

        /// <summary>
        /// Shared with the live feeder so the claim above (that this reproduces the drawable layer's
        /// call sequence exactly) is structural rather than a comment two files apart.
        /// </summary>
        private static void apply(TypingEngine engine, TypeBeatReplayFrame frame) => ReplayEngineFeed.Apply(engine, frame);

        /// <summary>
        /// The nested per-cell scoring objects, indexed the way the playfield indexes their
        /// drawables, plus the one thing the drawables own: a cell takes exactly ONE osu result,
        /// the first offered.
        /// </summary>
        private sealed class CellRegistry
        {
            private readonly Dictionary<int, LineCells> lines = new Dictionary<int, LineCells>();

            public CellRegistry(IReadOnlyList<TypeBeatHitObject> lineObjects)
            {
                foreach (var lineObject in lineObjects)
                {
                    var line = new LineCells(lineObject);

                    foreach (var nested in lineObject.NestedHitObjects.OfType<TypeBeatCharObject>())
                        line.Cells[(nested.CellIndex, nested.Phase)] = new Cell(nested);

                    foreach (var nested in lineObject.NestedHitObjects)
                    {
                        if (TypeBeatResultMapping.HoldPartKey(nested) is { } key)
                            line.HoldParts[(key.Cell, key.Tick)] = new Cell(nested);
                    }

                    lines[lineObject.LineIndex] = line;
                }
            }

            public void Resolve(ScoreProcessor scoreProcessor, int lineIndex, int cellIndex, HitResult result, int phase = 0, IReadOnlyList<HitResult>? inputs = null, bool upgraded = false, double? delta = null)
            {
                if (!lines.TryGetValue(lineIndex, out var line) || !line.Cells.TryGetValue((cellIndex, phase), out var cell))
                    return;

                cell.Apply(scoreProcessor, result, inputs, upgraded, delta);
            }

            /// <summary><see cref="Resolve"/> for a hold's tail (tick -1) or tick.</summary>
            public void ResolveHoldPart(ScoreProcessor scoreProcessor, int lineIndex, int cellIndex, int tickIndex, HitResult result)
            {
                if (lines.TryGetValue(lineIndex, out var line) && line.HoldParts.TryGetValue((cellIndex, tickIndex), out var part))
                    part.Apply(scoreProcessor, result);
            }

            public void Seal(ScoreProcessor scoreProcessor, int lineIndex, TypingEngine engine, TypoRule rule)
            {
                if (!lines.TryGetValue(lineIndex, out var line))
                    return;

                foreach ((var key, var cell) in line.Cells)
                {
                    if (cell.Judged)
                        continue;

                    cell.Apply(scoreProcessor, cell.Enabled ? TypeBeatComboFeed.SealedCellResult(scoreProcessor, engine, lineIndex, key.Cell, rule) : HitResult.IgnoreHit);
                }

                line.Apply(scoreProcessor, TypeBeatResultMapping.LINE_RESULT);
            }
        }

        private sealed class LineCells(TypeBeatHitObject lineObject)
        {
            /// <summary>
            /// SORTED, because <see cref="CellRegistry.Seal"/> walks it and since backlog 124 the
            /// order reaches the score: a Miss breaks combo and an unfixed typo is weighted by the
            /// combo it finds. Ascending cell order is what
            /// <c>DrawableTypeBeatHitObject.ApplySealResults</c> walks, and the two have to agree.
            /// </summary>
            public readonly SortedDictionary<(int Cell, int Phase), Cell> Cells = new SortedDictionary<(int Cell, int Phase), Cell>();

            /// <summary>Hold tails (tick -1) and ticks, keyed by (held cell, tick).</summary>
            public readonly Dictionary<(int Cell, int Tick), Cell> HoldParts = new Dictionary<(int, int), Cell>();

            private readonly Slot slot = new Slot(lineObject);

            public void Apply(ScoreProcessor scoreProcessor, HitResult result) => slot.Apply(scoreProcessor, result);
        }

        /// <summary>A cell, hold tail or hold tick.</summary>
        private sealed class Cell(HitObject hitObject)
        {
            // A Japanese finish phase is scored off (ScoringEnabled); hold tails and ticks always score.
            public bool Enabled => hitObject is not TypeBeatCharObject charObject || charObject.ScoringEnabled;
            private readonly Slot slot = new Slot(hitObject);

            /// <summary><c>DrawableHitObject.Judged</c>: this cell has already taken its one result.</summary>
            public bool Judged => slot.Judged;

            public void Apply(ScoreProcessor scoreProcessor, HitResult result, IReadOnlyList<HitResult>? inputs = null, bool upgraded = false, double? delta = null) => slot.Apply(scoreProcessor, result, inputs, upgraded, delta);
        }

        /// <summary>
        /// One judged object. <c>DrawableHitObject</c> holds exactly one
        /// <see cref="JudgementResult"/> per object and <c>ApplyResult</c> refuses to run twice
        /// (<c>Judged</c>); this is that, without the drawable.
        /// </summary>
        private sealed class Slot(HitObject hitObject)
        {
            private readonly TypeBeatJapaneseJudgementResult result = new TypeBeatJapaneseJudgementResult(hitObject, hitObject.Judgement);

            private bool judged;

            public bool Judged => judged;

            public void Apply(ScoreProcessor scoreProcessor, HitResult hitResult, IReadOnlyList<HitResult>? inputs = null, bool upgraded = false, double? delta = null)
            {
                if (judged)
                {
                    if (upgraded && scoreProcessor is TypeBeatScoreProcessor processor)
                        processor.UpdateCellResult(result, hitResult, delta, inputs);
                    return;
                }

                judged = true;
                result.Type = hitResult;
                result.InputResults = inputs;
                result.JudgedTimeOffset = delta;
                scoreProcessor.ApplyResult(result);
            }
        }
    }
}
