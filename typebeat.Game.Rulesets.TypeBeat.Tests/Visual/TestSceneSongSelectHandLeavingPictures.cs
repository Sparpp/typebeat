// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The pictures of the cards on their way out of a hand in a row, where the stacks spread out and gather back.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandLeavingPictures : LeavingPicturesTestScene
    {
        protected override bool Ring => false;

        /// <summary>
        /// Difficulties that gather back into their stack when another mapset is selected are on their way out, but in view: one still
        /// waiting for its picture keeps waiting for it, rather than dropping it and staying blank.
        /// </summary>
        [Test]
        public void TestCardsLeavingInViewKeepLoading()
        {
            HoldLoadThreads();

            // A stack that has not been in view, so it has no picture for its difficulties to take.
            AddStep("select the stack of mapset 40", () => SelectSet(40));
            WaitForStill();
            AddUntilStep("its difficulties wait for their pictures", () => Spread().Length == DifficultiesOf(40) && Spread().All(c => !HasPicture(c.Picture) && c.Picture.IsLoading));

            AddStep("watch the cards on their way out", () => Watching = new Watch());
            AddStep("select the mapset beside it", () => SelectSet(41));
            AddUntilStep("its difficulties have gathered", () => Watching!.LeftInViewLoading.Count >= DifficultiesOf(40) && Spread().Length == 0);
            AddAssert("none in view dropped its load", () => Watching!.DroppedInView, () => Is.Empty);
        }

        /// <summary>
        /// A stack that spreads out into its difficulties leaves the hand, as do the difficulties when they gather back into it: they keep
        /// the pictures they show, which the cards taking their places take at once, with no load thread free.
        /// </summary>
        [Test]
        public void TestLeavingCardsKeepTheirPictures()
        {
            AddStep("select mapset 13", () => SelectSet(13));
            WaitForStill();
            AddUntilStep("the stack of mapset 15 has its picture", () => StackOf(15) is HandCardMapset stack && HasPicture(stack.Picture));

            HoldLoadThreads();

            AddStep("watch the cards on their way out", () => Watching = new Watch());
            AddStep("select mapset 15", () => SelectSet(15));
            AddUntilStep("it spread out", () => Spread().Length == DifficultiesOf(15));
            AddAssert("every difficulty has its picture", () => Spread().All(c => HasPicture(c.Picture)));

            AddStep("select mapset 16", () => SelectSet(16));
            AddUntilStep("they gathered", () => Spread().Length == 0 && StackOf(15) is HandCardMapset stack && HasPicture(stack.Picture));
            WaitForStill();

            AddAssert("some cards left with their pictures", () => Watching!.LeftWithPicture, () => Is.GreaterThan(0));
            AddAssert("none lost its picture on the way out", () => Watching!.LostPicture, () => Is.Empty);
        }
    }
}
