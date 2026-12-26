// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using osu.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Bindings;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Configuration;
using typebeat.Game.Rulesets.Difficulty;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Replays.Types;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.Scoring.Legacy;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Ranking.Statistics;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Storyboards;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat
{
    public partial class TypeBeatRuleset : Ruleset, ILegacyRuleset
    {
        static TypeBeatRuleset()
        {
            // Runs when RulesetStore instantiates the ruleset at game startup, before any
            // beatmap import or load can request a decoder, covering both paths. Tests call
            // Register() directly.
            LyricBeatmapDecoder.Register();
        }

        public override string Description => "type!beat";

        public override string PlayingVerb => "Typing lyrics";

        public override DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods = null) =>
            new DrawableTypeBeatRuleset(this, beatmap, mods);

        public override IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap) =>
            new TypeBeatBeatmapConverter(beatmap, this);

        public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap) =>
            new TypeBeatDifficultyCalculator(RulesetInfo, beatmap);

        /// <summary>
        /// pp for a finished score, for the shared results-screen components that reach it this way
        /// (the score panel's pp readout and the performance breakdown chart). Without it they fall
        /// back to a hardcoded 0 for every type!beat play.
        /// </summary>
        public override PerformanceCalculator CreatePerformanceCalculator() => new TypeBeatPerformanceCalculator(this);

        /// <summary>Ranked mods earn pp only at a standard clock rate: a custom Double Time or Half Time
        /// speed still ranks on the score leaderboards but earns no pp, so mod select shows it as unranked.</summary>
        public override bool ModsEarnPerformancePoints(IReadOnlyList<Mod> mods, BeatmapInfo? beatmap)
            => base.ModsEarnPerformancePoints(mods, beatmap) && PerformancePoints.EligibleRate(mods) != null;

        public override bool ScoreSupportsPerformancePoints(ScoreInfo score)
            => PolyglotRatingSupport.SupportsDeclaredLanguage(score.BeatmapInfo?.Metadata.Language ?? BeatmapLanguage.Unspecified, score.Mods);

        /// <summary>
        /// A number shows only for a play that earns pp. An unranked mod (Mashing and the like) gets the dash and the
        /// "not granted because of unranked mods" hover text, as in osu!, not a local estimate drawn like real pp.
        /// </summary>
        public override bool ScoreCanDisplayPerformancePoints(ScoreInfo score)
            => ScoreEarnsPerformancePoints(score) && ScoreSupportsPerformancePoints(score);

        public override IEnumerable<Mod> GetModsFor(ModType type) => type switch
        {
            ModType.DifficultyReduction => new Mod[]
            {
                new TypeBeatModEasy(),
                new TypeBeatModNoFail(),
                new TypeBeatModHalfTime(),
                new TypeBeatModDaycore(),
                new TypeBeatModShorthand(),
                new TypeBeatModSpaceless(),
            },
            ModType.DifficultyIncrease => new Mod[]
            {
                new TypeBeatModHardRock(),
                new TypeBeatModSuddenDeath(),
                new TypeBeatModDoubleTime(),
                new TypeBeatModNightcore(),
                new TypeBeatModFlashlight(),
                new TypeBeatModLiterate(),
                new TypeBeatModRecite(),
            },
            ModType.Conversion => new Mod[]
            {
                new TypeBeatModFletcher(),
                new TypeBeatModGatekeeper(),
                new TypeBeatModDyslexia(),
                new TypeBeatModPolyglot(),
            },
            ModType.Automation => new Mod[]
            {
                new TypeBeatModAutoplay(),
                new TypeBeatModMashing(),
            },
            ModType.Fun => new Mod[]
            {
                new TypeBeatModMuted(),
                new ModWindUp(),
                new ModWindDown(),
                new TypeBeatModPuppeteer(),
            },
            // NOT a player-facing column: ModSelectOverlay builds columns for the five types above
            // only, and marks every System mod invalid for selection. What listing them here DOES
            // buy is resolution: Ruleset.CreateAllMods walks every ModType, so a stored score's
            // acronym still resolves to a real mod instead of UnknownMod.
            //
            // "FT" keeps its 0.98x multiplier, its 0.90x pp and (crucially) the
            // flexible-caret-without-snap era it was played under; see TypeBeatModLegacyFletcher.
            // "CT" keeps its own control law, so an old Conductor replay still watches as it was
            // played; backlog 257 retired it when Puppeteer took over as the one follower (and took
            // the NAME "Conductor" with it), and see TypeBeatModConductor for why the acronym can
            // never be re-pointed at the mod that replaced it.
            ModType.System => new Mod[]
            {
                new TypeBeatModLegacyFletcher(),
                new TypeBeatModConductor(),
                // The synthetic "CL" (backlog 398): the server appends it to a score played on a
                // version of the map that is not the ranked one. Not selectable (System), but listed
                // so a stored CL row renders "Classic" rather than UnknownMod. See TypeBeatModClassic.
                new TypeBeatModClassic(),
                // The synthetic "MB" (backlog 513): on every play made in the phone app, and on a
                // browser play typed through a phone's on-screen keyboard. Listed for the same reason
                // as CL, so an MB row renders "Mobile" rather than UnknownMod. See TypeBeatModMobile.
                new TypeBeatModMobile(),
            },
            _ => Array.Empty<Mod>(),
        };

        public override Mod? GetMobileMod() => CreateMod<TypeBeatModMobile>();

        public override ScoreMultiplierCalculator CreateScoreMultiplierCalculator(ScoreMultiplierContext context) =>
            new TypeBeatScoreMultiplierCalculator(context);

        /// <summary>
        /// type!beat maps are stored in the "type!beat file format" .osu variant (currently v2,
        /// <see cref="LyricOsuFormat.FORMAT_VERSION"/>); the legacy encoder cannot represent the
        /// [Lyrics] section, so the ruleset serialises itself. This also makes the editor treat the
        /// ruleset as save-capable despite not being legacy.
        /// </summary>
        public override bool CanEncodeToNativeFormat => true;

        public override void EncodeToNativeFormat(IBeatmap beatmap, Storyboard? storyboard, System.IO.TextWriter writer) =>
            TypeBeatBeatmapEncoder.Encode(beatmap, storyboard, writer);

        /// <summary>
        /// Five things in this format are cosmetic for online status. The intro beatdrop
        /// (<c>beatdrop_ms</c>) only soundtracks the main-menu intro, the [Events] video offset only
        /// syncs a decorative clip to the song, the magic line's FORMAT VERSION says how to read
        /// the file rather than what is in it, the [Editor] block is what the editor remembers, and
        /// no typed character is timed by the BPM of the [TimingPoints] block. The server keeps the
        /// rank for all five. So a save that changes only those,
        /// or the line endings of the system it is saved on, must not demote a ranked map to
        /// LocallyModified: compare with all of them normalised out. Everything else, the video's FILE
        /// included, still counts.
        /// </summary>
        public override bool NativeEncodingsEquivalentForStatus(string encodedA, string encodedB) =>
            normaliseForStatus(encodedA) == normaliseForStatus(encodedB);

        /// <summary>
        /// A map holding words the romaniser could not spell (backlog 330) is saved and played
        /// locally but not submitted: see <see cref="LyricOriginals.SubmissionRefusal"/>, or words
        /// carrying objects a play would not honour: see <see cref="WordObjectsSubmission"/>.
        /// </summary>
        public override string? GetSubmissionRefusal(IBeatmap beatmap)
            => LyricOriginals.SubmissionRefusal(beatmap) ?? WordObjectsSubmission.Refusal(beatmap);

        public override (string Typed, string Original) GetLyrics(IBeatmap beatmap)
        {
            var lines = beatmap.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line).ToList();

            return (string.Join('\n', lines.Select(l => l.RawText)),
                LyricOriginals.HasOriginals(lines) ? string.Join('\n', lines.Select(originalOf)) : string.Empty);
        }

        /// <summary>
        /// The words of the lyric lines as the mapper wrote them, with their sung times, in line order. A word with syllable boundaries
        /// comes as one entry per syllable (its text cut as <see cref="SyllableSegments"/> cuts it), each from its boundary to the next.
        /// A freestyle mark (<see cref="Typeability.FREESTYLE_MARKER"/>) stands for no written lyric and is dropped.
        /// </summary>
        public override IReadOnlyList<SungWord> GetSungWords(IBeatmap beatmap)
        {
            var sung = new List<SungWord>();

            foreach (var hitObject in beatmap.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex))
            {
                foreach (var unit in hitObject.Line.Units)
                {
                    var texts = SyllableSegments.SegmentTexts(unit.Text, SyllableSegments.SplitsFor(unit));
                    bool continuesWord = false;

                    for (int i = 0; i < texts.Count; i++)
                    {
                        string text = Typeability.ToPlain(string.Concat(texts[i].Where(c => !Typeability.IsFreestyle(c))));

                        if (text.Length == 0)
                            continue;

                        double start = i == 0 ? unit.StartTime : unit.SyllableBoundaries[i - 1];
                        double end = i + 1 < texts.Count ? unit.SyllableBoundaries[i] : unit.EndTime;

                        sung.Add(new SungWord(text, start, end, continuesWord, hitObject.LineIndex));
                        continuesWord = true;
                    }
                }
            }

            return sung;
        }

        /// <summary>
        /// The backing vocals of the lyric lines, each leaning as it does in a play.
        /// </summary>
        public override IReadOnlyList<BackingWord> GetBackingWords(IBeatmap beatmap)
            => beatmap.HitObjects.OfType<TypeBeatHitObject>()
                      .OrderBy(h => h.LineIndex)
                      .SelectMany(h => h.Line.BackingVocals.Select((w, i) => new BackingWord(w.Text, w.StartTime, w.EndTime, w.Anchor, LyricLineDisplay.BackingTilt(w, i), h.LineIndex)))
                      .ToArray();

        /// <summary>
        /// A line in the song's own script: its own original, otherwise its words' originals (or typed texts) joined by
        /// spaces. Empty when neither has one.
        /// </summary>
        private static string originalOf(LyricLine line)
        {
            string? original = string.IsNullOrWhiteSpace(line.Original) ? null : line.Original;

            if (original == null && line.Units.Any(u => !string.IsNullOrWhiteSpace(u.Original)))
                original = string.Join(' ', line.Units.Select(u => u.Original ?? u.Text));

            return LyricOriginals.CollapseWhitespace(original);
        }

        /// <summary>
        /// Drain counts gameplay only (backlog 423): the lyric span minus every instrumental stretch
        /// the mid-song skip rule recognises (<see cref="InstrumentalGaps.DrainLengthMs"/>), the same
        /// figure the server stores as <c>hit_length_s</c>. Computed from the lines rather than by
        /// adding Breaks to the beatmap, because Breaks drive the break overlay and health drain. A
        /// beatmap holding no lyric line (not a type!beat map) keeps the base rule.
        /// </summary>
        public override double CalculateDrainLength(IBeatmap beatmap)
        {
            var lines = beatmap.HitObjects.OfType<TypeBeatHitObject>()
                               .OrderBy(h => h.LineIndex)
                               .Select(h => TypingLine.FromLyricLine(h.Line))
                               .ToList();

            return lines.Count == 0 ? base.CalculateDrainLength(beatmap) : InstrumentalGaps.DrainLengthMs(lines);
        }

        private static string normaliseForStatus(string encoded) =>
            LyricOsuFormat.StripTimingPoints(LyricOsuFormat.StripEditorSection(LyricOsuFormat.StripBacking(LyricOsuFormat.StripUnassignedOnlineIds(LyricOsuFormat.StripOriginals(LyricOsuFormat.StripFormatVersion(LyricOsuFormat.StripVideoOffset(LyricOsuFormat.StripBeatdrop(encoded.Replace("\r\n", "\n")))))))));

        /// <summary>Compose mode is type!beat's own lyric surface, not a circle composer.</summary>
        public override typebeat.Game.Screens.Edit.EditorScreen CreateEditorComposeScreen() => new LyricComposeScreen();

        /// <summary>
        /// Review flags on the fields of the setup and timing screens, and those screens read-only while a review is placed.
        /// </summary>
        public override typebeat.Game.Screens.Edit.Review.EditorReviewLayer CreateEditorReviewLayer() => new Edit.Review.ReviewSettingsLayer();

        /// <summary>
        /// Compares an uploaded lyric chart with a reviewer's edited copy and writes the differences as review flags.
        /// </summary>
        public override typebeat.Game.Screens.Edit.Review.IReviewChangeConverter CreateReviewChangeConverter() => new Edit.Review.Conversion.TypeBeatReviewChangeConverter();

        /// <summary>
        /// The editor setup screen for type!beat: song metadata, audio/background resources, and a
        /// type!beat section (global offset + in-editor auto-timing). The circle-game sections
        /// (difficulty, combo colours, design) are dropped; they are meaningless for lyrics.
        ///
        /// <para>None of these may set <see cref="Drawable.RelativeSizeAxes"/> on X.
        /// <see cref="SetupScreen"/> assigns every section it is handed
        /// <c>Width = SetupScreen.COLUMN_WIDTH</c>, which a relative-X section reads as a MULTIPLE of
        /// its parent (450 columns wide, ~417000px), pushing the section's captions and controls
        /// hundreds of thousands of pixels off both edges of the screen. The base ruleset can set it
        /// because it nests its ResourcesSection inside a plain container that takes the width
        /// instead; type!beat lists the section directly, so the section itself must be the 450.</para>
        /// </summary>
        public override IEnumerable<Drawable> CreateEditorSetupSections() => new Drawable[]
        {
            new MetadataSection(),
            new ResourcesSection(),
            new TypeBeatSetupSection(),
            // Beside the type!beat section, so the second row has two columns like the first (backlog 506).
            new FillFlowContainer
            {
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(25),
                Children = new Drawable[]
                {
                    new TypeBeatPaceSection { RelativeSizeAxes = Axes.X },
                    new CollaboratorsSection { RelativeSizeAxes = Axes.X },
                },
            },
        };

        /// <summary>
        /// Health is a genuine HP pool (<see cref="TypeBeatHealthProcessor"/>): untyped cells drain
        /// it and typing recovers it, so sustained AFK fails the play, while mashing
        /// (<see cref="TypeBeatHealthProcessor.WRONG_KEY_FAIL_STREAK"/> consecutive wrong keys) fails
        /// outright. Score/accuracy/combo are unaffected by health.
        /// </summary>
        public override HealthProcessor CreateHealthProcessor(double drainStartTime) => new TypeBeatHealthProcessor();

        /// <summary>
        /// Grades use accuracy and missed-character limits; see
        /// <see cref="TypeBeatScoreProcessor"/>. Score, combo and accuracy stay standardised.
        /// </summary>
        public override ScoreProcessor CreateScoreProcessor() => new TypeBeatScoreProcessor(this);

        /// <summary>
        /// type!beat only ever awards Great/Ok/Meh and the implicit Miss. Restricting the
        /// valid results keeps the base ruleset from surfacing spurious rows on the results card,
        /// notably the obsolete <see cref="HitResult.LegacyComboIncrease"/>, which the base "all
        /// enum values" default would otherwise emit at count 0.
        ///
        /// <para>The uncorrected-typo tier (<see cref="TypeBeatResultMapping.UNFIXED_TYPO"/>) is
        /// deliberately NOT listed, which is backlog 140. A cell can still end up as one and it
        /// still costs accuracy, completion and rank exactly as it did; what it no longer does is
        /// show up as a SECOND typo number. The player-facing account of typing wrong is one stat,
        /// TYPOS, which counts wrong KEYPRESSES (see
        /// <see cref="CreateCompletionStatistics"/>), and every uncorrected typo'd cell implied one
        /// of those, so listing the seal-state count beside it offered a smaller number under a
        /// near-identical name and no way to tell which was which. This list is what the judgement
        /// counter, the in-game score table and the results card read, so dropping it here is what
        /// retires the split everywhere at once.</para>
        ///
        /// <para>Backlog 213 makes that absence LOAD-BEARING rather than merely tidy: the typo's
        /// count is now folded into the Miss column (<see cref="GetDisplayResultFor"/>), so listing
        /// it here would give it a column of its own AND add it to Miss, double-counting it and
        /// breaking the property that the shown columns sum to the judged cell count.</para>
        /// </summary>
        public override IEnumerable<HitResult> GetValidHitResults() => new[]
        {
            HitResult.Great,
            HitResult.Ok,
            HitResult.Meh,
        };

        /// <summary>
        /// <see cref="TypeBeatResultMapping.UNFIXED_TYPO"/> is a borrowed enum member, not a grade:
        /// its stock description would print "Good" beside Great/Ok/Meh, which reads as the opposite
        /// of what it is. Everything else keeps the base description.
        ///
        /// <para>Kept after backlog 140 dropped the result from
        /// <see cref="GetValidHitResults"/>, which is what the results card and the judgement
        /// counter filter on: the name is a property of the result, and anything that asks for one
        /// by a route that does not consult that list must still be told the truth rather than
        /// "Good".</para>
        /// </summary>
        public override LocalisableString GetDisplayNameForHitResult(HitResult result)
            => result == TypeBeatResultMapping.UNFIXED_TYPO ? "Typo" : base.GetDisplayNameForHitResult(result);

        /// <summary>
        /// The display fold of backlog 213: an UNCORRECTED TYPO
        /// (<see cref="TypeBeatResultMapping.UNFIXED_TYPO"/>) is counted in the MISS column.
        ///
        /// <para>Which is the display half of the same one-sided change the accuracy weight
        /// (<see cref="Scoring.UnfixedTypoWorthRule"/>) and pp
        /// (<c>PerformancePoints.CountNotes</c>) make: the seal keeps writing the typo's own
        /// key, so the WIRE, realm and MessagePack shapes are untouched and a stored row means today
        /// what it meant when it was submitted, and every CONSUMER reclassifies. The fold therefore
        /// reaches OLD rows and new ones alike, which is the point: the field report that forced it
        /// was a stored score reading MISS 0 while carrying <c>good: 2</c>, so two characters the
        /// player never typed right appeared in no column at all.</para>
        ///
        /// <para>The typo takes no column of its own, and must not: it is absent from
        /// <see cref="GetValidHitResults"/> (backlog 140 dropped it, for its own reasons), so
        /// nothing yields it as a row and the fold cannot double-count. With it folded in, the shown
        /// columns (Great, Ok, Meh, Miss) once again SUM to the judged cell count, which they had
        /// not done since backlog 124 gave the typo a key nothing displayed.</para>
        ///
        /// <para>Read by <c>ScoreInfo.GetStatisticsForDisplay</c> (the results panels, the
        /// leaderboard tooltips, the beatmap-set score table) and by the live judgement counter, so
        /// it is the one place the fold is implemented for every surface at once.
        /// <see cref="CreateCompletionStatistics"/>'s "Missed characters" row folds the same way,
        /// and cannot come through here because it reads the score directly.</para>
        /// </summary>
        public override HitResult GetDisplayResultFor(HitResult result)
            => result == TypeBeatResultMapping.UNFIXED_TYPO ? HitResult.Miss : result;

        /// <summary>
        /// A Japanese character typed under Polyglot adds its shortest romaji spelling to the combo, whatever spelling
        /// was typed, while the score's maximum statistics count the keys that were pressed. Its map knows the full combo.
        /// A map that names no language can be Japanese by its lyrics (<see cref="LyricOriginals.RomanisationLanguage"/>);
        /// if it is not, both counts are the same. The smaller one also keeps scores from before every key was counted right.
        /// </summary>
        public override int GetMaximumAchievableCombo(ScoreInfo score, DifficultyAttributes? attributes)
            => attributes?.MaxCombo > 0 && score.Mods.OfType<TypeBeatModPolyglot>().Any()
                                        && score.BeatmapInfo?.Metadata.Language is BeatmapLanguage.Japanese or BeatmapLanguage.Unspecified or BeatmapLanguage.Other or BeatmapLanguage.Instrumental
                ? Math.Min(attributes.MaxCombo, base.GetMaximumAchievableCombo(score, attributes))
                : base.GetMaximumAchievableCombo(score, attributes);

        public override ScoreRank GetDisplayRankForScore(ScoreInfo score)
        {
            if (!score.Passed || score.Rank == ScoreRank.F)
                return ScoreRank.F;

            ScoreRank rank = TypeBeatScoreProcessor.RankFromStatistics(score.Accuracy, score.Statistics);
            foreach (var mod in score.Mods.OfType<IApplicableToScoreProcessor>())
                rank = mod.AdjustRank(rank, score.Accuracy);
            return rank;
        }

        /// <summary>
        /// Results-screen statistics: completion alongside the judgement counts. Grades use
        /// accuracy and missed-character limits; completion remains a separate typing statistic.
        ///
        /// <para>TYPOS is ONE number (backlog 140), counting wrong KEYPRESSES as events, and it is
        /// the only typo figure the player is shown: the cells left holding a wrong character at the
        /// seal are not counted separately, because each of them took a wrong keypress that this
        /// number already carries. It sits BESIDE the missed-character count and is not folded into
        /// it, which is a different statement from backlog 213's fold: a keypress is an event and a
        /// cell is a cell, so the typo count still counts every wrong key including the ones the
        /// player went back and fixed, while an UNCORRECTED typo's CELL is now a missed character
        /// and is counted in the row above. The row appears only for a score that actually CARRIES
        /// the stat (<see cref="TypeBeatScoreProcessor.MistypesOf"/>); plays from before it existed
        /// show no row at all rather than a fabricated 0.</para>
        ///
        /// <para>PP closes the table, after the raw counts it is derived from: it is what the whole
        /// play was worth. Unlike the typo row it is unconditional, because a pp reading is
        /// always knowable, either as a number or as "this could never have earned any"
        /// (<see cref="PerformancePointsDisplay"/>, which also owns the gates and the rounding, so
        /// this table and the live in-game counter can never disagree). No round trip is involved:
        /// an offline play, an imported <c>.osr</c> and a replay downloaded from the website are all
        /// priced here on the spot; a play the server DID price shows the server's number.</para>
        /// </summary>
        public override StatisticItem[] CreateStatisticsForScore(ScoreInfo score, IBeatmap playableBeatmap) => new[]
        {
            new StatisticItem("Completion", () => new SimpleStatisticTable(2, CreateCompletionStatistics(score, playableBeatmap))),
        };

        /// <summary>
        /// The rows of the completion table. Public so a test can pin WHICH rows a score gets
        /// (notably: none for typos on a play that carries no typo stat) against the very
        /// list the results screen renders, rather than a second copy of the rule.
        /// </summary>
        /// <param name="score">The score being shown.</param>
        /// <param name="playableBeatmap">
        /// The map it was set on, converted with its mods, which is what the pp row is priced from.
        /// Null is the honest reading of "no map to price against", and shows pp as ineligible.
        /// </param>
        public static SimpleStatisticItem[] CreateCompletionStatistics(ScoreInfo score, IBeatmap? playableBeatmap = null)
        {
            var items = new List<SimpleStatisticItem>
            {
                new CompletionStatistic(TypeBeatScoreProcessor.ComputeCompletion(score)),
                new SimpleStatisticItem<int>("Missed characters")
                {
                    // Backlog 213: a character left holding the WRONG letter is a missed character
                    // too. Folded here rather than at the seal, exactly as in
                    // GetDisplayResultFor, and it reaches old rows for the same reason.
                    Value = score.Statistics.GetValueOrDefault(HitResult.Miss)
                            + score.Statistics.GetValueOrDefault(TypeBeatResultMapping.UNFIXED_TYPO),
                },
            };

            if (TypeBeatScoreProcessor.MistypesOf(score) is int typos)
            {
                items.Add(new SimpleStatisticItem<int>("Typos")
                {
                    Value = typos,
                });
            }

            items.Add(new PerformanceStatistic(PerformancePointsDisplay.ForScore(score, playableBeatmap)));

            return items.ToArray();
        }

        /// <summary>"98.7%" formatting for the completion statistic.</summary>
        private partial class CompletionStatistic : SimpleStatisticItem<double>
        {
            public CompletionStatistic(double completion)
                : base("Completion")
            {
                Value = completion;
            }

            protected override LocalisableString DisplayValue(double value) => value.ToString("0.0%", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The play's performance points, or <see cref="PerformancePointsDisplay.INELIGIBLE_TEXT"/>
        /// when it could never have earned any. Nullable rather than a plain double precisely so
        /// those two stay apart: 0 is a real price (a give-up run is worth 0 and still counts),
        /// while "ineligible" is the absence of a price.
        /// </summary>
        private partial class PerformanceStatistic : SimpleStatisticItem<double?>
        {
            public PerformanceStatistic(double? pp)
                : base("pp")
            {
                Value = pp;
            }

            protected override LocalisableString DisplayValue(double? value) => PerformancePointsDisplay.Format(value);
        }

        /// <summary>
        /// CS/AR/OD/HP are meaningless for typing; pace statistics (average WPM/CPM) surface
        /// through the playable beatmap's <see cref="TypeBeatBeatmap.GetStatistics"/> instead.
        /// </summary>
        public override IEnumerable<RulesetBeatmapAttribute> GetBeatmapAttributesForDisplay(IBeatmapInfo beatmapInfo, IReadOnlyCollection<Mod> mods)
            => Array.Empty<RulesetBeatmapAttribute>();

        public override IRulesetConfigManager CreateConfig(SettingsStore? settings) => new TypeBeatRulesetConfigManager(settings, RulesetInfo);

        public override RulesetSettingsSubsection CreateSettings() => new TypeBeatSettingsSubsection(this);

        public override RulesetSettingsSubsection CreateExperimentalSettings() => new TypeBeatExperimentalSettingsSubsection(this);

        public override RulesetSettingsSubsection CreateAudioSettings() => new TypeBeatAudioSettingsSubsection(this);

        public override Drawable CreateGameplayPreview() => TypeBeatGameplayPreview.Create(this);

        public override string ShortName => "typebeat";

        /// <summary>
        /// type!beat's server-side ruleset ID. Claiming a "legacy" ID is what gives the ruleset
        /// an <c>OnlineID</c> (0); without one, score submission (<c>SoloPlayer</c>) and global
        /// leaderboards (<c>LeaderboardManager</c>) silently no-op. Our server owns all
        /// interpretation of ID 0; there is no osu!standard to collide with.
        /// </summary>
        public int LegacyID => 0;

        public ILegacyScoreSimulator CreateLegacyScoreSimulator() => new TypeBeatLegacyScoreSimulator();

        /// <summary>
        /// Required for decoding stored replays (.osr) back into typed frames; see
        /// <see cref="TypeBeatReplayFrame"/> for the frame format and its legacy mapping.
        /// </summary>
        public override IConvertibleReplayFrame CreateConvertibleReplayFrame() => new TypeBeatReplayFrame();

        /// <summary>
        /// Only a stream that opens with its session's CONFIG frame. The engine judges every keystroke
        /// against the state every earlier one left, under the rules the header selects, so a stream
        /// picked up part-way (its player's connection dropped mid-play and the server began a new
        /// session for the rest) cannot be judged into the play that was made.
        /// </summary>
        public override bool CanSpectateFrom(LegacyReplayFrame firstFrame) => TypeBeatReplayFrame.OpensSession(firstFrame);

        /// <summary>
        /// The modifier the two word-level recovery gestures
        /// (<see cref="TypeBeatAction.EraseWord"/> and <see cref="TypeBeatAction.SelectBackToTypo"/>)
        /// are chorded with by DEFAULT: Ctrl everywhere, and the Command key on macOS, where Ctrl+A
        /// and Ctrl+Backspace are not the editing chords the rest of the OS uses for them.
        ///
        /// <para>This is the DEFAULT only. The rows are written into the user's realm the first time
        /// the game runs and a rebind replaces them (see <c>RealmKeyBindingStore</c>), so this decides
        /// what a fresh install is offered; the migration that moves an existing macOS install off
        /// the old Ctrl chords - which it would otherwise keep forever, because the store only fills
        /// in rows that are MISSING - is version 56 in <c>RealmAccess</c>.</para>
        /// </summary>
        public static InputKey RecoveryGestureModifier => RecoveryGestureModifierFor(RuntimeInfo.OS);

        /// <summary>
        /// <see cref="RecoveryGestureModifier"/> as a pure function of the platform, so the choice
        /// can be pinned for the hosts the tests are not running on.
        /// </summary>
        public static InputKey RecoveryGestureModifierFor(RuntimeInfo.Platform platform)
            => platform == RuntimeInfo.Platform.macOS ? InputKey.Super : InputKey.Control;

        /// <summary>
        /// The ruleset's rebindable actions, as shown under type!beat in the key configuration screen:
        /// the TYPING GESTURES, defaulting to the chords (and, for the line skip, the keys) every other
        /// typing site uses for them. The two placeholder buttons are left out, because nothing acts on
        /// them (typing is taken from raw key events).
        ///
        /// <para>The two recovery chords are the PLATFORM's editing chords rather than one fixed
        /// pair: <see cref="RecoveryGestureModifier"/> is Ctrl everywhere and Command on macOS.</para>
        ///
        /// <para>Appended to <see cref="TypeBeatAction"/> rather than inserted, because the stored
        /// binding rows key off the enum's INTEGER value: removing Button1/Button2 from the enum would
        /// silently re-point every existing user's saved rows.</para>
        /// </summary>
        public override IEnumerable<KeyBinding> GetDefaultKeyBindings(int variant = 0) => new[]
        {
            new KeyBinding(new KeyCombination(RecoveryGestureModifier, InputKey.BackSpace), TypeBeatAction.EraseWord),
            new KeyBinding(new KeyCombination(RecoveryGestureModifier, InputKey.A), TypeBeatAction.SelectBackToTypo),

            // The line skip (backlog 241) takes BOTH Enter keys, which is why this list is not one
            // binding per action: a keyboard has two keys that mean "next" and a player reaching for
            // either of them means the same thing.
            new KeyBinding(InputKey.Enter, TypeBeatAction.SkipLine),
            new KeyBinding(InputKey.KeypadEnter, TypeBeatAction.SkipLine),
        };

        public override Drawable CreateIcon() => new Icon();

        /// <summary>
        /// Rendered in the toolbar ruleset button and the intro's ruleset flow. Deliberately
        /// glyphless; the label rendered poorly at toolbar size.
        /// </summary>
        public partial class Icon : CompositeDrawable
        {
            public Icon()
            {
                InternalChild = new Circle
                {
                    Size = new Vector2(20),
                    Colour = Color4.White,
                };
            }
        }

        // Leave this line intact. It will bake the correct version into the ruleset on each build/release.
        public override string RulesetAPIVersionSupported => CURRENT_RULESET_API_VERSION;
    }
}
