// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Chat;

/// <summary>What a line in the chat log is, which decides how a renderer colors it.</summary>
public enum ChatMessageKind
{
    /// <summary>A message from the game, such as the result of a command.</summary>
    Info,

    /// <summary>A message that something went wrong, such as a command that could not run.</summary>
    Error,

    /// <summary>A line the player typed.</summary>
    Player,
}
