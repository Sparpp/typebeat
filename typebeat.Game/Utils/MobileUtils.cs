// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osuTK;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Utils
{
    public static class MobileUtils
    {
        /// <summary>
        /// Determines the correct <see cref="Orientation"/> state which a mobile device should be put into for the given information.
        /// </summary>
        /// <param name="currentScreen">The current screen which the user is at.</param>
        /// <param name="isTablet">Whether the user is playing on a mobile tablet device instead of a phone.</param>
        public static Orientation GetOrientation(IOsuScreen currentScreen, bool isTablet)
        {
            if (currentScreen.RequiresPortraitOrientation && !isTablet)
                return Orientation.Portrait;

            switch (currentScreen)
            {
                // A play keeps the orientation it started in, through its pauses and breaks too.
                case Player:
                    return Orientation.Locked;

                case PlayerLoader when !isTablet:
                    return Orientation.Free;

                default:
                    return Orientation.Default;
            }
        }

        /// <summary>
        /// The size to lay the game out in (<see cref="OsuGame.ScalingContainerTargetDrawSize"/>) when it covers <paramref name="drawSize"/>.
        /// A phone held upright gets a narrower one, as everything would be tiny at the width it has sideways.
        /// </summary>
        public static Vector2 GetTargetDrawSize(Vector2 drawSize, bool isTablet)
        {
            float width = drawSize.X < drawSize.Y && !isTablet ? 640 : 1024;
            return new Vector2(width, width * drawSize.Y / drawSize.X);
        }

        public enum Orientation
        {
            /// <summary>
            /// Lock the game orientation.
            /// </summary>
            Locked,

            /// <summary>
            /// Lock the game to portrait orientation (does not include upside-down portrait).
            /// </summary>
            Portrait,

            /// <summary>
            /// Follow the way a phone is held, sideways or upright (does not include upside-down portrait).
            /// </summary>
            Free,

            /// <summary>
            /// Use the application's default settings.
            /// </summary>
            Default,
        }
    }
}
