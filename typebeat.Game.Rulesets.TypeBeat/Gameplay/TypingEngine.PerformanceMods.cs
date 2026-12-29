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
            if (!ModFailed && !isFinished && lines.Count > 0 && AudioEndTime is double end && time >= end
                && !(activeLineIndex == lines.Count - 1 && IsLineComplete && !holdOpenOn(activeLineIndex)))
            {
                ModFailed = true;
                raise(ModFailure);
            }

            return ModFailed;
        }
    }
}
