// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Domain.World;

/// <summary>
/// A world's clock, counted in simulation ticks. It reads no real clock: whoever runs the world advances it.
/// A day is <see cref="TicksPerDay"/> ticks, and tick 0 is a sunrise.
/// </summary>
/// <param name="Ticks">Ticks since the first sunrise.</param>
public readonly record struct WorldTime(long Ticks)
{
    /// <summary>Ticks in one day and night; 20 minutes at <see cref="Entities.PlayerMovement.TicksPerSecond"/>.</summary>
    public const long TicksPerDay = 24000;

    /// <summary>When a new world starts: shortly after sunrise.</summary>
    public static WorldTime NewWorld => new(1000);

    /// <summary>How far through the current day, from 0 up to but not including 1: 0 is sunrise, 0.25 noon, 0.5 sunset and 0.75 midnight.</summary>
    public float TimeOfDay => (((Ticks % TicksPerDay) + TicksPerDay) % TicksPerDay) / (float)TicksPerDay;

    /// <summary>The time <paramref name="ticks"/> later.</summary>
    /// <param name="ticks">How many ticks pass.</param>
    public WorldTime Advance(long ticks) => new(Ticks + ticks);
}
