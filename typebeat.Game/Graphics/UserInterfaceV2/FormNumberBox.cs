// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Globalization;
using System.Linq;
using osu.Framework.Input;

namespace typebeat.Game.Graphics.UserInterfaceV2
{
    public partial class FormNumberBox : FormTextBox
    {
        private readonly bool allowDecimals;

        public FormNumberBox(bool allowDecimals = false)
        {
            this.allowDecimals = allowDecimals;
        }

        /// <summary>
        /// The number in the box, or null when it holds none. Every way the box lets a number be typed is read: with either minus,
        /// and with a point or the current language's separator for the decimals.
        /// </summary>
        public double? Number => double.TryParse(asInvariant(Current.Value ?? string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : null;

        private static string asInvariant(string text)
            => text.Replace(minus_sign, '-').Replace(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ".");

        /// <summary>The minus of the languages that do not use the keyboard's.</summary>
        private const char minus_sign = '\u2212';

        internal override InnerTextBox CreateTextBox() => new InnerSignedNumberBox(allowDecimals)
        {
            SelectAllOnFocus = true,
        };

        /// <summary>
        /// Takes the keyboard's minus and point beside the current language's own signs. The framework's number input only takes the
        /// latter, so it refuses the '-' key in Swedish and the '.' key in German, and the numbers this game puts in the box with them.
        /// </summary>
        private partial class InnerSignedNumberBox : InnerTextBox
        {
            private readonly bool allowDecimals;

            public InnerSignedNumberBox(bool allowDecimals)
            {
                this.allowDecimals = allowDecimals;
                InputProperties = new TextInputProperties(TextInputType.Code, false);
            }

            protected override bool CanAddCharacter(char character)
            {
                if (char.IsAsciiDigit(character))
                    return true;

                // Selected text is replaced by what is typed, so a minus in it does not count.
                if (isMinus(character))
                    return !Text.Any(isMinus) || SelectedText.Any(isMinus);

                return allowDecimals && (character == '.' || CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator.Contains(character));
            }

            private static bool isMinus(char character) => character is '-' or minus_sign;
        }

        internal partial class InnerNumberBox : InnerTextBox
        {
            public InnerNumberBox(bool allowDecimals)
            {
                InputProperties = new TextInputProperties(allowDecimals ? TextInputType.Decimal : TextInputType.Number, false);
            }
        }
    }
}
