// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;

using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Worlds;

namespace Nerdcraft.Application.Ui;

/// <summary>A page of the world selection screen.</summary>
public enum WorldSelectPage
{
    /// <summary>The saved worlds.</summary>
    List,

    /// <summary>Naming and seeding a new world.</summary>
    Create,

    /// <summary>Renaming a world.</summary>
    Rename,

    /// <summary>Confirming that a world should be deleted.</summary>
    ConfirmDelete,
}

/// <summary>A text field of the world selection screen.</summary>
public enum WorldSelectField
{
    /// <summary>The world's name.</summary>
    Name,

    /// <summary>The new world's seed.</summary>
    Seed,
}

/// <summary>What a button of the world selection screen does.</summary>
public enum WorldSelectCommand
{
    /// <summary>Nothing; the button is disabled.</summary>
    None,

    /// <summary>Play the action's world.</summary>
    Play,

    /// <summary>Open the rename page for the action's world.</summary>
    OpenRename,

    /// <summary>Ask to confirm deleting the action's world.</summary>
    OpenDelete,

    /// <summary>Open the page for a new world.</summary>
    OpenCreate,

    /// <summary>Show the worlds before these.</summary>
    PreviousWorlds,

    /// <summary>Show the worlds after these.</summary>
    NextWorlds,

    /// <summary>Leave the game.</summary>
    Quit,

    /// <summary>Type into the name field.</summary>
    FocusName,

    /// <summary>Type into the seed field.</summary>
    FocusSeed,

    /// <summary>Fill the seed field with a random seed.</summary>
    RandomSeed,

    /// <summary>Create the new world and play it.</summary>
    Create,

    /// <summary>Give the world its new name.</summary>
    SaveName,

    /// <summary>Delete the world.</summary>
    Delete,

    /// <summary>Go back to the list.</summary>
    Cancel,

    /// <summary>List the worlds again after a listing that failed.</summary>
    Retry,
}

/// <summary>What clicking a button of the world selection screen does.</summary>
/// <param name="Command">The command; <see cref="WorldSelectCommand.None"/> for a disabled button.</param>
/// <param name="World">The world of a row's button, otherwise <see langword="null"/>.</param>
public readonly record struct WorldSelectAction(WorldSelectCommand Command, WorldSummary? World = null);

/// <summary>Everything the world selection screen shows.</summary>
/// <param name="Page">The page to lay out.</param>
/// <param name="Worlds">The saved worlds, in the order to show them.</param>
/// <param name="FirstRow">Index in <paramref name="Worlds"/> of the first world on the list page.</param>
/// <param name="Name">Text of the name field.</param>
/// <param name="Seed">Text of the seed field.</param>
/// <param name="Focus">The field being typed into.</param>
/// <param name="Target">The world being renamed or deleted; needed on those two pages.</param>
/// <param name="Busy">True while something is running; every button is then disabled.</param>
/// <param name="Note">A line to show under the page, or <see langword="null"/>.</param>
/// <param name="ListFailed">
/// True when the latest listing failed, so <paramref name="Worlds"/> may be out of date. The list page then offers to try again
/// in place of the worlds.
/// </param>
public sealed record WorldSelectModel(
    WorldSelectPage Page,
    IReadOnlyList<WorldSummary> Worlds,
    int FirstRow = 0,
    string Name = "",
    string Seed = "",
    WorldSelectField Focus = WorldSelectField.Name,
    WorldSummary? Target = null,
    bool Busy = false,
    string? Note = null,
    bool ListFailed = false);

/// <summary>A laid out page of the world selection screen.</summary>
/// <param name="View">What a renderer draws.</param>
/// <param name="Actions">What each button does, in the order of <see cref="MenuView.Buttons"/>.</param>
public readonly record struct WorldSelectLayout(MenuView View, IReadOnlyList<WorldSelectAction> Actions);

/// <summary>Layout of the world selection screen. Pure, so every renderer shows the same screen.</summary>
public static class WorldSelectMenu
{
    /// <summary>The most worlds the list shows at once.</summary>
    public const int RowsPerPage = 6;

    private const float ListWidth = 1160f;
    private const float NameWidth = 460f;
    private const float SeedWidth = 230f;
    private const float SizeWidth = 120f;
    private const float RowButtonWidth = 110f;
    private const float FormWidth = 600f;
    private const float RowHeight = 44f;
    private const float Gap = 8f;
    private const float SectionGap = 24f;
    private const float NoteHeight = 30f;
    private const float PanelPadding = 12f;

    /// <summary>
    /// A size as the list shows it: whole bytes below 1 KB, otherwise one decimal in the largest of KB, MB and GB that keeps the
    /// number at least 1. Each unit is 1024 of the one before.
    /// </summary>
    /// <param name="bytes">A size in bytes; not negative.</param>
    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        string[] units = ["KB", "MB", "GB"];
        double size = bytes / 1024d;
        int unit = 0;

        // Compared after rounding, so no size shows as "1024.0".
        while (unit < units.Length - 1 && Math.Round(size, 1) >= 1024d)
        {
            size /= 1024d;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{size:F1} {units[unit]}");
    }

    /// <summary>
    /// Lays a page out centered in the space below the title (see <see cref="TitleScreen.HeaderHeight"/>), with the model's note
    /// below it and a panel behind it all. The scene behind is not dimmed.
    /// </summary>
    /// <param name="model">What to show.</param>
    /// <param name="screenSize">Window size in pixels. Hosts must supply it; a zero size puts the screen off-screen.</param>
    /// <param name="pointer">Pointer position in pixels; decides which button is hovered.</param>
    public static WorldSelectLayout Layout(WorldSelectModel model, Vector2 screenSize, Vector2 pointer)
    {
        List<MenuLabel> labels = [];
        List<MenuButton> buttons = [];
        List<WorldSelectAction> actions = [];

        // The list always takes the room of a full page, so its buttons stay put as worlds come and go.
        float width = model.Page == WorldSelectPage.List ? ListWidth : FormWidth;
        int rows = model.Page == WorldSelectPage.List ? RowsPerPage + 2 : 5;
        float totalHeight = (rows * (RowHeight + Gap)) + SectionGap;

        // Whole pixels, so what is drawn and what is clicked are the same rectangle.
        float left = MathF.Floor((screenSize.X - width) / 2f);
        float y = MathF.Max(TitleScreen.HeaderHeight + PanelPadding, MathF.Floor((screenSize.Y + TitleScreen.HeaderHeight - totalHeight) / 2f));
        float top = y;

        string title = model.Page switch
        {
            WorldSelectPage.Create => "Create new world",
            WorldSelectPage.Rename => "Rename world",
            WorldSelectPage.ConfirmDelete => "Delete world",
            _ => "Select world",
        };
        AddLabel(title, new UiRect(left, y, width, RowHeight));
        y += RowHeight + SectionGap;

        switch (model.Page)
        {
            case WorldSelectPage.List:
                LayoutList();
                break;
            case WorldSelectPage.Create:
                AddField("Name", model.Name, WorldSelectField.Name, WorldSelectCommand.FocusName);
                AddField("Seed", model.Seed, WorldSelectField.Seed, WorldSelectCommand.FocusSeed);
                AddButton("Random seed", new UiRect(left, y, width, RowHeight), new(WorldSelectCommand.RandomSeed));
                y += RowHeight + Gap;
                AddLabel("A blank seed gives a random world.", new UiRect(left, y, width, NoteHeight));
                y += NoteHeight + Gap;
                AddPair("Create", WorldNames.Normalize(model.Name) is null ? WorldSelectCommand.None : WorldSelectCommand.Create);
                break;
            case WorldSelectPage.Rename:
                AddField("Name", model.Name, WorldSelectField.Name, WorldSelectCommand.FocusName);
                AddPair("Save", WorldNames.Normalize(model.Name) is null ? WorldSelectCommand.None : WorldSelectCommand.SaveName);
                break;
            case WorldSelectPage.ConfirmDelete:
                AddLabel($"Delete '{model.Target?.Name}'? This cannot be undone.", new UiRect(left, y, width, RowHeight));
                y += RowHeight + Gap;
                AddPair("Delete", WorldSelectCommand.Delete);
                break;
        }

        float panelWidth = width;
        if (model.Note is { } note)
        {
            // As wide as the list on every page: error messages are long.
            panelWidth = ListWidth;
            AddLabel(note, new UiRect(MathF.Floor((screenSize.X - ListWidth) / 2f), y, ListWidth, NoteHeight));
            y += NoteHeight;
        }

        UiRect panel = new(
            MathF.Floor((screenSize.X - panelWidth) / 2f) - PanelPadding,
            top - PanelPadding,
            panelWidth + (2 * PanelPadding),
            y - top + (2 * PanelPadding));
        return new WorldSelectLayout(new MenuView(labels, buttons, DimAlpha: 0, Panels: [panel]), actions);

        void LayoutList()
        {
            if (model.ListFailed && !model.Busy)
            {
                AddLabel("The worlds could not be listed.", new UiRect(left, y, width, RowHeight));
                AddButton(
                    "Retry",
                    new UiRect(left + ((width - FormWidth) / 2f), y + RowHeight + Gap, FormWidth, RowHeight),
                    new(WorldSelectCommand.Retry));
            }
            else if (model.Worlds.Count == 0 && !model.Busy)
            {
                AddLabel("There are no worlds yet.", new UiRect(left, y, width, RowHeight));
            }

            // After a failed listing the worlds known from before are not shown, since they may be out of date.
            int shown = model.ListFailed ? 0 : model.Worlds.Count;
            for (int row = 0; row < RowsPerPage; row++)
            {
                int index = model.FirstRow + row;
                if (index < shown)
                {
                    WorldSummary world = model.Worlds[index];
                    float top = y + (row * (RowHeight + Gap));
                    AddLabel(world.Name, new UiRect(left, top, NameWidth, RowHeight));
                    AddLabel(
                        string.Create(CultureInfo.InvariantCulture, $"Seed {world.Seed}"),
                        new UiRect(left + NameWidth, top, SeedWidth, RowHeight));
                    AddLabel(FormatSize(world.SizeBytes), new UiRect(left + NameWidth + SeedWidth, top, SizeWidth, RowHeight));
                    float x = left + width - (3 * RowButtonWidth) - (2 * Gap);
                    AddButton("Play", new UiRect(x, top, RowButtonWidth, RowHeight), new(WorldSelectCommand.Play, world));
                    x += RowButtonWidth + Gap;
                    AddButton("Rename", new UiRect(x, top, RowButtonWidth, RowHeight), new(WorldSelectCommand.OpenRename, world));
                    x += RowButtonWidth + Gap;
                    AddButton("Delete", new UiRect(x, top, RowButtonWidth, RowHeight), new(WorldSelectCommand.OpenDelete, world));
                }
            }

            y += (RowsPerPage * (RowHeight + Gap)) + SectionGap;
            float footerWidth = MathF.Floor((width - (3 * Gap)) / 4f);
            AddFooter(0, "Previous", model.FirstRow > 0 && shown > 0 ? WorldSelectCommand.PreviousWorlds : WorldSelectCommand.None);
            AddFooter(1, "Next", model.FirstRow + RowsPerPage < shown ? WorldSelectCommand.NextWorlds : WorldSelectCommand.None);
            AddFooter(2, "Create new world", WorldSelectCommand.OpenCreate);
            AddFooter(3, "Quit", WorldSelectCommand.Quit);
            y += RowHeight + Gap;

            void AddFooter(int column, string text, WorldSelectCommand command)
                => AddButton(text, new UiRect(left + (column * (footerWidth + Gap)), y, footerWidth, RowHeight), new(command));
        }

        // The focused field looks hovered and ends in a cursor.
        void AddField(string name, string text, WorldSelectField field, WorldSelectCommand command)
        {
            bool focused = model.Focus == field && !model.Busy;
            UiRect bounds = new(left, y, width, RowHeight);
            buttons.Add(new MenuButton($"{name}: {text}{(focused ? "_" : string.Empty)}", bounds, focused, !model.Busy));
            actions.Add(new WorldSelectAction(model.Busy ? WorldSelectCommand.None : command));
            y += RowHeight + Gap;
        }

        void AddPair(string confirm, WorldSelectCommand command)
        {
            float half = MathF.Floor((width - Gap) / 2f);
            AddButton(confirm, new UiRect(left, y, half, RowHeight), new(command));
            AddButton("Cancel", new UiRect(left + half + Gap, y, half, RowHeight), new(WorldSelectCommand.Cancel));
            y += RowHeight + Gap;
        }

        void AddLabel(string text, UiRect bounds) => labels.Add(new MenuLabel(text, bounds));

        void AddButton(string text, UiRect bounds, WorldSelectAction action)
        {
            WorldSelectAction effective = model.Busy ? default : action;
            bool enabled = effective.Command != WorldSelectCommand.None;
            buttons.Add(new MenuButton(text, bounds, enabled && bounds.Contains(pointer), enabled));
            actions.Add(effective);
        }
    }
}
