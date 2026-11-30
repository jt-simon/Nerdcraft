// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Persistence.Sqlite.Tests;

public class ChunkCodecTests
{
    // Format 1, produced by the previous codec using ZstdSharp.Port 0.9.1.
    private const string LegacyCompressedChunk = "010128B52FFD6008039D0000600300000001000200000400800100F92BE005";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(4096)]
    public void Decode_EncodedChunkWithPaletteOfSize_ReturnsTheSameBlocks(int paletteSize)
    {
        BlockId[] blocks = new BlockId[Chunk.Volume];
        for (int i = 0; i < blocks.Length; i++)
        {
            blocks[i] = new BlockId((ushort)(((i * 7) % paletteSize) * 13));
        }

        Assert.Equal(blocks, RoundTrip(blocks));
    }

    [Fact]
    public void Decode_EncodedRandomChunk_ReturnsTheSameBlocks()
    {
        // Random ids do not compress, which exercises the stored-uncompressed form.
        Random random = new(7);
        BlockId[] blocks = new BlockId[Chunk.Volume];
        for (int i = 0; i < blocks.Length; i++)
        {
            blocks[i] = new BlockId((ushort)random.Next(ushort.MaxValue + 1));
        }

        Assert.Equal(blocks, RoundTrip(blocks));
    }

    [Fact]
    public void Encode_ChunkOfOneBlockType_IsTiny()
    {
        using ChunkCodec codec = new();

        byte[] encoded = codec.Encode(new BlockId[Chunk.Volume]);

        Assert.Equal(0, encoded[1]);
        Assert.True(encoded.Length <= 8);
    }

    [Fact]
    public void Decode_LegacyCompressedChunk_ReturnsTheSavedBlocks()
    {
        using ChunkCodec codec = new();
        BlockId[] expected = new BlockId[Chunk.Volume];
        expected[5] = BlockTypes.Stone;
        expected[^1] = BlockTypes.Dirt;
        BlockId[] decoded = new BlockId[Chunk.Volume];

        codec.Decode(Convert.FromHexString(LegacyCompressedChunk), decoded);

        Assert.Equal(expected, decoded);
    }

    [Fact]
    public void Decode_CompressedFrameWithTrailingBytes_Throws()
    {
        using ChunkCodec codec = new();
        byte[] encoded = [.. Convert.FromHexString(LegacyCompressedChunk), 0];

        Assert.Throws<InvalidDataException>(() => codec.Decode(encoded, new BlockId[Chunk.Volume]));
    }

    [Fact]
    public void Decode_AfterTruncatedCompressedChunk_DecodesTheNextChunk()
    {
        using ChunkCodec codec = new();
        BlockId[] blocks = new BlockId[Chunk.Volume];
        blocks[5] = BlockTypes.Stone;
        byte[] encoded = codec.Encode(blocks);
        Assert.Equal(1, encoded[1]);
        BlockId[] decoded = new BlockId[Chunk.Volume];

        Assert.Throws<InvalidDataException>(() => codec.Decode(encoded.AsSpan(0, encoded.Length - 1), decoded));

        blocks[5] = BlockTypes.Dirt;
        encoded = codec.Encode(blocks);
        codec.Decode(encoded, decoded);
        Assert.Equal(blocks, decoded);
    }

    [Fact]
    public void Decode_UnknownFormat_Throws()
    {
        using ChunkCodec codec = new();

        Assert.Throws<InvalidDataException>(() => codec.Decode([2, 0, 1, 0, 0, 0], new BlockId[Chunk.Volume]));
    }

    private static BlockId[] RoundTrip(BlockId[] blocks)
    {
        using ChunkCodec codec = new();
        BlockId[] decoded = new BlockId[Chunk.Volume];
        codec.Decode(codec.Encode(blocks), decoded);
        return decoded;
    }
}
