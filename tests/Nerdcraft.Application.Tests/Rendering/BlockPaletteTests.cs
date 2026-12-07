// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Rendering;
using Nerdcraft.Domain.Blocks;

namespace Nerdcraft.Application.Tests.Rendering;

public class BlockPaletteTests
{
    [Fact]
    public void TryFindBlock_EveryListedBlock_IsFoundByItsDisplayNameInAnyCase()
    {
        foreach (BlockId block in BlockTypes.All)
        {
            string? name = BlockPalette.GetDisplayName(block);

            Assert.NotNull(name); // A block added to BlockTypes.All needs a display name in the palette.
            Assert.True(BlockPalette.TryFindBlock(name.ToUpperInvariant(), out BlockId found));
            Assert.Equal(block, found);
        }
    }

    [Fact]
    public void TryFindBlock_UnknownName_ReturnsFalse()
    {
        Assert.False(BlockPalette.TryFindBlock("cheese", out BlockId found));
        Assert.True(found.IsAir);
    }
}
