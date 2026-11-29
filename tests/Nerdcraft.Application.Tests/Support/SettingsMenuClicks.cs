// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Ui;

namespace Nerdcraft.Application.Tests.Support;

/// <summary>Finds settings menu buttons by what a player reads: the setting's name and the button's text.</summary>
public static class SettingsMenuClicks
{
    private static readonly Vector2 Screen = new(1280f, 720f);

    /// <summary>
    /// The button with <paramref name="text"/> on the row named <paramref name="row"/>, or, when <paramref name="row"/> is null,
    /// the only button with that text.
    /// </summary>
    public static MenuButton Button(GameSettings settings, SettingsPage page, string? row, string text)
    {
        MenuView view = SettingsMenu.Layout(settings, page, Screen, Vector2.Zero).View;
        return view.Buttons.Single(button => button.Label == text
            && (row is null || button.Bounds.Y == view.Labels.Single(label => label.Text == row).Bounds.Y));
    }

    /// <summary>What the button named by <paramref name="row"/> and <paramref name="text"/>, as for <see cref="Button"/>, does.</summary>
    public static SettingsMenuAction Action(GameSettings settings, string? row, string text, SettingsPage page = SettingsPage.General)
    {
        SettingsMenuLayout menu = SettingsMenu.Layout(settings, page, Screen, Vector2.Zero);
        MenuButton button = Button(settings, page, row, text);
        return menu.Actions[menu.View.Buttons.ToList().IndexOf(button)];
    }
}
