// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.World.Generation.ThirdParty;

namespace Nerdcraft.Domain.World.Generation;

/// <summary>
/// Generates terrain from a 3D density field. Three 2D noises (continentalness, erosion and weirdness) are mapped
/// through splines to a target height, a roughness and a jaggedness for each column: continentalness runs from
/// ocean to inland, low erosion gives mountains and high erosion flat land, and weirdness is folded into peaks and
/// valleys. 3D noise scaled by the roughness then pushes the surface up and down, which makes cliffs and overhangs
/// where the roughness is high. Each exposed layer's material depends on its height: gravel on the deep seabed,
/// sand on the shallow seabed and beaches, grass over dirt in between, bare stone on high ground and snow on the
/// peaks. Each band edge is shifted by a little noise so the boundaries wander. <c>DirtDepth</c> (3) layers of the
/// matching material sit under each exposed block, over stone, with bedrock on the bottom layer of the world. Water
/// fills all open space up to <see cref="SeaLevel"/>. Caves are carved afterwards from 3D noise: large caverns,
/// winding tunnels and patches of thin noodle tunnels, which stay sealed below the surface except for occasional
/// openings, and never open up beside or below water.
/// The same seed and bounds always yield the same world.
/// </summary>
public sealed class DensityTerrainGenerator : ITerrainGenerator
{
    /// <summary>World Y of the water surface: water fills the terrain's open space up to and including this height. Caves carved afterwards stay dry.</summary>
    public const int SeaLevel = 0;

    private const int DirtDepth = 3;

    // Surface material bands, as surface heights. Each edge is moved by up to BandJitter blocks of noise.
    private const int DeepWaterDepth = 6; // Surfaces this far below sea level or deeper are gravel.
    private const int BeachHeight = 2; // Surfaces up to this far above sea level (and the shallow seabed) are sand.
    private const int RockLine = 26; // Surfaces from here up are bare stone.
    private const int SnowLine = 38; // Surfaces from here up are snow.
    private const float BandJitter = 3f;

    // FastNoiseLite spans about +/-0.96 where the terrain was tuned against noise spanning about +/-0.7.
    // Scaling by this keeps the same height statistics.
    private const float NoiseScale = 0.71f;

    // Splines are (input, output) points in rising input order, joined by straight lines and flat beyond the ends.
    // Target height by continentalness: deep ocean, coast, then inland plateaus.
    private static readonly (float In, float Out)[] BaseHeightSpline =
        [(-0.55f, -30f), (-0.3f, -20f), (-0.17f, -5f), (-0.1f, 1f), (0.02f, 5f), (0.3f, 8f), (0.6f, 18f)];

    // Blocks a full peak rises above the target height, by erosion: tall mountains where erosion is low, falling
    // off quickly to nearly nothing so that everywhere from middling erosion up is plains.
    private static readonly (float In, float Out)[] ReliefSpline =
        [(-0.5f, 110f), (-0.3f, 70f), (-0.12f, 24f), (0.02f, 4f), (0.5f, 2f)];

    // How much of the relief applies, by peaks-and-valleys (-1 is a valley floor, 1 a ridge).
    private static readonly (float In, float Out)[] PeakSpline =
        [(-1f, -0.1f), (-0.5f, 0f), (0.2f, 0.25f), (0.7f, 0.7f), (1f, 1f)];

    // The roughness of plains and coasts. More than this leaves no ground level: the noise then adds bumps everywhere.
    private const float CalmRoughness = 1f;

    // Largest distance, in blocks, that 3D noise can move the surface, by erosion. High values make overhangs.
    private static readonly (float In, float Out)[] RoughnessSpline =
        [(-0.4f, 24f), (-0.15f, 14f), (0.02f, CalmRoughness), (0.5f, CalmRoughness)];

    // The shape noise rarely nears +/-1. This stretches it so the surface folds over into overhangs where rough.
    private const float ShapeNoiseGain = 2f;

    private const float MaxJaggedHeight = 24f; // Extra height of the sharpest peaks.

    private const int ContinentSeedOffset = 101;
    private const int ErosionSeedOffset = 202;
    private const int WeirdnessSeedOffset = 303;
    private const int BandSeedOffset = 707;
    private const int CavernSeedOffset = 404;
    private const int TunnelASeedOffset = 505;
    private const int TunnelBSeedOffset = 606;
    private const int ShapeSeedOffset = 808;
    private const int JaggedSeedOffset = 909;
    private const int NoodleASeedOffset = 1010;
    private const int NoodleBSeedOffset = 1111;
    private const int NoodleMaskSeedOffset = 1212;

    // The 3D noise, for both the terrain shape and caves, is sampled on a lattice every LatticeStep blocks and interpolated, which is about 64 times
    // cheaper than sampling every block and stays continuous across chunk borders because the lattice is aligned
    // to world coordinates (chunk origins are multiples of LatticeStep).
    private const int LatticeShift = 2;
    private const int LatticeStep = 1 << LatticeShift;
    private const int LatticePoints = (Chunk.Size / LatticeStep) + 1;
    private const int ShapeLatticePointsY = LatticePoints + 2; // Two cells above the chunk, to see what covers its top blocks.
    private const int LookAbove = OpeningDepth; // Blocks above a chunk that decide the materials and cave roofs of its top blocks.
    private const int FloodPointsXZ = LatticePoints + 2; // The chunk's lattice plus one cell on each side, to see its neighbors.
    private const int NoWater = int.MaxValue;
    private const int CaveFloorMargin = 3; // Blocks within this distance above the world's bottom are never carved.
    private const float CavernThreshold = 0.55f; // A cavern is where its noise exceeds this.
    private const float TunnelWidth = 0.09f; // A tunnel is where both tunnel noises are within this of zero.
    private const float NoodleWidth = 0.07f; // As TunnelWidth, for the thinner noodle tunnels.
    private const float NoodleMaskThreshold = 0.25f; // Noodle tunnels only occur where the mask noise exceeds this.
    private const int OpeningDepth = 8; // Within this many blocks of the surface, carving needs a stronger signal.
    private const float OpeningStrictness = 0.85f; // The score a block exactly at the surface needs to be carved.

    private readonly WorldBounds _bounds;

    // Configured once in the constructor and never changed afterwards, so workers may share them: GetNoise only reads.
    private readonly FastNoiseLite _continent;
    private readonly FastNoiseLite _erosion;
    private readonly FastNoiseLite _weirdness;
    private readonly FastNoiseLite _jagged;
    private readonly FastNoiseLite _shape;
    private readonly FastNoiseLite _bands;
    private readonly FastNoiseLite _caverns;
    private readonly FastNoiseLite _tunnelsA;
    private readonly FastNoiseLite _tunnelsB;
    private readonly FastNoiseLite _noodlesA;
    private readonly FastNoiseLite _noodlesB;
    private readonly FastNoiseLite _noodleMask;

    // Highest block Y any column can reach, assuming full-range noise; chunks above it are all air.
    private readonly int _maxSurface;

    /// <summary>Creates a generator for one world.</summary>
    /// <param name="seed">Seed for the noise; different seeds give different terrain.</param>
    /// <param name="bounds">Vertical extent of the world; the bottom layer is bedrock and nothing generates outside it.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bounds"/> has <c>MaxY</c> not above <c>MinY</c>.</exception>
    public DensityTerrainGenerator(int seed, WorldBounds bounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bounds.MaxY, bounds.MinY);
        _bounds = bounds;
        _continent = CreateLayer(seed + ContinentSeedOffset, scale: 1000f, octaves: 3);
        _erosion = CreateLayer(seed + ErosionSeedOffset, scale: 600f, octaves: 2);
        _weirdness = CreateLayer(seed + WeirdnessSeedOffset, scale: 400f, octaves: 3);
        _jagged = CreateLayer(seed + JaggedSeedOffset, scale: 48f, octaves: 3);
        _shape = CreateVolumeLayer(seed + ShapeSeedOffset, scale: 44f, octaves: 3);
        _bands = CreateLayer(seed + BandSeedOffset, scale: 40f, octaves: 2);
        _caverns = CreateVolumeLayer(seed + CavernSeedOffset, scale: 55f, octaves: 2);
        _tunnelsA = CreateVolumeLayer(seed + TunnelASeedOffset, scale: 48f, octaves: 1);
        _tunnelsB = CreateVolumeLayer(seed + TunnelBSeedOffset, scale: 48f, octaves: 1);
        _noodlesA = CreateVolumeLayer(seed + NoodleASeedOffset, scale: 26f, octaves: 1);
        _noodlesB = CreateVolumeLayer(seed + NoodleBSeedOffset, scale: 26f, octaves: 1);
        _noodleMask = CreateVolumeLayer(seed + NoodleMaskSeedOffset, scale: 90f, octaves: 1);
        float highestTarget = BaseHeightSpline[^1].Out + ReliefSpline[0].Out + MaxJaggedHeight + RoughnessSpline[0].Out;
        _maxSurface = Math.Min((int)MathF.Ceiling(highestTarget), bounds.MaxY);
    }

    /// <inheritdoc/>
    public void Generate(ChunkPosition position, Span<BlockId> blocks)
        => GenerateColumn(position.X, position.Z, position.Y, position.Y, blocks);

    /// <inheritdoc/>
    /// <remarks>Works out each column's shape from the 2D noises once and reuses it for every row, which is most of the cost of a chunk.</remarks>
    public void GenerateColumn(int chunkX, int chunkZ, int minChunkY, int maxChunkY, Span<BlockId> blocks)
    {
        if (maxChunkY < minChunkY)
        {
            return;
        }

        int rows = maxChunkY - minChunkY + 1;
        blocks[..(rows * Chunk.Volume)].Clear();
        // The bottom two layers always generate, even in a world whose floor is above all the terrain.
        int lowestSolidTop = _bounds.MinY + 1;
        if ((minChunkY << Chunk.SizeShift) > Math.Max(_maxSurface, lowestSolidTop))
        {
            return;
        }

        int originX = chunkX << Chunk.SizeShift;
        int originZ = chunkZ << Chunk.SizeShift;
        Span<ColumnShape> shapes = stackalloc ColumnShape[Chunk.Size * Chunk.Size];
        Span<float> jitters = stackalloc float[shapes.Length];
        float highestTerrain = Math.Max(SeaLevel, lowestSolidTop); // Nothing, water included, generates above this.
        for (int z = 0; z < Chunk.Size; z++)
        {
            for (int x = 0; x < Chunk.Size; x++)
            {
                int column = (z * Chunk.Size) + x;
                shapes[column] = ShapeAt(originX + x, originZ + z);
                highestTerrain = MathF.Max(highestTerrain, shapes[column].Target + shapes[column].Roughness);
                jitters[column] = Sample(_bands, originX + x, originZ + z) * (BandJitter / 0.7f);
            }
        }

        Span<int> protectedFrom = stackalloc int[shapes.Length];
        protectedFrom.Fill(NoWater);
        if ((minChunkY << Chunk.SizeShift) <= SeaLevel)
        {
            FindWaterProtection(originX, originZ, shapes, protectedFrom);
        }

        Span<byte> depths = stackalloc byte[Chunk.Volume];
        for (int row = 0; row < rows; row++)
        {
            BlockPosition origin = new(originX, (minChunkY + row) << Chunk.SizeShift, originZ);
            if (origin.Y > highestTerrain)
            {
                break; // Rows above are all air, and already cleared.
            }

            Span<BlockId> rowBlocks = blocks.Slice(row * Chunk.Volume, Chunk.Volume);
            FillRow(origin, shapes, jitters, rowBlocks, depths);
            CarveCaves(origin, depths, protectedFrom, rowBlocks);
        }
    }

    // Fills one chunk row: bedrock, then for each solid block the top, filler or stone material according to how far
    // it is below open space, and water in open space up to sea level. Also records that distance for every block,
    // up to LookAbove.
    private void FillRow(
        BlockPosition origin, ReadOnlySpan<ColumnShape> shapes, ReadOnlySpan<float> jitters, Span<BlockId> blocks, Span<byte> depths)
    {
        // The shape noise only matters if some block here is within the roughness of its column's target height.
        int highestRead = origin.Y + Chunk.Size - 1 + LookAbove;
        bool surfacePossible = false;
        foreach (ColumnShape shape in shapes)
        {
            if (origin.Y <= shape.Target + shape.Roughness && highestRead >= shape.Target - shape.Roughness)
            {
                surfacePossible = true;
                break;
            }
        }

        Span<float> lattice = stackalloc float[LatticePoints * LatticePoints * ShapeLatticePointsY];
        if (surfacePossible)
        {
            SampleLattice(_shape, origin, lattice);
        }

        int waterTop = Math.Min(SeaLevel, _bounds.MaxY);
        for (int z = 0; z < Chunk.Size; z++)
        {
            for (int x = 0; x < Chunk.Size; x++)
            {
                int column = (z * Chunk.Size) + x;
                ColumnShape shape = shapes[column];
                int cover = LookAbove; // Solid blocks between this one and open space above, up to LookAbove.
                for (int y = Chunk.Size - 1 + LookAbove; y >= 0; y--)
                {
                    int worldY = origin.Y + y;
                    bool solid = IsTerrain(worldY, shape, surfacePossible ? Interpolate(lattice, x, y, z) : 0f);
                    if (y < Chunk.Size)
                    {
                        depths[Chunk.Index(x, y, z)] = (byte)cover;
                    }

                    if (y < Chunk.Size && worldY >= _bounds.MinY)
                    {
                        if (worldY == _bounds.MinY)
                        {
                            blocks[Chunk.Index(x, y, z)] = BlockTypes.Bedrock;
                        }
                        else if (solid)
                        {
                            blocks[Chunk.Index(x, y, z)] = Material(worldY, cover, jitters[column]);
                        }
                        else if (worldY <= waterTop)
                        {
                            blocks[Chunk.Index(x, y, z)] = BlockTypes.Water;
                        }
                    }

                    cover = solid ? Math.Min(cover + 1, LookAbove) : 0;
                }
            }
        }
    }

    // Works out, for each column of a chunk, the lowest height caves must leave alone (NoWater when there is none):
    // OpeningDepth below the lowest water in the column or in the four columns beside it, some of which belong to
    // neighboring chunks. Up to sea level, carving from there would open the seabed or leave water standing by air.
    private void FindWaterProtection(int originX, int originZ, ReadOnlySpan<ColumnShape> shapes, Span<int> protectedFrom)
    {
        const int Side = Chunk.Size + 2; // The chunk's columns with a border one column wide.
        Span<ColumnShape> around = stackalloc ColumnShape[Side * Side];
        float lowestPossible = float.MaxValue;
        for (int z = -1; z <= Chunk.Size; z++)
        {
            for (int x = -1; x <= Chunk.Size; x++)
            {
                bool outsideX = x is -1 or Chunk.Size;
                bool outsideZ = z is -1 or Chunk.Size;
                if (outsideX && outsideZ)
                {
                    continue; // A corner touches no column of the chunk.
                }

                ColumnShape shape = outsideX || outsideZ ? ShapeAt(originX + x, originZ + z) : shapes[(z * Chunk.Size) + x];
                around[((z + 1) * Side) + x + 1] = shape;
                lowestPossible = MathF.Min(lowestPossible, shape.Target - shape.Roughness);
            }
        }

        if (lowestPossible > SeaLevel || _bounds.MinY + 2 > SeaLevel)
        {
            return; // The ground is above sea level everywhere here.
        }

        // The shape noise at the lattice points the search reads, each sampled when first needed (NaN until then).
        int baseY = (Math.Max((int)MathF.Floor(lowestPossible), _bounds.MinY + 2) >> LatticeShift) << LatticeShift;
        int pointsY = ((SeaLevel - baseY) / LatticeStep) + 2;
        Span<float> lattice = stackalloc float[FloodPointsXZ * FloodPointsXZ * pointsY];
        lattice.Fill(float.NaN);

        Span<int> water = stackalloc int[around.Length];
        water.Fill(NoWater);
        for (int z = -1; z <= Chunk.Size; z++)
        {
            for (int x = -1; x <= Chunk.Size; x++)
            {
                if (x is -1 or Chunk.Size && z is -1 or Chunk.Size)
                {
                    continue;
                }

                int index = ((z + 1) * Side) + x + 1;
                water[index] = LowestWater(originX, originZ, x, z, around[index], baseY, lattice);
            }
        }

        for (int z = 0; z < Chunk.Size; z++)
        {
            for (int x = 0; x < Chunk.Size; x++)
            {
                int index = ((z + 1) * Side) + x + 1;
                int lowest = Math.Min(water[index], Math.Min(
                    Math.Min(water[index - 1], water[index + 1]), Math.Min(water[index - Side], water[index + Side])));
                if (lowest != NoWater)
                {
                    protectedFrom[(z * Chunk.Size) + x] = lowest - OpeningDepth;
                }
            }
        }
    }

    // World Y of the lowest water in a column, or NoWater: the lowest open block of the terrain at or below sea level.
    // The column is given relative to the chunk's origin and may lie one block outside the chunk.
    private int LowestWater(int originX, int originZ, int x, int z, ColumnShape shape, int baseY, Span<float> lattice)
    {
        // Everything below Target - Roughness is solid, so the search starts there.
        int start = (int)MathF.Max(MathF.Floor(shape.Target - shape.Roughness), _bounds.MinY + 2);
        Span<float> cell = stackalloc float[8];
        int cellJ = -1;
        int i = (x + LatticeStep) / LatticeStep;
        int k = (z + LatticeStep) / LatticeStep;
        for (int y = start; y <= Math.Min(SeaLevel, _bounds.MaxY); y++)
        {
            int j = (y - baseY) / LatticeStep;
            if (j != cellJ)
            {
                cellJ = j;
                for (int corner = 0; corner < cell.Length; corner++)
                {
                    int ci = i + (corner & 1);
                    int cj = j + ((corner >> 1) & 1);
                    int ck = k + ((corner >> 2) & 1);
                    ref float point = ref lattice[(((cj * FloodPointsXZ) + ck) * FloodPointsXZ) + ci];
                    if (float.IsNaN(point))
                    {
                        point = _shape.GetNoise(
                            originX + ((ci - 1) * LatticeStep), baseY + (cj * LatticeStep), originZ + ((ck - 1) * LatticeStep));
                    }

                    cell[corner] = point;
                }
            }

            float noise = InterpolateCell(
                cell,
                ((x + LatticeStep) % LatticeStep) / (float)LatticeStep,
                ((y - baseY) % LatticeStep) / (float)LatticeStep,
                ((z + LatticeStep) % LatticeStep) / (float)LatticeStep);
            if (!IsTerrain(y, shape, noise))
            {
                return y;
            }
        }

        return NoWater;
    }

    // Whether the terrain, before caves, is solid at a height in a column, given the shape noise there. The lowest
    // layer above bedrock is always solid and nothing is solid above the world.
    private bool IsTerrain(int worldY, ColumnShape shape, float noise)
    {
        if (worldY > _bounds.MaxY)
        {
            return false;
        }

        float push = shape.Roughness * Math.Clamp(noise * ShapeNoiseGain, -1f, 1f);
        return worldY <= _bounds.MinY + 1 || shape.Target - worldY + push > 0f;
    }

    /// <summary>
    /// World Y of the topmost solid block of the terrain, before caves, in the column at the given world X and Z,
    /// relative to sea level at Y = 0. Blocks below it may be open, under an overhang, and a cave may have carved
    /// the block itself. Always in [<c>MinY + 1</c>, <c>MaxY</c>] so bedrock stays below the surface.
    /// </summary>
    public int SurfaceHeight(int worldX, int worldZ)
    {
        ColumnShape shape = ShapeAt(worldX, worldZ);
        int chunkOriginX = (worldX >> Chunk.SizeShift) << Chunk.SizeShift;
        int chunkOriginZ = (worldZ >> Chunk.SizeShift) << Chunk.SizeShift;
        int localX = worldX - chunkOriginX;
        int localZ = worldZ - chunkOriginZ;

        // Nothing above Target + Roughness is solid, so the scan starts there.
        int y = Math.Clamp((int)MathF.Ceiling(shape.Target + shape.Roughness), _bounds.MinY + 1, _bounds.MaxY);
        Span<float> cell = stackalloc float[8];
        int cellY = int.MinValue;
        while (true)
        {
            int baseY = (y >> LatticeShift) << LatticeShift;
            if (baseY != cellY)
            {
                cellY = baseY;
                SampleCell(_shape, chunkOriginX + (localX & -LatticeStep), cellY, chunkOriginZ + (localZ & -LatticeStep), cell);
            }

            float noise = InterpolateCell(
                cell, (localX % LatticeStep) / (float)LatticeStep, (y - cellY) / (float)LatticeStep, (localZ % LatticeStep) / (float)LatticeStep);
            if (IsTerrain(y, shape, noise))
            {
                return y;
            }

            y--;
        }
    }

    // Maps the 2D noises through the splines to a column's target height and roughness.
    private ColumnShape ShapeAt(int worldX, int worldZ)
    {
        float continent = Sample(_continent, worldX, worldZ);
        float erosion = Sample(_erosion, worldX, worldZ);

        // Folds weirdness into peaks and valleys: -1 where it is zero, rising to 1 at +/-2/3 and falling beyond.
        float weirdness = _weirdness.GetNoise(worldX, worldZ);
        float peaks = 1f - MathF.Abs((3f * MathF.Abs(weirdness)) - 2f);
        peaks = Math.Clamp(peaks, -1f, 1f);

        float inland = SmoothStep(-0.15f, 0.15f, continent); // Mountains fade out toward the coast.
        float target = Evaluate(BaseHeightSpline, continent) + (Evaluate(ReliefSpline, erosion) * Evaluate(PeakSpline, peaks) * inland);

        float jaggedness = inland * SmoothStep(0.05f, -0.35f, erosion) * SmoothStep(0.35f, 0.9f, peaks);
        if (jaggedness > 0f)
        {
            // Only ever raises the ground, so the target minus the roughness stays a lower bound of the surface.
            target += jaggedness * MaxJaggedHeight * MathF.Abs(_jagged.GetNoise(worldX, worldZ));
        }

        // Low near the coast, so beaches stay level.
        float roughness = CalmRoughness + ((Evaluate(RoughnessSpline, erosion) - CalmRoughness) * inland);
        return new ColumnShape(target, roughness);
    }

    private static float Evaluate(ReadOnlySpan<(float In, float Out)> spline, float input)
    {
        if (input <= spline[0].In)
        {
            return spline[0].Out;
        }

        for (int i = 1; i < spline.Length; i++)
        {
            if (input <= spline[i].In)
            {
                (float fromIn, float fromOut) = spline[i - 1];
                return Lerp(fromOut, spline[i].Out, (input - fromIn) / (spline[i].In - fromIn));
            }
        }

        return spline[^1].Out;
    }

    // The material of a solid block with the given number of solid blocks between it and open space above.
    private static BlockId Material(int worldY, int cover, float jitter)
    {
        if (cover > DirtDepth)
        {
            return BlockTypes.Stone;
        }

        // The exposed block's height picks the band, so the layers under it always match it.
        (BlockId top, BlockId filler) = SurfaceMaterials(worldY + cover - jitter);
        return cover == 0 ? top : filler;
    }

    // The exposed block and the layers under it at a height. Bands are checked from the top down; the caller moves
    // the height by band noise so the boundaries are not flat contour lines.
    private static (BlockId Top, BlockId Filler) SurfaceMaterials(float height)
    {
        if (height >= SnowLine)
        {
            return (BlockTypes.Snow, BlockTypes.Stone);
        }

        if (height >= RockLine)
        {
            return (BlockTypes.Stone, BlockTypes.Stone);
        }

        if (height <= SeaLevel - DeepWaterDepth)
        {
            return (BlockTypes.Gravel, BlockTypes.Gravel);
        }

        if (height <= SeaLevel + BeachHeight)
        {
            return (BlockTypes.Sand, BlockTypes.Sand);
        }

        return (BlockTypes.Grass, BlockTypes.Dirt);
    }

    // Turns blocks to air where the cave noise is strong enough. Each block gets a score in (0, 1] from the cavern,
    // tunnel and noodle noise (0 means "not cave"); it is carved when the score beats a bar that is 0 deep underground
    // and rises to OpeningStrictness at the surface. So caves are solid-roofed except where the noise is at its very
    // strongest. Depths and protectedFrom come from FillRow and FindWaterProtection.
    private void CarveCaves(BlockPosition origin, ReadOnlySpan<byte> depths, ReadOnlySpan<int> protectedFrom, Span<BlockId> blocks)
    {
        int lowestCarved = _bounds.MinY + CaveFloorMargin;
        if (origin.Y + Chunk.Size - 1 < lowestCarved)
        {
            return;
        }

        const int Points = LatticePoints * LatticePoints * LatticePoints;
        Span<float> caverns = stackalloc float[Points];
        Span<float> tunnelsA = stackalloc float[Points];
        Span<float> tunnelsB = stackalloc float[Points];
        Span<float> noodleMask = stackalloc float[Points];
        Span<float> noodlesA = stackalloc float[Points];
        Span<float> noodlesB = stackalloc float[Points];
        SampleLattice(_caverns, origin, caverns);
        SampleLattice(_tunnelsA, origin, tunnelsA);
        SampleLattice(_tunnelsB, origin, tunnelsB);
        SampleLattice(_noodleMask, origin, noodleMask);

        // Interpolated values never leave the range of the lattice values around them, so a chunk whose lattice
        // shows no cavern above the threshold and no place where both tunnel noises can be near zero has no cave.
        bool cavernPossible = Range(caverns).Max > CavernThreshold;
        bool tunnelPossible = NearZeroPossible(tunnelsA, TunnelWidth) && NearZeroPossible(tunnelsB, TunnelWidth);
        bool noodlePossible = Range(noodleMask).Max > NoodleMaskThreshold;
        if (noodlePossible)
        {
            SampleLattice(_noodlesA, origin, noodlesA);
            SampleLattice(_noodlesB, origin, noodlesB);
            noodlePossible = NearZeroPossible(noodlesA, NoodleWidth) && NearZeroPossible(noodlesB, NoodleWidth);
        }

        if (!cavernPossible && !tunnelPossible && !noodlePossible)
        {
            return;
        }

        for (int z = 0; z < Chunk.Size; z++)
        {
            for (int x = 0; x < Chunk.Size; x++)
            {
                int protectedY = protectedFrom[(z * Chunk.Size) + x];
                for (int y = Math.Max(lowestCarved - origin.Y, 0); y < Chunk.Size; y++)
                {
                    ref BlockId block = ref blocks[Chunk.Index(x, y, z)];
                    int worldY = origin.Y + y;
                    if (block.IsAir || block == BlockTypes.Water || (worldY >= protectedY && worldY <= SeaLevel))
                    {
                        continue;
                    }

                    int depth = depths[Chunk.Index(x, y, z)];
                    float bar = depth >= OpeningDepth ? 0f : OpeningStrictness * (1f - ((float)depth / OpeningDepth));

                    float score = (Interpolate(caverns, x, y, z) - CavernThreshold) / (1f - CavernThreshold);
                    score = MathF.Max(score, TunnelScore(tunnelsA, tunnelsB, TunnelWidth, x, y, z));
                    if (noodlePossible && Interpolate(noodleMask, x, y, z) > NoodleMaskThreshold)
                    {
                        score = MathF.Max(score, TunnelScore(noodlesA, noodlesB, NoodleWidth, x, y, z));
                    }

                    if (score > 0f && score > bar)
                    {
                        block = BlockId.Air;
                    }
                }
            }
        }
    }

    // A tunnel runs where two noises are both near zero: 1 on its center line, 0 or less outside it.
    private static float TunnelScore(ReadOnlySpan<float> a, ReadOnlySpan<float> b, float width, int x, int y, int z)
        => 1f - (MathF.Max(MathF.Abs(Interpolate(a, x, y, z)), MathF.Abs(Interpolate(b, x, y, z))) / width);

    private static bool NearZeroPossible(ReadOnlySpan<float> lattice, float width)
    {
        (float min, float max) = Range(lattice);
        return min < width && max > -width;
    }

    private static (float Min, float Max) Range(ReadOnlySpan<float> values)
    {
        float min = values[0];
        float max = values[0];
        foreach (float value in values)
        {
            min = MathF.Min(min, value);
            max = MathF.Max(max, value);
        }

        return (min, max);
    }

    // Samples a noise at every lattice point of the chunk, LatticeStep blocks apart, in world coordinates: LatticePoints
    // along X and Z, and as many along Y as the lattice's length holds.
    private static void SampleLattice(FastNoiseLite noise, BlockPosition origin, Span<float> lattice)
    {
        for (int j = 0; j < lattice.Length / (LatticePoints * LatticePoints); j++)
        {
            for (int k = 0; k < LatticePoints; k++)
            {
                for (int i = 0; i < LatticePoints; i++)
                {
                    lattice[LatticeIndex(i, j, k)] = noise.GetNoise(
                        origin.X + (i * LatticeStep),
                        origin.Y + (j * LatticeStep),
                        origin.Z + (k * LatticeStep));
                }
            }
        }
    }

    // Trilinear interpolation of a sampled lattice at a chunk-local block coordinate.
    private static float Interpolate(ReadOnlySpan<float> lattice, int x, int y, int z)
    {
        int i = x / LatticeStep;
        int j = y / LatticeStep;
        int k = z / LatticeStep;
        float fx = (x % LatticeStep) / (float)LatticeStep;
        float fy = (y % LatticeStep) / (float)LatticeStep;
        float fz = (z % LatticeStep) / (float)LatticeStep;

        float x00 = Lerp(lattice[LatticeIndex(i, j, k)], lattice[LatticeIndex(i + 1, j, k)], fx);
        float x10 = Lerp(lattice[LatticeIndex(i, j + 1, k)], lattice[LatticeIndex(i + 1, j + 1, k)], fx);
        float x01 = Lerp(lattice[LatticeIndex(i, j, k + 1)], lattice[LatticeIndex(i + 1, j, k + 1)], fx);
        float x11 = Lerp(lattice[LatticeIndex(i, j + 1, k + 1)], lattice[LatticeIndex(i + 1, j + 1, k + 1)], fx);
        return Lerp(Lerp(x00, x10, fy), Lerp(x01, x11, fy), fz);
    }

    private static int LatticeIndex(int i, int j, int k) => (((j * LatticePoints) + k) * LatticePoints) + i;

    // Samples a noise at the eight corners of one lattice cell, for InterpolateCell. Corner bits are X, Y, Z from the lowest.
    private static void SampleCell(FastNoiseLite noise, int worldX, int worldY, int worldZ, Span<float> cell)
    {
        for (int corner = 0; corner < cell.Length; corner++)
        {
            cell[corner] = noise.GetNoise(
                worldX + ((corner & 1) * LatticeStep),
                worldY + (((corner >> 1) & 1) * LatticeStep),
                worldZ + (((corner >> 2) & 1) * LatticeStep));
        }
    }

    private static float InterpolateCell(ReadOnlySpan<float> cell, float fx, float fy, float fz)
    {
        float x00 = Lerp(cell[0], cell[1], fx);
        float x10 = Lerp(cell[2], cell[3], fx);
        float x01 = Lerp(cell[4], cell[5], fx);
        float x11 = Lerp(cell[6], cell[7], fx);
        return Lerp(Lerp(x00, x10, fy), Lerp(x01, x11, fy), fz);
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private static FastNoiseLite CreateVolumeLayer(int seed, float scale, int octaves)
    {
        FastNoiseLite noise = new(seed);
        noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        noise.SetRotationType3D(FastNoiseLite.RotationType3D.ImproveXZPlanes); // Y is up: keeps horizontal slices free of grid artifacts.
        noise.SetFractalType(octaves > 1 ? FastNoiseLite.FractalType.FBm : FastNoiseLite.FractalType.None);
        noise.SetFractalOctaves(octaves);
        noise.SetFrequency(1f / scale);
        return noise;
    }

    private static FastNoiseLite CreateLayer(int seed, float scale, int octaves)
    {
        FastNoiseLite noise = new(seed);
        noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        noise.SetFractalType(FastNoiseLite.FractalType.FBm);
        noise.SetFractalOctaves(octaves);
        noise.SetFrequency(1f / scale);
        return noise;
    }

    private static float Sample(FastNoiseLite noise, int worldX, int worldZ) => noise.GetNoise(worldX, worldZ) * NoiseScale;

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    // A column's shape: the height the surface is pulled toward, and how far 3D noise can move it from there.
    private readonly record struct ColumnShape(float Target, float Roughness);
}
