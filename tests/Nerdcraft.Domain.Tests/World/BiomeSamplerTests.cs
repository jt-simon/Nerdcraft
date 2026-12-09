// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.World.Generation;

namespace Nerdcraft.Domain.Tests.World;

public class BiomeSamplerTests
{
    [Theory]
    [InlineData(0.35f, BiomeId.Grassland)]
    [InlineData(0.50f, BiomeId.Grassland)]
    [InlineData(0.65f, BiomeId.Woodland)]
    public void SelectBiome_ReferenceClimatesAndMidpoint_ReturnsNearestWithLowestIdOnTie(float moisture, BiomeId expected)
    {
        Assert.Equal(expected, BiomeSampler.SelectBiome(0.5f, moisture));
    }

    [Fact]
    public void Sample_FixedSeedRegion_ContainsBothBiomesWithNormalizedClimate()
    {
        BiomeSampler sampler = new(42);
        HashSet<BiomeId> biomes = [];
        for (int z = -512; z <= 512; z += 256)
        {
            for (int x = -512; x <= 512; x += 256)
            {
                BiomeSample sample = sampler.Sample(x, z);
                Assert.InRange(sample.Temperature, 0f, 1f);
                Assert.InRange(sample.Moisture, 0f, 1f);
                biomes.Add(sample.Biome);
            }
        }

        Assert.Contains(BiomeId.Grassland, biomes);
        Assert.Contains(BiomeId.Woodland, biomes);
    }

    [Fact]
    public void Sample_SameSeedAndDifferentQueryOrder_ReturnsSameSamples()
    {
        BiomeSampler first = new(int.MaxValue);
        BiomeSampler second = new(int.MaxValue);
        BiomeSample northwest = first.Sample(-650, -217);
        BiomeSample southeast = first.Sample(175, 301);

        Assert.Equal(southeast, second.Sample(175, 301));
        Assert.Equal(northwest, second.Sample(-650, -217));
    }

    [Fact]
    public void Sample_DifferentSeeds_ChangesBothClimateValues()
    {
        BiomeSample first = new BiomeSampler(42).Sample(175, 301);
        BiomeSample second = new BiomeSampler(43).Sample(175, 301);

        Assert.NotEqual(first.Temperature, second.Temperature);
        Assert.NotEqual(first.Moisture, second.Moisture);
    }
}
