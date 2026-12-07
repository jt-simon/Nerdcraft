// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Chat;
using Nerdcraft.Application.Input;

namespace Nerdcraft.Application.Tests.Chat;

public class ChatTests
{
    private static InputState Typing(string? typed = null, bool submit = false)
        => new(Vector2.Zero, Vector2.Zero, false, false, TypedText: typed, Submit: submit);

    [Fact]
    public void Layout_ClosedAfterTenSeconds_HidesMessage()
    {
        ChatBox chat = new();
        chat.AddMessage("hello", ChatMessageKind.Info);

        chat.Advance(ChatLayout.LifetimeSeconds - 0.5);
        Assert.Single(ChatLayout.Create(chat)!.Value.Lines);

        chat.Advance(0.5);
        Assert.Null(ChatLayout.Create(chat));
    }

    [Fact]
    public void Layout_ClosedInLastTwoSeconds_FadesLinearly()
    {
        ChatBox chat = new();
        chat.AddMessage("hello", ChatMessageKind.Info);

        chat.Advance(ChatLayout.LifetimeSeconds - (ChatLayout.FadeSeconds / 2));

        Assert.Equal(0.5f, ChatLayout.Create(chat)!.Value.Lines[0].Opacity, 0.001f);
    }

    [Fact]
    public void Layout_Open_ShowsOldMessagesAtFullOpacityWithTheDraft()
    {
        ChatBox chat = new();
        chat.AddMessage("old", ChatMessageKind.Info);
        chat.Advance(60);
        chat.Open("/gi");

        ChatView view = ChatLayout.Create(chat)!.Value;

        Assert.Equal(1f, Assert.Single(view.Lines).Opacity);
        Assert.Equal("/gi", view.Draft);
    }

    [Fact]
    public void Layout_MoreThanTenMessages_ShowsTheNewestTenOldestFirst()
    {
        ChatBox chat = new();
        for (int i = 0; i < 12; i++)
        {
            chat.AddMessage($"m{i}", ChatMessageKind.Info);
        }

        IReadOnlyList<ChatLineView> lines = ChatLayout.Create(chat)!.Value.Lines;

        Assert.Equal(ChatLayout.VisibleLines, lines.Count);
        Assert.Equal("m2", lines[0].Text);
        Assert.Equal("m11", lines[^1].Text);
    }

    [Fact]
    public void AddMessage_BeyondTheLimit_DropsTheOldest()
    {
        ChatBox chat = new();
        for (int i = 0; i <= ChatBox.MaxMessages; i++)
        {
            chat.AddMessage($"m{i}", ChatMessageKind.Info);
        }

        Assert.Equal(ChatBox.MaxMessages, chat.Messages.Count);
        Assert.Equal("m1", chat.Messages[0].Text);
    }

    [Fact]
    public void Update_SubmitWithTypedText_ReturnsTheLineIncludingThatFramesText()
    {
        ChatBox chat = new();
        chat.Open();
        chat.Update(Typing("hel"));

        string? line = chat.Update(Typing("lo", submit: true));

        Assert.Equal("hello", line);
        Assert.False(chat.IsOpen);
        Assert.Equal(string.Empty, chat.Draft);
    }

    [Fact]
    public void Update_TypingPastTheLimit_KeepsTheFirstCharacters()
    {
        ChatBox chat = new();
        chat.Open();

        chat.Update(Typing(new string('a', ChatBox.MaxDraftLength + 5)));

        Assert.Equal(ChatBox.MaxDraftLength, chat.Draft.Length);
    }
}
