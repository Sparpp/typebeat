// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.IO;
using System.Text;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The editor reads <see cref="EditorChangeHandler.CurrentStateHash"/> on every frame, so it is made once per state.
    /// </summary>
    [TestFixture]
    public partial class EditorStateHashTest
    {
        [Test]
        public void TheHashIsMadeOncePerState()
        {
            var handler = new Handler { State = new string('x', 100_000) };
            string first = handler.CurrentStateHash;

            Assert.That(handler.CurrentStateHash, Is.SameAs(first));
        }

        [Test]
        public void TheHashFollowsEditsUndoAndRedo()
        {
            var handler = new Handler { State = "one" };
            Assert.That(handler.CurrentStateHash, Is.EqualTo(hash("one")));

            handler.Change("two");
            Assert.That(handler.CurrentStateHash, Is.EqualTo(hash("two")));

            handler.RestoreState(-1);
            Assert.That(handler.CurrentStateHash, Is.EqualTo(hash("one")));

            handler.RestoreState(1);
            Assert.That(handler.CurrentStateHash, Is.EqualTo(hash("two")));

            handler.RestoreState(-1);
            handler.Change("three");
            Assert.That(handler.CurrentStateHash, Is.EqualTo(hash("three")));
        }

        /// <summary>The oldest state goes when there are too many, so one index then names another state.</summary>
        [Test]
        public void TheHashIsRightPastTheOldestState()
        {
            var handler = new Handler { State = "0" };
            _ = handler.CurrentStateHash;

            for (int i = 1; i < EditorChangeHandler.MAX_SAVED_STATES * 2; i++)
            {
                handler.Change(i.ToString());
                Assert.That(handler.CurrentStateHash, Is.EqualTo(hash(i.ToString())));
            }
        }

        private static string hash(string state)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(state));
            return stream.ComputeSHA2Hash();
        }

        private partial class Handler : EditorChangeHandler
        {
            public string State = string.Empty;

            public void Change(string state)
            {
                BeginChange();
                State = state;
                EndChange();
            }

            protected override void WriteCurrentStateToStream(MemoryStream stream) => stream.Write(Encoding.UTF8.GetBytes(State));

            protected override void ApplyStateChange(byte[] previousState, byte[] newState) => State = Encoding.UTF8.GetString(newState);
        }
    }
}
