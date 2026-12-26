// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Rulesets.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Scoring
{
    /// <summary>
    /// The running account of a WATCHED replay (combo, highest combo, the score portions and health), noted after
    /// every tick of the feed, so a backwards seek can put back what the account was at the tick it lands on.
    ///
    /// <para>The framework undoes a seek by reverting results, and that cannot reach the moves type!beat makes
    /// without one: the typo's, the word skip's and the seal's combo breaks, the streak a fix restores, and the
    /// HP drains and refunds beside them. Undoing only the results in between adds a broken run back on top of a
    /// combo that was never lowered again, and every later result is weighted by it. So the account is restored
    /// whole rather than unwound.</para>
    ///
    /// <para>Nothing here judges anything, and live play never uses it: only the feeder of an attached replay
    /// notes and rewinds it.</para>
    /// </summary>
    public sealed class ReplayAccountHistory
    {
        private readonly Func<TypeBeatScoreProcessor?> score;
        private readonly Func<TypeBeatHealthProcessor?> health;

        /// <summary>The account by time: each entry held from its first tick to its last, oldest first.</summary>
        private readonly List<Entry> entries = new List<Entry>();

        private Account? toRestore;

        public ReplayAccountHistory(Func<TypeBeatScoreProcessor?> score, Func<TypeBeatHealthProcessor?> health)
        {
            this.score = score;
            this.health = health;
        }

        public void Clear()
        {
            entries.Clear();
            toRestore = null;
        }

        /// <summary>
        /// Starts over for a newly attached replay. <paramref name="time"/> is one before its first frame and its
        /// first tick, where a play that has judged nothing yet can be rebuilt to. A replay taken up part way
        /// through a play has no such time: what was judged before it is not the replay's.
        /// </summary>
        public void Begin(double time)
        {
            Clear();

            if (score()?.JudgedHits == 0)
                Note(time);
        }

        /// <summary>Notes the account as the feed's tick at <paramref name="time"/> left it.</summary>
        public void Note(double time)
        {
            if (score() is not TypeBeatScoreProcessor processor)
                return;

            var hp = health();

            if (entries.Count > 0 && entries[^1].Account.StillReads(processor, hp))
            {
                entries[^1] = entries[^1] with { To = Math.Max(entries[^1].To, time) };
                return;
            }

            entries.Add(new Entry(time, time, new Account(processor, hp)));
        }

        /// <summary>
        /// A seek has come back to <paramref name="time"/>, its results already reverted. Returns the time the engine
        /// is to be rebuilt to: the last tick at or before it, because the results of any later one are gone and
        /// have to be judged again. The account of that tick is what <see cref="Restore"/> then puts back. Returns
        /// <paramref name="time"/> itself, with nothing to put back, where the results left are not that tick's.
        /// </summary>
        public double RewindTo(double time)
        {
            toRestore = null;

            int kept = entries.FindLastIndex(e => e.From <= time) + 1;
            entries.RemoveRange(kept, entries.Count - kept);

            if (entries.Count == 0 || score()?.JudgedHits != entries[^1].Account.JudgedHits)
                return time;

            entries[^1] = entries[^1] with { To = Math.Min(entries[^1].To, time) };
            toRestore = entries[^1].Account;
            return entries[^1].To;
        }

        /// <summary>Puts back the account <see cref="RewindTo"/> chose, if any.</summary>
        public void Restore()
        {
            if (toRestore is not Account account)
                return;

            toRestore = null;
            score()?.RestoreAccount(account.Combo, account.HighestCombo, account.Portions);
            health()?.RestoreAfterRewind(account.Health, account.HasFailed);
        }

        private readonly record struct Entry(double From, double To, Account Account);

        private sealed class Account
        {
            public readonly int JudgedHits;
            public readonly int Combo;
            public readonly int HighestCombo;
            public readonly ScoreProcessorStatistics Portions;
            public readonly double Health;
            public readonly bool HasFailed;

            private readonly long totalScore;
            private readonly double accuracy;
            private readonly double minimumAccuracy;

            public Account(TypeBeatScoreProcessor score, TypeBeatHealthProcessor? health)
            {
                JudgedHits = score.JudgedHits;
                Combo = score.Combo.Value;
                HighestCombo = score.HighestCombo.Value;
                Portions = score.GetScoreProcessorStatistics();
                totalScore = score.TotalScoreWithoutMods.Value;
                accuracy = score.Accuracy.Value;
                minimumAccuracy = score.MinimumAccuracy.Value;
                Health = health?.Health.Value ?? 1;
                HasFailed = health?.HasFailed == true;
            }

            /// <summary>Whether nothing has moved since. Asked every tick, so it allocates nothing.</summary>
            public bool StillReads(TypeBeatScoreProcessor score, TypeBeatHealthProcessor? health)
                => JudgedHits == score.JudgedHits
                   && Combo == score.Combo.Value
                   && HighestCombo == score.HighestCombo.Value
                   && totalScore == score.TotalScoreWithoutMods.Value
                   && accuracy == score.Accuracy.Value
                   && minimumAccuracy == score.MinimumAccuracy.Value
                   && Health == (health?.Health.Value ?? 1)
                   && HasFailed == (health?.HasFailed == true);
        }
    }
}
