// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace Nerdcraft.Application.Ui;

/// <summary>Layout of the pause menu. Pure arithmetic, so every renderer shows the same menu.</summary>
public static class PauseMenu
{
    /// <summary>Index of the Resume button in <see cref="MenuView.Buttons"/>.</summary>
    public const int ResumeIndex = 0;

    /// <summary>Index of the Settings button in <see cref="MenuView.Buttons"/>.</summary>
    public const int SettingsIndex = 1;

    /// <summary>Index of the Quit button in <see cref="MenuView.Buttons"/>.</summary>
    public const int QuitIndex = 2;

    private const float ButtonWidth = 300f;
    private const float ButtonHeight = 50f;
    private const float Gap = 16f;
    private const float NoteWidth = 600f;
    private const float NoteHeight = 30f;

    private static readonly string[] Labels = ["Resume", "Settings", "Quit"];

    /// <summary>Lays the buttons out centered in the window, with an optional note below them.</summary>
    /// <param name="screenSize">Window size in pixels. Hosts must supply it; a zero size puts the buttons off-screen.</param>
    /// <param name="pointer">Pointer position in pixels; decides which button is hovered.</param>
    /// <param name="note">A line to show under the buttons, or <see langword="null"/> for none. It does not move the buttons.</param>
    public static MenuView Layout(Vector2 screenSize, Vector2 pointer, string? note = null)
    {
        float totalHeight = (Labels.Length * ButtonHeight) + ((Labels.Length - 1) * Gap);

        // Whole pixels, so what a renderer draws and what Contains tests are the same rectangle.
        float left = MathF.Floor((screenSize.X - ButtonWidth) / 2f);
        float top = MathF.Floor((screenSize.Y - totalHeight) / 2f);

        MenuButton[] buttons = new MenuButton[Labels.Length];
        for (int i = 0; i < Labels.Length; i++)
        {
            UiRect bounds = new(left, top + (i * (ButtonHeight + Gap)), ButtonWidth, ButtonHeight);
            buttons[i] = new MenuButton(Labels[i], bounds, bounds.Contains(pointer));
        }

        MenuLabel[] labels = note is null
            ? []
            : [new MenuLabel(note, new UiRect(MathF.Floor((screenSize.X - NoteWidth) / 2f), top + totalHeight + Gap, NoteWidth, NoteHeight))];
        return new MenuView(labels, buttons);
    }
}
