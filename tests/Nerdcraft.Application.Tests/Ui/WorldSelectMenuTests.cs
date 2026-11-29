// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Ui;

namespace Nerdcraft.Application.Tests.Ui;

public class WorldSelectMenuTests
{
    [Theory]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048575, "1.0 MB")] // Rounds up into the next unit.
    [InlineData(5368709120, "5.0 GB")]
    [InlineData(2199023255552, "2048.0 GB")]
    public void FormatSize_Bytes_UsesTheLargestFittingUnit(long bytes, string expected)
        => Assert.Equal(expected, WorldSelectMenu.FormatSize(bytes));
}
