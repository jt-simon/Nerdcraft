// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Player;
using Nerdcraft.Application.Ports;

namespace Nerdcraft.Application.Tests.Support;

/// <summary>A thread-safe in-memory <see cref="IPlayerStore"/> that counts saves.</summary>
public sealed class InMemoryPlayerStore : IPlayerStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, SavedPlayer> _players = [];
    private int _saveCount;

    /// <summary>Number of saves made.</summary>
    public int SaveCount
    {
        get
        {
            lock (_gate)
            {
                return _saveCount;
            }
        }
    }

    public SavedPlayer? Load(string playerId)
    {
        lock (_gate)
        {
            return _players.GetValueOrDefault(playerId);
        }
    }

    public void Save(string playerId, SavedPlayer player)
    {
        lock (_gate)
        {
            _players[playerId] = player with { Slots = [.. player.Slots] };
            _saveCount++;
        }
    }
}
