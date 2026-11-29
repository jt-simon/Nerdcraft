// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Player;

namespace Nerdcraft.Application.Ports;

/// <summary>
/// Durable storage for the players of one world. Each world has its own store, so nothing about a player is shared between worlds.
/// </summary>
public interface IPlayerStore
{
    /// <summary>
    /// Reads one player. Blocks the calling thread while it reads, so do not call it every frame. Safe to call from any thread.
    /// Sees every earlier <see cref="Save"/> from any thread, even one not yet written to disk.
    /// </summary>
    /// <param name="playerId">Who to read; ids are compared exactly, including case.</param>
    /// <returns>The latest save of this player, or null when none was ever saved.</returns>
    /// <exception cref="InvalidDataException">The stored player is unreadable. A caller must not treat this as a new player, which would overwrite it.</exception>
    /// <exception cref="IOException">Storage cannot be read.</exception>
    SavedPlayer? Load(string playerId);

    /// <summary>
    /// Stores a player, replacing any earlier save with the same id. Safe to call from any thread. Copies <paramref name="player"/>
    /// and returns without waiting for the disk, so the caller may reuse its slot list. When one id is saved twice, the later call wins.
    /// </summary>
    /// <remarks>
    /// A player save is a commit point. An implementation that also stores the world's chunks may, once it is used for players, write
    /// chunk edits (<see cref="IChunkStore.Save"/>) only together with the next player save, so that after a crash the players and the
    /// blocks agree. A caller therefore saves the player after saving edited chunks, even when the player has not changed.
    /// </remarks>
    /// <param name="playerId">Who is saved.</param>
    /// <param name="player">What to store.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="player"/> cannot be stored: it does not have <see cref="Domain.Items.Inventory.SlotCount"/> slots, its
    /// selected slot or a stack count is out of range, or its position or look is not finite.
    /// </exception>
    /// <exception cref="Exception">Rethrows the failure that stopped an earlier write, for example a full disk.</exception>
    void Save(string playerId, SavedPlayer player);
}
