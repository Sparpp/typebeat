// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The declaration side of backlog 183: the typing gestures (the two word-level ones, and the
    /// line skip since backlog 241) are ordinary ruleset
    /// ACTIONS with defaults and labels, which is the whole of what the key configuration screen
    /// needs to render a rebindable row for each (see <c>VariantBindingsSubsection</c>, which builds
    /// its rows straight out of <see cref="Ruleset.GetDefaultKeyBindings"/> and captions them with
    /// each action's description). <c>TestSceneTypeBeatKeyBindings</c> pins the rows themselves;
    /// this pins what they are built from.
    /// </summary>
    [TestFixture]
    public class GestureKeyBindingsTest
    {
        [Test]
        public void EveryGestureIsBoundAndLabelled()
        {
            var defaults = new TypeBeatRuleset().GetDefaultKeyBindings().ToList();

            foreach (var action in Enum.GetValues<TypeBeatAction>())
            {
                // The two placeholder buttons do nothing, so they are not offered for rebinding.
                if (action is TypeBeatAction.Button1 or TypeBeatAction.Button2)
                    continue;

                Assert.That(defaults.Select(b => b.Action), Does.Contain(action), $"{action} has no default binding");
                Assert.That(action.GetDescription(), Is.Not.EqualTo(action.ToString()), $"{action} has no description to caption its row with");
            }
        }

        /// <summary>
        /// Stored bindings key off the enum's INTEGER value (<c>RealmKeyBinding.ActionInt</c>), so the
        /// two actions that existed before backlog 183 have to keep the numbers they were saved under.
        /// Renumbering them would silently re-point every existing user's rows.
        /// </summary>
        [Test]
        public void PreExistingActionsKeepTheirStoredNumbers()
        {
            Assert.That((int)TypeBeatAction.Button1, Is.EqualTo(0));
            Assert.That((int)TypeBeatAction.Button2, Is.EqualTo(1));
            Assert.That((int)TypeBeatAction.SkipLine, Is.EqualTo(4), "appended, never inserted");
        }
    }
}
