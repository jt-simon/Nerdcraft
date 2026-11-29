// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Input;
using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Application.Title;
using Nerdcraft.Application.Ui;
using Nerdcraft.Application.Worlds;

namespace Nerdcraft.Application.Tests.Worlds;

public class WorldSelectTests
{
    private static readonly Vector2 Screen = new(1280f, 720f);

    private readonly InMemoryWorldCatalog _catalog = new();

    [Fact]
    public void Create_TypedNameAndSeed_ChoosesTheNewWorld()
    {
        WorldSelect select = Open();
        Click(select, "Create new world");
        Type(select, "Homf");
        select.Update(Idle with { Backspace = true }, 0f);
        Type(select, "e");
        Click(select, "Seed: ");
        Type(select, "42");

        Click(select, "Create");
        select.Update(Idle, 0f);

        Assert.Equal("Home", Assert.Single(_catalog.Worlds).Name);
        Assert.Equal(new WorldChoice("world-1", 42), select.Chosen);
    }

    [Fact]
    public void Create_BlankName_IsDisabled()
    {
        WorldSelect select = Open();
        Click(select, "Create new world");
        Type(select, "   ");

        Assert.False(Button(select, "Create").Enabled);
    }

    [Fact]
    public void Create_CatalogFails_ShowsTheErrorAndKeepsWhatWasTyped()
    {
        WorldSelect select = Open();
        Click(select, "Create new world");
        Type(select, "Home");
        _catalog.Failure = new IOException("The disk is full.");

        Click(select, "Create");
        select.Update(Idle, 0f);

        Assert.Null(select.Chosen);
        Assert.Contains(select.View.Labels, label => label.Text == "The disk is full.");
        Assert.Equal("Name: Home_", select.View.Buttons[0].Label);
    }

    [Fact]
    public void Play_ListedWorld_ChoosesItWithItsSeed()
    {
        _catalog.Add("Home", seed: 9);
        WorldSelect select = Open();

        Click(select, "Play");

        Assert.Equal(new WorldChoice("Home", 9), select.Chosen);
    }

    [Fact]
    public void Delete_Cancelled_KeepsTheWorld()
    {
        _catalog.Add("Home");
        WorldSelect select = Open();
        Click(select, "Delete");

        Click(select, "Cancel");
        select.Update(Idle, 0f);

        Assert.Single(_catalog.Worlds);
    }

    [Fact]
    public void Delete_Confirmed_RemovesTheWorldFromTheList()
    {
        _catalog.Add("Home");
        WorldSelect select = Open();
        Click(select, "Delete");
        Assert.Single(_catalog.Worlds);

        Click(select, "Delete");
        select.Update(Idle, 0f);

        Assert.Empty(_catalog.Worlds);
        Assert.DoesNotContain(select.View.Labels, label => label.Text == "Home");
    }

    [Fact]
    public void Delete_CatalogFails_ShowsTheErrorOnTheList()
    {
        _catalog.Add("Home");
        WorldSelect select = Open();
        Click(select, "Delete");
        _catalog.Failure = new IOException("The world is open.");

        Click(select, "Delete");
        select.Update(Idle, 0f);

        Assert.Contains(select.View.Labels, label => label.Text == "The world is open.");
        Assert.Contains(select.View.Labels, label => label.Text == "Home");
    }

    [Fact]
    public void Rename_Saved_ShowsTheNewName()
    {
        _catalog.Add("Home");
        WorldSelect select = Open();
        Click(select, "Rename");
        Type(select, " 2");

        Click(select, "Save");
        select.Update(Idle, 0f);

        Assert.Contains(select.View.Labels, label => label.Text == "Home 2");
    }

    [Fact]
    public void Escape_OnTheCreatePage_ReturnsToTheList()
    {
        WorldSelect select = Open();
        Click(select, "Create new world");

        select.Update(Idle with { TogglePause = true }, 0f);

        Assert.Contains(select.View.Labels, label => label.Text == "Select world");
    }

    [Fact]
    public void Fail_AfterAWorldWasChosen_ShowsTheErrorAndAllowsAnotherChoice()
    {
        _catalog.Add("Home");
        WorldSelect select = Open();
        Click(select, "Play");

        select.Fail("The world is damaged.");
        select.Update(Idle, 0f);

        Assert.Null(select.Chosen);
        Assert.Contains(select.View.Labels, label => label.Text == "The world is damaged.");
        Assert.True(Button(select, "Play").Enabled);
    }

    [Fact]
    public void NextWorlds_MoreThanAPage_ShowsTheRest()
    {
        for (int i = 0; i <= WorldSelectMenu.RowsPerPage; i++)
        {
            _catalog.Add($"World {i}");
        }

        WorldSelect select = Open();

        Click(select, "Next");

        Assert.Contains(select.View.Labels, label => label.Text == $"World {WorldSelectMenu.RowsPerPage}");
        Assert.DoesNotContain(select.View.Labels, label => label.Text == "World 0");
    }

    [Fact]
    public void View_ListingFails_ShowsTheErrorWithoutSayingThereAreNoWorlds()
    {
        _catalog.ListFailure = new UnauthorizedAccessException("Access is denied.");

        WorldSelect select = Open();

        Assert.Contains(select.View.Labels, label => label.Text == "Access is denied.");
        Assert.DoesNotContain(select.View.Labels, label => label.Text == "There are no worlds yet.");
    }

    [Fact]
    public void Retry_ListingWorksAgain_ShowsTheWorlds()
    {
        _catalog.Add("Home");
        _catalog.ListFailure = new IOException("The drive is not ready.");
        WorldSelect select = Open();
        _catalog.ListFailure = null;

        Click(select, "Retry");
        select.Update(Idle, 0f);

        Assert.Contains(select.View.Labels, label => label.Text == "Home");
        Assert.DoesNotContain(select.View.Buttons, button => button.Label == "Retry");
    }

    [Fact]
    public void Update_TimePasses_PulsesTheSameQuote()
    {
        WorldSelect select = Open();
        MenuLabel before = Quote(select);

        select.Update(Idle, 0.15f); // About a quarter of a pulse.

        MenuLabel after = Quote(select);
        Assert.Equal(before.Text, after.Text);
        Assert.NotEqual(before.FontSize, after.FontSize);
    }

    [Fact]
    public void View_OnEveryPage_ShowsTheVersion()
    {
        WorldSelect select = Open();
        Assert.Contains(select.View.Labels, label => label.Text == "v1.2.3");

        Click(select, "Create new world");

        Assert.Contains(select.View.Labels, label => label.Text == "v1.2.3");
    }

    private static MenuLabel Quote(WorldSelect select)
        => select.View.Labels.Single(label => Splashes.All.Contains(label.Text));

    private static InputState Idle => new(Vector2.Zero, Vector2.Zero, false, false, ScreenSize: Screen);

    // The catalog finishes at once, so one update takes in the first listing.
    private WorldSelect Open()
    {
        WorldSelect select = new(_catalog, new Random(1), "v1.2.3");
        select.Update(Idle, 0f);
        return select;
    }

    private static MenuButton Button(WorldSelect select, string label)
        => select.View.Buttons.Single(button => button.Label == label);

    private static void Click(WorldSelect select, string label)
    {
        UiRect bounds = Button(select, label).Bounds;
        select.Update(Idle with { Click = true, Pointer = new Vector2(bounds.X + 1f, bounds.Y + 1f) }, 0f);
    }

    private static void Type(WorldSelect select, string text) => select.Update(Idle with { TypedText = text }, 0f);
}
