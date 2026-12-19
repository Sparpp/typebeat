// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime;
using System.Threading;
using osu.Framework.Allocation;
using osu.Framework.Logging;
using typebeat.Game.Performance;

namespace typebeat.Desktop.Performance
{
    public class HighPerformanceSessionManager : IHighPerformanceSessionManager
    {
        public bool IsSessionActive => activeSessions > 0;

        private int activeSessions;

        private GCLatencyMode originalGCMode;

        public IDisposable BeginSession()
        {
            enterSession();
            return new InvokeOnDisposal<HighPerformanceSessionManager>(this, static m => m.exitSession());
        }

        private void enterSession()
        {
            if (Interlocked.Increment(ref activeSessions) > 1)
            {
                Logger.Log($"High performance session requested ({activeSessions} running in total)");
                return;
            }

            Logger.Log("Starting high performance session");

            originalGCMode = GCSettings.LatencyMode;

            // SustainedLowLatency, not LowLatency. LowLatency turns background collection off, so any gen-2
            // collection that is asked for runs as a full blocking one, and one is asked for during play:
            // ImageSharp calls GC.AddMemoryPressure for each large image it decodes (the leaderboard avatars
            // that load as a play starts, for one), and once that pressure passes the runtime's budget the
            // runtime induces a gen-2 collection. In LowLatency that stopped every thread while the whole heap
            // was marked, which players felt as a freeze every so often mid-song. SustainedLowLatency still
            // keeps blocking gen-2 collections out and runs an induced one in the background. It is also the
            // framework's own default on desktop, so most sessions now leave the mode as they found it.
            if (originalGCMode == GCLatencyMode.SustainedLowLatency)
                return;

            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

            // Without doing this, the new GC mode won't kick in until the next GC, which could be at a more noticeable point in time.
            GC.Collect(0);
        }

        private void exitSession()
        {
            if (Interlocked.Decrement(ref activeSessions) > 0)
            {
                Logger.Log($"High performance session finished ({activeSessions} others remain)");
                return;
            }

            Logger.Log("Ending high performance session");

            if (GCSettings.LatencyMode == GCLatencyMode.SustainedLowLatency)
                GCSettings.LatencyMode = originalGCMode;

            // No GC.Collect() as we were already collecting at a higher frequency in the old mode.
        }
    }
}
