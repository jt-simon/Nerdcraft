// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace Nerdcraft.Application.Ui;

/// <summary>An axis-aligned rectangle in window pixels, measured from the top-left corner.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    /// <summary>True when <paramref name="point"/> lies inside the rectangle (left and top edges inclusive).</summary>
    public bool Contains(Vector2 point)
        => point.X >= X && point.X < X + Width && point.Y >= Y && point.Y < Y + Height;
}

/// <summary>One button of a menu, ready to draw.</summary>
/// <param name="Label">Text shown on the button.</param>
/// <param name="Bounds">Where the button sits, in window pixels.</param>
/// <param name="Hovered">True when the button is highlighted: the pointer is over it and it is enabled, or it is the text field being typed into.</param>
/// <param name="Enabled">False when clicking the button does nothing; a renderer draws it grayed out.</param>
public readonly record struct MenuButton(string Label, UiRect Bounds, bool Hovered, bool Enabled = true);

/// <summary>A line of menu text that cannot be clicked.</summary>
/// <param name="Text">The text.</param>
/// <param name="Bounds">The area, in window pixels, that the text is centered in.</param>
public readonly record struct MenuLabel(string Text, UiRect Bounds);

/// <summary>What a renderer draws for a menu: text and buttons over the dimmed scene.</summary>
/// <param name="Labels">Titles, setting names, values and notes.</param>
/// <param name="Buttons">The buttons.</param>
public readonly record struct MenuView(IReadOnlyList<MenuLabel> Labels, IReadOnlyList<MenuButton> Buttons);
