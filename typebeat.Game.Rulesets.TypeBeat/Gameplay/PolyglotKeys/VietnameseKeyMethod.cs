// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>Vietnamese on the plain keyboard.</summary>
    internal sealed class VietnameseKeyMethod : PolyglotKeyMethod
    {
        public override PolyglotKeyPlan? PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive) => null;
    }
}
