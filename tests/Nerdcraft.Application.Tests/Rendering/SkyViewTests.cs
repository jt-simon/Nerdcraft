// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Rendering;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Tests.Rendering;

public class SkyViewTests
{
    [Fact]
    public void At_Noon_IsFullDaylightWithTheSunOverheadAndNoStars()
    {
        SkyView sky = SkyView.At(new WorldTime(6000));

        Assert.Equal(1f, sky.Daylight);
        Assert.Equal(0f, sky.StarOpacity);
        Assert.Equal(1f, sky.SunDirection.Y, 0.001f);
    }

    [Fact]
    public void At_Midnight_HasNoDaylightAndShowsStars()
    {
        SkyView sky = SkyView.At(new WorldTime(18000));

        Assert.Equal(0f, sky.Daylight);
        Assert.Equal(1f, sky.StarOpacity);
        Assert.Equal(-1f, sky.SunDirection.Y, 0.001f);
    }

    [Fact]
    public void At_DayWrap_IsContinuous()
    {
        SkyView before = SkyView.At(new WorldTime(WorldTime.TicksPerDay - 1));
        SkyView after = SkyView.At(new WorldTime(WorldTime.TicksPerDay));

        Assert.Equal(before.Daylight, after.Daylight, 0.001f);
        Assert.True(Vector3.Distance(before.SunDirection, after.SunDirection) < 0.001f);
        Assert.InRange(after.SkyColor.R - before.SkyColor.R, -1, 1);
    }
}
