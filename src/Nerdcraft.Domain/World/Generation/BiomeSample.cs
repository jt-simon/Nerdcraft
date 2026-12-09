// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Domain.World.Generation;

/// <summary>The regional surface biome and base climate at a horizontal world coordinate.</summary>
/// <param name="Biome">The biome selected from the base climate, independent of elevation and surface material.</param>
/// <param name="Temperature">Relative temperature on a scale from 0 (coldest) to 1 (warmest).</param>
/// <param name="Moisture">Relative moisture on a scale from 0 (driest) to 1 (wettest).</param>
public readonly record struct BiomeSample(BiomeId Biome, float Temperature, float Moisture);
