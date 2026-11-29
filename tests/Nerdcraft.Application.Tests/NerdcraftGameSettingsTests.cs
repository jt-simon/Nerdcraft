// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Input;
using Nerdcraft.Application.Meshing;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Application.Ui;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Tests;

public class NerdcraftGameSettingsTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly Vector2 Screen = new(1280f, 720f);
    private static readonly InputState Idle = new(Vector2.Zero, Vector2.Zero, false, false, ScreenSize: Screen);
    private static readonly InputState PauseKey = Idle with { TogglePause = true };

    // One chunk tall. At render distance 4 the column four chunks east of spawn is loaded. At distance 2 it is unloaded, while
    // the ring one beyond the distance is kept so that crossing a border does not thrash.
    private static readonly GameSettings Small = new() { RenderDistance = 4, Bounds = TestWorlds.OneRow, MaxUploadsPerFrame = 128 };
    private static readonly ChunkPosition FourEast = new(4, 0, 0);

    private readonly VoxelWorld _world = new();
    private readonly InMemoryChunkStore _chunks = new();
    private readonly InMemorySettingsStore _store = new();
    private readonly FakeRenderer _renderer = new();
    private readonly NerdcraftGame _game;

    public NerdcraftGameSettingsTests()
    {
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher(), _chunks);
        _game = new NerdcraftGame(Small, queue, _world, spawnHeight: 8f, _chunks, _store);
    }

    [Fact]
    public void Update_FieldOfViewRaisedInMenu_ChangesCamera()
    {
        OpenSettings();

        Click("Field of view", "+");
        _game.Render(_renderer);

        Assert.Equal(75f, _renderer.Cameras[^1].FovYDegrees);
    }

    [Fact]
    public void Update_RenderDistanceLowered_MovesFogUnloadsOuterChunksAndKeepsTheirEdits()
    {
        Settle();
        BlockPosition edit = new((FourEast.X * Chunk.Size) + 1, Chunk.Size - 1, 1);
        Assert.True(_world.SetBlock(edit, BlockTypes.Stone));
        Settle();
        OpenSettings();

        Click("Render distance", "-");
        Click("Render distance", "-");
        Settle();

        Assert.False(_world.IsLoaded(FourEast));
        Assert.Equal(BlockTypes.Stone, _chunks.Get(FourEast)?[Chunk.Index(1, Chunk.Size - 1, 1)]);
        Assert.NotEmpty(_renderer.Releases);
        Assert.Equal(new DistanceFog(12f, 16f), _renderer.FogRanges[^1]);
    }

    [Fact]
    public void Update_RenderDistanceRaised_LoadsFartherChunks()
    {
        Settle();
        OpenSettings();

        Click("Render distance", "+");
        Settle();

        Assert.True(_world.IsLoaded(new ChunkPosition(5, 0, 0)));
    }

    [Fact]
    public void Update_RenderDistanceChangedWhileWorkIsInFlight_SettlesOnTheNewRadius()
    {
        _game.Update(Idle, 0f); // Terrain is requested but not installed.
        OpenSettings();

        Click("Render distance", "-");
        Click("Render distance", "-");
        Click("Render distance", "+");
        Click("Render distance", "-");
        _game.Update(Idle with { ToggleDebug = true }, 0f);
        Settle();

        Assert.True(_world.IsLoaded(new ChunkPosition(2, 0, 0)));
        Assert.False(_world.IsLoaded(FourEast));

        // Every mesh still on the renderer belongs to a loaded chunk, which here has at most one: none was leaked.
        int liveMeshes = _renderer.Uploads.Except(_renderer.Releases).Count();
        Assert.Equal(_renderer.DebugOverlays[^1]!.Value.Stats.ChunksMeshed, liveMeshes);
    }

    [Fact]
    public void Update_MouseSensitivityRaised_ScalesTurnAfterResuming()
    {
        OpenSettings();
        Click("Mouse sensitivity", "+");
        _game.Update(PauseKey, 0f);
        _game.Update(PauseKey, 0f);
        for (int i = 0; i < 3; i++)
        {
            _game.Update(Idle, 0f); // Look is ignored while the cursor is recaptured.
        }

        _game.Update(Idle with { LookDelta = new Vector2(100f, 0f) }, 0f);
        _game.Render(_renderer);

        Vector3 forward = _renderer.CameraForwards[^1];
        Assert.Equal(12f, float.RadiansToDegrees(MathF.Atan2(forward.X, -forward.Z)), 0.001f);
    }

    [Theory]
    [InlineData(false, 10f)]
    [InlineData(true, -10f)]
    public void Update_MouseMovedUp_PitchFollowsInvertSetting(bool invert, float expectedPitch)
    {
        OpenSettings();
        if (invert)
        {
            Click("Invert mouse Y", "Off");
        }

        _game.Update(PauseKey, 0f);
        _game.Update(PauseKey, 0f);
        for (int i = 0; i < 3; i++)
        {
            _game.Update(Idle, 0f); // Look is ignored while the cursor is recaptured.
        }

        _game.Update(Idle with { LookDelta = new Vector2(0f, -100f) }, 0f);
        _game.Render(_renderer);

        Assert.Equal(expectedPitch, float.RadiansToDegrees(MathF.Asin(_renderer.CameraForwards[^1].Y)), 0.001f);
    }

    [Fact]
    public void Constructor_InvertMouseYSet_AppliesFromTheStart()
    {
        NerdcraftGame game = new(
            Small with { InvertMouseY = true }, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld());

        game.Update(Idle with { LookDelta = new Vector2(0f, -100f) }, 0f);
        game.Render(_renderer);

        Assert.True(_renderer.CameraForwards[^1].Y < 0f);
    }

    [Fact]
    public void Update_ViewBobbingTurnedOffWhileBobbing_SettlesTheCamera()
    {
        Settle();
        for (int i = 0; i < 20; i++)
        {
            _game.Update(Idle with { Move = Vector2.UnitY }, 0.05f);
        }

        _game.Update(Idle with { ToggleDebug = true }, 0f);
        _game.Render(_renderer);
        Assert.NotEqual(_renderer.DebugOverlays[^1]!.Value.CameraPosition, _renderer.Cameras[^1].Position);
        OpenSettings();

        Click("View bobbing", "On");
        _game.Render(_renderer);

        Assert.Equal(_renderer.DebugOverlays[^1]!.Value.CameraPosition, _renderer.Cameras[^1].Position);
    }

    [Fact]
    public void Update_PauseKeyInSettings_ReturnsToPauseMenuThenResumes()
    {
        OpenSettings();

        _game.Update(PauseKey, 0f);
        _game.Render(_renderer);

        Assert.True(_game.IsPaused);
        Assert.Contains(_renderer.Menus[^1]!.Value.Buttons, button => button.Label == "Resume");
        _game.Update(PauseKey, 0f);
        Assert.False(_game.IsPaused);
    }

    [Fact]
    public void Update_WorkerThreadsChanged_SaysARestartIsNeeded()
    {
        OpenSettings();
        Click(null, "Advanced");
        string direction = _game.Settings.WorkerCount > 1 ? "-" : "+";

        Click("Worker threads", direction, SettingsPage.Advanced);
        _game.Render(_renderer);

        Assert.Contains(_renderer.Menus[^1]!.Value.Labels, label => label.Text == "Restart to apply worker threads");
    }

    [Fact]
    public async Task Update_SettingsLeftAfterChanges_SavesTheResultOnce()
    {
        OpenSettings();
        Click("Field of view", "+");
        Click("Field of view", "+");
        Assert.Equal(0, _store.Attempts);

        Click(null, "Done");

        await WaitUntilAsync(() => _store.Saved.Count == 1);
        await _game.DisposeAsync();
        Assert.Equal(80f, Assert.Single(_store.Saved).FovYDegrees);
    }

    [Fact]
    public async Task Update_SettingsLeftWithoutChanges_SavesNothing()
    {
        OpenSettings();

        Click(null, "Done");
        await _game.DisposeAsync();

        Assert.Equal(0, _store.Attempts);
    }

    [Fact]
    public async Task Update_SettingsSaveFails_ShowsItAndRetriesOnTheNextExit()
    {
        _store.Failure = new IOException("The disk is full.");
        OpenSettings();
        Click("Field of view", "+");
        Click(null, "Done");

        await WaitUntilAsync(() =>
        {
            _game.Update(Idle, 0f);
            return _game.SettingsSaveError is not null;
        });
        _game.Render(_renderer);

        Assert.True(_game.IsPaused);
        Assert.Contains(_renderer.Menus[^1]!.Value.Labels, label => label.Text == "Could not save settings");

        _store.Failure = null;
        Click(PauseMenu.SettingsIndex);
        Click(null, "Done");
        await WaitUntilAsync(() =>
        {
            _game.Update(Idle, 0f);
            return _game.SettingsSaveError is null;
        });
        Assert.Single(_store.Saved);
    }

    [Fact]
    public async Task DisposeAsync_SettingsChangedWithMenuOpen_SavesThem()
    {
        OpenSettings();
        Click("Field of view", "+");

        await _game.DisposeAsync();

        Assert.Equal(75f, Assert.Single(_store.Saved).FovYDegrees);
    }

    [Fact]
    public async Task DisposeAsync_SettingsStoreFails_StillSavesTheWorld()
    {
        Settle();
        Assert.True(_world.SetBlock(new BlockPosition(1, Chunk.Size - 1, 1), BlockTypes.Stone));
        _store.Failure = new UnauthorizedAccessException("Read only.");
        OpenSettings();
        Click("Field of view", "+");

        await _game.DisposeAsync();

        Assert.Equal(1, _chunks.SaveCount(new ChunkPosition(0, 0, 0)));
        Assert.Equal("Read only.", _game.SettingsSaveError);
    }

    [Fact]
    public async Task DisposeAsync_OlderSaveFailedUnexpectedlyAfterANewerOneWasQueued_Rethrows()
    {
        GatedFailingStore store = new();
        NerdcraftGame game = new(
            Small, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(), settingsStore: store);
        game.Update(PauseKey, 0f);
        for (int save = 0; save < 2; save++)
        {
            ClickAt(game, PauseMenu.Layout(Screen, Vector2.Zero).Buttons[PauseMenu.SettingsIndex].Bounds);
            ClickAt(game, SettingsMenuClicks.Button(game.Settings, SettingsPage.General, "Field of view", "+").Bounds);
            ClickAt(game, SettingsMenuClicks.Button(game.Settings, SettingsPage.General, null, "Done").Bounds);
        }

        store.FailFirstSave();

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await game.DisposeAsync());
    }

    [Fact]
    public async Task DisposeAsync_ChunkAndSettingsStoresBothThrow_ThrowsTheChunkFailure()
    {
        VoxelWorld world = new();
        InMemorySettingsStore settings = new() { Failure = new InvalidOperationException("Settings broke.") };
        NerdcraftGame game = new(
            Small, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), world, spawnHeight: 8f,
            new UnwritableChunkStore(), settings);
        game.Update(Idle, 0f);
        game.Update(Idle, 0f);
        Assert.True(world.SetBlock(new BlockPosition(1, Chunk.Size - 1, 1), BlockTypes.Stone));
        game.Update(PauseKey, 0f);
        ClickAt(game, PauseMenu.Layout(Screen, Vector2.Zero).Buttons[PauseMenu.SettingsIndex].Bounds);
        ClickAt(game, SettingsMenuClicks.Button(game.Settings, SettingsPage.General, "Field of view", "+").Bounds);

        IOException failure = await Assert.ThrowsAsync<IOException>(async () => await game.DisposeAsync());

        Assert.Equal("The disk is full.", failure.Message);
        Assert.Equal("Settings broke.", game.SettingsSaveError);
    }

    private void Settle()
    {
        for (int frame = 0; frame < 8; frame++)
        {
            _game.Update(Idle, 0f);
            _game.Render(_renderer);
        }
    }

    private void OpenSettings()
    {
        _game.Update(PauseKey, 0f);
        Click(PauseMenu.SettingsIndex);
    }

    private void Click(int pauseMenuButton) => ClickAt(PauseMenu.Layout(Screen, Vector2.Zero).Buttons[pauseMenuButton].Bounds);

    private void Click(string? row, string text, SettingsPage page = SettingsPage.General)
        => ClickAt(SettingsMenuClicks.Button(_game.Settings, page, row, text).Bounds);

    private void ClickAt(UiRect bounds) => ClickAt(_game, bounds);

    private static void ClickAt(NerdcraftGame game, UiRect bounds)
    {
        Vector2 center = new(bounds.X + (bounds.Width / 2f), bounds.Y + (bounds.Height / 2f));
        game.Update(Idle with { Pointer = center, Click = true }, 0f);
    }

    // The first save waits to be released and then fails with an error that is not a storage error; later saves succeed.
    private sealed class GatedFailingStore : ISettingsStore
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _saves;

        public void FailFirstSave() => _first.SetException(new InvalidOperationException("A bug."));

        public ValueTask<SettingsLoadResult> LoadAsync(GameSettings defaults, CancellationToken cancellationToken)
            => ValueTask.FromResult(new SettingsLoadResult(defaults, []));

        public ValueTask SaveAsync(GameSettings settings, CancellationToken cancellationToken)
            => Interlocked.Increment(ref _saves) == 1 ? new ValueTask(_first.Task) : ValueTask.CompletedTask;
    }

    // Holds nothing and fails every save of an edit.
    private sealed class UnwritableChunkStore : IChunkStore
    {
        public void ReadColumn(int chunkX, int chunkZ, int minChunkY, int maxChunkY, Span<BlockId> blocks, Span<bool> found, CancellationToken cancellationToken)
            => found.Clear();

        public void Save(ChunkPosition position, ReadOnlySpan<BlockId> blocks) => throw new IOException("The disk is full.");

        public ValueTask SaveGeneratedAsync(ChunkPosition position, ReadOnlyMemory<BlockId> blocks, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);
        while (!condition())
        {
            await Task.Delay(5, cts.Token);
        }
    }
}
