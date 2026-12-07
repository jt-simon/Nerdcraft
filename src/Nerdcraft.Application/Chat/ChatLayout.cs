// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Chat;

/// <summary>Decides which chat lines are shown and how faded. Pure arithmetic, so every renderer shows the same chat.</summary>
public static class ChatLayout
{
    /// <summary>The most lines shown at once.</summary>
    public const int VisibleLines = 10;

    /// <summary>How long a line stays visible while the box is closed.</summary>
    public const float LifetimeSeconds = 10f;

    /// <summary>The last part of <see cref="LifetimeSeconds"/>, during which a line fades out linearly.</summary>
    public const float FadeSeconds = 2f;

    /// <summary>
    /// Builds the view of <paramref name="chat"/>. While the box is open, the last <see cref="VisibleLines"/> messages show at
    /// full opacity, whatever their age. While it is closed, only messages younger than <see cref="LifetimeSeconds"/> show.
    /// </summary>
    /// <param name="chat">The chat box.</param>
    /// <returns>The view, or <see langword="null"/> when there is nothing to draw.</returns>
    public static ChatView? Create(ChatBox chat)
    {
        List<ChatLineView> lines = [];
        IReadOnlyList<ChatMessage> messages = chat.Messages;
        for (int i = messages.Count - 1; i >= 0 && lines.Count < VisibleLines; i--)
        {
            float opacity = chat.IsOpen ? 1f : Opacity(chat.Time - messages[i].Time);
            if (opacity <= 0f)
            {
                break; // Everything before this is older still.
            }

            lines.Add(new ChatLineView(messages[i].Text, messages[i].Kind, opacity));
        }

        if (lines.Count == 0 && !chat.IsOpen)
        {
            return null;
        }

        lines.Reverse();
        return new ChatView(lines, chat.IsOpen ? chat.Draft : null);
    }

    private static float Opacity(double ageSeconds) => (float)Math.Clamp((LifetimeSeconds - ageSeconds) / FadeSeconds, 0d, 1d);
}
