// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Beatmaps;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Replays.Types;
using typebeat.Game.Screens.Play.Danmu;

namespace typebeat.Game.Rulesets.TypeBeat.Replays
{
    /// <summary>
    /// One discrete typing input event. Typing has no positional state, so unlike the circle games a
    /// type!beat replay is not a sampled stream: it is exactly the sequence of engine mutations, one
    /// frame per accepted call into <see cref="Gameplay.TypingEngine"/>, plus the KEY frames
    /// (<see cref="KEY_DOWN"/>, <see cref="KEY_UP"/>, see below) that record the keyboard itself so a
    /// replay holds the run's whole input, which never reach the engine.
    ///
    /// <para><b>Frame format (the recalculation contract).</b> A frame is (Time, Character):</para>
    /// <list type="bullet">
    /// <item><see cref="ReplayFrame.Time"/> is the ENGINE (lyric-clock) time in milliseconds, already
    /// rounded to an integer at capture so the legacy .osr encoding (integral frame deltas) is
    /// lossless. It is the exact time value passed to <c>TypingEngine.Update</c>/<c>ProcessKey</c>,
    /// so judgement deltas recompute bit-identically.</item>
    /// <item><see cref="Character"/> is the exact character fed to the engine, AFTER keyboard-layout
    /// remapping and Shift application (so it carries the case the Literate mod judges on, and is
    /// independent of the player's physical layout). Control sentinels reuse ASCII control codes:
    /// <see cref="BACKSPACE"/> (0x08) is a backspace erase, <see cref="ENTER"/> (0x0A) is a line
    /// skip (backlog 241), <see cref="CONFIG_EXTENDED"/> (0x01) is the SECOND settings header
    /// (backlog 347, see below), and <see cref="CONFIG"/> (0x00) is a
    /// settings header frame carrying the judgement-relevant settings as BITS: bit 0
    /// <see cref="AllowWrongInput"/> (the wrong-key model the run was judged under), bit 1
    /// <see cref="SpaceSkipsWord"/> (whether a space pressed inside a word abandoned it), bit 2
    /// <see cref="SyllableTiming"/> (whether a press was graded against its syllable's sung span or
    /// against its cell's point target), bit 3 <see cref="WrongInputOnWordGaps"/> (whether a
    /// wrong letter on a word gap was typed through or rejected), bit 4
    /// <see cref="StrictSpaces"/> (whether the spacebar was the word boundary the player owed at
    /// every gap), bit 5 <see cref="FlexibleLines"/> (whether the caret was unpinned from the
    /// playhead AND snapped forward when the next line started), bit 6
    /// <see cref="CharTimedStretch"/> (whether a freestyle slot or a stretched identical-character
    /// run was judged on its own character target rather than its syllable's span), bit 7
    /// <see cref="BoundedRush"/> (whether rushing onto the next line was bounded to the same
    /// 1500 ms before its cue that dragging is granted past a line's end) and bit 8
    /// <see cref="FirstCharTiming"/> (whether the first character of a syllable was judged on its
    /// distance from the syllable's start rather than paid 0 anywhere in the span), bit 9
    /// <see cref="WallClockFrames"/> (whether every frame's <see cref="ReplayFrame.Time"/> in this
    /// run is a WALL-CLOCK stamp rather than a lyric time, which is the Puppeteer era, backlog 256)
    /// and bit 10 <see cref="BackDatedSealBreak"/> (whether a sealed line's combo break destroyed
    /// only the run earned up to its missed cells rather than the whole of it, backlog 259) and
    /// bit 11 <see cref="LosslessSkipReclaim"/> (whether a word given up by accident and then typed
    /// out in full cost the run nothing, backlog 260) and bit 12
    /// <see cref="FoldsDisplacedClaim"/> (whether a break taking the claim off an older break folded
    /// that claim into its own rather than discarding it, backlog 262) and bit 13
    /// <see cref="UnhalvedHardRockWindows"/> (whether this run's Hard Rock left the judgement
    /// windows at their normal width instead of halving them, backlog 264) and bit 14
    /// <see cref="ManualNewlines"/> (whether a finished line was handed over by the player's own
    /// space or Enter rather than automatically, the manual-newlines setting) and bit 15
    /// <see cref="NewlineOnTypedLetter"/> (whether typing the next line's first slot also handed a
    /// finished line over) and bit 16 <see cref="FirstLineLeadIn"/> (whether a press shortly before
    /// the map's first vocal opened the first line, rather than being refused until the line's own
    /// activation).
    /// Other mods
    /// (Literate/Polyglot/Mashing/rate) travel in the score itself and need no frames.
    ///
    /// <para>Backlog 107 turned that model from a local SETTING into a mod (Gatekeeper), so it now
    /// travels in the score's mods too, and the header frame is kept anyway, for two reasons. It is
    /// what makes a replay self-describing, so playback reproduces the run without depending on the
    /// mod list surviving; and, more concretely, every replay recorded BEFORE the flip carries
    /// bit 0 = 0 for a strict run that has no Gatekeeper mod on it, so the header is the only thing
    /// that still judges those runs the way they were played. The BIT therefore keeps its original
    /// meaning exactly (1 = wrong input allowed), which is also why the engine property was not
    /// renamed to match the mod.</para></item>
    /// </list>
    ///
    /// <para><b>Legacy (.osr) mapping</b> (the bit positions of both words are one table,
    /// <see cref="ReplayEraBits"/>), chosen to round-trip through
    /// <see cref="typebeat.Game.Scoring.Legacy.LegacyScoreEncoder"/>/<c>Decoder</c> untouched:
    /// MouseX = character code, MouseY = config flags (bit 0 = allow-wrong-input, bit 1 =
    /// space-skips-word, bit 2 = syllable-span timing, bit 3 = wrong-input-on-word-gaps, bit 4 =
    /// strict-spaces, bit 5 = flexible-lines, bit 6 = char-timed-stretch, bit 7 = bounded-rush,
    /// bit 8 = first-char-timing, bit 9 = wall-clock-frames, bit 10 = back-dated-seal-break,
    /// bit 11 = lossless-skip-reclaim, bit 12 = displaced-claim-fold,
    /// bit 13 = unhalved-hard-rock-windows, bit 14 = manual-newlines,
    /// bit 15 = newline-on-typed-letter, bit 16 = first-line-lead-in; only
    /// meaningful on CONFIG frames),
    /// ButtonState = None, time = the integral frame time. A flags word of at most 16383 is as harmless
    /// to the encoder as the single bit was, and each new bit is appended ABOVE the existing ones,
    /// never renumbered: bits 0 to 4 keep their meaning and their positions untouched, so every
    /// replay already on disk decodes identically and simply reads false for the newer bits. All
    /// typeable characters (including Polyglot's BMP Unicode characters, at most 0xFFFF)
    /// and all control sentinels are below the decoder's
    /// coordinate parse limits and its (256, -500) stable-header positions, so no stable fixup can
    /// mangle them. Bits 8, 9 and 10 push the flags word itself to 256 and then past 512 and 1024,
    /// and the safety
    /// argument does not depend on the word's size at all: the stable-header strip matches the
    /// POSITION PAIR (256, -500) exactly, and a CONFIG frame's MouseX is 0x00 with a MouseY that is
    /// never negative, so neither coordinate can match whatever the flags word grows to. The
    /// sentinels sit at 0x00 to 0x08 and 0x0A, below every
    /// printable mark, so nothing collides. Bit 12 pushed the word to 4096 and the ceiling to 8191, and bit 13 pushes them to
    /// 8192 and 16383, and bit 14 to 16384 and 32767; none of them changes anything about that
    /// argument, which never depended on the
    /// word's size: the strip matches the POSITION PAIR (256, -500) exactly, and a CONFIG frame's
    /// MouseX is 0x00 with a MouseY that is never negative.</para>
    ///
    /// <para><b>Bit 16 is the LAST bit this carrier can hold.</b> The decoder parses MouseY with
    /// <c>Parsing.ParseFloat(..., Parsing.MAX_COORDINATE_VALUE)</c>, which THROWS above 131072.
    /// Bit 15 took the word to 32768 and its ceiling to 65535, and bit 16 takes them to 65536 and
    /// 131071, one below that limit. A bit 17 would push a fully set word to 262143 and make the
    /// replay undecodable, so the next era needed another carrier, which is the second one
    /// below.</para>
    ///
    /// <para><b>The SECOND carrier (backlog 347): <see cref="CONFIG_EXTENDED"/>.</b> That next era
    /// arrived, and it lives on a second header frame rather than on a bit 17: the character is
    /// <see cref="CONFIG_EXTENDED"/> (0x01, ASCII SOH) and its MouseY is a SECOND flags word, bits
    /// numbered from 0 again, on exactly the first word's terms. Bit 0 (value 1) is
    /// <see cref="RushCapCostsAccuracy"/>: a press out past the rush cap was awarded Meh and credited
    /// combo, and the cap was six characters, rather than the press breaking the combo at five. The
    /// same <c>MAX_COORDINATE_VALUE</c> ceiling bounds this word, so it too holds bits 0 to 16
    /// (a fully set word is 131071), and a THIRD carrier (0x02) is the move after that. The legacy
    /// mapping is the first word's: MouseX = 1, MouseY = the word, ButtonState = None, time = the
    /// CONFIG frame's own time. Nothing about the stable-header strip or the first-three-frames
    /// fixups can touch it: its MouseX is 1, never 256, and its MouseY is never negative.</para>
    ///
    /// <para>ORDER AND ABSENCE are the whole contract. The recorder writes it IMMEDIATELY after the
    /// CONFIG frame, at the same time, and only there. <c>ReplayEngineFeed.Apply</c> CLEARS every
    /// second-word flag on a CONFIG frame and SETS them from an extended one, so a replay with no
    /// extended frame (every replay recorded before 347) reads the word as absent, all false, and
    /// re-derives exactly as it was played; a new replay re-derives on the new rule. An OLDER CLIENT
    /// reading a new replay sees an unknown sentinel below 0x20 and IGNORES it (the paragraph on
    /// unknown sentinels below), so it replays the file without choking, under the rule it knows. A
    /// consumer that has to clone frames (<c>PuppeteerReplayTransform</c>) carries the word across
    /// like any other field.</para>
    ///
    /// <para><b>Second word, bit 1 (value 2): <see cref="InputEra2"/>, the SECOND INPUT ERA.</b> One
    /// bit for a set of input and judgement rules that changed together, named for the era rather
    /// than for any one rule so the whole set moves as one. With it set (every new live run) the
    /// engine plays by all of the following; with it clear (every replay stored before it, whether
    /// it has no extended frame at all or an extended frame with only bit 0) by none of them:</para>
    /// <list type="number">
    /// <item>THE RUSH CAP IS GONE. A press that leaves the unpinned caret any distance past the
    /// playhead is judged on its timing alone and credits combo like any other: no combo break (the
    /// pre-347 rule) and no Meh award (bit 0's rule). Bit 0 is still recorded, and is simply inert
    /// under this one, exactly as it is under Puppeteer's <c>RushCapExempt</c>.</item>
    /// <item>BACKSPACE UNDOES A WORD SKIP (<c>TypingEngine.tryUndoWordSkip</c>). One backspace
    /// with the caret on or just past the gap after a word a skip abandoned re-opens every abandoned
    /// (and auto-skipped) cell of that word, erases the space the skip typed onto that gap when it
    /// is Correct, and parks the caret on the FIRST abandoned cell, leaving the correctly typed prefix
    /// of the word intact. The old rule erased the typed gap on the first press and then stepped
    /// transparently over the abandoned run onto the last character actually typed, erasing it.</item>
    /// <item>SPACE TO SKIP NEEDS WRONG INPUT. <c>SpaceSkipsWord</c> abandons a word only when
    /// <c>AllowWrongInput</c> is also on; under Gatekeeper a space pressed inside a word is a
    /// rejected wrong key like any other. The old rule skipped under Gatekeeper too.</item>
    /// <item>THE RETYPE SELECTION ANCHOR (<c>TypingEngine.RetypeSelectionAnchor</c>, Ctrl+A). A typo
    /// on a word gap anchors at the start of the word BEFORE the gap rather than on the gap itself; a
    /// word given up whole anchors on its own head rather than being widened back onto the gap in
    /// front of it (backlog 260's widening, which the old backspace needed and the new one does not);
    /// and leading punctuation a word auto-skips is stepped over. The anchor only decides which
    /// BACKSPACE frames the live gesture records, never how a recorded one plays back, so this item
    /// is gated for coherence with item 2 rather than for re-derivation.</item>
    /// </list>
    ///
    /// <para>Applied exactly like bit 0: <c>ReplayEngineFeed.Apply</c> clears it on the CONFIG frame
    /// and sets it from the extended one, before the first keystroke it could move.</para>
    ///
    /// <para><b>Second word, bit 2 (value 4): <see cref="AuthoredSyllablesOnly"/> (backlog 363).</b>
    /// Only the MAPPER subdivides a word. With it set (every new live run) a word with no authored
    /// syllable boundary and no usable pause is ONE syllable group spanning its whole unit, so it is
    /// judged, lit, marked and paced as the editor shows it; a stylised spelling
    /// (<c>Syllabifier.IsSyllabifiable</c> false) stays ungrouped and point-judged exactly as
    /// before. With it clear (every replay stored before it) the engine's automatic syllabifier
    /// cuts such a word at gameplay into the natural groups it was played against, spans read off
    /// the flat-ramp targets. No target moves under either arm: only which cells share a span, which
    /// cell the <c>FirstCharTiming</c> anchor applies to, and the stretch runs derived from the
    /// groups. <c>TypingLine</c> carries both groupings, because its groups are built at engine
    /// construction, before any header frame, and the watch path attaches a replay to an engine
    /// that already exists; the engine flag selects which one judgement, the lyric display and the
    /// pace bands read. Applied like bits 0 and 1.</para>
    ///
    /// <para><b>Second word, bit 3 (value 8): <see cref="AlignSubdivisionTargets"/>.</b>
    /// Live character targets use the same effective character cuts as the editor's timed
    /// subdivisions, including derived cuts. Clear retains the legacy index-even spread when
    /// explicit character cuts are absent, preserving existing replay judgements and caret timing.
    /// Applied like the other extended flags, before a keystroke or playback tick.</para>
    ///
    /// <para><b>Second word, bit 4 (value 16): <see cref="EarlyFinish"/>.</b>
    /// The map's FINAL line seals the moment every typeable cell of it is typed correctly, rather
    /// than waiting for the line's own end, so the run (and the results screen) follows the last
    /// word instead of the song. Clear (every replay stored before it) keeps the seal at the
    /// line's end, which matters because a key after the last word (a backspace, say) could still
    /// change the line there. Applied like the other extended flags.</para>
    ///
    /// <para><b>The WALL-CLOCK axis (bit 9, backlog 256).</b> Ordinarily a frame's time is a lyric
    /// time and can be fed to the engine as it stands. Under the Puppeteer mod the song's position
    /// is a FUNCTION of the typing, so the lyric time of a keystroke is an OUTPUT of the model
    /// rather than an input to it, and storing only that would leave the run unable to reproduce the
    /// tape it was played on. Such a run therefore stores the one axis that is an input: WALL time.
    /// Bit 9 says so, and under it every frame's time (the CONFIG frame's included) is
    /// <c>anchor + model ticks</c>, where the ANCHOR is the CONFIG frame's own time and is the track
    /// position the tape started at. <c>PuppeteerReplayTransform</c> turns such a stream back into
    /// ordinary track-time frames by re-running the model, and is the ONE consumer of this bit:
    /// unlike every bit below it this is a FRAME-AXIS marker and not an engine flag, so
    /// <c>ReplayEngineFeed.Apply</c> deliberately does not apply it to anything.</para>
    ///
    /// <para><b>A sentinel this client does not know</b> is IGNORED rather than typed
    /// (<c>ReplayEngineFeed.Apply</c>): any character below 0x20 that is not one of the nine this build knows (<see cref="CONFIG"/>, <see cref="BACKSPACE"/>, <see cref="ENTER"/>, <see cref="CONFIG_EXTENDED"/>, <see cref="CONFIG_THIRD"/>, <see cref="RELEASE"/>, <see cref="STREAM_TICK"/>, <see cref="KEY_DOWN"/> and <see cref="KEY_UP"/>, the last three of which are ignored too)
    /// resolves no cell and mutates nothing, so a frame kind added later degrades to a missing input
    /// on an older client instead of a wrong-key judgement that desynchronises every keystroke after
    /// it. <see cref="ENTER"/> itself needs no era bit for the opposite reason: a replay recorded
    /// before backlog 241 contains no such frame at all, and the skip it encodes changes no judged
    /// value or time (see <c>TypingEngine.ProcessEnter</c>), only which line the caret is on.</para>
    ///
    /// <para><b>A hold's release (<see cref="RELEASE"/>, 0x03)</b> needs no era bit: it exists only in
    /// replays of maps with holds. Legacy mapping: MouseX = 3, MouseY = 0.</para>
    ///
    /// <para><b>Key frames (<see cref="KEY_DOWN"/>, 0x05, and <see cref="KEY_UP"/>, 0x06)</b> record
    /// the keyboard rather than the engine, so a replay holds the run's whole input: one frame when a
    /// physical key goes down and one when it comes back up, for every key the gameplay key handler
    /// receives, modifiers included. A key is named by a number local to the run
    /// (<see cref="KeyNumber"/>): 1, 2, 3 and on in the order each key was first pressed in the run,
    /// the same number for the same key for the whole run, and 0 for a key the framework reports as
    /// unknown, so a replay never names a physical key. The OS's own key repeat writes no down
    /// frame, and a key still held when the run ends has no up frame. Legacy mapping: MouseX = 5 or 6,
    /// MouseY = the key number. The time is on the run's own axis like every other frame's (the lyric
    /// time the engine stood at, or the wall stamp under Puppeteer). A key's down frame is written
    /// before any character its press typed. The stream stays in time order, which the .osr decoder
    /// needs (it drops a frame stamped earlier than the one before it): a key frame stamped later
    /// than a press still waiting for its text commit, or at the same time but after it, is held
    /// back until that press is written (see <see cref="ReplayKeyFrames"/>).</para>
    ///
    /// <para>They never reach the engine (<c>ReplayEngineFeed.Apply</c> returns on them before
    /// ticking anything, as an older client does for a sentinel it does not know), so a replay
    /// re-derives exactly as it would without them, and they need no era bit.</para>
    ///
    /// <para>Of the engine's inputs, only EFFECTIVE ones are recorded (calls where the engine mutated
    /// state), which is what makes playback deterministic: replaying performs, per frame,
    /// <c>Update(Time)</c> then the keystroke, the same call sequence live play makes.</para>
    /// <para><b>Second word, bit 8 (value 256): <see cref="JapaneseInputEra3"/>.</b> Japanese
    /// Polyglot Space to Skip abandons the rest of the authored word rather than one character,
    /// and the romaji input plan reads a single-word line original per timed unit and records the
    /// word windows that skip uses, and an authored original-script space between Japanese words is
    /// joined away rather than typed. Older replays retain the single-character skip, the plan and
    /// the space cells they were played on. The space join changes the CELL LIST, so that half of
    /// the bit is not applied by <c>ReplayEngineFeed.Apply</c>: the player reads it before the
    /// playable beatmap is built (<c>TypeBeatModPolyglot.ApplyToStoredReplay</c>), and
    /// <c>TypeBeatReplayScorer</c> rebuilds a playable built for the other era.</para>
    ///
    /// <para><b>Second word, bit 9 (value 512): <see cref="KeyTimeJudgement"/>.</b> A Latin or
    /// Japanese-romaji press's frame carries the time its KEY went down, also when the OS committed its text
    /// frames later or committed none (the spacebar's fallback). Like bit 9 of the first word it
    /// describes the frames rather than a rule: playback feeds every frame at its own time either
    /// way, so a replay without it re-derives at the pairing-time stamps it was recorded with, and
    /// one with it at the key times the live engine judged at.</para>
    ///
    /// <para><b>Second word, bit 7 (value 128): <see cref="JapaneseInputEra2"/>.</b> Japanese
    /// Space to Skip advances by one unfinished character; completed readings remain protected.
    /// WPM counts accepted input keys instead of the characters produced by conversion. Older
    /// replays retain their denied-space behavior and character-based WPM.</para>
    ///
    /// <para><b>Second word, bit 6 (value 64): <see cref="JapaneseWordTiming"/>.</b> Japanese
    /// Polyglot ignores subdivisions inside each mapper-authored word and converts dictionary
    /// compounds within those word windows. Older replays retain their subdivision timing.</para>
    ///
    /// <para><b>Second word, bit 5 (value 32): <see cref="JapaneseRomajiInput"/>.</b>
    /// Japanese Polyglot presses contain raw romaji, including accepted partial prefixes and
    /// backspaces. The engine converts completed readings to the unchanged original-script cells.
    /// With this bit absent, frames are committed characters as before this input processor.</para>
    ///
    /// <para><b>Second word, bit 14 (value 16384): <see cref="StacksDisplacedClaims"/>.</b> A break
    /// that displaces an older break's claim keeps it below its own instead of folding it in, so a
    /// correction refunds only the run its own break broke and a claim whose line sealed is dropped
    /// (backlog 422, see <c>TypingEngine.StacksDisplacedClaims</c>). Absent on existing replays,
    /// which re-derive with the first word's bit 12 fold.</para>
    ///
    /// <para><b>Second word, bit 15 (value 32768): <see cref="HoldLeadIn"/>.</b> A held letter is due
    /// at its hold's start, and the letters leading into it from the start of its syllable segment are
    /// re-spread to meet it (backlog 494, see <c>TypingEngine.HoldLeadIn</c>). Absent on existing
    /// replays, which re-derive on the even-spread targets their holds were played against.</para>
    ///
    /// <para><b>Second word, bit 16 (value 65536): <see cref="JapaneseAuthoredReadings"/>.</b> A Japanese
    /// Polyglot word's reading spells the mapper's romaji wherever the line's dictionary parts, the word
    /// read on its own or the romaji itself can (see <c>TypingEngine.JapaneseAuthoredReadings</c>). Absent
    /// on existing replays, which re-derive on the readings they were played on. It is the LAST bit this
    /// word can carry (a fully set word is 131071), so the next era moved to the third carrier.</para>
    ///
    /// <para><b>The THIRD carrier: <see cref="CONFIG_THIRD"/>.</b> A third header frame straight after the
    /// second, on the second's terms: MouseX = 2, MouseY = a THIRD flags word with bits numbered from 0 again,
    /// the CONFIG frame's own time. Bit 0 (value 1) is <see cref="InputEra3"/>, one bit for the set of rules
    /// <see cref="Gameplay.TypingEngine.InputEra3"/> lists. Absent on existing replays, which re-derive on the
    /// rules they were played on; an older client ignores the frame. Bit 1 (value 2) is <see cref="PolyglotKeys"/>.</para>
    ///
    /// <para><b>The <see cref="JAPANESE_ALIGNMENT"/> frame's value, from 1: <see cref="JapaneseWholeSyllables"/>.</b>
    /// The reading of a Japanese word is divided over its characters between syllables only (今日 is きょ and う). Frames
    /// written before carry 0 there, and re-derive on the division they were played on (き and ょう).</para>
    /// </summary>
    public class TypeBeatReplayFrame : ReplayFrame, IConvertibleReplayFrame, IDanmuReplayFrame
    {
        /// <summary>Sentinel character for a backspace erase (ASCII BS).</summary>
        public const char BACKSPACE = '\b';

        /// <summary>
        /// Sentinel character for a LINE SKIP (ASCII LF), backlog 241: the player gave up the rest of
        /// the line and parked the caret past its end. Played back through
        /// <c>TypingEngine.ProcessEnter</c>, which takes the frame's own time (the skip's landing
        /// place depends on it, through the rush bound), unlike <see cref="BACKSPACE"/>.
        /// </summary>
        public const char ENTER = '\n';

        /// <summary>Sentinel character for the settings header frame (ASCII NUL).</summary>
        public const char CONFIG = '\0';

        /// <summary>
        /// Sentinel character for the EXTENDED settings header frame (ASCII SOH), backlog 347: the
        /// second flags word, written straight after the <see cref="CONFIG"/> frame because the
        /// first word's carrier is full (see the class summary). An older client ignores it.
        /// </summary>
        public const char CONFIG_EXTENDED = '';

        /// <summary>
        /// Japanese Polyglot uses the complete caption and character-aligned cuts. The first two flags
        /// words are full, so this cell-list change has its own non-input header. Legacy mapping:
        /// MouseX = 7, MouseY = <see cref="JapaneseAlignmentEra"/>.
        /// </summary>
        public const char JAPANESE_ALIGNMENT = '\u0007';

        /// <summary>
        /// Sentinel character for the THIRD settings header frame (ASCII STX): the third flags word, written straight
        /// after the <see cref="CONFIG_EXTENDED"/> frame because that word is full too (see the class summary). An older
        /// client ignores it.
        /// </summary>
        public const char CONFIG_THIRD = '\u0002';

        /// <summary>Sentinel character for a hold release (ASCII ETX), played back through <c>TypingEngine.ProcessRelease</c>.</summary>
        public const char RELEASE = '\u0003';

        /// <summary>
        /// Sentinel character for a spectator stream's TICK (ASCII EOT): a frame with no input, sent
        /// to watchers alone while the player is not typing, to say how far the play has got. A
        /// watcher's clock only runs up to the newest frame it holds, and type!beat records a frame
        /// only for a keystroke, so without ticks every pause in the typing (an unskipped instrumental
        /// gap, a line left untyped, the outro) would stall the watcher's song until the next key, and
        /// a stalled stream could not be told from an idle player. Never written into a stored replay
        /// (<see cref="TypeBeatReplayRecorder"/> streams it past the replay), and changes nothing when
        /// played (<c>ReplayEngineFeed.Apply</c>). Legacy mapping: MouseX = 4, MouseY = 0.
        /// </summary>
        public const char STREAM_TICK = '\u0004';

        /// <summary>
        /// Sentinel character for a KEY going down (ASCII ENQ), with the key's run-local number in
        /// <see cref="KeyNumber"/>. Never fed to the engine. Legacy mapping: MouseX = 5, MouseY = the
        /// key number.
        /// </summary>
        public const char KEY_DOWN = '\u0005';

        /// <summary>
        /// Sentinel character for a KEY coming back up (ASCII ACK), with the same
        /// <see cref="KeyNumber"/> its down frame carried. Never fed to the engine. Legacy mapping:
        /// MouseX = 6, MouseY = the key number.
        /// </summary>
        public const char KEY_UP = '\u0006';

        /// <summary>
        /// The danmu box opened (ASCII VT). Never fed to the engine. Legacy mapping: MouseX = 0x0B, MouseY = 0. The danmu's
        /// time is not carried: past 131072 ms the legacy decoder would refuse the whole replay, and playback goes by the
        /// frames' own times. Every danmu frame's MouseY is within 0 to 65535.
        /// </summary>
        public const char DANMU_OPEN = (char)DanmuFrameKind.Open;

        /// <summary>One UTF-16 code unit added at the end of the danmu box's text (ASCII FF). MouseY = the code unit.</summary>
        public const char DANMU_CHAR = (char)DanmuFrameKind.Char;

        /// <summary>The danmu box's text cut from its end (ASCII SO). MouseY = the text's new length.</summary>
        public const char DANMU_CUT = (char)DanmuFrameKind.Cut;

        /// <summary>The danmu was sent (ASCII SI). MouseY = 0.</summary>
        public const char DANMU_SEND = (char)DanmuFrameKind.Send;

        /// <summary>The danmu box was closed without sending (ASCII DLE). MouseY = 0.</summary>
        public const char DANMU_CANCEL = (char)DanmuFrameKind.Cancel;

        /// <summary>A danmu frame's value (see <see cref="DanmuFrameKind"/>). Zero on every other kind of frame.</summary>
        public int DanmuValue;

        /// <summary>Whether this frame records the danmu box, which the engine never sees.</summary>
        public bool IsDanmu => DanmuFrameKinds.IsDanmu(Character);

        DanmuFrameKind? IDanmuReplayFrame.DanmuKind => IsDanmu ? (DanmuFrameKind)Character : null;

        int IDanmuReplayFrame.DanmuValue => DanmuValue;

        double IDanmuReplayFrame.Time => Time;

        /// <summary>A danmu box frame of <paramref name="kind"/> with <paramref name="value"/>.</summary>
        public static TypeBeatReplayFrame CreateDanmuFrame(double time, DanmuFrameKind kind, int value) => new TypeBeatReplayFrame(time, (char)kind)
        {
            DanmuValue = value,
        };

        /// <summary>
        /// The run-local number of the key a <see cref="KEY_DOWN"/> or <see cref="KEY_UP"/> frame is
        /// about: 1, 2, 3 and on in the order each physical key was first pressed in the run, kept by
        /// that key for the whole run, and 0 for a key the framework reports as unknown. Zero on every
        /// other kind of frame.
        /// </summary>
        public int KeyNumber;

        /// <summary>
        /// The character fed to the engine (layout-remapped, Shift-cased), or a sentinel
        /// (<see cref="BACKSPACE"/>/<see cref="ENTER"/>/<see cref="CONFIG"/>/<see cref="CONFIG_EXTENDED"/>/<see cref="CONFIG_THIRD"/>). Never a sentinel value for real typing:
        /// the typeable surface is a-z/A-Z/0-9/space, widened under the Literate mod by the
        /// supported punctuation marks, all of them printable ASCII. Under the Polyglot mod (backlog
        /// 331) it is any character of the original script, which the legacy frame's MouseX float holds
        /// exactly across the whole BMP (every value up to 0xFFFF, far below the decoder's coordinate
        /// limit); a character outside the BMP is never fed, so no frame carries half a surrogate pair.
        /// A Polyglot run is identified by the mod in its score, and carries no CONFIG bit.
        /// </summary>
        public char Character;

        /// <summary>
        /// The engine's allow-wrong-input setting at record time. Only meaningful on
        /// <see cref="CONFIG"/> frames; playback applies it to the engine so a replay judges
        /// identically regardless of the watching machine's local setting.
        /// </summary>
        public bool AllowWrongInput;

        /// <summary>
        /// The engine's space-to-skip-a-word setting at record time (see
        /// <see cref="Gameplay.TypingEngine.SpaceSkipsWord"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames. Judgement-relevant, hence recorded: the same recorded space
        /// keystroke abandons a word with it on and is rejected with it off, so a replay watched on a
        /// machine with the opposite setting would otherwise diverge from the run it stores.
        /// </summary>
        public bool SpaceSkipsWord;

        /// <summary>
        /// The engine's syllable-span judgement setting at record time (see
        /// <see cref="Gameplay.TypingEngine.SyllableTiming"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 179: the live client records
        /// it true, and every replay stored before it existed carries the bit clear and so
        /// re-derives under the classic point-target rule it was actually judged on. Judgement
        /// relevant in the strongest sense, since it decides the delta of every press on a grouped
        /// cell.
        /// </summary>
        public bool SyllableTiming;

        /// <summary>
        /// The engine's wrong-letter-on-a-word-gap setting at record time (see
        /// <see cref="Gameplay.TypingEngine.WrongInputOnWordGaps"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 181: the live client records
        /// it true, and every replay stored before it existed carries the bit clear, so a wrong key
        /// its player pressed on a word gap is REJECTED on re-derivation exactly as it was when the
        /// run was played. Judgement relevant in the strongest sense: the two arms disagree about
        /// whether the caret moved at all, so a single such frame decoded under the wrong one
        /// desynchronises every keystroke after it.
        /// </summary>
        public bool WrongInputOnWordGaps;

        /// <summary>
        /// The engine's monkeytype space-discipline setting at record time (see
        /// <see cref="Gameplay.TypingEngine.StrictSpaces"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 184: the live client records
        /// it true, and every replay stored before it existed carries the bit clear, so a gap typo
        /// its player made still carries the caret forward and a mid-word space its player pressed is
        /// still rejected, exactly as they were when the run was played. Judgement relevant in the
        /// strongest sense, on both halves: each of them decides where the caret ends up after an
        /// already-recorded keystroke, so one frame decoded under the wrong arm desynchronises every
        /// keystroke after it.
        /// </summary>
        public bool StrictSpaces;

        /// <summary>
        /// The engine's flexible-lines setting at record time (see
        /// <see cref="Gameplay.TypingEngine.FlexibleLineSnap"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 208, which made the unpinned
        /// caret the DEFAULT and added the one behaviour the old "FT" mod never had: a caret sitting
        /// past the end of its line is snapped onto the next line when that line starts. The live
        /// client records it set for every stack but the pinning mod's, and every replay stored
        /// before it existed carries the bit clear, which is exactly right for both kinds of older
        /// run: a plain one re-derives PINNED (the caret it was played with), and an "FT" one
        /// re-derives unpinned but WITHOUT the snap, because the mod is on its score and
        /// <see cref="Gameplay.TypingEngine.FlexibleCaretFromMod"/> carries that half.
        ///
        /// <para>Judgement relevant in the strongest sense: each arm decides which line the caret is
        /// on at a given time, so one frame decoded under the wrong one lands every keystroke after
        /// it on different cells.</para>
        /// </summary>
        public bool FlexibleLines;

        /// <summary>
        /// The engine's stretch-timing setting at record time (see
        /// <see cref="Gameplay.TypingEngine.CharTimedStretch"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 209: the live client records
        /// it true, and every replay stored before it existed carries the bit clear, so a freestyle
        /// section or an identical-character run its player mashed ahead of the vocal still grades a
        /// delta of zero across the whole syllable span, exactly as it did when the run was played.
        /// Judgement relevant in the strongest sense, since it decides the delta of every press on
        /// such a cell.
        /// </summary>
        public bool CharTimedStretch;

        /// <summary>
        /// The engine's rush-bound setting at record time (see
        /// <see cref="Gameplay.TypingEngine.BoundedRush"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 218, which made rushing onto
        /// the next line symmetric with dragging behind on the current one: entry opens 1500 ms
        /// before that line's cue, the same 1500 ms drag borrows past a line's end. The live client
        /// records it true for every stack (inert under the pinning mod, which has no roll at all),
        /// and every replay stored before it existed carries the bit clear, so a run whose player
        /// typed a line out seconds before its vocals re-derives with the UNBOUNDED roll it was
        /// actually played with.
        ///
        /// <para>Judgement relevant in the strongest sense, exactly like <see cref="FlexibleLines"/>:
        /// it decides which line the caret is on at a given time, so one frame decoded under the
        /// wrong arm lands every keystroke after it on different cells (under the bound those
        /// keystrokes are refused outright, which moves nothing at all).</para>
        /// </summary>
        public bool BoundedRush;

        /// <summary>
        /// The engine's first-char-timing setting at record time (see
        /// <see cref="Gameplay.TypingEngine.FirstCharTiming"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 247: the live client records
        /// it true, and every replay stored before it existed carries the bit clear, so a syllable
        /// whose first character its player pressed late in the sung span still grades that press a
        /// delta of zero, exactly as it did when the run was played. Judgement relevant in the
        /// strongest sense, since it decides the delta of every press that opens a syllable.
        /// </summary>
        public bool FirstCharTiming;

        /// <summary>
        /// Whether every frame in this run is stamped on the WALL clock rather than the lyric clock.
        /// Only meaningful on <see cref="CONFIG"/> frames, and the ERA carrier for backlog 256: the
        /// live client records it set only for a Puppeteer run, and every other replay, before and
        /// after, carries the bit clear, which means what it has always meant, that a frame's time
        /// IS the lyric time the engine was fed at.
        ///
        /// <para>Unlike every other bit here this is not an engine flag, and
        /// <c>ReplayEngineFeed.Apply</c> never applies it: it describes the AXIS the frames are on,
        /// which has to be resolved before a single frame reaches an engine. Its one consumer is
        /// <c>PuppeteerReplayTransform</c>, which both the headless scorer and the watch path run up
        /// front; downstream of it every frame is an ordinary track-time frame again, and the
        /// derived stream carries this bit CLEAR, so the transform is idempotent.</para>
        ///
        /// <para>Judgement relevant in the strongest sense, and in a way no earlier bit is: it does
        /// not select a rule the engine judges under, it decides what the numbers on the frames MEAN.
        /// Read on the wrong axis, a Puppeteer run's keystrokes are fed at wall times that have no
        /// relation to the song, so every judgement, every seal and the caret itself land somewhere
        /// else.</para>
        /// </summary>
        public bool WallClockFrames;

        /// <summary>
        /// The engine's back-dated-seal-break setting at record time (see
        /// <see cref="Gameplay.TypingEngine.BackDatedSealBreak"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 259: the live client records
        /// it true for every stack, and every replay stored before it existed carries the bit clear,
        /// so a line sealing on cells its player never typed still wipes the whole run they were
        /// holding, which is the <c>max_combo</c> and the <c>total_score</c> that run was submitted
        /// with.
        ///
        /// <para>Judgement relevant, though not in the caret-moving sense bits 4, 5 and 7 are: it
        /// changes no delta, no tier, no cell state and no keystroke's landing place. What it moves
        /// is the COMBO a seal leaves behind, and therefore the combo every judgement after that seal
        /// is weighted by, so a stored row re-derived under the wrong arm comes back with a different
        /// <c>total_score</c> and, wherever the surviving run outgrows the old maximum, a different
        /// <c>max_combo</c>.</para>
        /// </summary>
        public bool BackDatedSealBreak;

        /// <summary>
        /// The engine's lossless-skip-reclaim setting at record time (see
        /// <see cref="Gameplay.TypingEngine.LosslessSkipReclaim"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 260: the live client records
        /// it true for every stack, and every replay stored before it existed carries the bit clear,
        /// so a word its player gave up by accident and then typed out in full still costs that run
        /// the one combo increment the word gap earned, which is the <c>max_combo</c> and the
        /// <c>total_score</c> the run was submitted with.
        ///
        /// <para>Judgement relevant in exactly the narrow sense bit 10 is, and no wider: it changes
        /// no delta, no tier, no cell state and no keystroke's landing place. What it moves is the
        /// COMBO a skip leaves recoverable, so a stored row re-derived under the wrong arm comes back
        /// with a different <c>total_score</c> and, wherever the recovered run outgrows the old
        /// maximum, a different <c>max_combo</c>.</para>
        /// </summary>
        public bool LosslessSkipReclaim;

        /// <summary>
        /// The engine's displaced-claim-fold setting at record time (see
        /// <see cref="Gameplay.TypingEngine.FoldsDisplacedClaim"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 262: the live client records
        /// it true for every stack, and every replay stored before it existed carries the bit clear,
        /// so a second accident, fully corrected like the first, still throws away the whole run the
        /// first one was holding, which is the <c>max_combo</c> and the <c>total_score</c> the run
        /// was submitted with.
        ///
        /// <para>Judgement relevant in exactly the narrow sense bits 10 and 11 are, and no wider: it
        /// changes no delta, no tier, no cell state and no keystroke's landing place. What it moves is
        /// the COMBO a displaced claim leaves recoverable, so a stored row re-derived under the wrong
        /// arm comes back with a different <c>total_score</c> and, wherever the recovered run outgrows
        /// the old maximum, a different <c>max_combo</c>.</para>
        /// </summary>
        public bool FoldsDisplacedClaim;

        /// <summary>
        /// The engine's Hard Rock window era at record time (see
        /// <see cref="Gameplay.TypingEngine.UnhalvedHardRockWindows"/>). Only meaningful on
        /// <see cref="CONFIG"/> frames, and the ERA carrier for backlog 264: the live client records
        /// it true for every stack, and every replay stored before it existed carries the bit clear,
        /// so a Hard Rock run its player made against HALVED judgement windows (backlog 150) is still
        /// re-derived against them, which is the accuracy, the <c>total_score</c> and the rank that
        /// run was submitted with.
        ///
        /// <para>Inert without Hard Rock on the score, the way bits 6 and 8 are inert under it: the
        /// mod fact travels on the score rather than in the frames, so
        /// <c>ReplayEngineFeed.Apply</c> pairs this bit with
        /// <see cref="Gameplay.TypingEngine.HardRockFromMod"/>, the same two-source shape bit 5 has.
        /// It is recorded SET for every live stack regardless, the uniform convention every era bit
        /// since bit 3 follows, so no reader has to work out which stacks stamped it.</para>
        ///
        /// <para>Judgement relevant in the window sense, which no bit since bit 8 has been: it moves
        /// no caret, no cell state and no keystroke's landing place, but it decides the TIER every
        /// press in the run is classified as, so a stored row re-derived under the wrong arm comes
        /// back with a different accuracy, a different <c>total_score</c> and possibly a different
        /// rank.</para>
        /// </summary>
        public bool UnhalvedHardRockWindows;

        /// <summary>
        /// The engine's manual-newlines setting at record time (see
        /// <see cref="Gameplay.TypingEngine.ManualNewlines"/>). Only meaningful on <see cref="CONFIG"/>
        /// frames, and the ERA carrier for the setting: with it set, a finished line is handed on by
        /// the player's own space or Enter rather than by the two time-driven arms, so this bit
        /// decides WHICH LINE the caret is on at a given time exactly as <see cref="FlexibleLines"/>
        /// and <see cref="BoundedRush"/> do, and a run decoded under the wrong arm lands every
        /// keystroke after a finished line on different cells. Clear - every replay stored before the
        /// setting existed, and every run played with it off - means the automatic hand-over those
        /// runs were played with.
        /// </summary>
        public bool ManualNewlines;

        /// <summary>
        /// Whether a finished line may ALSO be handed over by TYPING the next line's first slot
        /// (see <see cref="Gameplay.TypingEngine.NewlineOnTypedLetter"/>): any letter, provided that
        /// line's entry window is already open, and the letter is then judged on the slot it landed
        /// on - right or wrong.
        ///
        /// <para>The second half of the manual-newline era, and its own bit because it changes which
        /// keystrokes are ACCEPTED rather than only which line the caret is on: with it clear a letter
        /// at a finished caret is inert, with it set that same press moves the caret and types. A run
        /// decoded under the wrong arm therefore refuses or accepts a whole keystroke, and every press
        /// after it lands on different cells.</para>
        /// </summary>
        public bool NewlineOnTypedLetter;

        /// <summary>
        /// Whether the map's first line took its head start (see
        /// <see cref="Gameplay.TypingEngine.FirstLineLeadIn"/>): a press up to
        /// <see cref="Gameplay.TypingEngine.FIRST_LINE_LEAD_MS"/> before the first vocal opened the
        /// line. Only meaningful on <see cref="CONFIG"/> frames, and the ERA carrier for the head
        /// start: the live client records it true for every stack, and every replay stored before it
        /// carries the bit clear, so those runs re-derive under the gate they were played on (a press
        /// before the first line's own activation refused).
        ///
        /// <para>Its own bit because it decides whether a keystroke is ACCEPTED: a frame stored a
        /// rounding fraction before a fractional activation is refused by the old gate and opens the
        /// line under the new one, and every press after it then lands on different cells.</para>
        /// </summary>
        public bool FirstLineLeadIn;

        /// <summary>
        /// Whether an over-cap press cost its JUDGEMENT rather than the combo (see
        /// <see cref="Gameplay.TypingEngine.RushCapCostsAccuracy"/>): awarded Meh, combo credited,
        /// cap six. Only meaningful on <see cref="CONFIG_EXTENDED"/> frames, where it is bit 0 of the
        /// SECOND flags word, and the ERA carrier for backlog 347: the live client records it true for
        /// every stack, and every replay stored before it has no extended frame at all, which reads as
        /// false, so those runs re-derive with the combo break at five they were played with.
        ///
        /// <para>Judgement relevant in the combo-and-tier sense: it moves no keystroke's landing
        /// place, but it decides the tier of every over-cap press, whether that press breaks the
        /// run, and (through the cap size) which presses are over the cap at all, so a stored row
        /// re-derived under the wrong arm comes back with different statistics, a different
        /// <c>max_combo</c> and a different <c>total_score</c>.</para>
        /// </summary>
        public bool RushCapCostsAccuracy;

        /// <summary>
        /// Whether the run was played in the SECOND INPUT ERA (see
        /// <see cref="Gameplay.TypingEngine.InputEra2"/> and the class remarks for the exact rules it
        /// switches): no rush cap, backspace undoing a word skip, Space to Skip only under wrong input,
        /// and the refined retype anchor. Only meaningful on <see cref="CONFIG_EXTENDED"/> frames, where
        /// it is bit 1 of the SECOND flags word. The live client records it true for every stack; a
        /// replay stored before it reads false and re-derives under the rules it was played with.
        /// </summary>
        public bool InputEra2;

        /// <summary>
        /// Whether the run was played with AUTHORED SYLLABLES ONLY (see
        /// <see cref="Gameplay.TypingEngine.AuthoredSyllablesOnly"/>, backlog 363): a word the mapper
        /// did not subdivide was one syllable group over its unit, not the automatic syllabifier's
        /// natural groups. Only meaningful on <see cref="CONFIG_EXTENDED"/> frames, where it is bit 2
        /// (value 4) of the SECOND flags word. The live client records it true for every stack; a
        /// replay stored before it reads false and re-derives under the natural groups it was played
        /// against.
        /// </summary>
        public bool AuthoredSyllablesOnly;

        /// <summary>
        /// Character targets use the editor's effective subdivision cuts, including derived cuts.
        /// Bit 3 of the extended flags word; absent on existing replays, which retain their targets.
        /// </summary>
        public bool AlignSubdivisionTargets;

        /// <summary>Bit 5 of the extended word: Japanese Polyglot frames carry raw romaji.</summary>
        public bool JapaneseRomajiInput;

        /// <summary>Bit 6 of the extended word: Japanese words ignore romanised subdivisions.</summary>
        public bool JapaneseWordTiming;

        /// <summary>Bit 7: Japanese Space skips one unfinished character and WPM counts actual inputs.</summary>
        public bool JapaneseInputEra2;

        /// <summary>Bit 8: Japanese Space skips the remainder of the authored word, on the word-aware input plan.</summary>
        public bool JapaneseInputEra3;

        /// <summary>
        /// Bit 9 of the extended word: typed characters are stamped at their key's time, not at the
        /// pairing of key and text commit (see <see cref="Gameplay.TypingEngine.KeyTimeJudgement"/>).
        /// Absent on existing replays, whose frames carry the pairing time.
        /// </summary>
        public bool KeyTimeJudgement;

        /// <summary>Extended bit 10: JapaneseCharacterTiming input/scoring era.</summary>
        public bool JapaneseCharacterTiming;

        /// <summary>Extended bit 11: JapaneseInputScoring input/scoring era.</summary>
        public bool JapaneseInputScoring;

        /// <summary>Extended bit 12: JapaneseKanaInput input/scoring era.</summary>
        public bool JapaneseKanaInput;

        /// <summary>Extended bit 13: BestRetypeJudgement input/scoring era.</summary>
        public bool BestRetypeJudgement;

        /// <summary>
        /// Extended bit 14 (value 16384): displaced combo claims were stacked rather than folded, so a
        /// correction refunded only its own break's run (see
        /// <see cref="Gameplay.TypingEngine.StacksDisplacedClaims"/>). Absent on existing replays.
        /// </summary>
        public bool StacksDisplacedClaims;

        /// <summary>
        /// Extended bit 15 (value 32768): a held letter was due at its hold's start (see
        /// <see cref="Gameplay.TypingEngine.HoldLeadIn"/>). Absent on existing replays.
        /// </summary>
        public bool HoldLeadIn;

        /// <summary>
        /// Extended bit 16 (value 65536): a Japanese word's reading spelled the mapper's romaji (see
        /// <see cref="Gameplay.TypingEngine.JapaneseAuthoredReadings"/>). Absent on existing replays.
        /// </summary>
        public bool JapaneseAuthoredReadings;

        /// <summary>
        /// Third word, bit 0 (value 1): the third input era, one bit for its set of rules (see
        /// <see cref="Gameplay.TypingEngine.InputEra3"/>). Absent on existing replays.
        /// </summary>
        public bool InputEra3;

        /// <summary>
        /// The presses are plain keys, read through the language's own method (see <see cref="Gameplay.TypingEngine.PolyglotKeys"/>). Bit 1
        /// (value 2) of the THIRD flags word; absent on existing replays, whose presses are the characters the OS committed.
        /// </summary>
        public bool PolyglotKeys;

        /// <summary>A <see cref="JAPANESE_ALIGNMENT"/> frame's value: 1 since <see cref="JapaneseWholeSyllables"/>, 0 before.</summary>
        public int JapaneseAlignmentEra;

        /// <summary>
        /// No reading of the run was cut inside a syllable (see <see cref="Gameplay.JapaneseCharacterReadings.Split"/>).
        /// </summary>
        public bool JapaneseWholeSyllables => Character == JAPANESE_ALIGNMENT && JapaneseAlignmentEra >= 1;



        /// <summary>
        /// The final line sealed as soon as it was fully typed correctly (see
        /// <see cref="Gameplay.TypingEngine.EarlyFinish"/>). Bit 4 (value 16) of the extended flags
        /// word; absent on existing replays, which seal the final line at its end.
        /// </summary>
        public bool EarlyFinish;

        /// <summary>
        /// The ANCHOR carried by a bit-9 CONFIG frame: the track position the tape was started at,
        /// which is also the origin of the wall axis every other frame in the run is stamped on. It
        /// is simply this frame's own <see cref="ReplayFrame.Time"/>, named here because that is a
        /// second meaning for one field and the transform reads it through this name.
        /// </summary>
        public double AnchorMs => Time;

        public bool IsBackspace => Character == BACKSPACE;

        public bool IsEnter => Character == ENTER;

        public bool IsConfig => Character == CONFIG;

        public bool IsConfigExtended => Character == CONFIG_EXTENDED;

        public bool IsConfigThird => Character == CONFIG_THIRD;

        public bool IsRelease => Character == RELEASE;

        public bool IsStreamTick => Character == STREAM_TICK;

        public bool IsKeyDown => Character == KEY_DOWN;

        public bool IsKeyUp => Character == KEY_UP;

        /// <summary>Whether this is a <see cref="KEY_DOWN"/> or <see cref="KEY_UP"/> frame, which the engine never sees.</summary>
        public bool IsKeyEvent => IsKeyDown || IsKeyUp;

        /// <summary>
        /// Whether <paramref name="frame"/> is the first frame a run opens with, its
        /// <see cref="CONFIG"/> header, read straight off the legacy encoding (<see cref="FromLegacy"/>
        /// puts the character in MouseX).
        /// </summary>
        public static bool OpensSession(LegacyReplayFrame frame) => frame.MouseX is float character && character == CONFIG;

        public TypeBeatReplayFrame()
        {
        }

        public TypeBeatReplayFrame(double time, char character)
            : base(time)
        {
            Character = character;
        }

        /// <summary>
        /// The header frame for a run. <paramref name="spaceSkipsWord"/>,
        /// <paramref name="syllableTiming"/>, <paramref name="wrongInputOnWordGaps"/>,
        /// <paramref name="strictSpaces"/>, <paramref name="charTimedStretch"/>,
        /// <paramref name="flexibleLines"/>, <paramref name="boundedRush"/> and
        /// <paramref name="firstCharTiming"/> are optional so the
        /// older call sites keep meaning what they always did (bit clear = no word skipping, classic
        /// point-target judgement, a wrong key on a word gap rejected, a gap typo carrying the caret
        /// forward, a mid-word space rejected, a mashed stretch paid across its whole syllable span,
        /// a caret pinned to the playhead, an unbounded rush onto the next line, a syllable's
        /// first character paid anywhere in its span and a Hard Rock run judged against halved
        /// windows), which is also
        /// exactly how a replay recorded before each setting existed decodes.
        ///
        /// <para>The PARAMETER order is append-only and therefore does NOT track bit order:
        /// <paramref name="charTimedStretch"/> (bit 6) shipped first and holds slot 7, so
        /// <paramref name="flexibleLines"/> (bit 5) is appended after it rather than renumbering a
        /// positional argument out from under a call site that already passes it,
        /// <paramref name="boundedRush"/> (bit 7) is appended after both,
        /// <paramref name="firstCharTiming"/> (bit 8) after that,
        /// <paramref name="wallClockFrames"/> (bit 9) after that again, and
        /// <paramref name="backDatedSealBreak"/> (bit 10) after that,
        /// <paramref name="losslessSkipReclaim"/> (bit 11) after that again,
        /// <paramref name="foldsDisplacedClaim"/> (bit 12) after that, and
        /// <paramref name="unhalvedHardRockWindows"/> (bit 13) after that, and
        /// <paramref name="manualNewlines"/> (bit 14) after that,
        /// <paramref name="newlineOnTypedLetter"/> (bit 15) after that, and
        /// <paramref name="firstLineLeadIn"/> (bit 16) last. Pass the newer ones by name.</para>
        ///
        /// <para>Every parameter is one entry of <see cref="ReplayEraBits"/> (the same name, camel
        /// cased), which <c>ReplayEraBitsTest</c> checks in both directions.</para>
        /// </summary>
        public static TypeBeatReplayFrame CreateConfigFrame(double time, bool allowWrongInput, bool spaceSkipsWord = false, bool syllableTiming = false, bool wrongInputOnWordGaps = false, bool strictSpaces = false, bool charTimedStretch = false, bool flexibleLines = false, bool boundedRush = false, bool firstCharTiming = false, bool wallClockFrames = false, bool backDatedSealBreak = false, bool losslessSkipReclaim = false, bool foldsDisplacedClaim = false, bool unhalvedHardRockWindows = false, bool manualNewlines = false, bool newlineOnTypedLetter = false, bool firstLineLeadIn = false) => new TypeBeatReplayFrame(time, CONFIG)
        {
            AllowWrongInput = allowWrongInput,
            SpaceSkipsWord = spaceSkipsWord,
            SyllableTiming = syllableTiming,
            WrongInputOnWordGaps = wrongInputOnWordGaps,
            StrictSpaces = strictSpaces,
            FlexibleLines = flexibleLines,
            CharTimedStretch = charTimedStretch,
            BoundedRush = boundedRush,
            FirstCharTiming = firstCharTiming,
            WallClockFrames = wallClockFrames,
            BackDatedSealBreak = backDatedSealBreak,
            LosslessSkipReclaim = losslessSkipReclaim,
            FoldsDisplacedClaim = foldsDisplacedClaim,
            UnhalvedHardRockWindows = unhalvedHardRockWindows,
            ManualNewlines = manualNewlines,
            NewlineOnTypedLetter = newlineOnTypedLetter,
            FirstLineLeadIn = firstLineLeadIn,
        };

        /// <summary>
        /// The EXTENDED header frame for a run (backlog 347): the second flags word, emitted at the
        /// same <paramref name="time"/> as, and immediately after, the <see cref="CONFIG"/> frame.
        /// Parameters are append-only and named, as <see cref="CreateConfigFrame"/>'s are; each one
        /// defaults to clear, which is what a replay with no extended frame decodes to.
        /// </summary>
        public static TypeBeatReplayFrame CreateExtendedConfigFrame(double time, bool rushCapCostsAccuracy = false, bool inputEra2 = false, bool authoredSyllablesOnly = false, bool alignSubdivisionTargets = false, bool earlyFinish = false, bool japaneseRomajiInput = false, bool japaneseWordTiming = false, bool japaneseInputEra2 = false, bool japaneseInputEra3 = false, bool keyTimeJudgement = false, bool japaneseCharacterTiming = false, bool japaneseInputScoring = false, bool japaneseKanaInput = false, bool bestRetypeJudgement = false, bool stacksDisplacedClaims = false, bool holdLeadIn = false, bool japaneseAuthoredReadings = false) => new TypeBeatReplayFrame(time, CONFIG_EXTENDED)
        {
            EarlyFinish = earlyFinish,
            RushCapCostsAccuracy = rushCapCostsAccuracy,
            InputEra2 = inputEra2,
            AuthoredSyllablesOnly = authoredSyllablesOnly,
            AlignSubdivisionTargets = alignSubdivisionTargets,
            JapaneseRomajiInput = japaneseRomajiInput,
            JapaneseWordTiming = japaneseWordTiming,
            JapaneseInputEra2 = japaneseInputEra2,
            JapaneseInputEra3 = japaneseInputEra3,
            KeyTimeJudgement = keyTimeJudgement,
            JapaneseCharacterTiming = japaneseCharacterTiming,
            JapaneseInputScoring = japaneseInputScoring,
            JapaneseKanaInput = japaneseKanaInput,
            BestRetypeJudgement = bestRetypeJudgement,
            StacksDisplacedClaims = stacksDisplacedClaims,
            HoldLeadIn = holdLeadIn,
            JapaneseAuthoredReadings = japaneseAuthoredReadings,

        };

        /// <summary>
        /// The THIRD header frame for a run: the third flags word, emitted at the same <paramref name="time"/> as, and
        /// immediately after, the extended one, on <see cref="CreateExtendedConfigFrame"/>'s terms.
        /// </summary>
        public static TypeBeatReplayFrame CreateThirdConfigFrame(double time, bool inputEra3 = false, bool polyglotKeys = false) => new TypeBeatReplayFrame(time, CONFIG_THIRD)
        {
            InputEra3 = inputEra3,
            PolyglotKeys = polyglotKeys,
        };

        /// <summary>The <see cref="JAPANESE_ALIGNMENT"/> frame of a new Japanese Polyglot run.</summary>
        public static TypeBeatReplayFrame CreateJapaneseAlignmentFrame(double time) => new TypeBeatReplayFrame(time, JAPANESE_ALIGNMENT)
        {
            JapaneseAlignmentEra = 1,
        };

        /// <summary>
        /// A key frame: <see cref="KEY_DOWN"/> when <paramref name="down"/>, <see cref="KEY_UP"/>
        /// otherwise, for the key numbered <paramref name="keyNumber"/> in this run.
        /// </summary>
        public static TypeBeatReplayFrame CreateKeyFrame(double time, bool down, int keyNumber) => new TypeBeatReplayFrame(time, down ? KEY_DOWN : KEY_UP)
        {
            KeyNumber = keyNumber,
        };

        public void FromLegacy(LegacyReplayFrame currentFrame, IBeatmap beatmap, ReplayFrame? lastFrame = null)
        {
            Character = (char)(int)(currentFrame.MouseX ?? 0);

            int flags = (int)(currentFrame.MouseY ?? 0);

            // A key frame's MouseY is its key number, not a flags word.
            if (IsKeyEvent)
            {
                KeyNumber = flags;
                return;
            }

            if (Character == JAPANESE_ALIGNMENT)
            {
                JapaneseAlignmentEra = flags;
                return;
            }

            // A danmu frame's MouseY is its own value.
            if (IsDanmu)
            {
                DanmuValue = (int)Math.Round(currentFrame.MouseY ?? 0);
                return;
            }

            // The header kinds carry DIFFERENT words in the same slot, so each decodes its own
            // and leaves the others' fields false. Before backlog 347 every frame decoded the first
            // word regardless of kind, which was harmless because only a CONFIG frame carries a
            // non-zero one; a later header's word must not be read as first-word bits. The bit
            // positions are ReplayEraBits' table.
            ReplayEraBits.Decode(this, IsConfigThird ? EraWord.ConfigThird : IsConfigExtended ? EraWord.ConfigExtended : EraWord.Config, flags);
        }

        public LegacyReplayFrame ToLegacy(IBeatmap beatmap) =>
            new LegacyReplayFrame(Time, Character, IsConfig ? ReplayEraBits.Encode(this, EraWord.Config) : IsConfigExtended ? ReplayEraBits.Encode(this, EraWord.ConfigExtended) : IsConfigThird ? ReplayEraBits.Encode(this, EraWord.ConfigThird) : IsKeyEvent ? KeyNumber : Character == JAPANESE_ALIGNMENT ? JapaneseAlignmentEra : IsDanmu ? DanmuValue : 0, ReplayButtonState.None);

        /// <summary>
        /// Never equivalent: every frame is a discrete keystroke. Two identical characters at the
        /// same (rounded) time are two real keypresses and must both survive recording, so the
        /// recorder's frame-collapse optimisation is disabled outright.
        /// </summary>
        public override bool IsEquivalentTo(ReplayFrame other) => false;

        /// <summary>Settings, keys, stream ticks and the danmu box are no input to the play, so nothing changes at their frames.</summary>
        public override bool IsStep => Character is not (CONFIG or CONFIG_EXTENDED or CONFIG_THIRD or JAPANESE_ALIGNMENT or STREAM_TICK or KEY_DOWN or KEY_UP
            or DANMU_OPEN or DANMU_CHAR or DANMU_CUT or DANMU_SEND or DANMU_CANCEL);
    }
}
