// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Chat;

/// <summary>One line in the chat log.</summary>
/// <param name="Text">The text of the line.</param>
/// <param name="Kind">What the line is.</param>
/// <param name="Time">When it was added, in seconds on <see cref="ChatBox.Time"/>.</param>
public sealed record ChatMessage(string Text, ChatMessageKind Kind, double Time);
