// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Domain.World.Generation;

/// <summary>A regional surface biome selected from the base climate.</summary>
public enum BiomeId
{
    /// <summary>The temperate biome with the drier reference climate.</summary>
    Grassland = 0,

    /// <summary>The temperate biome with the wetter reference climate.</summary>
    Woodland = 1,
}
