// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Graphics.Containers
{
    /// <summary>
    /// A container whose sheared controls are drawn upright, as plain rectangles with straight vertical edges.
    /// </summary>
    /// <remarks>
    /// The sheared controls (<see cref="UserInterface.ShearedButton"/>, <see cref="UserInterfaceV2.ShearedDropdown{T}"/>,
    /// <see cref="UserInterface.ShearedSearchTextBox"/>, <see cref="UserInterface.ShearedRangeSlider"/>, <see cref="UserInterface.ShearedSliderBar{T}"/>
    /// and <see cref="UserInterface.ShearedNub"/>) resolve this when they load. When they find one they drop their shear along with the
    /// counter-shear of their contents. Outside of one they keep <see cref="OsuGame.SHEAR"/>.
    /// </remarks>
    [Cached]
    public partial class StraightEdgesContainer : Container
    {
    }
}
