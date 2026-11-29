// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;

namespace Nerdcraft.Application.Ui;

/// <summary>A page of the settings menu.</summary>
public enum SettingsPage
{
    /// <summary>The settings a player is likely to change.</summary>
    General,

    /// <summary>Tuning settings.</summary>
    Advanced,
}

/// <summary>What clicking an enabled settings menu button does. Exactly one of the three is set.</summary>
/// <param name="Change">The settings to switch to, or <see langword="null"/>.</param>
/// <param name="OpenPage">The page to show, or <see langword="null"/>.</param>
/// <param name="Done">True to leave the settings menu.</param>
public readonly record struct SettingsMenuAction(GameSettings? Change = null, SettingsPage? OpenPage = null, bool Done = false);

/// <summary>A laid out settings page.</summary>
/// <param name="View">What a renderer draws.</param>
/// <param name="Actions">
/// What each button does, in the order of <see cref="MenuView.Buttons"/>. A disabled button has an action with nothing set.
/// </param>
public readonly record struct SettingsMenuLayout(MenuView View, IReadOnlyList<SettingsMenuAction> Actions);

/// <summary>
/// Layout and stepping rules of the settings menu. Pure, so every renderer shows the same menu. A number setting steps through a
/// fixed list of values, which may be narrower than what <see cref="GameSettings"/> accepts. A value that is not in the list is
/// shown as it is, and its buttons go to the nearest listed value on either side.
/// </summary>
public static class SettingsMenu
{
    private const float Width = 600f;
    private const float NameWidth = 320f;
    private const float ControlWidth = 260f;
    private const float StepWidth = 50f;
    private const float FooterWidth = 188f;
    private const float FooterGap = 18f; // Three footer buttons and two gaps fill the width.
    private const float RowHeight = 40f;
    private const float RowGap = 8f;
    private const float TitleGap = 16f;
    private const float NoteHeight = 30f;

    private static readonly Row[] GeneralRows =
    [
        Number("Render distance", Range(2, 32, 1), s => s.RenderDistance, (s, v) => s with { RenderDistance = (int)v }),
        Number("Field of view", Range(30, 110, 5), s => s.FovYDegrees, (s, v) => s with { FovYDegrees = v }),
        Number(
            "Mouse sensitivity",
            [0.02f, 0.04f, 0.06f, 0.08f, 0.1f, 0.12f, 0.15f, 0.2f, 0.25f, 0.3f, 0.4f, 0.5f, 0.75f, 1f],
            s => s.MouseSensitivity,
            (s, v) => s with { MouseSensitivity = v }),
        Toggle("Invert mouse Y", s => s.InvertMouseY, s => s with { InvertMouseY = !s.InvertMouseY }),
        Toggle("View bobbing", s => s.ViewBobbing, s => s with { ViewBobbing = !s.ViewBobbing }),
        Toggle("VSync", s => s.VSync, s => s with { VSync = !s.VSync }),

        // No cap is stored as 0 and steps as infinity, so it comes after the highest cap.
        Number(
            "FPS cap",
            [30f, 60f, 75f, 90f, 120f, 144f, 165f, 240f, 360f, float.PositiveInfinity],
            s => s.MaxFps == 0 ? float.PositiveInfinity : s.MaxFps,
            (s, v) => s with { MaxFps = float.IsPositiveInfinity(v) ? 0 : (int)v }),
        Toggle("Mipmaps", s => s.Mipmaps, s => s with { Mipmaps = !s.Mipmaps }),
    ];

    private static readonly Row[] AdvancedRows =
    [
        Number("Worker threads", Range(1, 64, 1), s => s.WorkerCount, (s, v) => s with { WorkerCount = (int)v }),
        Number("Mesh uploads per frame", Doublings(256), s => s.MaxUploadsPerFrame, (s, v) => s with { MaxUploadsPerFrame = (int)v }),
        Number(
            "Chunk installs per frame",
            Doublings(1024),
            s => s.MaxChunkInstallsPerFrame,
            (s, v) => s with { MaxChunkInstallsPerFrame = (int)v }),
        Number(
            "Mesh requests per frame",
            Doublings(256),
            s => s.MaxMeshRequestsPerFrame,
            (s, v) => s with { MaxMeshRequestsPerFrame = (int)v }),
        Number(
            "Autosave seconds",
            [1f, 2f, 5f, 10f, 30f, 60f, 300f, 600f, 1800f, 3600f],
            s => s.AutosaveSeconds,
            (s, v) => s with { AutosaveSeconds = v }),
    ];

    /// <summary>
    /// Lays a page out centered in the window: a title, one row per setting, then the buttons for the other page, Reset page and
    /// Done. Reset page returns this page's settings, and no others, to those of a new <see cref="GameSettings"/>; it is disabled
    /// when they already match.
    /// </summary>
    /// <param name="settings">The values to show.</param>
    /// <param name="page">The page to lay out.</param>
    /// <param name="screenSize">Window size in pixels. Hosts must supply it; a zero size puts the menu off-screen.</param>
    /// <param name="pointer">Pointer position in pixels; decides which button is hovered.</param>
    /// <param name="notes">Lines to show under the buttons. They do not move the rest of the menu.</param>
    public static SettingsMenuLayout Layout(
        GameSettings settings, SettingsPage page, Vector2 screenSize, Vector2 pointer, IReadOnlyList<string>? notes = null)
    {
        Row[] rows = page == SettingsPage.General ? GeneralRows : AdvancedRows;
        List<MenuLabel> labels = [];
        List<MenuButton> buttons = [];
        List<SettingsMenuAction> actions = [];

        // The title, the rows and the footer. Whole pixels, so what is drawn and what is clicked are the same rectangle.
        float totalHeight = RowHeight + TitleGap + (rows.Length * (RowHeight + RowGap)) + RowGap + RowHeight;
        float left = MathF.Floor((screenSize.X - Width) / 2f);
        float y = MathF.Floor((screenSize.Y - totalHeight) / 2f);
        float controlLeft = left + Width - ControlWidth;

        string title = page == SettingsPage.General ? "Settings" : "Advanced settings";
        labels.Add(new MenuLabel(title, new UiRect(left, y, Width, RowHeight)));
        y += RowHeight + TitleGap;

        foreach (Row row in rows)
        {
            labels.Add(new MenuLabel(row.Name, new UiRect(left, y, NameWidth, RowHeight)));
            if (row.Previous is null)
            {
                AddButton(row.Text(settings), new UiRect(controlLeft, y, ControlWidth, RowHeight), Changing(row.Next(settings)));
            }
            else
            {
                AddButton("-", new UiRect(controlLeft, y, StepWidth, RowHeight), Changing(row.Previous(settings)));
                labels.Add(new MenuLabel(row.Text(settings), new UiRect(controlLeft + StepWidth, y, ControlWidth - (2 * StepWidth), RowHeight)));
                AddButton("+", new UiRect(controlLeft + ControlWidth - StepWidth, y, StepWidth, RowHeight), Changing(row.Next(settings)));
            }

            y += RowHeight + RowGap;
        }

        y += RowGap;
        SettingsPage other = page == SettingsPage.General ? SettingsPage.Advanced : SettingsPage.General;
        AddButton(
            other == SettingsPage.Advanced ? "Advanced" : "Back",
            new UiRect(left, y, FooterWidth, RowHeight),
            new SettingsMenuAction(OpenPage: other));

        GameSettings defaults = new();
        GameSettings reset = rows.Aggregate(settings, (current, row) => row.Reset(current, defaults));
        AddButton(
            "Reset page",
            new UiRect(left + FooterWidth + FooterGap, y, FooterWidth, RowHeight),
            Changing(reset == settings ? null : reset));
        AddButton("Done", new UiRect(left + Width - FooterWidth, y, FooterWidth, RowHeight), new SettingsMenuAction(Done: true));
        y += RowHeight + RowGap;

        foreach (string note in notes ?? [])
        {
            labels.Add(new MenuLabel(note, new UiRect(left, y, Width, NoteHeight)));
            y += NoteHeight;
        }

        return new SettingsMenuLayout(new MenuView(labels, buttons), actions);

        void AddButton(string text, UiRect bounds, SettingsMenuAction action)
        {
            bool enabled = action != default;
            buttons.Add(new MenuButton(text, bounds, enabled && bounds.Contains(pointer), enabled));
            actions.Add(action);
        }
    }

    private static SettingsMenuAction Changing(GameSettings? result) => new(Change: result);

    private static Row Toggle(string name, Func<GameSettings, bool> get, Func<GameSettings, GameSettings> flip)
        => new(name, s => get(s) ? "On" : "Off", null, flip, (s, d) => get(s) == get(d) ? s : flip(s));

    // steps must be in ascending order.
    private static Row Number(string name, float[] steps, Func<GameSettings, float> get, Func<GameSettings, float, GameSettings> set)
        => new(
            name,
            s => float.IsPositiveInfinity(get(s)) ? "Unlimited" : get(s).ToString(CultureInfo.InvariantCulture),
            s =>
            {
                float current = get(s);
                int index = Array.FindLastIndex(steps, step => step < current);
                return index < 0 ? null : set(s, steps[index]);
            },
            s =>
            {
                float current = get(s);
                int index = Array.FindIndex(steps, step => step > current);
                return index < 0 ? null : set(s, steps[index]);
            },
            (s, d) => set(s, get(d)));

    private static float[] Range(int first, int last, int step)
        => [.. Enumerable.Range(0, ((last - first) / step) + 1).Select(i => (float)(first + (i * step)))];

    // 1, 2, 4 and so on up to last, which must be a power of two.
    private static float[] Doublings(int last)
        => [.. Enumerable.Range(0, BitOperations.Log2((uint)last) + 1).Select(i => (float)(1 << i))];

    // Previous is null for a toggle, which has a single button that applies Next. Either may return null at the end of a list.
    // Reset copies the row's setting from its second argument.
    private sealed record Row(
        string Name,
        Func<GameSettings, string> Text,
        Func<GameSettings, GameSettings?>? Previous,
        Func<GameSettings, GameSettings?> Next,
        Func<GameSettings, GameSettings, GameSettings> Reset);
}
