// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using typebeat.Game.Rulesets.TypeBeat.Tests;
using typebeat.Game.Tests;

[assembly: NoRealNetwork]

namespace typebeat.Game.Rulesets.TypeBeat.Tests
{
    /// <summary>
    /// Fails every test during which something tried to reach a real server. <see cref="RealNetworkGuard"/> refuses
    /// the request itself; this turns the refusal into a failure, since most callers swallow a failed request.
    /// </summary>
    /// <remarks>
    /// A refusal is reported by the first test to finish after it, so one made while a fixture loads its game is
    /// reported by that fixture's first test.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class NoRealNetworkAttribute : Attribute, ITestAction
    {
        public ActionTargets Targets => ActionTargets.Test;

        public void BeforeTest(ITest test)
        {
        }

        public void AfterTest(ITest test) => FailOnRefusals(RealNetworkGuard.TakeRefusals());

        internal static void FailOnRefusals(IReadOnlyList<string> refusals)
        {
            if (refusals.Count > 0)
                Assert.Fail($@"{refusals.Count} request(s) to a real server were refused:{Environment.NewLine}{string.Join(Environment.NewLine, refusals)}");
        }
    }

    /// <summary>
    /// Installs <see cref="RealNetworkGuard"/> before the first fixture of the run, so a game loading in a fixture's
    /// one-time set up is checked too.
    /// </summary>
    [SetUpFixture]
    public class NoRealNetworkSetUp
    {
        [OneTimeSetUp]
        public void InstallGuard() => RealNetworkGuard.Install();

        /// <summary>
        /// Anything refused after the last test finished (a lookup still running when the run ended).
        /// </summary>
        [OneTimeTearDown]
        public void CheckAfterTheLastTest() => NoRealNetworkAttribute.FailOnRefusals(RealNetworkGuard.TakeRefusals());
    }
}
