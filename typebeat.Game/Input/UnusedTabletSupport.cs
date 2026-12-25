// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Bindables;
using osu.Framework.Input.Handlers;
using osu.Framework.Input.Handlers.Tablet;

namespace typebeat.Game.Input
{
    /// <summary>
    /// Keeps the framework's own drawing tablet support off, so that no tablet is looked for: its handler starts the
    /// search as soon as it is enabled, which it is by default, in most players' saved input settings and again whenever
    /// the input settings are reset. A tablet still moves the cursor through its driver, as a mouse does.
    /// </summary>
    public class UnusedTabletSupport
    {
        // Bound copies, so that the handler itself never sees the value while it is on (bindings are told first).
        private readonly List<Bindable<bool>> enabled = new List<Bindable<bool>>();

        /// <param name="handlers">The host's input handlers, ahead of their start.</param>
        public UnusedTabletSupport(IEnumerable<InputHandler> handlers)
        {
            foreach (var handler in handlers.Where(h => h is ITabletHandler))
            {
                var copy = handler.Enabled.GetBoundCopy();

                copy.BindValueChanged(_ => copy.Value = false, true);
                enabled.Add(copy);
            }
        }
    }
}
