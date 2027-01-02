// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.EnumExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.IO.Stores;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Legacy;
using typebeat.Game.Configuration;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Localisation;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Rulesets.Configuration;
using typebeat.Game.Rulesets.Difficulty;
using typebeat.Game.Rulesets.Edit;
using typebeat.Game.Rulesets.Filter;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Replays.Types;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Ranking.Statistics;
using typebeat.Game.Skinning;
using typebeat.Game.Storyboards;
using typebeat.Game.Users;
using osuTK;

namespace typebeat.Game.Rulesets
{
    public abstract class Ruleset
    {
        public RulesetInfo RulesetInfo { get; }

        private static readonly ConcurrentDictionary<string, IMod[]> mod_reference_cache = new ConcurrentDictionary<string, IMod[]>();

        /// <summary>
        /// Version history:
        /// 2022.205.0   FramedReplayInputHandler.CollectPendingInputs renamed to FramedReplayHandler.CollectReplayInputs.
        /// 2022.822.0   All strings return values have been converted to LocalisableString to allow for localisation support.
        /// 2026.818.0   Support for ruleset-specific key bindings in editor:
        ///              - `Ruleset.AvailableVariants` renamed to <see cref="GameplayVariants"/>
        ///              - Variant ID <see cref="EDITOR_VARIANT"/> reserved for editor key bindings
        ///              - Overriders of <see cref="GetVariantName"/> should ensure to return an appropriate string for <see cref="EDITOR_VARIANT"/>
        ///              - <see cref="HitObjectComposer{TObject,TAction}"/> gains a second generic parameter, representing the enumeration type with relevant actions
        ///                (it is strongly encouraged to keep it the same as the type in <see cref="RulesetInputManager{T}"/>,
        ///                as the same ID space is used in realm for storing them)
        /// </summary>
        public const string CURRENT_RULESET_API_VERSION = "2026.818.0";

        /// <summary>
        /// Define the ruleset API version supported by this ruleset.
        /// Ruleset implementations should be updated to support the latest version to ensure they can still be loaded.
        /// </summary>
        /// <remarks>
        /// Generally, all ruleset implementations should point this directly to <see cref="CURRENT_RULESET_API_VERSION"/>.
        /// This will ensure that each time you compile a new release, it will pull in the most recent version.
        /// See https://github.com/ppy/osu/wiki/Breaking-Changes for full details on required ongoing changes.
        /// </remarks>
        public virtual string RulesetAPIVersionSupported => string.Empty;

        /// <summary>
        /// A queryable source containing all available mods.
        /// Call <see cref="IMod.CreateInstance"/> for consumption purposes.
        /// </summary>
        public IEnumerable<IMod> AllMods
        {
            get
            {
                // Is the case for many test usages.
                if (string.IsNullOrEmpty(ShortName))
                    return CreateAllMods();

                if (!mod_reference_cache.TryGetValue(ShortName, out var mods))
                    mod_reference_cache[ShortName] = mods = CreateAllMods().Cast<IMod>().ToArray();

                return mods;
            }
        }

        /// <summary>
        /// Returns fresh instances of all mods.
        /// </summary>
        /// <remarks>
        /// This comes with considerable allocation overhead. If only accessing for reference purposes (ie. not changing bindables / settings)
        /// use <see cref="AllMods"/> instead.
        /// </remarks>
        public IEnumerable<Mod> CreateAllMods() => Enum.GetValues<ModType>()
                                                       // Confine all mods of each mod type into a single IEnumerable<Mod>
                                                       .SelectMany(GetModsFor)
                                                       // Filter out all null mods
                                                       // This is to handle old rulesets which were doing mods bad. Can be removed at some point we are sure nulls will not appear here.
                                                       // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                                                       .Where(mod => mod != null)
                                                       // Resolve MultiMods as their .Mods property
                                                       .SelectMany(mod => (mod as MultiMod)?.Mods ?? new[] { mod });

        /// <summary>
        /// Returns a fresh instance of the mod matching the specified acronym.
        /// </summary>
        /// <param name="acronym">The acronym to query for .</param>
        public Mod? CreateModFromAcronym(string acronym)
        {
            return AllMods.FirstOrDefault(m => string.Equals(m.Acronym, acronym, StringComparison.OrdinalIgnoreCase))?.CreateInstance();
        }

        /// <summary>
        /// Returns a fresh instance of the mod matching the specified type.
        /// </summary>
        public T? CreateMod<T>()
            where T : Mod
        {
            return AllMods.FirstOrDefault(m => m is T)?.CreateInstance() as T;
        }

        /// <summary>
        /// Creates an enumerable with mods that are supported by the ruleset for the supplied <paramref name="type"/>.
        /// </summary>
        /// <remarks>
        /// If there are no applicable mods from the given <paramref name="type"/> in this ruleset,
        /// then the proper behaviour is to return an empty enumerable.
        /// <see langword="null"/> mods should not be present in the returned enumerable.
        /// </remarks>
        public abstract IEnumerable<Mod> GetModsFor(ModType type);

        /// <summary>
        /// Converts mods from legacy enum values. Do not override if you're not a legacy ruleset.
        /// </summary>
        /// <param name="mods">The legacy enum which will be converted.</param>
        /// <returns>An enumerable of constructed <see cref="Mod"/>s.</returns>
        public virtual IEnumerable<Mod> ConvertFromLegacyMods(LegacyMods mods) => Array.Empty<Mod>();

        /// <summary>
        /// Converts mods to legacy enum values. Do not override if you're not a legacy ruleset.
        /// </summary>
        /// <param name="mods">The mods which will be converted.</param>
        /// <returns>A single bitwise enumerable value representing (to the best of our ability) the mods.</returns>
        public virtual LegacyMods ConvertToLegacyMods(Mod[] mods)
        {
            var value = LegacyMods.None;

            foreach (var mod in mods)
            {
                switch (mod)
                {
                    case ModNoFail:
                        value |= LegacyMods.NoFail;
                        break;

                    case ModEasy:
                        value |= LegacyMods.Easy;
                        break;

                    case ModHidden:
                        value |= LegacyMods.Hidden;
                        break;

                    case ModHardRock:
                        value |= LegacyMods.HardRock;
                        break;

                    case ModPerfect:
                        value |= LegacyMods.Perfect | LegacyMods.SuddenDeath;
                        break;

                    case ModSuddenDeath:
                        value |= LegacyMods.SuddenDeath;
                        break;

                    case ModNightcore:
                        value |= LegacyMods.Nightcore | LegacyMods.DoubleTime;
                        break;

                    case ModDoubleTime:
                        value |= LegacyMods.DoubleTime;
                        break;

                    case ModRelax:
                        value |= LegacyMods.Relax;
                        break;

                    case ModHalfTime:
                        value |= LegacyMods.HalfTime;
                        break;

                    case ModFlashlight:
                        value |= LegacyMods.Flashlight;
                        break;

                    case ModCinema:
                        value |= LegacyMods.Cinema | LegacyMods.Autoplay;
                        break;

                    case ModAutoplay:
                        value |= LegacyMods.Autoplay;
                        break;

                    case ModScoreV2:
                        value |= LegacyMods.ScoreV2;
                        break;
                }
            }

            return value;
        }

        public ModAutoplay? GetAutoplayMod() => CreateMod<ModAutoplay>();

        public ModTouchDevice? GetTouchDeviceMod() => CreateMod<ModTouchDevice>();

        /// <summary>
        /// The mod that marks a play made in the phone app, or null when the ruleset has none.
        /// </summary>
        public virtual Mod? GetMobileMod() => null;

        /// <summary>
        /// Creates a <see cref="ScoreMultiplierCalculator"/> relevant to this ruleset.
        /// </summary>
        public virtual ScoreMultiplierCalculator CreateScoreMultiplierCalculator(ScoreMultiplierContext context) => new ScoreMultiplierCalculator(context);

        /// <summary>
        /// Create a transformer which adds lookups specific to a ruleset to skin sources.
        /// </summary>
        /// <param name="skin">The source skin.</param>
        /// <param name="beatmap">The current beatmap.</param>
        /// <returns>A skin with a transformer applied, or null if no transformation is provided by this ruleset.</returns>
        public virtual ISkin? CreateSkinTransformer(ISkin skin, IBeatmap beatmap) => null;

        protected Ruleset()
        {
            RulesetInfo = new RulesetInfo
            {
                Name = Description,
                ShortName = ShortName,
                OnlineID = (this as ILegacyRuleset)?.LegacyID ?? -1,
                InstantiationInfo = GetType().GetInvariantInstantiationInfo(),
                Available = true,
            };
        }

        /// <summary>
        /// Attempt to create a hit renderer for a beatmap
        /// </summary>
        /// <param name="beatmap">The beatmap to create the hit renderer for.</param>
        /// <param name="mods">The <see cref="Mod"/>s to apply.</param>
        /// <exception cref="BeatmapInvalidForRulesetException">Unable to successfully load the beatmap to be usable with this ruleset.</exception>
        public abstract DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods = null);

        /// <summary>
        /// Creates a <see cref="ScoreProcessor"/> for this <see cref="Ruleset"/>.
        /// </summary>
        /// <returns>The score processor.</returns>
        public virtual ScoreProcessor CreateScoreProcessor() => new ScoreProcessor(this);

        /// <summary>
        /// Creates a <see cref="HealthProcessor"/> for this <see cref="Ruleset"/>.
        /// </summary>
        /// <returns>The health processor.</returns>
        public virtual HealthProcessor CreateHealthProcessor(double drainStartTime) => new DrainingHealthProcessor(drainStartTime);

        /// <summary>
        /// Creates a <see cref="IBeatmapConverter"/> to convert a <see cref="IBeatmap"/> to one that is applicable for this <see cref="Ruleset"/>.
        /// </summary>
        /// <param name="beatmap">The <see cref="IBeatmap"/> to be converted.</param>
        /// <returns>The <see cref="IBeatmapConverter"/>.</returns>
        public abstract IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap);

        /// <summary>
        /// Optionally creates a <see cref="IBeatmapProcessor"/> to alter a <see cref="IBeatmap"/> after it has been converted.
        /// </summary>
        /// <param name="beatmap">The <see cref="IBeatmap"/> to be processed.</param>
        /// <returns>The <see cref="IBeatmapProcessor"/>.</returns>
        public virtual IBeatmapProcessor? CreateBeatmapProcessor(IBeatmap beatmap) => null;

        public abstract DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap);

        /// <summary>
        /// Optionally creates a <see cref="PerformanceCalculator"/> to generate performance data from the provided score.
        /// </summary>
        /// <returns>A performance calculator instance for the provided score.</returns>
        public virtual PerformanceCalculator? CreatePerformanceCalculator() => null;

        /// <summary>Whether this play has a supported performance model. Unlike ranking eligibility,
        /// a refusal also suppresses archived pp estimates.</summary>
        public virtual bool ScoreSupportsPerformancePoints(ScoreInfo score) => true;

        /// <summary>Whether a local pp estimate can be displayed. Rulesets may allow estimates
        /// for unranked mods without changing whether the score earns ranked pp.</summary>
        public virtual bool ScoreCanDisplayPerformancePoints(ScoreInfo score) => ScoreEarnsPerformancePoints(score);

        /// <summary>
        /// Whether <paramref name="score"/> is a play that CAN earn performance points, i.e. whether
        /// any number a <see cref="PerformanceCalculator"/> produces for it is one the player could
        /// actually keep. Purely about eligibility; it says nothing about how much.
        ///
        /// <para>
        /// The default is the universal rule set: the map must grant pp at all, the stack must
        /// carry no unranked mod, and the play must not have failed. Rulesets whose server refuses
        /// pp for reasons of their own (type!beat, for instance, pays only the BASE DT/HT rates and
        /// nothing for a custom one, while still ranking every rate on the score leaderboards)
        /// override this and narrow it further. Nothing widens it.
        /// </para>
        ///
        /// <para>
        /// Display surfaces use this to choose between printing a number and printing "no pp was
        /// ever on offer here", which must not be confused with printing 0: 0 is a real price that
        /// a real play can earn.
        /// </para>
        /// </summary>
        public virtual bool ScoreEarnsPerformancePoints(ScoreInfo score)
        {
            if (score.BeatmapInfo?.Status.GrantsPerformancePoints() != true)
                return false;

            if (score.Rank == ScoreRank.F || !score.Passed)
                return false;

            IEnumerable<Mod> modsToCheck = score.Mods;

            // A legacy score's Classic mod is an artefact of importing it, not a choice the player
            // made, so it never disqualifies the play.
            if (score.IsLegacyScore)
                modsToCheck = modsToCheck.Where(m => m is not ModClassic);

            return ModsEarnPerformancePoints(modsToCheck.ToArray(), score.BeatmapInfo);
        }

        /// <summary>
        /// Whether a play with <paramref name="mods"/> on <paramref name="beatmap"/> can earn pp, as far as
        /// the mods decide it. Mod select and the song select mods button show "Unranked" when it can't.
        /// </summary>
        public virtual bool ModsEarnPerformancePoints(IReadOnlyList<Mod> mods, BeatmapInfo? beatmap)
            => mods.All(m => m.IsRankedFor(beatmap));

        /// <summary>
        /// Supplies a whole custom editor compose screen for the ruleset's editing surface
        /// (e.g. type!beat's lyric timeline).
        /// </summary>
        public virtual Screens.Edit.EditorScreen? CreateEditorComposeScreen() => null;

        /// <summary>
        /// Supplies the editor's layer for map reviews over the setup and timing screens (see
        /// <see cref="Screens.Edit.Review.EditorReviewLayer"/>). While a review is being placed the editor offers those two
        /// screens only when there is one, since the layer is what keeps them read-only; without one it stays on compose.
        /// </summary>
        public virtual Screens.Edit.Review.EditorReviewLayer? CreateEditorReviewLayer() => null;

        /// <summary>
        /// Supplies the converter that turns a reviewer's local edits of a map into review flags for its owner (see
        /// <see cref="Screens.Edit.Review.IReviewChangeConverter"/>), or null when the ruleset cannot compare its charts.
        /// </summary>
        public virtual Screens.Edit.Review.IReviewChangeConverter? CreateReviewChangeConverter() => null;

        /// <summary>
        /// Whether this ruleset persists beatmaps in a native on-disk text format of its own
        /// rather than the legacy <c>.osu</c> encoder. When true, <see cref="EncodeToNativeFormat"/>
        /// is used to serialise beatmaps for saving and editor undo/redo, and the editor treats
        /// the ruleset as save-capable even though it is not an <see cref="ILegacyRuleset"/>.
        /// </summary>
        public virtual bool CanEncodeToNativeFormat => false;

        /// <summary>
        /// Encodes <paramref name="beatmap"/> to this ruleset's native on-disk text format.
        /// Only called when <see cref="CanEncodeToNativeFormat"/> is true.
        /// </summary>
        /// <param name="beatmap">The beatmap to encode.</param>
        /// <param name="storyboard">The beatmap's storyboard, when available; carries the background video.</param>
        /// <param name="writer">The output writer.</param>
        public virtual void EncodeToNativeFormat(IBeatmap beatmap, Storyboard? storyboard, TextWriter writer) =>
            throw new NotSupportedException($"{GetType().Name} does not support native-format encoding.");

        /// <summary>
        /// For a native-format ruleset (<see cref="CanEncodeToNativeFormat"/>), whether two encodings
        /// of a beatmap are equivalent for ONLINE-STATUS purposes: i.e. the edit between them was
        /// cosmetic and a save must NOT demote a ranked map to <c>LocallyModified</c>. Default is exact
        /// text equality; rulesets whose native format carries menu/cosmetic-only fields (type!beat's
        /// intro beatdrop) override this to ignore those fields.
        /// </summary>
        public virtual bool NativeEncodingsEquivalentForStatus(string encodedA, string encodedB) => encodedA == encodedB;

        /// <summary>
        /// Why <paramref name="beatmap"/> may be saved but not SUBMITTED yet, or null when nothing
        /// stands in the way as far as this ruleset is concerned. The editor asks before it starts a
        /// submission and shows the message instead. type!beat refuses a map that still holds words
        /// its romaniser could not spell.
        /// </summary>
        public virtual string? GetSubmissionRefusal(IBeatmap beatmap) => null;

        /// <summary>
        /// The words of <paramref name="beatmap"/>, one lyric line per '\n': as they are typed, and as the song writes
        /// them in its own script (line for line with the typed words, or empty when no line has any). Submission sends
        /// them for the server to recognise the song by.
        /// </summary>
        public virtual (string Typed, string Original) GetLyrics(IBeatmap beatmap) => (string.Empty, string.Empty);

        /// <summary>
        /// Every word sung in <paramref name="beatmap"/> with the times it is sung, in the order of the lyrics, a word split into
        /// syllables or by pauses as one entry per part, a held letter as one of its own, in the song's own script where the map has it. The main menu types them out
        /// (see <see cref="Screens.Menu.MenuLyrics"/>).
        /// Empty for a ruleset with no lyrics.
        /// </summary>
        public virtual IReadOnlyList<SungWord> GetSungWords(IBeatmap beatmap) => Array.Empty<SungWord>();

        /// <summary>
        /// A freestyle character (<see cref="SungWord.FREESTYLE"/>) of <paramref name="beatmap"/> for the main menu's lyrics, looking as in a play.
        /// Null for a ruleset without them.
        /// </summary>
        /// <param name="beatmap">The map it is of.</param>
        /// <param name="config">The settings of this ruleset.</param>
        /// <param name="font">The font of the lyrics.</param>
        /// <param name="position">Where it is in its line.</param>
        public virtual FreestyleCharacter? CreateFreestyleCharacter(IBeatmap beatmap, IRulesetConfigManager? config, FontUsage font, int position) => null;

        /// <summary>
        /// Every word sung in the background of <paramref name="beatmap"/>, line by line. The main menu pops them up over the lyrics it
        /// types out. Empty for a ruleset with no lyrics.
        /// </summary>
        public virtual IReadOnlyList<BackingWord> GetBackingWords(IBeatmap beatmap) => Array.Empty<BackingWord>();

        /// <summary>
        /// How smoothly the player set the typing caret to move, as the time it takes to close half the distance to its place (ms), where zero
        /// puts it there at once. The caret of the main menu's lyrics moves the same. Null for a ruleset with no such setting.
        /// </summary>
        /// <param name="config">The settings of this ruleset.</param>
        public virtual IBindable<float>? GetCaretSmoothing(IRulesetConfigManager? config) => null;

        /// <summary>
        /// The font the main menu types out the lyrics of <paramref name="beatmap"/> in: the map's own, where it has one and the player lets
        /// maps choose their font, as in a play. Null for the game's own font. Can take long, as it may load the font.
        /// </summary>
        /// <param name="beatmap">The difficulty whose lyrics are shown.</param>
        /// <param name="config">The settings of this ruleset.</param>
        /// <param name="fonts">Where the fonts of lyrics are loaded.</param>
        public virtual string? GetMenuLyricFont(WorkingBeatmap beatmap, IRulesetConfigManager? config, LyricFontManager? fonts) => null;

        /// <summary>
        /// The drain length of <paramref name="beatmap"/> in milliseconds: the time that is actually
        /// gameplay, which song select and the IPC data source show beside the map length. Defaults
        /// to <see cref="BeatmapExtensions.CalculateDrainLength"/> (the playable length minus break
        /// time). type!beat maps carry no breaks, so that ruleset subtracts its instrumental
        /// stretches instead.
        /// </summary>
        public virtual double CalculateDrainLength(IBeatmap beatmap) => beatmap.CalculateDrainLength();

        public virtual IResourceStore<byte[]> CreateResourceStore() => new NamespacedResourceStore<byte[]>(new DllResourceStore(GetType().Assembly), @"Resources");

        public abstract string Description { get; }

        /// <summary>
        /// The ruleset's own settings. Settings > Gameplay hosts them, ahead of its game-wide
        /// subsections (backlog 479: they no longer get a section of their own).
        /// </summary>
        public virtual RulesetSettingsSubsection? CreateSettings() => null;

        /// <summary>
        /// The ruleset's controls for the EXPERIMENTAL settings section, kept apart from
        /// <see cref="CreateSettings"/> so a ruleset can flag some of its own settings as experimental
        /// without the hosting section having to know what they are. A ruleset's config keys are only
        /// reachable through <see cref="RulesetSettingsSubsection"/>, so the section asks for the
        /// subsection rather than building the controls itself.
        /// </summary>
        public virtual RulesetSettingsSubsection? CreateExperimentalSettings() => null;

        /// <summary>
        /// The ruleset's controls for Settings > Audio, shown under the volume settings, for a ruleset's own
        /// sound settings (in the same way as <see cref="CreateExperimentalSettings"/>).
        /// </summary>
        public virtual RulesetSettingsSubsection? CreateAudioSettings() => null;

        /// <summary>
        /// A looping demo of this ruleset's gameplay for <see cref="Screens.Play.Preview.GameplayPreview"/> (backlog 586),
        /// or null when the ruleset has none. It is created inside a preview, which keeps the real game from it: its
        /// dependencies hold configs of the preview's own, carrying a gameplay preset's values (a drawable ruleset reads
        /// its settings through the <see cref="IRulesetConfigCache"/> there), and they do not hold the game's beatmap,
        /// ruleset or mods. <see cref="Screens.Play.Preview.GameplayPreviewPlayback"/>, which autoplays a demo beatmap
        /// on a clock of its own, is the usual answer.
        /// </summary>
        public virtual Drawable? CreateGameplayPreview() => null;

        /// <summary>
        /// A screen that teaches this ruleset. The main menu opens it. Null for a ruleset without one.
        /// </summary>
        public virtual OsuScreen? CreateTutorial() => null;

        /// <summary>
        /// Creates the <see cref="IRulesetConfigManager"/> for this <see cref="Ruleset"/>.
        /// </summary>
        /// <param name="settings">The <see cref="SettingsStore"/> to store the settings.</param>
        public virtual IRulesetConfigManager? CreateConfig(SettingsStore? settings) => null;

        /// <summary>
        /// A unique short name to reference this ruleset in online requests.
        /// </summary>
        public abstract string ShortName { get; }

        /// <summary>
        /// The playing verb to be shown in the <see cref="UserActivity.InGame"/> activities.
        /// </summary>
        public virtual string PlayingVerb => "Playing";

        /// <summary>
        /// A list of available gameplay variant IDs.
        /// </summary>
        public virtual IEnumerable<int> GameplayVariants => new[] { 0 };

        /// <summary>
        /// A list of all available variants.
        /// type!beat: the same as <see cref="GameplayVariants"/>. Upstream also appends <see cref="EDITOR_VARIANT"/>
        /// for its hit object composer's tool keys, but type!beat has no composer, so an editor variant would only
        /// store a copy of the gameplay bindings and show an empty-purpose "Beatmap editor" key binding section.
        /// </summary>
        public IEnumerable<int> AllVariants => GameplayVariants;

        /// <summary>
        /// A special variant used for supporting editor-specific customisable key bindings.
        /// </summary>
        public const int EDITOR_VARIANT = int.MaxValue;

        /// <summary>
        /// Get a list of default keys for the specified variant.
        /// </summary>
        /// <param name="variant">A variant.</param>
        /// <returns>A list of valid <see cref="KeyBinding"/>s.</returns>
        public virtual IEnumerable<KeyBinding> GetDefaultKeyBindings(int variant = 0) => Array.Empty<KeyBinding>();

        /// <summary>
        /// Text that describes what variants in a ruleset are.
        /// Override this to provide better copy than the generic "Variant" text which may not tell users much.
        /// </summary>
        public virtual LocalisableString VariantDescription => "Variant";

        /// <summary>
        /// Gets the name for a key binding variant. This is used for display in the settings overlay.
        /// </summary>
        /// <param name="variant">The variant.</param>
        /// <returns>A descriptive name of the variant.</returns>
        public virtual LocalisableString GetVariantName(int variant) => string.Empty;

        /// <summary>
        /// Returns the ID of the variant that is applicable for the given <paramref name="beatmapInfo"/>, given the current active <paramref name="mods"/>.
        /// </summary>
        public virtual int GetVariantForBeatmap(IBeatmapInfo beatmapInfo, IReadOnlyList<Mod>? mods = null) => 0;

        /// <summary>
        /// For rulesets which support legacy (osu-stable) replay conversion, this method will create an empty replay frame
        /// for conversion use.
        /// </summary>
        /// <returns>An empty frame for the current ruleset, or null if unsupported.</returns>
        public virtual IConvertibleReplayFrame? CreateConvertibleReplayFrame() => null;

        /// <summary>
        /// Whether a spectated play session whose stream opens with <paramref name="firstFrame"/> can
        /// be watched. A positional ruleset can be picked up from any frame; one whose playback has to
        /// see the whole session (from header frames it opens with) refuses a stream that starts
        /// part-way, since watching it would show a play the player never made.
        /// </summary>
        public virtual bool CanSpectateFrom(LegacyReplayFrame firstFrame) => true;

        /// <summary>
        /// Creates the statistics for a <see cref="ScoreInfo"/> to be displayed in the results screen.
        /// </summary>
        /// <param name="score">The <see cref="ScoreInfo"/> to create the statistics for. The score is guaranteed to have <see cref="ScoreInfo.HitEvents"/> populated.</param>
        /// <param name="playableBeatmap">The <see cref="IBeatmap"/>, converted for this <see cref="Ruleset"/> with all relevant <see cref="Mod"/>s applied.</param>
        /// <returns>The <see cref="StatisticItem"/>s to display.</returns>
        public virtual StatisticItem[] CreateStatisticsForScore(ScoreInfo score, IBeatmap playableBeatmap) => Array.Empty<StatisticItem>();

        /// <summary>
        /// Get all <see cref="HitResult"/>s for this ruleset which are important enough to displayed to the end user.
        /// Used for results display purposes, where it can't be determined if zero-count means the user has not achieved any or the type is not used by this ruleset.
        /// </summary>
        /// <remarks>
        /// <see cref="HitResult.Miss"/> is implicitly included. Special types like <see cref="HitResult.IgnoreHit"/> are not returned by this method.
        /// Values are returned as ordered by <see cref="OrderAttribute"/>.
        /// </remarks>
        /// <returns>
        /// All relevant <see cref="HitResult"/>s along with a display-friendly name.
        /// </returns>
        public IEnumerable<(HitResult result, LocalisableString displayName)> GetHitResultsForDisplay()
        {
            var validResults = GetValidHitResults();

            // enumerate over ordered list to guarantee return order is stable.
            foreach (var result in EnumExtensions.GetValuesInOrder<HitResult>())
            {
                switch (result)
                {
                    // hard blocked types, should never be displayed even if the ruleset tells us to.
                    case HitResult.None:
                    case HitResult.IgnoreHit:
                    case HitResult.IgnoreMiss:
                    case HitResult.ComboBreak:
                    // display is handled as a completion count with corresponding "hit" type.
                    case HitResult.LargeTickMiss:
                    case HitResult.SmallTickMiss:
                        continue;
                }

                if (result == HitResult.Miss || validResults.Contains(result))
                    yield return (result, GetDisplayNameForHitResult(result));
            }
        }

        /// <summary>
        /// Get all valid <see cref="HitResult"/>s for this ruleset.
        /// Used for strict validation purposes. The ruleset should return ALL applicable <see cref="HitResult"/> types here
        /// (except <see cref="HitResult.None"/> and obsolete types).
        /// </summary>
        public virtual IEnumerable<HitResult> GetValidHitResults() => EnumExtensions.GetValuesInOrder<HitResult>();

        /// <summary>
        /// Get a display friendly name for the specified result type.
        /// </summary>
        /// <param name="result">The result type to get the name for.</param>
        /// <returns>The display name.</returns>
        public virtual LocalisableString GetDisplayNameForHitResult(HitResult result) => result.GetLocalisableDescription();

        /// <summary>
        /// The result a STORED <see cref="HitResult"/> is counted under when a score's statistics are
        /// shown to a player. The identity by default, and the seam a ruleset overrides when a result
        /// it must keep as its own key on the wire has to be SHOWN as another one.
        /// </summary>
        /// <remarks>
        /// Every count a player sees goes through this: <see cref="ScoreInfo.GetStatisticsForDisplay"/>
        /// (the results screen, the leaderboard tooltips and the beatmap-set score table) and the live
        /// judgement counter. A result that folds into another must NOT also appear in
        /// <see cref="GetValidHitResults"/>, or it would take a column of its own as well as adding to
        /// the one it folds into, and the shown columns would no longer sum to the judged object count.
        /// </remarks>
        /// <param name="result">The result as the score stores it.</param>
        /// <returns>The result its count is displayed under.</returns>
        public virtual HitResult GetDisplayResultFor(HitResult result) => result;

        /// <summary>
        /// The largest combo the map of a score allows with its mods, for display.
        /// </summary>
        /// <param name="score">The score.</param>
        /// <param name="attributes">The difficulty of the score's map with its mods, or null when it is not known.</param>
        public virtual int GetMaximumAchievableCombo(ScoreInfo score, DifficultyAttributes? attributes) => score.GetMaximumAchievableCombo();

        /// <summary>
        /// The grade shown for a stored score. Rulesets may derive it using their current grade rules.
        /// </summary>
        public virtual ScoreRank GetDisplayRankForScore(ScoreInfo score) => score.Rank;

        /// <summary>
        /// Applies changes to difficulty attributes for presenting to a user a rough estimate of how mods affect difficulty.
        /// Importantly, this should NOT BE USED FOR ANY CALCULATIONS.
        ///
        /// It is also not always correct, and arguably is never correct depending on your frame of mind.
        /// </summary>
        /// <param name="beatmapInfo">The <see cref="IBeatmapInfo"/> for which to display the adjusted difficulty.</param>
        /// <param name="mods">The active mods.</param>
        /// <returns>The adjusted difficulty attributes.</returns>
        public virtual BeatmapDifficulty GetAdjustedDisplayDifficulty(IBeatmapInfo beatmapInfo, IReadOnlyCollection<Mod> mods)
        {
            BeatmapDifficulty adjustedDifficulty = new BeatmapDifficulty(beatmapInfo.Difficulty);

            foreach (var mod in mods.OfType<IApplicableToDifficulty>())
                mod.ApplyToDifficulty(adjustedDifficulty);

            return adjustedDifficulty;
        }

        /// <summary>
        /// Returns a list of <see cref="RulesetBeatmapAttribute"/>s to be displayed wherever it is wanted to display a given beatmap's difficulty information.
        /// The returned data includes both material changes to difficulty from <see cref="IApplicableToDifficulty"/> mods,
        /// as well as "effective" adjustments coming from <see cref="GetAdjustedDisplayDifficulty"/>.
        /// </summary>
        public virtual IEnumerable<RulesetBeatmapAttribute> GetBeatmapAttributesForDisplay(IBeatmapInfo beatmapInfo, IReadOnlyCollection<Mod> mods)
        {
            var originalDifficulty = beatmapInfo.Difficulty;
            var adjustedDifficulty = GetAdjustedDisplayDifficulty(beatmapInfo, mods);

            yield return new RulesetBeatmapAttribute(SongSelectStrings.CircleSize, @"CS", originalDifficulty.CircleSize, adjustedDifficulty.CircleSize, 10);
            yield return new RulesetBeatmapAttribute(SongSelectStrings.ApproachRate, @"AR", originalDifficulty.ApproachRate, adjustedDifficulty.ApproachRate, 10);
            yield return new RulesetBeatmapAttribute(SongSelectStrings.Accuracy, @"OD", originalDifficulty.OverallDifficulty, adjustedDifficulty.OverallDifficulty, 10);
            yield return new RulesetBeatmapAttribute(SongSelectStrings.HPDrain, @"HP", originalDifficulty.DrainRate, adjustedDifficulty.DrainRate, 10);
        }

        /// <summary>
        /// Overload of <see cref="GetAdjustedDisplayDifficulty"/> for display on Ranked Cards
        /// </summary>
        public virtual IEnumerable<RulesetBeatmapAttribute> GetBeatmapAttributesForRankedPlayCard(IBeatmapInfo beatmapInfo, IReadOnlyCollection<Mod> mods) =>
            GetBeatmapAttributesForDisplay(beatmapInfo, mods);

        /// <summary>
        /// Creates ruleset-specific beatmap filter criteria to be used on the song select screen.
        /// </summary>
        public virtual IRulesetFilterCriteria? CreateRulesetFilterCriteria() => null;

        /// <summary>
        /// Can be overridden to add ruleset-specific sections to the editor beatmap setup screen.
        /// </summary>
        public virtual IEnumerable<Drawable> CreateEditorSetupSections() =>
        [
            new MetadataSection(),
            new DifficultySection(),
            new FillFlowContainer
            {
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(25),
                Children = new Drawable[]
                {
                    new ResourcesSection
                    {
                        RelativeSizeAxes = Axes.X,
                    },
                    new ColoursSection
                    {
                        RelativeSizeAxes = Axes.X,
                    }
                }
            },
            new DesignSection(),
        ];
    }
}
