#nullable enable
using System;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay
{
    public sealed partial class TypingEngine
    {
        public bool Typewriter { get; internal set; }
        public double? AudioEndTime { get; set; }
        public bool ModFailed { get; private set; }
        public event Action? ModFailure;

        private bool typewriterExpired(double time)
        {
            if (ModFailed || isFinished || lines.Count == 0 || AudioEndTime is not double end || time < end)
                return ModFailed;

            // A hold ending exactly at the audio boundary still earns its tail.
            creditTicksDueBy(end);
            completeHoldsDueBy(end);
            tryCommitJapanesePending();
            tryCommitPendingKeys();
            if (activeLineIndex == lines.Count - 1 && IsLineComplete && !holdOpenOn(activeLineIndex))
                return false;

            failTypewriter(end);
            return true;
        }

        private void failTypewriter(double time)
        {
            // Resolve every outstanding scoring object, even when the room continues after failure.
            ModFailed = true;
            while (nextSealIndex < lines.Count)
                sealLine(nextSealIndex, time);

            raise(ModFailure);
            activateByTime(time);
        }
    }
}
