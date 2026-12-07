// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Ui;

/// <summary>The editing rules shared by every text field.</summary>
public static class TextField
{
    /// <summary>
    /// Applies one frame of typing to <paramref name="text"/>: Backspace first, which removes the last character, or both halves
    /// of a surrogate pair that ends the text; then each typed character is appended while the text is shorter than
    /// <paramref name="maxLength"/>. Control characters and surrogates are not appended.
    /// </summary>
    /// <param name="text">The text before this frame.</param>
    /// <param name="typed">The characters typed this frame (<see cref="Input.InputState.TypedText"/>), or <see langword="null"/>.</param>
    /// <param name="backspace">Whether Backspace was pressed this frame (<see cref="Input.InputState.Backspace"/>).</param>
    /// <param name="maxLength">The most characters the text may hold.</param>
    /// <returns>The edited text; <paramref name="text"/> itself when nothing changed.</returns>
    public static string Edit(string text, string? typed, bool backspace, int maxLength)
    {
        if (backspace && text.Length > 0)
        {
            text = text.Length >= 2 && char.IsHighSurrogate(text[^2]) && char.IsLowSurrogate(text[^1]) ? text[..^2] : text[..^1];
        }

        foreach (char character in typed ?? string.Empty)
        {
            if (text.Length < maxLength && !char.IsControl(character) && !char.IsSurrogate(character))
            {
                text += character;
            }
        }

        return text;
    }
}
