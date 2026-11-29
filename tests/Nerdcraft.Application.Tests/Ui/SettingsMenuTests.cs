// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Application.Ui;

namespace Nerdcraft.Application.Tests.Ui;

public class SettingsMenuTests
{
    private static readonly Vector2 Screen = new(1280f, 720f);

    [Fact]
    public void Layout_ValueBetweenSteps_ShowsItAndStepsToItsNeighbors()
    {
        GameSettings settings = new() { FovYDegrees = 72f };

        Assert.Contains(Layout(settings).View.Labels, label => label.Text == "72");
        Assert.Equal(70f, SettingsMenuClicks.Action(settings, "Field of view", "-").Change?.FovYDegrees);
        Assert.Equal(75f, SettingsMenuClicks.Action(settings, "Field of view", "+").Change?.FovYDegrees);
    }

    [Fact]
    public void Layout_ValueOutsideTheSteps_OnlyStepsTowardThem()
    {
        GameSettings settings = new() { RenderDistance = 0 };

        Assert.Null(SettingsMenuClicks.Action(settings, "Render distance", "-").Change);
        Assert.Equal(2, SettingsMenuClicks.Action(settings, "Render distance", "+").Change?.RenderDistance);
    }

    [Fact]
    public void Layout_FpsCap_PutsUnlimitedAfterTheHighestCap()
    {
        GameSettings highest = new() { MaxFps = 360 };

        GameSettings? unlimited = SettingsMenuClicks.Action(highest, "FPS cap", "+").Change;

        Assert.NotNull(unlimited);
        Assert.Equal(0, unlimited.MaxFps);
        Assert.Null(SettingsMenuClicks.Action(unlimited, "FPS cap", "+").Change);
        Assert.Equal(360, SettingsMenuClicks.Action(unlimited, "FPS cap", "-").Change?.MaxFps);
    }

    [Fact]
    public void Layout_ButtonAtEndOfList_IsDisabledAndNotHovered()
    {
        GameSettings settings = new() { RenderDistance = 32 };
        UiRect plus = SettingsMenuClicks.Button(settings, SettingsPage.General, "Render distance", "+").Bounds;

        MenuButton button = SettingsMenu.Layout(settings, SettingsPage.General, Screen, new Vector2(plus.X, plus.Y))
            .View.Buttons.Single(b => b.Bounds == plus);

        Assert.False(button.Enabled);
        Assert.False(button.Hovered);
    }

    [Fact]
    public void Layout_ResetPage_RestoresEveryGeneralSettingAndLeavesAdvancedOnes()
    {
        GameSettings changed = new()
        {
            RenderDistance = 5,
            FovYDegrees = 90f,
            MouseSensitivity = 0.5f,
            InvertMouseY = true,
            ViewBobbing = false,
            VSync = false,
            MaxFps = 0,
            Mipmaps = false,
            MaxUploadsPerFrame = 32,
        };

        GameSettings? reset = SettingsMenuClicks.Action(changed, null, "Reset page").Change;

        Assert.Equal(new GameSettings { MaxUploadsPerFrame = 32 }, reset);
    }

    [Fact]
    public void Layout_ResetAdvancedPage_RestoresEveryAdvancedSettingAndLeavesGeneralOnes()
    {
        GameSettings defaults = new();
        GameSettings changed = new()
        {
            FovYDegrees = 90f,
            WorkerCount = defaults.WorkerCount + 1,
            MaxUploadsPerFrame = 32,
            MaxChunkInstallsPerFrame = 32,
            MaxMeshRequestsPerFrame = 32,
            AutosaveSeconds = 60f,
        };

        GameSettings? reset = SettingsMenuClicks.Action(changed, null, "Reset page", SettingsPage.Advanced).Change;

        Assert.Equal(defaults with { FovYDegrees = 90f }, reset);
    }

    [Fact]
    public void Layout_PageAlreadyAtDefaults_DisablesReset()
    {
        GameSettings onlyAdvancedChanged = new() { MaxUploadsPerFrame = 32 };

        Assert.False(SettingsMenuClicks.Button(onlyAdvancedChanged, SettingsPage.General, null, "Reset page").Enabled);
    }

    [Theory]
    [InlineData(SettingsPage.General)]
    [InlineData(SettingsPage.Advanced)]
    public void Layout_AtDefaultWindowSize_FitsWithoutOverlap(SettingsPage page)
    {
        MenuView view = SettingsMenu.Layout(new GameSettings(), page, Screen, Vector2.Zero, ["A note", "Another"]).View;
        UiRect[] areas = [.. view.Labels.Select(l => l.Bounds), .. view.Buttons.Select(b => b.Bounds)];

        Assert.All(areas, a => Assert.True(a.X >= 0 && a.Y >= 0 && a.X + a.Width <= Screen.X && a.Y + a.Height <= Screen.Y));
        for (int i = 0; i < areas.Length; i++)
        {
            for (int j = i + 1; j < areas.Length; j++)
            {
                UiRect a = areas[i];
                UiRect b = areas[j];
                Assert.False(a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height);
            }
        }
    }

    private static SettingsMenuLayout Layout(GameSettings settings)
        => SettingsMenu.Layout(settings, SettingsPage.General, Screen, Vector2.Zero);
}
