// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Commands;

/// <summary>What running a command produced.</summary>
/// <param name="Success">False when the command could not do what was asked; the lines then say why.</param>
/// <param name="Lines">The text to show the player, one chat line each; never empty.</param>
public sealed record CommandResult(bool Success, IReadOnlyList<string> Lines);
