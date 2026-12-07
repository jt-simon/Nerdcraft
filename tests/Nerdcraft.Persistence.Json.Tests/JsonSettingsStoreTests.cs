// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application;
using Nerdcraft.Application.Ports;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Persistence.Json.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "nerdcraft-tests-" + Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_directory, "settings.json");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_FileMissing_CreatesFileThatFollowsLaterDefaults()
    {
        JsonSettingsStore store = new(SettingsPath);
        GameSettings defaults = new();
        GameSettings later = new() { RenderDistance = 7, WorkerCount = 9 };

        SettingsLoadResult first = await store.LoadAsync(defaults, Token);
        SettingsLoadResult second = await store.LoadAsync(later, Token);

        Assert.Equal(defaults, first.Settings);
        Assert.Empty(first.Problems);
        Assert.True(File.Exists(SettingsPath));
        Assert.Equal(later, second.Settings);
    }

    [Fact]
    public async Task SaveAsync_UnchangedSettings_FollowLaterDefaults()
    {
        JsonSettingsStore store = new(SettingsPath);
        GameSettings later = new() { MaxUploadsPerFrame = 20 };

        await store.SaveAsync(new GameSettings { RenderDistance = 5 }, Token);
        SettingsLoadResult result = await store.LoadAsync(later, Token);

        Assert.Equal(later with { RenderDistance = 5 }, result.Settings);
    }

    [Fact]
    public async Task LoadAsync_LinkToMissingFile_ReportsProblemAndKeepsLink()
    {
        Directory.CreateDirectory(_directory);
        string target = Path.Combine(_directory, "elsewhere", "settings.json");
        File.CreateSymbolicLink(SettingsPath, target);
        GameSettings defaults = new();

        SettingsLoadResult result = await new JsonSettingsStore(SettingsPath).LoadAsync(defaults, Token);

        Assert.Equal(defaults, result.Settings);
        Assert.Single(result.Problems);
        Assert.Equal(target, new FileInfo(SettingsPath).LinkTarget);
    }

    [Fact]
    public async Task SaveAsync_ThenLoad_RestoresEverySavedSetting()
    {
        GameSettings saved = new()
        {
            RenderDistance = 5,
            FovYDegrees = 90.5f,
            ViewBobbing = false,
            MouseSensitivity = 0.25f,
            VSync = false,
            MaxFps = 0,
            Mipmaps = false,
            InvertMouseY = true,
            WorkerCount = 9,
            MaxUploadsPerFrame = 3,
            MaxChunkInstallsPerFrame = 11,
            MaxMeshRequestsPerFrame = 13,
            AutosaveSeconds = 17.5f,
            Username = "Steve_2",
            Seed = 42,
            Bounds = new WorldBounds(-16, 31),
        };
        JsonSettingsStore store = new(SettingsPath);
        GameSettings defaults = new();

        await store.SaveAsync(saved, Token);
        SettingsLoadResult result = await store.LoadAsync(defaults, Token);

        Assert.Equal(saved with { Seed = defaults.Seed, Bounds = defaults.Bounds }, result.Settings);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public async Task LoadAsync_MalformedJson_ReturnsDefaultsAndLeavesFileUnchanged()
    {
        const string Broken = "{ \"renderDistance\": 5,";
        await WriteFileAsync(Broken);
        GameSettings defaults = new();

        SettingsLoadResult result = await new JsonSettingsStore(SettingsPath).LoadAsync(defaults, Token);

        Assert.Equal(defaults, result.Settings);
        Assert.Single(result.Problems);
        Assert.Equal(Broken, await File.ReadAllTextAsync(SettingsPath, Token));
    }

    [Fact]
    public async Task LoadAsync_OneValueInvalid_KeepsTheOtherValues()
    {
        await WriteFileAsync("""{ "renderDistance": "far", "fovYDegrees": 500, "maxFps": 30 }""");
        GameSettings defaults = new();

        SettingsLoadResult result = await new JsonSettingsStore(SettingsPath).LoadAsync(defaults, Token);

        Assert.Equal(defaults with { MaxFps = 30 }, result.Settings);
        Assert.Collection(
            result.Problems,
            problem => Assert.Contains("renderDistance", problem),
            problem => Assert.Contains("fovYDegrees", problem));
    }

    [Theory]
    [InlineData("""{ "username": "ab" }""")]
    [InlineData("""{ "username": "has space" }""")]
    [InlineData("""{ "username": 7 }""")]
    public async Task LoadAsync_InvalidUsername_KeepsDefaultAndReportsIt(string content)
    {
        await WriteFileAsync(content);
        GameSettings defaults = new();

        SettingsLoadResult result = await new JsonSettingsStore(SettingsPath).LoadAsync(defaults, Token);

        Assert.Equal(defaults, result.Settings);
        Assert.Contains("username", Assert.Single(result.Problems));
    }

    [Fact]
    public async Task LoadAsync_PartialFile_KeepsDefaultsForMissingSettings()
    {
        await WriteFileAsync("""{ "version": 1, "viewBobbing": false }""");
        GameSettings defaults = new();

        SettingsLoadResult result = await new JsonSettingsStore(SettingsPath).LoadAsync(defaults, Token);

        Assert.Equal(defaults with { ViewBobbing = false }, result.Settings);
        Assert.Empty(result.Problems);
    }

    [Theory]
    [InlineData("""{ "RenderDistance": 20, "viewBobbing": false }""", "RenderDistance")]
    [InlineData("""{ "somethingNewer": [1, 2], "viewBobbing": false }""", "somethingNewer")]
    [InlineData("""{ "version": 2, "viewBobbing": false }""", "version")]
    public async Task LoadAsync_ContentItDoesNotKnow_ReportsItAndKeepsACopyOnSave(string content, string reported)
    {
        await WriteFileAsync(content);
        JsonSettingsStore store = new(SettingsPath);
        GameSettings defaults = new();

        SettingsLoadResult result = await store.LoadAsync(defaults, Token);
        await store.SaveAsync(result.Settings, Token);

        Assert.Equal(defaults with { ViewBobbing = false }, result.Settings);
        Assert.Contains(reported, Assert.Single(result.Problems));
        Assert.Equal(content, await File.ReadAllTextAsync(SettingsPath + ".bak", Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // The folder, not the file, is the link.
    public async Task SaveAsync_LinkTargetAppearsAfterLoad_KeepsCopyOfIt(bool linkFolder)
    {
        string elsewhere = Path.Combine(_directory, "drive");
        string target = Path.Combine(elsewhere, "settings.json");
        string linkedPath = SettingsPath;
        Directory.CreateDirectory(_directory);
        if (linkFolder)
        {
            string folder = Path.Combine(_directory, "config");
            Directory.CreateSymbolicLink(folder, elsewhere);
            linkedPath = Path.Combine(folder, "settings.json");
        }
        else
        {
            File.CreateSymbolicLink(linkedPath, target);
        }

        JsonSettingsStore store = new(linkedPath);
        SettingsLoadResult loaded = await store.LoadAsync(new GameSettings(), Token);
        const string Real = """{ "renderDistance": 20 }""";
        Directory.CreateDirectory(elsewhere);
        await File.WriteAllTextAsync(target, Real, Token);

        await store.SaveAsync(new GameSettings { FovYDegrees = 90f }, Token);

        Assert.Single(loaded.Problems);
        Assert.Equal(Real, await File.ReadAllTextAsync(linkedPath + ".bak", Token));
    }

    [Theory]
    [InlineData("{ \"renderDistance\": 5,")]
    [InlineData("""{ "renderDistance": 500 }""")]
    public async Task SaveAsync_AfterLoadingBadFile_KeepsCopyOfIt(string content)
    {
        await WriteFileAsync(content);
        JsonSettingsStore store = new(SettingsPath);
        await store.LoadAsync(new GameSettings(), Token);

        await store.SaveAsync(new GameSettings { RenderDistance = 5 }, Token);

        Assert.Equal(content, await File.ReadAllTextAsync(SettingsPath + ".bak", Token));
        SettingsLoadResult saved = await store.LoadAsync(new GameSettings(), Token);
        Assert.Equal(5, saved.Settings.RenderDistance);
    }

    [Fact]
    public async Task SaveAsync_ThroughLink_UpdatesTargetAndKeepsLink()
    {
        Directory.CreateDirectory(_directory);
        string target = Path.Combine(_directory, "target.json");
        await File.WriteAllTextAsync(target, "{}", Token);
        File.CreateSymbolicLink(SettingsPath, target);

        await new JsonSettingsStore(SettingsPath).SaveAsync(new GameSettings { RenderDistance = 5 }, Token);

        Assert.Equal(target, new FileInfo(SettingsPath).LinkTarget);
        Assert.Contains("\"renderDistance\": 5", await File.ReadAllTextAsync(target, Token));
    }

    [Fact]
    public async Task SaveAsync_LinkToMissingFile_ThrowsAndKeepsLink()
    {
        Directory.CreateDirectory(_directory);
        string target = Path.Combine(_directory, "elsewhere", "settings.json");
        File.CreateSymbolicLink(SettingsPath, target);

        await Assert.ThrowsAsync<IOException>(
            async () => await new JsonSettingsStore(SettingsPath).SaveAsync(new GameSettings(), Token));

        Assert.Equal(target, new FileInfo(SettingsPath).LinkTarget);
        Assert.False(Directory.Exists(Path.GetDirectoryName(target)));
    }

    private async Task WriteFileAsync(string content)
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(SettingsPath, content, Token);
    }
}
