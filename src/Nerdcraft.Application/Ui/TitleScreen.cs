// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Rendering;

namespace Nerdcraft.Application.Ui;

/// <summary>Layout of the title decorations: the game's name, the pulsing quote and the version. Pure arithmetic.</summary>
public static class TitleScreen
{
    /// <summary>Height at the top of the window, in pixels, that the title and quote take. Menus under them start below it.</summary>
    public const float HeaderHeight = 176f;

    private const float TitleTop = 28f;
    private const float TitleWidth = 800f;
    private const float TitleHeight = 112f;
    private const float TitleFontSize = 100f;

    // The quote sits across the title's lower right.
    private const float QuoteOffsetX = 285f;
    private const float QuoteCenterY = 142f;
    private const float QuoteWidth = 420f;
    private const float QuoteHeight = 40f;
    private const float QuoteFontSize = 25f;
    private const float QuoteTiltDegrees = -12f;
    private const float PulseAmount = 0.07f;
    private const float PulsesPerSecond = 1.5f;

    private const float VersionWidth = 90f;
    private const float VersionHeight = 20f;
    private const float VersionFontSize = 18f;
    private const float Margin = 8f;

    private static readonly Color QuoteColor = new(255, 163, 56);
    private static readonly Color VersionColor = new(255, 255, 255, 150);

    /// <summary>
    /// The title centered at the top, the tilted quote over its lower right, growing and shrinking over time, and the version in
    /// the bottom-left corner.
    /// </summary>
    /// <param name="screenSize">Window size in pixels. Hosts must supply it.</param>
    /// <param name="quote">The quote to show.</param>
    /// <param name="seconds">Time the screen has been shown, which sets how far through a pulse the quote is.</param>
    /// <param name="version">The version text to show.</param>
    public static IReadOnlyList<MenuLabel> Layout(Vector2 screenSize, string quote, float seconds, string version)
    {
        float centerX = MathF.Floor(screenSize.X / 2f);
        float pulse = 1f + (PulseAmount * MathF.Sin(seconds * PulsesPerSecond * MathF.Tau));
        return
        [
            new MenuLabel(
                "NERDCRAFT",
                new UiRect(centerX - (TitleWidth / 2f), TitleTop, TitleWidth, TitleHeight),
                TitleFontSize,
                Shadow: true),
            new MenuLabel(
                quote,
                new UiRect(centerX + QuoteOffsetX - (QuoteWidth / 2f), QuoteCenterY - (QuoteHeight / 2f), QuoteWidth, QuoteHeight),
                QuoteFontSize * pulse,
                QuoteColor,
                QuoteTiltDegrees,
                Shadow: true),
            new MenuLabel(
                version,
                new UiRect(Margin, screenSize.Y - VersionHeight - Margin, VersionWidth, VersionHeight),
                VersionFontSize,
                VersionColor,
                Shadow: true),
        ];
    }
}
