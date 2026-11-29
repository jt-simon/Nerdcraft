// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Buffers;

using Nerdcraft.Application.Rendering;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Meshing;

/// <summary>
/// Emits one quad per block face that can be seen, into an opaque mesh or, for translucent blocks such as water,
/// a translucent mesh. An opaque block shows a face toward air or a translucent neighbor; a translucent block
/// shows a face only toward air, so there are no faces inside a body of water or between water and rock.
/// Vertices are chunk-local (0..16), so the renderer positions the chunk with a translation and large world
/// coordinates stay precise. Each face carries UVs into the texture atlas of <see cref="BlockPalette.Atlas"/>, with the
/// image's top edge toward +Y on side faces. Ambient occlusion is baked into the vertex colors: each vertex is darkened by how
/// many opaque blocks crowd its corner, which makes individual blocks and creases visible. Translucent blocks
/// do not occlude. Every vertex gets full skylight and no block light, because light does not spread through the world yet.
/// </summary>
public sealed class CulledChunkMesher : IChunkMesher
{
    // 16-bit indices cap a mesh at 65,536 vertices. A worst-case checkerboard chunk needs ~49,000.
    private const int MaxVertices = 65536;

    // Fraction of a tile left unused along each edge, so rounding never samples the neighboring tile.
    private const float TileInset = 0.002f;

    // Brightness by ambient occlusion level: 0 is a corner boxed in by two sides, 3 is fully open.
    private static readonly float[] AoBrightness = [0.55f, 0.7f, 0.85f, 1f];

    // Corners are counter-clockwise when seen from outside the cube.
    private static readonly Face[] Faces =
    [
        new(1, 0, 0, 0.8f, [1, 0, 0, 1, 1, 0, 1, 1, 1, 1, 0, 1]),
        new(-1, 0, 0, 0.8f, [0, 0, 1, 0, 1, 1, 0, 1, 0, 0, 0, 0]),
        new(0, 1, 0, 1.0f, [0, 1, 0, 0, 1, 1, 1, 1, 1, 1, 1, 0]),
        new(0, -1, 0, 0.5f, [0, 0, 1, 0, 0, 0, 1, 0, 0, 1, 0, 1]),
        new(0, 0, 1, 0.7f, [1, 0, 1, 1, 1, 1, 0, 1, 1, 0, 0, 1]),
        new(0, 0, -1, 0.7f, [0, 0, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0]),
    ];

    /// <inheritdoc/>
    /// <remarks>Stops adding faces, returning partial meshes, if the 16-bit index limit of either mesh would be exceeded.</remarks>
    public ChunkMesh Mesh(ChunkSnapshot snapshot)
    {
        ReadOnlySpan<BlockId> blocks = snapshot.Blocks;
        MeshBuilder? opaque = null;
        MeshBuilder? translucent = null;
        Span<int> ao = stackalloc int[4];
        ChunkVisibility visibility = ChunkVisibility.Compute(snapshot);

        try
        {
            for (int y = 0; y < Chunk.Size; y++)
            {
                for (int z = 0; z < Chunk.Size; z++)
                {
                    for (int x = 0; x < Chunk.Size; x++)
                    {
                        int index = ChunkSnapshot.Index(x, y, z);
                        BlockId block = blocks[index];
                        if (block.IsAir)
                        {
                            continue;
                        }

                        Color tint = BlockPalette.GetColor(block);
                        bool isTranslucent = BlockPalette.IsTranslucent(block);
                        foreach (Face face in Faces)
                        {
                            BlockId neighbor = blocks[index + face.NeighborOffset];
                            if (!neighbor.IsAir && (isTranslucent || !BlockPalette.IsTranslucent(neighbor)))
                            {
                                continue;
                            }

                            for (int corner = 0; corner < 4; corner++)
                            {
                                ao[corner] = OcclusionLevel(blocks, index, face, corner);
                            }

                            UvRect tile = BlockPalette.GetUv(block, face.Id);
                            MeshBuilder builder = isTranslucent
                                ? (translucent ??= new MeshBuilder())
                                : (opaque ??= new MeshBuilder());
                            if (!builder.TryAddQuad(x, y, z, face, tint, tile, ao))
                            {
                                return new ChunkMesh(opaque?.Build() ?? MeshData.Empty, translucent?.Build() ?? MeshData.Empty, visibility);
                            }
                        }
                    }
                }
            }

            return new ChunkMesh(opaque?.Build() ?? MeshData.Empty, translucent?.Build() ?? MeshData.Empty, visibility);
        }
        finally
        {
            opaque?.Dispose();
            translucent?.Dispose();
        }
    }

    // Ambient occlusion for one corner of a face. In the layer just outside the face, the two blocks beside the
    // corner (along the face's two tangent axes) and the block diagonal to it decide how crowded it is.
    // Returns 0 (darkest) to 3 (open).
    private static int OcclusionLevel(ReadOnlySpan<BlockId> blocks, int index, Face face, int corner)
    {
        int offsets = corner * 3;
        bool sideU = Occludes(blocks[index + face.OcclusionOffsets[offsets]]);
        bool sideV = Occludes(blocks[index + face.OcclusionOffsets[offsets + 1]]);
        bool diagonal = Occludes(blocks[index + face.OcclusionOffsets[offsets + 2]]);

        if (sideU && sideV)
        {
            return 0; // The diagonal is hidden behind the two sides; fully boxed in either way.
        }

        return 3 - ((sideU ? 1 : 0) + (sideV ? 1 : 0) + (diagonal ? 1 : 0));
    }

    private static bool Occludes(BlockId block) => !block.IsAir && !BlockPalette.IsTranslucent(block);

    private static (int X, int Y, int Z) AxisStep(int axis, int sign) => axis switch
    {
        0 => (sign, 0, 0),
        1 => (0, sign, 0),
        _ => (0, 0, sign),
    };

    private sealed record Face(int Dx, int Dy, int Dz, float Shade, int[] Corners)
    {
        // Which of the six faces this is, to pick its texture.
        public ChunkFace Id { get; } = (Dx, Dy, Dz) switch
        {
            (1, _, _) => ChunkFace.PositiveX,
            (-1, _, _) => ChunkFace.NegativeX,
            (_, 1, _) => ChunkFace.PositiveY,
            (_, -1, _) => ChunkFace.NegativeY,
            (_, _, 1) => ChunkFace.PositiveZ,
            _ => ChunkFace.NegativeZ,
        };

        // Per corner, the position inside the face's tile: U to the right and V downward as seen from outside. On side faces
        // V runs from the top edge (y = 1) down, so images are upright; the top and bottom faces use X and Z.
        public float[] CornerUvs { get; } = BuildCornerUvs(Dx, Dy, Dz, Corners);

        // The two axes (0 = X, 1 = Y, 2 = Z) lying in the face's plane, used to find a corner's neighbors.
        public int UAxis => Dx != 0 ? 1 : 0;

        public int VAxis => Dz != 0 ? 1 : 2;

        // Steps in a snapshot's block array: from a block to its neighbor across this face.
        public int NeighborOffset { get; } = Step(Dx, Dy, Dz);

        // For each corner, the steps from a block to the three blocks that crowd it: beside it along U, beside it
        // along V, and the diagonal. Three entries per corner, in that order.
        public int[] OcclusionOffsets { get; } = BuildOcclusionOffsets(Dx, Dy, Dz, Corners);

        private static float[] BuildCornerUvs(int dx, int dy, int dz, int[] corners)
        {
            float[] uvs = new float[8];
            for (int corner = 0; corner < 4; corner++)
            {
                int x = corners[corner * 3];
                int y = corners[(corner * 3) + 1];
                int z = corners[(corner * 3) + 2];
                (uvs[corner * 2], uvs[(corner * 2) + 1]) = (dx, dy, dz) switch
                {
                    (1, _, _) => (1 - z, 1 - y),
                    (-1, _, _) => (z, 1 - y),
                    (_, _, 1) => (x, 1 - y),
                    (_, _, -1) => (1 - x, 1 - y),
                    _ => (x, z),
                };
            }

            return uvs;
        }

        private static int Step(int dx, int dy, int dz) => ChunkSnapshot.Index(dx, dy, dz) - ChunkSnapshot.Index(0, 0, 0);

        private static int[] BuildOcclusionOffsets(int dx, int dy, int dz, int[] corners)
        {
            int uAxis = dx != 0 ? 1 : 0;
            int vAxis = dz != 0 ? 1 : 2;
            int[] offsets = new int[12];
            for (int corner = 0; corner < 4; corner++)
            {
                // +1 when this corner lies on the positive side of the face along each tangent axis, otherwise -1.
                (int ux, int uy, int uz) = AxisStep(uAxis, (corners[(corner * 3) + uAxis] * 2) - 1);
                (int vx, int vy, int vz) = AxisStep(vAxis, (corners[(corner * 3) + vAxis] * 2) - 1);
                offsets[corner * 3] = Step(dx + ux, dy + uy, dz + uz);
                offsets[(corner * 3) + 1] = Step(dx + vx, dy + vy, dz + vz);
                offsets[(corner * 3) + 2] = Step(dx + ux + vx, dy + uy + vy, dz + uz + vz);
            }

            return offsets;
        }
    }

    private sealed class MeshBuilder : IDisposable
    {
        private readonly float[] _positions = ArrayPool<float>.Shared.Rent(MaxVertices * 3);
        private readonly float[] _normals = ArrayPool<float>.Shared.Rent(MaxVertices * 3);
        private readonly float[] _texCoords = ArrayPool<float>.Shared.Rent(MaxVertices * 2);
        private readonly byte[] _colors = ArrayPool<byte>.Shared.Rent(MaxVertices * 4);
        private readonly byte[] _light = ArrayPool<byte>.Shared.Rent(MaxVertices * 2);
        private readonly ushort[] _indices = ArrayPool<ushort>.Shared.Rent(MaxVertices / 4 * 6);
        private int _vertexCount;
        private int _indexCount;

        public bool TryAddQuad(int x, int y, int z, Face face, Color tint, UvRect tile, ReadOnlySpan<int> ao)
        {
            if (_vertexCount + 4 > MaxVertices)
            {
                return false;
            }

            for (int corner = 0; corner < 4; corner++)
            {
                float shade = face.Shade * AoBrightness[ao[corner]];
                byte r = (byte)(tint.R * shade);
                byte g = (byte)(tint.G * shade);
                byte b = (byte)(tint.B * shade);

                int p = (_vertexCount + corner) * 3;
                _positions[p] = x + face.Corners[corner * 3];
                _positions[p + 1] = y + face.Corners[(corner * 3) + 1];
                _positions[p + 2] = z + face.Corners[(corner * 3) + 2];
                _normals[p] = face.Dx;
                _normals[p + 1] = face.Dy;
                _normals[p + 2] = face.Dz;

                int t = (_vertexCount + corner) * 2;
                _texCoords[t] = tile.U0 + ((tile.U1 - tile.U0) * Inset(face.CornerUvs[corner * 2]));
                _texCoords[t + 1] = tile.V0 + ((tile.V1 - tile.V0) * Inset(face.CornerUvs[(corner * 2) + 1]));

                int c = (_vertexCount + corner) * 4;
                _colors[c] = r;
                _colors[c + 1] = g;
                _colors[c + 2] = b;
                _colors[c + 3] = tint.A;

                // Light propagation will fill these; until then everything is open to the sky and nothing glows.
                int l = (_vertexCount + corner) * 2;
                _light[l] = MeshData.MaxLightLevel;
                _light[l + 1] = 0;
            }

            // Split the quad along the diagonal whose corners are darker in total. Splitting along the other one
            // makes a single dark corner bleed across a lopsided triangle.
            bool flip = ao[0] + ao[2] > ao[1] + ao[3];
            ushort first = (ushort)_vertexCount;
            ushort i0 = flip ? (ushort)(first + 1) : first;
            ushort i1 = flip ? (ushort)(first + 2) : (ushort)(first + 1);
            ushort i2 = flip ? (ushort)(first + 3) : (ushort)(first + 2);
            ushort i3 = flip ? first : (ushort)(first + 3);
            _indices[_indexCount++] = i0;
            _indices[_indexCount++] = i1;
            _indices[_indexCount++] = i2;
            _indices[_indexCount++] = i0;
            _indices[_indexCount++] = i2;
            _indices[_indexCount++] = i3;
            _vertexCount += 4;
            return true;
        }

        private static float Inset(float unit) => TileInset + (unit * (1f - (2f * TileInset)));

        public MeshData Build() => MeshData.CopyFrom(
            _positions.AsSpan(0, _vertexCount * 3),
            _normals.AsSpan(0, _vertexCount * 3),
            _texCoords.AsSpan(0, _vertexCount * 2),
            _colors.AsSpan(0, _vertexCount * 4),
            _light.AsSpan(0, _vertexCount * 2),
            _indices.AsSpan(0, _indexCount));

        public void Dispose()
        {
            ArrayPool<float>.Shared.Return(_positions);
            ArrayPool<float>.Shared.Return(_normals);
            ArrayPool<float>.Shared.Return(_texCoords);
            ArrayPool<byte>.Shared.Return(_colors);
            ArrayPool<byte>.Shared.Return(_light);
            ArrayPool<ushort>.Shared.Return(_indices);
        }
    }
}
