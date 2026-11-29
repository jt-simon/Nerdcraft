// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Rendering;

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
/// <param name="FontSize">Text height in pixels; need not be whole.</param>
/// <param name="Color">Text color, alpha included; white when <see langword="null"/>.</param>
/// <param name="RotationDegrees">Turns the text about the center of <paramref name="Bounds"/>; positive is clockwise.</param>
/// <param name="Shadow">True to draw a dark copy of the text just below and to the right of it.</param>
public readonly record struct MenuLabel(
    string Text, UiRect Bounds, float FontSize = MenuLabel.DefaultFontSize, Color? Color = null, float RotationDegrees = 0f,
    bool Shadow = false)
{
    /// <summary>The text height of an ordinary label, in pixels.</summary>
    public const float DefaultFontSize = 24f;
}

/// <summary>What a renderer draws for a menu: text and buttons over the scene.</summary>
/// <param name="Labels">Titles, setting names, values and notes. Drawn in order, over the panels.</param>
/// <param name="Buttons">The buttons.</param>
/// <param name="DimAlpha">How strongly the scene behind the whole menu is darkened, from 0 (not at all) to 255 (black).</param>
/// <param name="Panels">Translucent dark areas drawn behind the labels and buttons to keep them readable; none when <see langword="null"/>.</param>
public readonly record struct MenuView(
    IReadOnlyList<MenuLabel> Labels, IReadOnlyList<MenuButton> Buttons, byte DimAlpha = 150, IReadOnlyList<UiRect>? Panels = null);
