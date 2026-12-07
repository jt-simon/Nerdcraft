// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Input;
using Nerdcraft.Application.Ui;

namespace Nerdcraft.Application.Chat;

/// <summary>The chat box: the line being typed and the log of recent messages. Not thread-safe; use it from the update thread.</summary>
public sealed class ChatBox
{
    /// <summary>The most characters a line may have.</summary>
    public const int MaxDraftLength = 256;

    /// <summary>The most messages kept; the oldest are dropped first.</summary>
    public const int MaxMessages = 100;

    private readonly List<ChatMessage> _messages = [];

    /// <summary>Whether the player is typing a line.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The line being typed; empty while the box is closed.</summary>
    public string Draft { get; private set; } = string.Empty;

    /// <summary>Real seconds since the box was created, as counted by <see cref="Advance"/>. Messages are stamped with it.</summary>
    public double Time { get; private set; }

    /// <summary>The kept messages, oldest first.</summary>
    public IReadOnlyList<ChatMessage> Messages => _messages;

    /// <summary>Moves <see cref="Time"/> forward.</summary>
    /// <param name="seconds">Real seconds since the previous call.</param>
    public void Advance(double seconds) => Time += seconds;

    /// <summary>Starts a line. Does nothing to the log.</summary>
    /// <param name="prefix">What the line starts with, such as <c>/</c>; at most <see cref="MaxDraftLength"/> characters.</param>
    public void Open(string prefix = "")
    {
        IsOpen = true;
        Draft = prefix;
    }

    /// <summary>Discards the line being typed and closes the box.</summary>
    public void Close()
    {
        IsOpen = false;
        Draft = string.Empty;
    }

    /// <summary>
    /// Applies one frame of typing to the line, using <see cref="InputState.TypedText"/>, <see cref="InputState.Backspace"/> and
    /// <see cref="InputState.Submit"/>. Does nothing while the box is closed.
    /// </summary>
    /// <param name="input">This frame's input.</param>
    /// <returns>The finished line, as typed, when Submit was pressed (the box closes); otherwise <see langword="null"/>.</returns>
    public string? Update(InputState input)
    {
        if (!IsOpen)
        {
            return null;
        }

        Draft = TextField.Edit(Draft, input.TypedText, input.Backspace, MaxDraftLength);
        if (!input.Submit)
        {
            return null;
        }

        string line = Draft;
        Close();
        return line;
    }

    /// <summary>Adds a line to the log, stamped with <see cref="Time"/>, and drops the oldest one beyond <see cref="MaxMessages"/>.</summary>
    /// <param name="text">The text of the line.</param>
    /// <param name="kind">What the line is.</param>
    public void AddMessage(string text, ChatMessageKind kind)
    {
        _messages.Add(new ChatMessage(text, kind, Time));
        if (_messages.Count > MaxMessages)
        {
            _messages.RemoveAt(0);
        }
    }
}
