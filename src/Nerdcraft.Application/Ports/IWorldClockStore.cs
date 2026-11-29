// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Ports;

/// <summary>Durable storage for the clock of one world. Each world has its own store.</summary>
public interface IWorldClockStore
{
    /// <summary>
    /// Reads the world's time. Blocks the calling thread while it reads, so do not call it every frame. Safe to call from any thread.
    /// Sees every earlier <see cref="Save"/> from any thread, even one not yet written to disk.
    /// </summary>
    /// <returns>The latest saved time, or null when none was ever saved.</returns>
    /// <exception cref="InvalidDataException">The stored time is unreadable.</exception>
    /// <exception cref="IOException">Storage cannot be read.</exception>
    WorldTime? Load();

    /// <summary>
    /// Stores the world's time, replacing any earlier one. Safe to call from any thread, and returns without waiting for the disk.
    /// </summary>
    /// <remarks>
    /// An implementation that holds chunk edits back until a player save (see <see cref="IPlayerStore.Save"/>) may hold the time
    /// back with them. A caller that also has a player store therefore saves the player after saving the time.
    /// </remarks>
    /// <param name="time">The time to store.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="time"/> has a negative tick count.</exception>
    /// <exception cref="Exception">Rethrows the failure that stopped an earlier write, for example a full disk.</exception>
    void Save(WorldTime time);
}
