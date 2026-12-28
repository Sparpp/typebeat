// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Replays;

namespace typebeat.Game.Rulesets.TypeBeat.Mods
{
    /// <summary>
    /// Watch a perfect automated play: <see cref="TypeBeatAutoGenerator"/> presses every typeable
    /// cell's expected character at the instant that cell judges delta 0 under the era this mod
    /// stack will be graded in. Rides the standard lazer autoplay plumbing (song select swaps in a
    /// <c>ReplayPlayer</c> fed by <see cref="CreateReplayData"/>, and the editor's test-play
    /// autoplay toggle picks it up too).
    /// </summary>
    public class TypeBeatModAutoplay : ModAutoplay
    {
        public override ModReplayData CreateReplayData(IBeatmap beatmap, IReadOnlyList<Mod> mods)
            // Literate must be carried through: it decides which cells exist (punctuation becomes
            // typed) and the case each is pressed in, so a perfect play has to be generated against
            // the same flattening the engine will judge against.
            //
            // The judgement ERA must be carried through for the same reason, and the condition is
            // DrawableTypeBeatRuleset.createEngine's, mirrored: every mod stack but Hard Rock is
            // judged on syllable spans, and HR alone reverted to the classic point targets in
            // backlog 180. Get this wrong in either direction and autoplay stops being perfect:
            // pressing point targets against a span engine costs Oks wherever a subtimed word's
            // target falls outside its own syllable (backlog 181), and pressing span edges against
            // the classic HR engine presses past a target the engine is measuring.
            //
            // The SHELTER travels with it, which is the same mirror one level up: under Easy the
            // span is the whole word (TypingEngine.WordShelter), so a generator clamped into a
            // syllable would press an instant the engine no longer calls perfect and autoplay would
            // drop off 100%.
            //
            // Backlog 209's narrowing rides along unconditionally, exactly as createEngine stamps
            // it: a stretch cell is judged on its own character target, so autoplay must press that
            // target rather than the span edge it would otherwise be clamped to.
            //
            // Backlog 247's narrowing rides along the same way: a syllable's first character is
            // judged on distance from the span's start, so autoplay must press that start rather
            // than a target sitting later inside the span. Both are inert under Hard Rock, whose
            // classic engine presses and judges every cell on its point target.
            //
            // Backlog 363's grouping rides along too, and is the one the generator must also CARRY:
            // the live engine plays a word nobody subdivided as one group, the watch path clears
            // that era on attach, so the generator writes the extended header that sets it again.
            //
            // EarlyFinish rides in that same header for the same reason: without it the attach clears
            // the era and autoplay's run waits for the final line's end instead of its last press.
            //
            // So does the hold lead-in (backlog 494): the live engine has a held letter due at its
            // hold's start, so autoplay presses there, and the header keeps the attach from putting
            // the engine back on the even-spread targets. The third input era (a hold that opens its
            // syllable late is judged at the hold) rides in a header of its own, for the same reason.
            => new ModReplayData(new TypeBeatAutoGenerator(beatmap,
                    literate: mods.Any(m => m is TypeBeatModLiterate),
                    syllableTiming: !mods.Any(m => m is TypeBeatModHardRock),
                    charTimedStretch: true,
                    firstCharTiming: true,
                    wordShelter: mods.Any(m => m is TypeBeatModEasy),
                    authoredSyllablesOnly: true,
                    alignSubdivisionTargets: true,
                    earlyFinish: true,
                    holdLeadIn: true,
                    inputEra3: true,
                    typewriter: mods.Any(m => m is TypeBeatModTypewriter)).Generate(),
                new ModCreatedUser { Username = "typebot" });
    }
}
