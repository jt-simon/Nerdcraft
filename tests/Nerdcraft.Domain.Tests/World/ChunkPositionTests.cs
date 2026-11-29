// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.World;

namespace Nerdcraft.Domain.Tests.World;

public class ChunkPositionTests
{
    [Fact]
    public void FromBlockPosition_FloorsNegativeCoordinates()
    {
        BlockPosition block = new(-1, -16, -17);

        Assert.Equal(new ChunkPosition(-1, -1, -2), block.ChunkPosition);
        Assert.Equal(15, block.LocalX);
        Assert.Equal(0, block.LocalY);
        Assert.Equal(15, block.LocalZ);
    }

    [Fact]
    public void ToString_ChunkPosition_ShowsOnlyItsCoordinates()
        => Assert.Equal("ChunkPosition { X = -3, Y = 2, Z = 5 }", new ChunkPosition(-3, 2, 5).ToString());

    [Fact]
    public void ToString_BlockPosition_ShowsOnlyItsCoordinates()
        => Assert.Equal("BlockPosition { X = -1, Y = -16, Z = 17 }", new BlockPosition(-1, -16, 17).ToString());

    [Fact]
    public void Origin_RoundTripsThroughBlockPosition()
    {
        ChunkPosition chunk = new(-3, 2, 5);

        Assert.Equal(chunk, chunk.Origin.ChunkPosition);
    }
}
