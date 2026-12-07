// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Player;
using Nerdcraft.Domain.Items;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Commands;

/// <summary>What a command may read and change.</summary>
/// <param name="username">The name of the player who ran it, as <see cref="GameSettings.Username"/>.</param>
/// <param name="inventory">That player's hotbar.</param>
/// <param name="player">That player, who a command may move.</param>
/// <param name="bounds">The vertical extent of the world, which limits where a command may move the player.</param>
/// <param name="time">The world's clock when the command starts.</param>
public sealed class CommandContext(string username, Inventory inventory, LocalPlayer player, WorldBounds bounds, WorldTime time)
{
    /// <summary>The name of the player who ran the command.</summary>
    public string Username { get; } = username;

    /// <summary>The player's hotbar.</summary>
    public Inventory Inventory { get; } = inventory;

    /// <summary>The player, who a command may move.</summary>
    public LocalPlayer Player { get; } = player;

    /// <summary>The vertical extent of the world.</summary>
    public WorldBounds Bounds { get; } = bounds;

    /// <summary>The world's clock. A command that sets the time changes this, and the caller applies it afterwards.</summary>
    public WorldTime Time { get; set; } = time;
}
