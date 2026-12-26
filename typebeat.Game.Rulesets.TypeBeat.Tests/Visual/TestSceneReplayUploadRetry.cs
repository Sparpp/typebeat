// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Net.Http;
using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The replay of a play that ends while the site restarts gets there like its score does, in later rounds.</summary>
    [HeadlessTest]
    public partial class TestSceneReplayUploadRetry : OsuTestScene
    {
        private int uploads;

        [TestCase(2)]
        [TestCase(int.MaxValue)]
        public void TestAnUploadTheRestartSwallowsIsSentAgain(int failures)
        {
            int expected = failures == int.MaxValue ? UploadRetryPolicy.MAX_GATEWAY_ROUNDS : failures + 1;
            bool uploaded = false;

            AddStep("upload while the site is away", () =>
            {
                uploads = 0;

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not UploadReplayRequest upload)
                        return false;

                    if (++uploads <= failures)
                        upload.Fail(new HttpRequestException("The connection dropped"));
                    else
                    {
                        uploaded = true;
                        upload.TriggerSuccess();
                    }

                    return true;
                };

                new ReplayUploader(API, null!) { DelayBeforeRound = _ => 1 }.Upload(1234, new byte[] { 1 });
            });

            AddUntilStep($"sent {expected} times", () => uploads, () => Is.EqualTo(expected));
            AddWaitStep("wait for more", 10);
            AddAssert("and no more", () => uploads, () => Is.EqualTo(expected));
            AddAssert(failures == int.MaxValue ? "given up" : "it got there", () => uploaded, () => Is.EqualTo(failures != int.MaxValue));
        }

        [Test]
        public void TestARefusedUploadIsNotSentAgain()
        {
            AddStep("upload what the site refuses", () =>
            {
                uploads = 0;

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not UploadReplayRequest upload)
                        return false;

                    uploads++;
                    upload.Fail(new APIException("invalid replay", null));
                    return true;
                };

                new ReplayUploader(API, null!) { DelayBeforeRound = _ => 1 }.Upload(1234, new byte[] { 1 });
            });

            AddUntilStep("sent", () => uploads, () => Is.EqualTo(1));
            AddWaitStep("wait for more", 10);
            AddAssert("once", () => uploads, () => Is.EqualTo(1));
        }
    }
}
