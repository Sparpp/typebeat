// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Reflection;

namespace typebeat.Game.Graphics.UserInterface
{
    public partial class OsuEnumDropdown<T> : OsuDropdown<T>
        where T : struct, Enum
    {
        public OsuEnumDropdown()
        {
            // Members marked obsolete stay valid as stored values, but can't be picked any more.
            Items = Enum.GetValues<T>().Where(value => typeof(T).GetField(value.ToString())?.GetCustomAttribute<ObsoleteAttribute>() == null).ToArray();
        }
    }
}
