// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Ports;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Tests.Support;

/// <summary>An in-memory <see cref="IWorldClockStore"/>.</summary>
public sealed class InMemoryWorldClockStore : IWorldClockStore
{
    /// <summary>The stored time, or null when none was saved.</summary>
    public WorldTime? Time { get; set; }

    /// <summary>Number of saves made.</summary>
    public int SaveCount { get; private set; }

    public WorldTime? Load() => Time;

    public void Save(WorldTime time)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(time.Ticks, nameof(time));
        Time = time;
        SaveCount++;
    }
}
