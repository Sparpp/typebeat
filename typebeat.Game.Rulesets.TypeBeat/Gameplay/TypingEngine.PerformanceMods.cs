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

        // Both input and regular updates can advance the same clock. The health feed
        // owns the high-water mark and only charges the newly elapsed interval.
        internal event Action<double>? TypewriterTimeAdvanced;

        private bool typewriterExpired(double time)
        {
            if (ModFailed || isFinished || lines.Count == 0 || !double.IsFinite(time))
                return ModFailed;

            if (activeLineIndex == lines.Count - 1 && IsLineComplete && !holdOpenOn(activeLineIndex))
                return false;

            raise(TypewriterTimeAdvanced, time);
            return ModFailed;
        }

        internal void FailTypewriterOnEmptyHealth(double time)
        {
            if (Typewriter && !ModFailed && !isFinished)
                failTypewriter(time);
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
