// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.World.Generation.ThirdParty;

namespace Nerdcraft.Domain.World.Generation;

/// <summary>Samples regional surface biomes from a world seed. Safe to share among generation workers.</summary>
public sealed class BiomeSampler
{
    private const int TemperatureSeedOffset = 1313;
    private const int MoistureSeedOffset = 1414;

    private static readonly (BiomeId Id, double Temperature, double Moisture)[] Definitions =
    [
        (BiomeId.Grassland, 0.50, 0.35),
        (BiomeId.Woodland, 0.50, 0.65),
    ];

    private readonly FastNoiseLite _temperature;
    private readonly FastNoiseLite _moisture;

    /// <summary>Creates a sampler for the given world seed.</summary>
    /// <param name="seed">The world's seed.</param>
    public BiomeSampler(int seed)
    {
        _temperature = CreateClimateField(unchecked(seed + TemperatureSeedOffset), scale: 1024f);
        _moisture = CreateClimateField(unchecked(seed + MoistureSeedOffset), scale: 512f);
    }

    /// <summary>Returns the base climate and regional surface biome regardless of loaded terrain.</summary>
    /// <param name="worldX">World X in blocks.</param>
    /// <param name="worldZ">World Z in blocks.</param>
    public BiomeSample Sample(int worldX, int worldZ)
    {
        float temperature = Math.Clamp((_temperature.GetNoise(worldX, worldZ) + 1f) / 2f, 0f, 1f);
        float moisture = Math.Clamp((_moisture.GetNoise(worldX, worldZ) + 1f) / 2f, 0f, 1f);
        return new BiomeSample(SelectBiome(temperature, moisture), temperature, moisture);
    }

    /// <summary>Returns the nearest biome in climate space, breaking ties by lower numeric biome ID.</summary>
    /// <remarks>Grassland and Woodland share a reference temperature, so moisture determines the boundary between them.</remarks>
    /// <param name="temperature">Relative temperature in [0, 1].</param>
    /// <param name="moisture">Relative moisture in [0, 1].</param>
    public static BiomeId SelectBiome(float temperature, float moisture)
    {
        BiomeId nearest = Definitions[0].Id;
        double nearestDistance = double.PositiveInfinity;
        foreach ((BiomeId id, double preferredTemperature, double preferredMoisture) in Definitions)
        {
            double temperatureDelta = temperature - preferredTemperature;
            double moistureDelta = moisture - preferredMoisture;
            double distance = (temperatureDelta * temperatureDelta) + (moistureDelta * moistureDelta);
            if (distance < nearestDistance || (distance == nearestDistance && id < nearest))
            {
                nearest = id;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    private static FastNoiseLite CreateClimateField(int seed, float scale)
    {
        FastNoiseLite noise = new(seed);
        noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        noise.SetFractalType(FastNoiseLite.FractalType.FBm);
        noise.SetFractalOctaves(2);
        noise.SetFrequency(1f / scale);
        return noise;
    }
}
