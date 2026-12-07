// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.World;

namespace Nerdcraft.Domain.Tests.World;

public class WorldTimeTests
{
    [Fact]
    public void AtTickOfDay_LaterDay_KeepsTheDayCount()
    {
        WorldTime time = new((3 * WorldTime.TicksPerDay) + 500);

        Assert.Equal(new WorldTime((3 * WorldTime.TicksPerDay) + WorldTime.Night), time.AtTickOfDay(WorldTime.Night));
    }

    [Fact]
    public void AtTickOfDay_NegativeTime_StaysOnItsOwnDay()
    {
        WorldTime time = new(-100); // The last 100 ticks of day -1.

        Assert.Equal(new WorldTime(-WorldTime.TicksPerDay + 50), time.AtTickOfDay(50));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(WorldTime.TicksPerDay)]
    public void AtTickOfDay_OutsideTheDay_Throws(long tick)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldTime.NewWorld.AtTickOfDay(tick));
    }
}
