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

    /// <summary>Tick of the day for "day": shortly after sunrise, as in a new world.</summary>
    public const long Day = 1000;

    /// <summary>Tick of the day for noon, when the sun is highest.</summary>
    public const long Noon = 6000;

    /// <summary>Tick of the day for "night": well after sunset, with the sky dark and the stars out.</summary>
    public const long Night = 14000;

    /// <summary>Tick of the day for midnight, when the sun is lowest.</summary>
    public const long Midnight = 18000;

    /// <summary>When a new world starts: shortly after sunrise.</summary>
    public static WorldTime NewWorld => new(1000);

    /// <summary>How far through the current day, from 0 up to but not including 1: 0 is sunrise, 0.25 noon, 0.5 sunset and 0.75 midnight.</summary>
    public float TimeOfDay => (((Ticks % TicksPerDay) + TicksPerDay) % TicksPerDay) / (float)TicksPerDay;

    /// <summary>The time <paramref name="ticks"/> later.</summary>
    /// <param name="ticks">How many ticks pass.</param>
    public WorldTime Advance(long ticks) => new(Ticks + ticks);

    /// <summary>The time at <paramref name="tickOfDay"/> on the same day as this one, so setting the time of day keeps the day count.</summary>
    /// <param name="tickOfDay">Ticks since that day's sunrise, from 0 up to but not including <see cref="TicksPerDay"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tickOfDay"/> is outside that range.</exception>
    public WorldTime AtTickOfDay(long tickOfDay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tickOfDay);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(tickOfDay, TicksPerDay);
        long startOfDay = Ticks - (((Ticks % TicksPerDay) + TicksPerDay) % TicksPerDay);
        return new WorldTime(startOfDay + tickOfDay);
    }
}
