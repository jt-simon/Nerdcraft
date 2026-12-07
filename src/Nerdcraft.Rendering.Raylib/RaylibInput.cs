// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Input;

using Raylib_cs;

namespace Nerdcraft.Rendering.Raylib;

/// <summary>Reads raylib keyboard and mouse state into an <see cref="InputState"/>. Owns the key bindings: WASD move, Space jump, Left Shift sneak, F toggle flight, N toggle noclip, left button break, right button place, 1-9 and wheel select hotbar slot, F3 debug overlay, Esc pause menu (mouse picks its buttons) or back on the world selection screen, typing and Backspace in text fields, T opens the chat box, / opens it with a slash typed, Enter sends its line. F11 maximize is handled by <see cref="RaylibWindow"/>.</summary>
public static class RaylibInput
{
    /// <summary>Samples the current input. Call once per frame on the window's thread.</summary>
    public static InputState Read()
    {
        Vector2 move = new(
            Axis(KeyboardKey.D, KeyboardKey.A),
            Axis(KeyboardKey.W, KeyboardKey.S));

        return new InputState(
            move,
            Raylib_cs.Raylib.GetMouseDelta(),
            Raylib_cs.Raylib.IsKeyDown(KeyboardKey.Space),
            Raylib_cs.Raylib.IsKeyDown(KeyboardKey.LeftShift),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.F3),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.F),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.N),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.Escape),
            // While the cursor is captured raylib reports a virtual position; park it off-screen so no button looks hovered.
            Raylib_cs.Raylib.IsCursorHidden() ? new Vector2(-1f, -1f) : Raylib_cs.Raylib.GetMousePosition(),
            Raylib_cs.Raylib.IsMouseButtonPressed(MouseButton.Left),
            new Vector2(Raylib_cs.Raylib.GetScreenWidth(), Raylib_cs.Raylib.GetScreenHeight()),
            Raylib_cs.Raylib.IsMouseButtonDown(MouseButton.Left),
            Raylib_cs.Raylib.IsMouseButtonDown(MouseButton.Right),
            SlotKey(),
            -Math.Sign(Raylib_cs.Raylib.GetMouseWheelMove()),
            TypedText(),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.Backspace) || Raylib_cs.Raylib.IsKeyPressedRepeat(KeyboardKey.Backspace),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.T),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.Slash),
            Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.KpEnter));
    }

    // raylib queues the characters typed since the last frame and returns 0 once the queue is empty.
    private static string? TypedText()
    {
        string? text = null;
        for (int codepoint = Raylib_cs.Raylib.GetCharPressed(); codepoint > 0; codepoint = Raylib_cs.Raylib.GetCharPressed())
        {
            text += char.ConvertFromUtf32(codepoint);
        }

        return text;
    }

    private static int? SlotKey()
    {
        for (int i = 0; i < 9; i++)
        {
            if (Raylib_cs.Raylib.IsKeyPressed(KeyboardKey.One + i))
            {
                return i;
            }
        }

        return null;
    }

    private static float Axis(KeyboardKey positive, KeyboardKey negative)
        => (Raylib_cs.Raylib.IsKeyDown(positive) ? 1f : 0f) - (Raylib_cs.Raylib.IsKeyDown(negative) ? 1f : 0f);
}
