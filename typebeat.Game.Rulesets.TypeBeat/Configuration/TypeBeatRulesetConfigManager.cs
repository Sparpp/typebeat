// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.ComponentModel;
using System.Linq;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using typebeat.Game.Configuration;
using typebeat.Game.Rulesets.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Configuration
{
    public enum TypeBeatRulesetSetting
    {
        /// <summary>
        /// Positive = lyrics later relative to the music, negative = earlier. Applied at the
        /// playfield's single engine-feed seam (the lyric-offset clock the engine, stage, HUD
        /// extras and key handler all read). Has no settings UI today.
        /// </summary>
        LyricOffsetMs,

        /// <summary>
        /// Optional explicit path to the vendored lyriclab aligner directory (the folder holding
        /// align_lyrics.py). Empty = auto-discover by walking up from the game's runtime location.
        /// Read by the import pipeline's directory resolution, and set by the managed aligner install.
        /// Has no settings control of its own.
        /// </summary>
        LyricLabPath,

        /// <summary>
        /// Rendering style (monkeytype's caret options) of the PLAYER's typing caret only. The sung
        /// playhead has its own <see cref="SungCaretStyle"/>, so the two heads can be shaped apart.
        ///
        /// <para>DO NOT RENAME THIS MEMBER, however lopsided the pair looks next to
        /// <see cref="SungCaretStyle"/>. Rows in <c>RealmRulesetSetting</c> are keyed by the enum
        /// member's NAME (<c>RulesetConfigManager.AddBindable</c> matches <c>s.Key == lookup.ToString()</c>,
        /// and <c>PerformSave</c> writes the same), not by its ordinal. Renaming it would leave every
        /// existing player's stored row orphaned under the old key and silently reset their caret to
        /// the default. Adding members anywhere in this enum is safe for the same reason: position
        /// carries no meaning.</para>
        /// </summary>
        CaretStyle,

        /// <summary>
        /// Milliseconds for the typing caret and song playhead to close half their remaining
        /// distance to the next position. Zero snaps both immediately. Display only.
        /// </summary>
        CaretSmoothing,

        /// <summary>
        /// Rendering style of the SUNG playhead: the second head on the lyric line, which tracks the
        /// vocals rather than the player. Independent of the typing caret's <see cref="CaretStyle"/>,
        /// so a player can shape the two apart (they are already told apart by colour, damping and
        /// blink). Defaults to <see cref="TypeBeatRulesetConfigManager.DEFAULT_SUNG_CARET_STYLE"/>.
        /// </summary>
        SungCaretStyle,

        // NOTE (backlog 371): there used to be a KeyboardLayout member here. The layout now decides
        // which physical key every SHORTCUT in the game answers to, so it moved to the game config
        // (OsuSetting.KeyboardLayout), and KeyboardLayoutSettingCarry moved a stored choice across
        // once and deleted the orphaned row. Backlog 383 retired the game setting too (the layout is
        // read off the OS now) and the carry with it; a row older builds left here is an orphan
        // this config never reads.

        // NOTE (backlog 107): there used to be an AllowWrongInput member here. Typing wrong
        // characters through is now the DEFAULT gameplay for everyone and strict rejection is a mod
        // (Gatekeeper), so the choice is no longer a setting. Removing a member is safe for exactly
        // the reason stated on CaretStyle above: rows are keyed by member NAME, so every other
        // setting keeps its row and the orphaned AllowWrongInput row is simply never looked up.

        /// <summary>
        /// Whether pressing space in the middle of a word abandons the rest of it (every character
        /// of it you had not resolved yet counts as a miss) and moves you on to the next word, rather
        /// than being rejected as a wrong key. ON by default from backlog 198 until 2026-10-25, when the
        /// shipped default went back to OFF for new installs (an existing player keeps the value they
        /// have; no settings migration). Only this SHIPPED default ever changes; the engine property it drives
        /// (<see cref="Gameplay.TypingEngine.SpaceSkipsWord"/>) still defaults to off, because a stored
        /// replay with no CONFIG frame must keep decoding as the classic stack. See the engine doc for
        /// what the skip costs and why it needs no multiplier.
        /// </summary>
        SpaceSkipsWord,

        /// <summary>
        /// Whether the player must CLOSE a finished line themselves: with this on, space (on a line
        /// whose last cell is typed), Enter or a typed letter hands the caret to the next line, and
        /// nothing else does until the song forces it (the line's seal, which is the drag cutoff).
        /// ON by default since PR 2, so the settings checkbox exists to turn it OFF, which restores
        /// the automatic hand-over: a finished line rolls on by itself as soon as the next line's
        /// entry window opens. As with <see cref="SpaceSkipsWord"/>, only this SHIPPED default
        /// changed; the engine property (<see cref="Gameplay.TypingEngine.ManualNewlines"/>) still
        /// defaults to off, so a stored replay decodes on the arm its CONFIG frame records.
        ///
        /// <para>It is the manual half of what <see cref="Gameplay.TypingEngine.BoundedRush"/> bounds:
        /// the press itself always lands, and the timing constraints on WHEN the next line may be
        /// TYPED still apply to the line it lands on (it stays greyed until its entry window opens,
        /// 1500 ms before its cue), so this setting decides WHO asks, not how early typing may
        /// start. Reaching the live engine through
        /// <see cref="UI.TypeBeatPlayfield"/>'s load, like <see cref="SpaceSkipsWord"/>, because the
        /// replay CONFIG frame stamps whatever the engine holds at the first keystroke.</para>
        /// </summary>
        ManualNewlines,

        /// <summary>Vertical gap (px) between the three gameplay lyric lines. The drawn row pitch is
        /// never less than <see cref="UI.LyricStage.MIN_ROW_PITCH_RATIO"/> times the lyric font size,
        /// so a large <see cref="LyricFontSize"/> cannot overlap rows; the stored value is untouched.</summary>
        LineSpacing,

        /// <summary>
        /// Size (px) of the gameplay lyric text (backlog 334), default
        /// <see cref="UI.TypeBeatStyle.LYRIC_FONT_SIZE"/>. Read once when the lyric stage loads, so it
        /// applies from the next play. Display only: every adornment beside the lyric row (carets,
        /// rail, cues, markers, push warning, rejected-key letter) scales with it, and nothing about
        /// judgement, a replay or an era bit does. Orthogonal to <see cref="LyricFont"/> and to map
        /// fonts: the size applies to whichever family resolves.
        /// </summary>
        LyricFontSize,

        /// <summary>
        /// Family name of the font used for lyric text in gameplay and the editor.
        /// <see cref="TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT"/> keeps the game's built-in font;
        /// <c>"OpenDyslexic"</c> selects the bundled accessibility face; any other value is treated as
        /// an installed system-font family. Unknown or failed fonts fall back to the default. Other UI
        /// text keeps its default font.
        /// </summary>
        LyricFont,

        /// <summary>
        /// Use the player's typing font for editor lyrics; otherwise keep the built-in editor font.
        /// Map fonts never apply to editor lyric text. Enabled by default, and updates live.
        /// </summary>
        UseTypingFontInEditor,

        /// <summary>
        /// Whether a map's own font choice (<c>[General] LyricFont</c>, backlog 291) is applied to
        /// gameplay lyric text. ON by default, in the spirit of osu's beatmap skin/hitsound toggles:
        /// the mapper picked a look for their map and most players want to see it. When enabled,
        /// a usable map font takes priority over <see cref="LyricFont"/>; the player's font remains
        /// the fallback. Display only, so it never reaches the replay CONFIG frame.
        /// </summary>
        UseMapFonts,

        /// <summary>
        /// Whether a wrong character typed into a space between words is marked with a small red
        /// dot centred in that gap. Skipping a word does not earn a dot. Purely visual: it decides
        /// nothing about judgement, scoring, the replay or the
        /// wire, which is why it binds straight to the lyric displays and never reaches the replay
        /// CONFIG frame. See <see cref="UI.LyricLineDisplay.ComputeSpaceErrorDots"/> for the exact
        /// rule.
        /// </summary>
        UseSpaceErrorDot,

        /// <summary>
        /// Whether a word shows a tiny triangle in the inter-character gap at each of its
        /// interior syllable boundaries. Since backlog 363 every such boundary is one the map
        /// carries (the mapper's own, or one the import pass wrote): a word nobody subdivided is
        /// one syllable and shows none. ON by default:
        /// since backlog 179 a keypress inside a syllable is
        /// judged against that syllable's sung SPAN, so the subdivision is already something the
        /// player is being asked to pace to, and the mark is how they see it coming instead of
        /// discovering it by ear.
        ///
        /// <para>Purely visual, like <see cref="UseSpaceErrorDot"/> and for the same reasons: it
        /// decides nothing about judgement, scoring, the replay or the wire, so it binds straight to
        /// the lyric displays and never reaches the replay CONFIG frame. The cells it draws at come
        /// from <see cref="Gameplay.TypingLine.SyllableMarkerCells"/>, derived with the judgement
        /// groups themselves, so the mark cannot disagree with what is being judged (a replay that
        /// predates backlog 363 plays back on, and so marks, the natural grouping instead).</para>
        /// </summary>
        ShowSyllableMarkers,

        /// <summary>
        /// Whether the sung underline colours each word or authored subdivision by its speed
        /// relative to the preceding section. Display only.
        /// </summary>
        ShowPaceColours,

        /// <summary>
        /// Whether the SYNC METRIC is shown at all: the sync TINT that paints a correctly typed
        /// character on a brightness ramp by how in time the press was
        /// (<see cref="UI.LyricLineDisplay.CorrectCharColour"/>). OFF by default (backlog 251).
        ///
        /// <para>The metric was removed from the game because it AFFECTED things, and the fix was to
        /// stop it affecting them rather than to delete it: since backlog 251 no grade, score,
        /// judgement or submission reads sync anywhere (the rank, <c>TypeBeatScoreProcessor</c>'s
        /// ladder, is accuracy plus a missed-cell limit), so this key decides nothing but whether the tint is drawn. The
        /// numbers behind it (<see cref="Gameplay.TypingEngine.LiveSyncPercent"/>,
        /// <see cref="Gameplay.ResultsSummary.SyncPercent"/>) are computed either way, which is what
        /// lets the toggle be a pure display switch with no mid-play consequence.</para>
        ///
        /// <para>Backlog 389 removed the last other consumer of this switch: the gameplay HUD's
        /// "sync" readout was an invisible, off-by-default component on the "Typing counters" skin
        /// layer. The tint is what remains, so this toggle now decides exactly one thing.</para>
        ///
        /// <para>Purely visual on exactly the terms <see cref="UseSpaceErrorDot"/> and
        /// <see cref="ShowSyllableMarkers"/> are: it binds straight to the lyric displays and never
        /// reaches the replay CONFIG frame, so a replay re-derives identically whichever way the
        /// player left it.</para>
        /// </summary>
        ShowSyncMetric,

        /// <summary>
        /// Percentage change in speed needed to reach the strongest word pace colour. Purely
        /// visual and independent of the player's typing speed.
        /// </summary>
        PaceColourMaxChange,

        /// <summary>How far sung syllables brighten from untyped grey towards typed white.</summary>
        SyllableBrightness,

        /// <summary>Subtle text growth finishing at the early Great window. Display only.</summary>
        TextPopIn,

        /// <summary>How much smaller upcoming text starts, as a percentage of its full size.</summary>
        TextPopInAmount,

        /// <summary>
        /// Whether an open FREESTYLE cell shimmers through random glyphs (on, the default) or shows a
        /// still patch of frozen static instead (<see cref="UI.FrozenStatic"/>). Display only.
        /// </summary>
        AnimatedFreestyle,

        /// <summary>
        /// Whether the local auto-aligner runs at its high-accuracy tier (<c>--quality full</c>)
        /// rather than the script's own default (fast). OFF by default: the full tier listens to the
        /// song eight times instead of twice, which times about one more word in a hundred correctly
        /// on stamped lyrics and about two more on lyrics with no stamps at all, but makes every
        /// import roughly four times slower on a CPU (about two minutes for a four minute song
        /// instead of thirty seconds at six threads, twice that on two). That is a cost a player
        /// should choose, not one the game should impose on everybody's first import.
        ///
        /// <para>Only consulted when the LOCAL aligner runs at all (it is installed and the import
        /// did not opt in to <see cref="UseServerAligner"/>, whose runs take the server's own default
        /// tier), and it never touches the install: the tier is a per-run flag of the same script, so both
        /// tiers work off one environment. An installed aligner older than version 6 has no tiers,
        /// so the flag is then left out (see <c>AlignerEnvironment.AlignerArguments</c>).</para>
        ///
        /// <para>Appended last, like every new member: Realm stores these rows by member name, so
        /// order does not matter to it, but appending keeps that true for anything that ever
        /// casts.</para>
        /// </summary>
        LocalAlignerHighQuality,

        /// <summary>Gradually brighten sung text over the configured duration and completion point. Display only.</summary>
        SyllableFadeIn,

        /// <summary>Reference used to colour word and subdivision pace. Display only.</summary>
        PaceColourMode,

        /// <summary>Blend the pace colour opacity ramp from linear (0%) to exponential (100%).</summary>
        PaceColourOpacityCurve,

        /// <summary>Records the one-time switch of existing players to map-relative pace colours.</summary>
        PaceColourMapRelativeDefaultApplied,

        /// <summary>Replace the syllable brightness fade with a bottom-to-top glyph fill. Display only.</summary>
        SyllableColourFill,

        // NOTE (2026-10-25): SyllableFadeInEnd (the first "Indicator Alignment") was retired. A stored row
        // is orphaned and harmless: rows are looked up by member name and nothing asks for that name any
        // more. Do not reuse the name. Backlog 475 brought the slider back under a NEW key,
        // IndicatorAlignment (see there), precisely so these orphaned rows stay unread: installs that ran
        // a build between 2026-10-04 and 2026-10-25 still hold one, often at 0 (the shipped default then),
        // and reviving the name would silently move their indicators off the centre.

        /// <summary>Duration of the syllable brightness fade or fill in milliseconds. Display only.</summary>
        SyllableFadeInDuration,

        /// <summary>The gameplay lyric indicator style used to show the active judgement window. Display only.</summary>
        JudgementIndicator,

        /// <summary>Blend between pace colour bands, from sharp edges (0%) to smooth transitions (100%). Display only.</summary>
        PaceColourGradient,

        /// <summary>Independent bars approaching the sung target, arriving where <see cref="ApproachBarAlignment"/> sets (the Great window's centre by default).</summary>
        ApproachBars,

        /// <summary>Records the one-time application of the revised indicator and pace defaults.</summary>
        IndicatorDefaultsApplied,

        /// <summary>Retired checkbox, retained only to migrate its saved choice to PaceBarReveal.</summary>
        BuildPaceBarWithApproach,

        /// <summary>Per-letter underline colours for the awarded judgement. Display only.</summary>
        JudgementColouredBars,

        /// <summary>Build or colour in the pace underline as Approach bars arrive. Display only.</summary>
        PaceBarReveal,

        /// <summary>Red screen edges warning of an approaching forced line change. Display only.</summary>
        LinePushWarningEdges,

        /// <summary>
        /// The import screen's "use server aligner" choice (backlog 413), remembered so a player who
        /// cannot run the local auto-aligner does not tick it again for every import. OFF by default:
        /// the server aligner is an opt-in for players who cannot install the local one, never a
        /// silent route for everybody's audio. Only the import screen reads or writes it, through
        /// <c>ILyricMapImporter.ServerAlignerPreference</c>, and only while signed in: a guest sees the
        /// choice greyed out and unticked without the stored value being touched.
        ///
        /// <para>This replaces the hidden "use local auto-aligner" switch (backlog 381), which was
        /// deleted outright: a player opts IN to the server rather than out of the local aligner, so
        /// the local one runs whenever it is installed and this is unticked. The deleted member's
        /// stored rows (<c>LocalAlignerEnabled</c>) are orphaned and harmless: rows are looked up by
        /// member name, and nothing asks for that name any more.</para>
        /// </summary>
        UseServerAligner,

        /// <summary>
        /// The import screen's "isolate vocals" choice (backlog 414), remembered between imports. ON
        /// by default (the owner's call): an import that never runs automatic alignment (line or word
        /// stamps, a TTML, a blank map, the server aligner) then runs the local aligner's
        /// separate-only mode so the editor's vocals waveform has a stem. Only the import screen reads
        /// or writes it, through <c>ILyricMapImporter.IsolateVocalsPreference</c>, and only from the
        /// player's own clicks: the screen greying the choice out (no usable local aligner) or showing
        /// it ticked under local automatic alignment never writes it.
        /// </summary>
        IsolateVocalsOnImport,

        // NOTE (2026-10-25): CharacterIndicatorTiming ("Character timing for indicators") was retired
        // with Indicator Alignment; its stored rows are orphaned and harmless, as above.

        /// <summary>
        /// Tint each correctly typed character by WHICH WAY its keypress missed the beat: towards
        /// <see cref="UI.TypeBeatStyle.EarlyTint"/> when early, <see cref="UI.TypeBeatStyle.LateTint"/>
        /// when late, by how far outside the Great window it landed (see
        /// <see cref="UI.LyricLineDisplay.TimingTintColour"/>). OFF by default and display only, on
        /// the same terms as <see cref="ShowSyncMetric"/>: it reads the judged delta a keypress
        /// already earned and never reaches the replay CONFIG frame. Separate from that switch
        /// rather than a mode of it, and it wins over the sync metric's brightness ramp while both
        /// are on, so a Great press stays the clean typed colour.
        /// </summary>
        ShowTimingTint,

        /// <summary>
        /// How strongly the timing tint shades a press just outside the Great window, as a percentage
        /// of the way from the typed colour to its hue. Display only.
        /// </summary>
        TimingTintMinStrength,

        /// <summary>
        /// How strongly the timing tint shades a press at the Meh edge or beyond, as a percentage of
        /// the way from the typed colour to its hue. Display only. A value below
        /// <see cref="TimingTintMinStrength"/> is read as equal to it, so the tint never weakens with
        /// distance.
        /// </summary>
        TimingTintMaxStrength,

        /// <summary>
        /// The colour an EARLY press is tinted towards, stored as <c>#rrggbb</c> (read through
        /// <see cref="TypeBeatRulesetConfigManager.TintColour"/>, which falls back to the default for
        /// anything malformed). Display only.
        /// </summary>
        TimingTintEarlyColour,

        /// <summary>The colour a LATE press is tinted towards, stored and read like <see cref="TimingTintEarlyColour"/>. Display only.</summary>
        TimingTintLateColour,

        /// <summary>
        /// Whether a map's BACKING VOCALS (backlog 445) pop up above their lines. On by default; display
        /// only, live, and never in the replay CONFIG frame (backing vocals are never typed or judged).
        /// </summary>
        ShowBackingVocals,

        /// <summary>
        /// "Indicator Alignment" (backlog 475): when the judgement indicator's fade or bottom-to-top fill
        /// and the text pop-in COMPLETE, from the opening of the Great window (0%, the target minus
        /// GreatEarly) to its centre (100%, the target, the default). Each indicator keeps its own
        /// completion time at 100% (the judged span's start for the fade and pop-in, each letter's own
        /// target for the fill) and moves earlier by the rest of GreatEarly below it. Display only: no
        /// judgement, score, replay or autoplay reads it.
        ///
        /// <para>A NEW key, not the retired <c>SyllableFadeInEnd</c>: see the note where that member
        /// used to be. Defaulting to 100 keeps every display exactly as it was until a player moves the
        /// slider. Disabled while it has nothing to move (Judgement Indicator None with Text pop-in off).
        /// Independent of <see cref="ApproachBarAlignment"/>.</para>
        /// </summary>
        IndicatorAlignment,

        /// <summary>
        /// "Approach Bar Alignment" (backlog 475): where approach bars arrive, on the same scale as
        /// <see cref="IndicatorAlignment"/> (0% the opening of the Great window, 100% the centre, the
        /// default) and independent of it. The pace bar reveal follows the bars' arrival. Display only;
        /// disabled while <see cref="ApproachBars"/> is off.
        /// </summary>
        ApproachBarAlignment,

        /// <summary>Retired checkbox, retained only to migrate its saved choice to <see cref="KeyboardHitsoundMode"/>.</summary>
        KeyboardHitsounds,

        /// <summary>
        /// "Keyboard hitsounds" (<see cref="Configuration.KeyboardHitsoundMode"/>): off, a keyboard click once per
        /// syllable, or one on every character typed, each also clicking on every held hold tick, the sample chosen
        /// by where the key sits on a keyboard (see <see cref="UI.KeyboardHitsounds"/>). Off by default; feedback
        /// only, live while playing.
        /// </summary>
        KeyboardHitsoundMode,

        /// <summary>Keep the typing caret at the stage's centre and slide the lyric line under it. Display only.</summary>
        ScrollingLine,

        /// <summary>
        /// Whether the live WPM HUD counter measures raw typing speed (including incorrect character
        /// keypresses) instead of accepted keypresses only. Off by default; display only, live while
        /// playing, and never reaches the replay CONFIG frame.
        /// </summary>
        ShowRawWpm,
    }

    /// <summary>When the keyboard hitsounds click (see <see cref="UI.KeyboardHitsoundCues"/>).</summary>
    public enum KeyboardHitsoundMode
    {
        [Description("Off")]
        Off,

        /// <summary>On the key that types a syllable's first character, and on held hold ticks.</summary>
        [Description("Per syllable")]
        PerSyllable,

        /// <summary>On every key that types a lyric character (the space between words included), and on held hold ticks.</summary>
        [Description("Per character")]
        PerCharacter,
    }

    /// <summary>
    /// Monkeytype's caret styles. <see cref="Line"/> is the classic 3px beam.
    ///
    /// <para><see cref="None"/> is the odd one out: it is not a caret shape at all, it is the
    /// choice to have NO sung playhead, so it is offered by the SUNG playhead dropdown only (see
    /// <see cref="TypeBeatRulesetSetting.SungCaretStyle"/>) and deliberately left out of the typing
    /// caret's dropdown, which builds its item list explicitly for that reason. The enum is shared
    /// because both heads are the same <c>Caret</c> class; the restriction lives in the UI.</para>
    ///
    /// <para>APPEND ONLY. Values are databased by member NAME, exactly as the lookup keys are (see
    /// <see cref="TypeBeatRulesetSetting.CaretStyle"/>), so renaming or reordering a member does not
    /// merely reset stored player choices, it can take the game down:
    /// <c>RulesetConfigManager.AddBindable</c> hands the stored string to <c>Bindable.Parse</c>,
    /// which routes an enum through <c>Enum.Parse</c> and THROWS <c>ArgumentException</c> on a name
    /// that no longer exists (measured against the framework build this repo pins, not assumed).
    /// Adding a member at the end is free.</para>
    ///
    /// <para>WHY <see cref="None"/> COULD STILL BE RENAMED from <c>Highlight</c> (backlog 177), the
    /// one exception to the paragraph above: the member was ADDED by backlog 175 earlier the same
    /// day and the client has not been shipped since, so no install anywhere can hold a
    /// <c>RealmRulesetSetting</c> row reading "Highlight" except a developer's own working install,
    /// and only then if they opened the dropdown and picked it (everyone else's row was written from
    /// <see cref="TypeBeatRulesetConfigManager.DEFAULT_SUNG_CARET_STYLE"/> and says "Line"). Keeping
    /// the old name as an alias member was NOT the safer option it looks like: two members sharing a
    /// value makes <c>Enum.GetValues</c> return both, and <c>OsuEnumDropdown</c> feeds exactly that
    /// into <c>Dropdown.Items</c>, which throws on a duplicate, so the alias would break the settings
    /// panel for everybody in order to protect one machine. The residual risk is covered at the READ
    /// instead: a stored value that no longer parses now falls back to the default rather than
    /// throwing (see <c>RulesetConfigManager.AddBindable</c>), which also retires this landmine for
    /// any future rename.</para>
    /// </summary>
    public enum CaretStyle
    {
        Line,
        Block,
        Outline,
        Underline,

        /// <summary>
        /// Sung playhead only: NO playhead at all. The sung caret is hidden and the underline sweep
        /// is never fed, so where the song is up to is carried by the lit syllable group alone.
        ///
        /// <para>This member selects nothing but that absence. The lit group is NOT part of it:
        /// since backlog 177 the group the vocals are on lifts its untyped cells to a lighter grey
        /// under EVERY style, alongside the caret and the sweep, so picking this one subtracts the playhead and
        /// adds nothing. It was called <c>Highlight</c> while the two were one presentation.</para>
        ///
        /// <para>Independent of <see cref="Gameplay.TypingEngine.SyllableTiming"/>, which is a
        /// JUDGEMENT rule: <see cref="Gameplay.TypingLine.Syllables"/> is built for every line
        /// whatever the engine is judging on, so the lit group renders identically under classic
        /// judgement. Keeping the two apart is what stops the highlight from silently doing nothing
        /// in a Release build.</para>
        /// </summary>
        None
    }

    public enum PaceColourMode
    {
        [Description("Acceleration-based")]
        AccelerationBased,

        [Description("Map-relative")]
        MapRelative,
    }

    public enum PaceBarRevealMode
    {
        [Description("Off")]
        Off,

        [Description("Build pace bar")]
        Build,

        [Description("Colour in pace bar")]
        ColourIn,
    }

    /// <summary>How the active Great window is drawn over lyric text.</summary>
    public enum JudgementIndicatorMode
    {
        [Description("None")]
        None,

        [Description("Fade-In")]
        FadeIn,

        [Description("Bottom-to-top fill")]
        BottomToTopFill,

    }

    public class TypeBeatRulesetConfigManager : RulesetConfigManager<TypeBeatRulesetSetting>
    {
        /// <summary>Sentinel <see cref="TypeBeatRulesetSetting.LyricFont"/> value meaning "keep the game's built-in font".</summary>
        public const string LYRIC_FONT_DEFAULT = "Default";

        /// <summary>Caret smoothing for a player who has not changed the slider.</summary>
        public const float DEFAULT_CARET_SMOOTHING_MS = 20f;

        public const float DEFAULT_TEXT_POP_IN_AMOUNT = 5f;
        public const float DEFAULT_SYLLABLE_FADE_IN_DURATION_MS = 800f;
        public const float MAX_SYLLABLE_FADE_IN_DURATION_MS = 2000f;
        public const float MAX_TEXT_POP_IN_AMOUNT = 20f;

        // Keep the bound copies alive: ConfigManager.GetBindable() returns weakly-bound copies,
        // so a callback attached to a temporary copy can disappear after GC. These are assigned
        // in the constructor body, after the base constructor has finished virtual initialization.
        private readonly Bindable<bool> approachBarsBindable;
        private readonly Bindable<float> paceColourGradientBindable;
        private readonly Bindable<JudgementIndicatorMode> judgementIndicatorBindable;
        private readonly Bindable<bool> textPopInBindable;
        private readonly Bindable<float> indicatorAlignmentBindable;
        private readonly Bindable<float> approachBarAlignmentBindable;

        /// <summary>Indicator Alignment and Approach Bar Alignment for a player who has not moved them: the Great window's centre.</summary>
        public const float DEFAULT_ALIGNMENT_PERCENT = 100f;

        public const float DEFAULT_TIMING_TINT_MIN_STRENGTH = 33f;
        public const float DEFAULT_TIMING_TINT_MAX_STRENGTH = 100f;

        /// <summary>
        /// The stored spelling of a timing tint colour setting: <c>#rrggbb</c>, lowercase, opaque. The
        /// settings are kept as strings because a ruleset setting is persisted through its string
        /// form, which <see cref="Colour4"/> has no parser for.
        /// </summary>
        public static string FormatTintColour(Colour4 colour) => FreestyleColourKey.Format(colour);

        /// <summary>
        /// A stored timing tint colour, or <paramref name="fallback"/> when <paramref name="value"/> is
        /// not exactly <c>#rrggbb</c>, so a hand-edited or corrupted setting degrades to the default
        /// rather than to black.
        /// </summary>
        public static Color4 TintColour(string? value, Color4 fallback) => FreestyleColourKey.Parse(value) is Colour4 c ? c : fallback;

        /// <summary>
        /// The caret style a NEW install starts on. Changing this cannot disturb an existing player, and the reason is
        /// worth stating because the usual assumption about defaults is the opposite one: a default normally leaks to
        /// everyone who never touched the setting.
        ///
        /// <para>
        /// It does not here because <see cref="Rulesets.Configuration.RulesetConfigManager{TLookup}.AddBindable"/>
        /// databases EVERY setting the first time the config is constructed, not just the ones a player later changes.
        /// So anyone who has already launched the game owns an explicit <c>RealmRulesetSetting</c> row holding
        /// whatever they were given at the time, and <c>PerformLoad</c> parses that row back over this default on every
        /// subsequent boot. A player who has never opened the caret dropdown is therefore just as pinned as one who
        /// has. Only an install with no row yet, which is to say a new player, reads this value at all.
        /// </para>
        /// </summary>
        public const CaretStyle DEFAULT_CARET_STYLE = CaretStyle.Underline;

        /// <summary>
        /// The sung playhead's style for a NEW install, and so in the Minimal preset: <see cref="CaretStyle.Line"/>.
        /// Installs first started between 2026-11 and 2026-12-29 were given <see cref="CaretStyle.None"/>, no playhead.
        ///
        /// <para>
        /// This reaches new players only, for the reason given on <see cref="DEFAULT_CARET_STYLE"/>: every install
        /// that has booted owns a databased row holding the style it was given then, and that row is parsed back
        /// over this default on every boot. Do not add a migration that rewrites those rows; existing players keep
        /// the playhead (or the lack of one) they have, and one on Minimal without a playhead is shown as Custom.
        /// </para>
        ///
        /// <para>
        /// Should this ever move to another shape, avoid <see cref="CaretStyle.Underline"/>: it draws a 3px
        /// bar roughly 6px above the 3px sung sweep rail <c>LyricLineDisplay.SetSungPosition</c> draws in the same
        /// accent colour, so it reads as a double bar.
        /// </para>
        /// </summary>
        public const CaretStyle DEFAULT_SUNG_CARET_STYLE = CaretStyle.Line;

        public TypeBeatRulesetConfigManager(SettingsStore? settings, RulesetInfo ruleset, int? variant = null)
            : base(migrateKeyboardHitsoundMode(migratePaceBarReveal(migrateIndicatorDefaults(migratePaceColourMode(settings, ruleset, variant ?? 0), ruleset, variant ?? 0), ruleset, variant ?? 0), ruleset, variant ?? 0), ruleset, variant)
        {
            approachBarsBindable = GetBindable<bool>(TypeBeatRulesetSetting.ApproachBars);
            paceColourGradientBindable = GetBindable<float>(TypeBeatRulesetSetting.PaceColourGradient);
            approachBarsBindable.BindValueChanged(change =>
            {
                if (change.NewValue)
                    paceColourGradientBindable.Value = 0;

                paceColourGradientBindable.Disabled = change.NewValue;
            }, true);

            // The pin also holds against a write made with the gate lifted for it: "Reset all settings" and
            // Gameplay presets write a greyed-out setting that way, and a crafted preset code can ask for a
            // gradient with approach bars on. While a lease holds the gradient nothing can be written, so it
            // is left to the lease.
            paceColourGradientBindable.BindValueChanged(change =>
            {
                if (approachBarsBindable.Value && change.NewValue != 0 && !paceColourGradientBindable.Disabled)
                    paceColourGradientBindable.Value = 0;
            });

            // The two alignments are greyed out, never rewritten, while they have nothing to move:
            // the stored value is kept and applies again as soon as the control is enabled.
            approachBarAlignmentBindable = GetBindable<float>(TypeBeatRulesetSetting.ApproachBarAlignment);
            approachBarsBindable.BindValueChanged(change => approachBarAlignmentBindable.Disabled = !change.NewValue, true);

            // Indicator Alignment moves the fade or fill AND the text pop-in, so it only has nothing to
            // move when both are off.
            judgementIndicatorBindable = GetBindable<JudgementIndicatorMode>(TypeBeatRulesetSetting.JudgementIndicator);
            textPopInBindable = GetBindable<bool>(TypeBeatRulesetSetting.TextPopIn);
            indicatorAlignmentBindable = GetBindable<float>(TypeBeatRulesetSetting.IndicatorAlignment);
            judgementIndicatorBindable.BindValueChanged(_ => updateIndicatorAlignmentDisabled());
            textPopInBindable.BindValueChanged(_ => updateIndicatorAlignmentDisabled(), true);
        }

        private void updateIndicatorAlignmentDisabled() =>
            indicatorAlignmentBindable.Disabled = judgementIndicatorBindable.Value == JudgementIndicatorMode.None && !textPopInBindable.Value;

        // Run before the base constructor loads and parses any stored setting. A default alone
        // cannot change an existing row, and PreviousSegment is a name used by an older build.
        private static SettingsStore? migratePaceColourMode(SettingsStore? settings, RulesetInfo ruleset, int variant)
        {
            if (settings == null)
                return null;

            string rulesetName = ruleset.ShortName;
            string modeKey = nameof(TypeBeatRulesetSetting.PaceColourMode);
            string markerKey = nameof(TypeBeatRulesetSetting.PaceColourMapRelativeDefaultApplied);
            settings.Realm.Write(realm =>
            {
                var rows = realm.All<RealmRulesetSetting>().Where(s => s.RulesetName == rulesetName && s.Variant == variant);
                var mode = rows.FirstOrDefault(s => s.Key == modeKey);
                var marker = rows.FirstOrDefault(s => s.Key == markerKey);

                // Once migrated, honour subsequent choices. Also heal a legacy mode written by
                // running an older build again, before Enum.Parse can issue a warning.
                if (marker?.Value == bool.TrueString && (mode == null
                    || (Enum.TryParse<PaceColourMode>(mode.Value, out var value) && Enum.IsDefined(value))))
                    return;

                if (mode == null)
                    realm.Add(new RealmRulesetSetting { RulesetName = rulesetName, Variant = variant, Key = modeKey, Value = PaceColourMode.MapRelative.ToString() });
                else
                    mode.Value = PaceColourMode.MapRelative.ToString();

                if (marker == null)
                    realm.Add(new RealmRulesetSetting { RulesetName = rulesetName, Variant = variant, Key = markerKey, Value = bool.TrueString });
                else
                    marker.Value = bool.TrueString;
            });
            return settings;
        }

        // Apply the complete preset atomically before the base class parses settings, including
        // retired indicator names. The separate marker preserves all later player choices. A fresh
        // install has no marker, so this is also what a NEW player starts with: keep it equal to the
        // SetDefault values below. Changing a value here does not reach an existing player.
        private static SettingsStore? migrateIndicatorDefaults(SettingsStore? settings, RulesetInfo ruleset, int variant)
        {
            if (settings == null)
                return null;

            string rulesetName = ruleset.ShortName;
            string markerKey = nameof(TypeBeatRulesetSetting.IndicatorDefaultsApplied);
            settings.Realm.Write(realm =>
            {
                var rows = realm.All<RealmRulesetSetting>().Where(s => s.RulesetName == rulesetName && s.Variant == variant);
                if (rows.Any(s => s.Key == markerKey && s.Value == bool.TrueString))
                    return;

                var defaults = new (TypeBeatRulesetSetting Setting, string Value)[]
                {
                    (TypeBeatRulesetSetting.UseSpaceErrorDot, bool.TrueString),
                    (TypeBeatRulesetSetting.ApproachBars, bool.FalseString),
                    (TypeBeatRulesetSetting.SyllableBrightness, "60"),
                    (TypeBeatRulesetSetting.JudgementIndicator, nameof(JudgementIndicatorMode.BottomToTopFill)),
                    (TypeBeatRulesetSetting.SyllableFadeInDuration, "800"),
                    (TypeBeatRulesetSetting.TextPopIn, bool.TrueString),
                    (TypeBeatRulesetSetting.TextPopInAmount, "5"),
                    (TypeBeatRulesetSetting.ShowSyllableMarkers, bool.TrueString),
                    (TypeBeatRulesetSetting.ShowPaceColours, bool.FalseString),
                    (TypeBeatRulesetSetting.PaceColourMode, nameof(PaceColourMode.MapRelative)),
                    (TypeBeatRulesetSetting.PaceColourMaxChange, "100"),
                    (TypeBeatRulesetSetting.PaceColourOpacityCurve, "0"),
                    (TypeBeatRulesetSetting.PaceColourGradient, "0"),
                    (TypeBeatRulesetSetting.CaretSmoothing, "20"),
                    (TypeBeatRulesetSetting.IndicatorDefaultsApplied, bool.TrueString),
                };
                foreach (var (setting, value) in defaults)
                {
                    string key = setting.ToString();
                    var row = rows.FirstOrDefault(s => s.Key == key);
                    if (row == null)
                        realm.Add(new RealmRulesetSetting { RulesetName = rulesetName, Variant = variant, Key = key, Value = value });
                    else
                        row.Value = value;
                }
            });
            return settings;
        }

        // The new row is the migration marker: once it exists, later choices survive restarts
        // even if an older build changes the retired checkbox again.
        private static SettingsStore? migratePaceBarReveal(SettingsStore? settings, RulesetInfo ruleset, int variant)
        {
            if (settings == null)
                return null;

            string rulesetName = ruleset.ShortName;
            string modeKey = nameof(TypeBeatRulesetSetting.PaceBarReveal);
            string legacyKey = nameof(TypeBeatRulesetSetting.BuildPaceBarWithApproach);
            settings.Realm.Write(realm =>
            {
                var rows = realm.All<RealmRulesetSetting>().Where(s => s.RulesetName == rulesetName && s.Variant == variant);
                var mode = rows.FirstOrDefault(s => s.Key == modeKey);
                if (mode != null && Enum.TryParse<PaceBarRevealMode>(mode.Value, out var value) && Enum.IsDefined(value))
                    return;

                var legacy = rows.FirstOrDefault(s => s.Key == legacyKey);
                var migrated = bool.TryParse(legacy?.Value, out bool enabled) && enabled ? PaceBarRevealMode.Build : PaceBarRevealMode.Off;
                if (mode == null)
                    realm.Add(new RealmRulesetSetting { RulesetName = rulesetName, Variant = variant, Key = modeKey, Value = migrated.ToString() });
                else
                    mode.Value = migrated.ToString();
            });
            return settings;
        }

        // The "Keyboard hitsounds" checkbox became a three-way choice (backlog 499): a ticked box meant
        // the per-syllable click it played then. As with the pace bar reveal, the new row is the
        // migration marker, so later choices survive even if an older build flips the old checkbox.
        private static SettingsStore? migrateKeyboardHitsoundMode(SettingsStore? settings, RulesetInfo ruleset, int variant)
        {
            if (settings == null)
                return null;

            string rulesetName = ruleset.ShortName;
            string modeKey = nameof(TypeBeatRulesetSetting.KeyboardHitsoundMode);
            string legacyKey = nameof(TypeBeatRulesetSetting.KeyboardHitsounds);
            settings.Realm.Write(realm =>
            {
                var rows = realm.All<RealmRulesetSetting>().Where(s => s.RulesetName == rulesetName && s.Variant == variant);
                var mode = rows.FirstOrDefault(s => s.Key == modeKey);
                if (mode != null && Enum.TryParse<KeyboardHitsoundMode>(mode.Value, out var value) && Enum.IsDefined(value))
                    return;

                var legacy = rows.FirstOrDefault(s => s.Key == legacyKey);

                // Nothing to carry over (a fresh install): write nothing, so the default (per character) applies.
                // An install that ran an earlier build has one of the two rows and keeps what it had.
                if (mode == null && legacy == null)
                    return;

                var migrated = bool.TryParse(legacy?.Value, out bool enabled) && enabled ? KeyboardHitsoundMode.PerSyllable : KeyboardHitsoundMode.Off;
                if (mode == null)
                    realm.Add(new RealmRulesetSetting { RulesetName = rulesetName, Variant = variant, Key = modeKey, Value = migrated.ToString() });
                else
                    mode.Value = migrated.ToString();
            });
            return settings;
        }

        protected override void InitialiseDefaults()
        {
            base.InitialiseDefaults();

            SetDefault(TypeBeatRulesetSetting.LyricOffsetMs, 0.0, -500.0, 500.0, 1.0);
            SetDefault(TypeBeatRulesetSetting.LyricLabPath, string.Empty);
            SetDefault(TypeBeatRulesetSetting.LocalAlignerHighQuality, false);
            SetDefault(TypeBeatRulesetSetting.CaretStyle, DEFAULT_CARET_STYLE);
            SetDefault(TypeBeatRulesetSetting.CaretSmoothing, DEFAULT_CARET_SMOOTHING_MS, 0.0f, 50.0f, 1.0f);
            SetDefault(TypeBeatRulesetSetting.SungCaretStyle, DEFAULT_SUNG_CARET_STYLE);
            SetDefault(TypeBeatRulesetSetting.SpaceSkipsWord, false);
            SetDefault(TypeBeatRulesetSetting.ManualNewlines, true);
            SetDefault(TypeBeatRulesetSetting.LineSpacing, 96.0f, 40.0f, 200.0f, 1.0f);

            SetDefault(TypeBeatRulesetSetting.LyricFontSize, UI.TypeBeatStyle.LYRIC_FONT_SIZE, 24.0f, 72.0f, 1.0f);

            SetDefault(TypeBeatRulesetSetting.LyricFont, LYRIC_FONT_DEFAULT);
            SetDefault(TypeBeatRulesetSetting.UseTypingFontInEditor, true);
            SetDefault(TypeBeatRulesetSetting.UseMapFonts, true);
            SetDefault(TypeBeatRulesetSetting.UseSpaceErrorDot, true);
            SetDefault(TypeBeatRulesetSetting.ShowSyllableMarkers, true);
            SetDefault(TypeBeatRulesetSetting.ShowPaceColours, false);
            SetDefault(TypeBeatRulesetSetting.ShowBackingVocals, true);
            SetDefault(TypeBeatRulesetSetting.PaceColourMode, PaceColourMode.MapRelative);
            SetDefault(TypeBeatRulesetSetting.PaceColourMapRelativeDefaultApplied, true);
            SetDefault(TypeBeatRulesetSetting.PaceColourOpacityCurve, 0.0f, 0.0f, 100.0f, 1.0f);
            SetDefault(TypeBeatRulesetSetting.PaceColourMaxChange, 100.0f, 25.0f, 150.0f, 1.0f);
            SetDefault(TypeBeatRulesetSetting.SyllableBrightness, 60.0f, 0.0f, 100.0f, 1.0f);
            SetDefault(TypeBeatRulesetSetting.ShowSyncMetric, false);
            SetDefault(TypeBeatRulesetSetting.ShowTimingTint, false);
            SetDefault(TypeBeatRulesetSetting.TimingTintMinStrength, DEFAULT_TIMING_TINT_MIN_STRENGTH, 0f, 100f, 1f);
            SetDefault(TypeBeatRulesetSetting.TimingTintMaxStrength, DEFAULT_TIMING_TINT_MAX_STRENGTH, 0f, 100f, 1f);
            SetDefault(TypeBeatRulesetSetting.TimingTintEarlyColour, FormatTintColour(UI.TypeBeatStyle.EarlyTint));
            SetDefault(TypeBeatRulesetSetting.TimingTintLateColour, FormatTintColour(UI.TypeBeatStyle.LateTint));
            SetDefault(TypeBeatRulesetSetting.SyllableFadeIn, false);
            SetDefault(TypeBeatRulesetSetting.SyllableColourFill, false);
            SetDefault(TypeBeatRulesetSetting.SyllableFadeInDuration, DEFAULT_SYLLABLE_FADE_IN_DURATION_MS, 0f, MAX_SYLLABLE_FADE_IN_DURATION_MS, 1f);
            SetDefault(TypeBeatRulesetSetting.TextPopIn, true);
            SetDefault(TypeBeatRulesetSetting.AnimatedFreestyle, true);
            SetDefault(TypeBeatRulesetSetting.ScrollingLine, false);
            SetDefault(TypeBeatRulesetSetting.TextPopInAmount, DEFAULT_TEXT_POP_IN_AMOUNT, 0f, MAX_TEXT_POP_IN_AMOUNT, 1f);
            SetDefault(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.BottomToTopFill);
            SetDefault(TypeBeatRulesetSetting.PaceColourGradient, 0.0f, 0.0f, 100.0f, 1.0f);
            SetDefault(TypeBeatRulesetSetting.ApproachBars, false);
            SetDefault(TypeBeatRulesetSetting.BuildPaceBarWithApproach, false);
            SetDefault(TypeBeatRulesetSetting.PaceBarReveal, PaceBarRevealMode.Off);
            SetDefault(TypeBeatRulesetSetting.JudgementColouredBars, false);
            SetDefault(TypeBeatRulesetSetting.LinePushWarningEdges, false);
            SetDefault(TypeBeatRulesetSetting.IndicatorDefaultsApplied, true);
            SetDefault(TypeBeatRulesetSetting.UseServerAligner, false);
            SetDefault(TypeBeatRulesetSetting.IsolateVocalsOnImport, true);
            SetDefault(TypeBeatRulesetSetting.IndicatorAlignment, DEFAULT_ALIGNMENT_PERCENT, 0f, 100f, 1f);
            SetDefault(TypeBeatRulesetSetting.ApproachBarAlignment, DEFAULT_ALIGNMENT_PERCENT, 0f, 100f, 1f);
            SetDefault(TypeBeatRulesetSetting.KeyboardHitsounds, false);
            SetDefault(TypeBeatRulesetSetting.KeyboardHitsoundMode, KeyboardHitsoundMode.PerCharacter);
            SetDefault(TypeBeatRulesetSetting.ShowRawWpm, false);
        }
    }
}
