// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Chat;

/// <summary>One line of the chat log, ready to draw.</summary>
/// <param name="Text">The text of the line.</param>
/// <param name="Kind">What the line is, which decides its color.</param>
/// <param name="Opacity">Opacity in (0, 1].</param>
public readonly record struct ChatLineView(string Text, ChatMessageKind Kind, float Opacity);

/// <summary>What a renderer draws for the chat.</summary>
/// <param name="Lines">The lines to show, oldest first, so the newest is drawn nearest the input line.</param>
/// <param name="Draft">The line being typed, without a cursor, or <see langword="null"/> while the box is closed.</param>
public readonly record struct ChatView(IReadOnlyList<ChatLineView> Lines, string? Draft);
