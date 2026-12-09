// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Chat;
using Nerdcraft.Application.Input;
using Nerdcraft.Application.Meshing;
using Nerdcraft.Application.Player;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Streaming;
using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Application.Ui;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.Items;
using Nerdcraft.Domain.Physics;
using Nerdcraft.Domain.World;
using Nerdcraft.Domain.World.Generation;

namespace Nerdcraft.Application.Tests;

public class NerdcraftGameTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly InputState ToggleDebug = new(Vector2.Zero, Vector2.Zero, false, false, ToggleDebug: true);

    private static readonly InputState LookDown = new(Vector2.Zero, new Vector2(0f, 600f), false, false);

    private static readonly Vector2 Screen = new(800f, 600f);
    private static readonly InputState TogglePause = new(Vector2.Zero, Vector2.Zero, false, false, TogglePause: true, ScreenSize: Screen);

    // Each of these would otherwise start a game that runs but never shows any terrain.
    public static TheoryData<string> InvalidSettingNames =>
    [
        nameof(GameSettings.RenderDistance),
        nameof(GameSettings.Bounds),
        nameof(GameSettings.WorkerCount),
        nameof(GameSettings.MaxUploadsPerFrame),
        nameof(GameSettings.MaxChunkInstallsPerFrame),
        nameof(GameSettings.MaxMeshRequestsPerFrame),
        nameof(GameSettings.FovYDegrees),
        nameof(GameSettings.AutosaveSeconds),
        nameof(GameSettings.MouseSensitivity),
        nameof(GameSettings.MaxFps),
    ];

    [Fact]
    public void Update_MouseSensitivity_ScalesTurn()
    {
        GameSettings settings = new() { RenderDistance = 0, Bounds = TestWorlds.OneRow, MouseSensitivity = 0.5f };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld());
        FakeRenderer renderer = new();

        game.Update(new InputState(Vector2.Zero, new Vector2(20f, -10f), false, false), 0f);
        game.Render(renderer);

        Vector3 forward = renderer.CameraForwards[^1];
        Assert.Equal(10f, float.RadiansToDegrees(MathF.Atan2(forward.X, -forward.Z)), 0.001f);
        Assert.Equal(5f, float.RadiansToDegrees(MathF.Asin(forward.Y)), 0.001f);
    }

    [Fact]
    public void ReplaceInvalid_ValuesAtUpperLimits_KeepsThem()
    {
        GameSettings settings = new()
        {
            RenderDistance = 32,
            WorkerCount = 64,
            MaxUploadsPerFrame = 256,
            MaxChunkInstallsPerFrame = 1024,
            MaxMeshRequestsPerFrame = 256,
            AutosaveSeconds = 3600f,
            MouseSensitivity = 10f,
            MaxFps = 1000,
        };

        GameSettings result = settings.ReplaceInvalid(new GameSettings(), out IReadOnlyList<string> replaced);

        Assert.Equal(settings, result);
        Assert.Empty(replaced);
    }

    [Fact]
    public void ReplaceInvalid_ValuesAboveUpperLimits_ReplacesEach()
    {
        GameSettings settings = new()
        {
            RenderDistance = 33,
            WorkerCount = 65,
            MaxUploadsPerFrame = 257,
            MaxChunkInstallsPerFrame = 1025,
            MaxMeshRequestsPerFrame = 257,
            AutosaveSeconds = 3601f,
            MouseSensitivity = 10.1f,
            MaxFps = 1001,
        };
        GameSettings defaults = new();

        GameSettings result = settings.ReplaceInvalid(defaults, out IReadOnlyList<string> replaced);

        Assert.Equal(defaults, result);
        Assert.Equal(8, replaced.Count);
    }

    [Fact]
    public void ReplaceInvalid_OutOfRangeValue_TakesDefaultAndIsReported()
    {
        GameSettings settings = new() { RenderDistance = 3, FovYDegrees = 180f };

        GameSettings result = settings.ReplaceInvalid(new GameSettings { FovYDegrees = 60f }, out IReadOnlyList<string> replaced);

        Assert.Equal(settings with { FovYDegrees = 60f }, result);
        Assert.Equal([nameof(GameSettings.FovYDegrees)], replaced);
    }

    [Theory]
    [MemberData(nameof(InvalidSettingNames))]
    public void Create_SettingOutOfRange_Throws(string settingName)
        => Assert.Throws<ArgumentOutOfRangeException>(() => NerdcraftGame.Create(Invalid(settingName)));

    [Theory]
    [MemberData(nameof(InvalidSettingNames))]
    public void Constructor_SettingOutOfRange_Throws(string settingName)
    {
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher());

        Assert.Throws<ArgumentOutOfRangeException>(() => new NerdcraftGame(Invalid(settingName), queue, new VoxelWorld()));
    }

    [Theory]
    [InlineData(0, 6f, 8f)]
    [InlineData(1, 9f, 12f)]
    [InlineData(12, 126f, 168f)]
    public async Task Render_RenderDistanceConfigured_UsesMatchingFogRange(int renderDistance, float startBlocks, float endBlocks)
    {
        GameSettings settings = new() { RenderDistance = renderDistance, Bounds = TestWorlds.OneRow };
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher());
        await using NerdcraftGame game = new(settings, queue, new VoxelWorld());
        FakeRenderer renderer = new();

        game.Render(renderer);

        DistanceFog fog = Assert.Single(renderer.FogRanges);
        Assert.Equal(new DistanceFog(startBlocks, endBlocks), fog);
        Assert.True(fog.StartBlocks > LocalPlayer.ReachBlocks);
    }

    [Fact]
    public async Task DisposeAsync_ModifiedChunks_AreSaved()
    {
        InMemoryChunkStore store = new();
        ChunkPosition position = new(0, 0, 0);
        VoxelWorld world = TestWorlds.WithEmptyChunks(position);
        NerdcraftGame game = new(new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow }, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher(), store), world, store: store);
        world.SetBlock(new BlockPosition(1, 1, 1), BlockTypes.Stone);

        await game.DisposeAsync();

        Assert.Equal(BlockTypes.Stone, store.Get(position)?[Chunk.Index(1, 1, 1)]);
    }

    [Fact]
    public async Task DisposeAsync_StoreFails_StillDisposesTheWorkQueue()
    {
        VoxelWorld world = TestWorlds.WithEmptyChunks(new ChunkPosition(0, 0, 0));
        DisposableQueue queue = new();
        NerdcraftGame game = new(new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow }, queue, world, store: new ThrowingStore());
        world.SetBlock(new BlockPosition(1, 1, 1), BlockTypes.Stone);

        await Assert.ThrowsAsync<IOException>(async () => await game.DisposeAsync());

        Assert.True(queue.Disposed);
    }

    [Fact]
    public async Task Update_AutosaveIntervalElapsed_SavesModifiedChunksOnce()
    {
        InMemoryChunkStore store = new();
        ChunkPosition position = new(0, 0, 0);
        VoxelWorld world = new();
        GameSettings settings = new() { RenderDistance = 0, Bounds = TestWorlds.OneRow, AutosaveSeconds = 5f };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher(), store), world, store: store);
        game.Update(default, 0.1f, 0.1f); // Requests the terrain; the next update installs it.
        game.Update(default, 0.1f, 0.1f);
        Assert.True(world.SetBlock(new BlockPosition(1, Chunk.Size - 1, 1), BlockTypes.Stone));

        game.Update(default, 0.1f, 4f);
        Assert.Equal(0, store.SaveCount(position));
        game.Update(default, 0.1f, 1.5f);
        game.Update(default, 0.1f, 6f);

        Assert.Equal(1, store.SaveCount(position));
        await game.DisposeAsync();
    }

    [Fact]
    public async Task Update_AutosaveWithUnchangedPlayer_DoesNotSaveItAgain()
    {
        InMemoryPlayerStore players = new();
        GameSettings settings = new() { RenderDistance = 0, Bounds = TestWorlds.OneRow, AutosaveSeconds = 5f };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(), playerStore: players);

        // No simulation time passes, so the player cannot move between the two autosaves.
        game.Update(default, 0f, 6f);
        game.Update(default, 0f, 6f);

        Assert.Equal(1, players.SaveCount);
        await game.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_PlayerTurned_SavesThePlayer()
    {
        InMemoryPlayerStore players = new();
        GameSettings settings = new() { RenderDistance = 0, Bounds = TestWorlds.OneRow, MouseSensitivity = 0.5f };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(), playerStore: players);
        game.Update(new InputState(Vector2.Zero, new Vector2(20f, -10f), false, false), 0f);

        await game.DisposeAsync();

        SavedPlayer? saved = players.Load(NerdcraftGame.LocalPlayerId);
        Assert.NotNull(saved);
        Assert.Equal((10f, 5f), (saved.YawDegrees, saved.PitchDegrees));
    }

    [Fact]
    public async Task Constructor_SavedPlayer_RestoresPositionLookFlightAndHotbar()
    {
        SavedPlayer saved = FlyingPlayer(new Vector3(100.5f, 80f, -40.5f));
        InMemoryPlayerStore players = new();
        players.Save(NerdcraftGame.LocalPlayerId, saved);
        NerdcraftGame game = new(
            new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow, MouseSensitivity = 0.5f },
            new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(), playerStore: players);
        game.Update(new InputState(Vector2.Zero, new Vector2(20f, 0f), false, false), 0f);

        await game.DisposeAsync();

        // What the game saves back is what it restored, turned by 10 degrees.
        Assert.Equal(saved with { YawDegrees = 145f }, players.Load(NerdcraftGame.LocalPlayerId));
    }

    [Fact]
    public async Task DisposeAsync_RestoredPlayerUnchanged_DoesNotSaveItAgain()
    {
        InMemoryPlayerStore players = new();
        players.Save(NerdcraftGame.LocalPlayerId, FlyingPlayer(new Vector3(100.5f, 80f, -40.5f)));
        NerdcraftGame game = new(
            new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow },
            new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(), playerStore: players);

        await game.DisposeAsync();

        Assert.Equal(1, players.SaveCount);
    }

    [Theory]
    [InlineData(true, 80f)] // Asked to respawn.
    [InlineData(false, -100f)] // Below the world and not flying, so falling forever.
    public async Task Constructor_RespawnOrSavedBelowWorld_StartsAtSpawnWithTheHotbar(bool respawn, float savedY)
    {
        SavedPlayer saved = FlyingPlayer(new Vector3(100.5f, savedY, -40.5f)) with { Flying = respawn, Noclip = false };
        InMemoryPlayerStore players = new();
        players.Save(NerdcraftGame.LocalPlayerId, saved);
        NerdcraftGame game = new(
            new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow },
            new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(), spawnHeight: 56f,
            playerStore: players, respawn: respawn);

        await game.DisposeAsync();

        Assert.Equal(
            saved with { Position = new Vector3(8.5f, 56f, 8.5f), YawDegrees = 0f, PitchDegrees = 0f, Flying = false },
            players.Load(NerdcraftGame.LocalPlayerId));
    }

    [Fact]
    public async Task Update_EditedChunkUnloads_SavesThePlayerInTheSameFrame()
    {
        InMemoryChunkStore store = new();
        ChunkPosition position = new(0, 0, 0);
        VoxelWorld world = new();
        InMemoryPlayerStore players = new();
        players.Save(NerdcraftGame.LocalPlayerId, FlyingPlayer(new Vector3(8.5f, 8f, 8.5f)) with { YawDegrees = 90f });
        NerdcraftGame game = new(
            new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow },
            new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher(), store), world, store: store, playerStore: players);
        game.Update(default, 0f, 0f); // Requests the terrain; the next update installs it.
        game.Update(default, 0f, 0f);
        Assert.True(world.SetBlock(new BlockPosition(1, Chunk.Size - 1, 1), BlockTypes.Stone));
        InputState forward = new(new Vector2(0f, 1f), Vector2.Zero, false, false);

        // Flies east until the edited chunk unloads. No real time passes, so no autosave is due.
        for (int frame = 0; frame < 200 && store.SaveCount(position) == 0; frame++)
        {
            Assert.Equal(1, players.SaveCount);
            game.Update(forward, 0.05f, 0f);
        }

        Assert.Equal(1, store.SaveCount(position));
        Assert.Equal(2, players.SaveCount);
        await game.DisposeAsync();
    }

    private static SavedPlayer FlyingPlayer(Vector3 position)
    {
        ItemStack[] slots = new ItemStack[Inventory.SlotCount];
        slots[3] = new ItemStack(BlockTypes.Sand, 12);
        return new SavedPlayer(0, position, 135f, -20f, Flying: true, Noclip: true, SelectedSlot: 3, slots);
    }

    [Fact]
    public async Task Update_VeryShortFramesNearLongAutosaveInterval_StillSaves()
    {
        InMemoryChunkStore store = new();
        ChunkPosition position = new(0, 0, 0);
        VoxelWorld world = new();
        GameSettings settings = new() { RenderDistance = 0, Bounds = TestWorlds.OneRow, AutosaveSeconds = 3600f };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher(), store), world, store: store);
        game.Update(default, 0f, 0f); // Requests the terrain; the next update installs it.
        game.Update(default, 0f, 0f);
        Assert.True(world.SetBlock(new BlockPosition(1, Chunk.Size - 1, 1), BlockTypes.Stone));
        game.Update(default, 0f, 3599.99f);

        // 20 ms in steps too small to change a float total this large.
        for (int i = 0; i < 200; i++)
        {
            game.Update(default, 0f, 0.0001f);
        }

        Assert.Equal(1, store.SaveCount(position));
        await game.DisposeAsync();
    }

    [Fact]
    public void Constructor_WithSavedTime_RendersThatTime()
    {
        InMemoryWorldClockStore clock = new() { Time = new WorldTime(18000) };
        NerdcraftGame game = CreateClockGame(clock);
        FakeRenderer renderer = new();

        game.Render(renderer);

        Assert.Equal(SkyView.At(new WorldTime(18000)), renderer.Skies[^1]);
    }

    [Fact]
    public async Task DisposeAsync_AfterPlaying_SavesTheAdvancedTime()
    {
        InMemoryWorldClockStore clock = new() { Time = new WorldTime(500) };
        NerdcraftGame game = CreateClockGame(clock);

        game.Update(default, 2f);
        await game.DisposeAsync();

        Assert.Equal(new WorldTime(540), clock.Time);
    }

    [Fact]
    public async Task Update_WhilePaused_DoesNotAdvanceTime()
    {
        InMemoryWorldClockStore clock = new() { Time = new WorldTime(500) };
        NerdcraftGame game = CreateClockGame(clock);

        game.Update(TogglePause, 2f);
        game.Update(default, 2f);
        await game.DisposeAsync();

        Assert.Equal(new WorldTime(500), clock.Time);
    }

    // An SQLite world holds the time back until a player save, so an otherwise unchanged player must be saved too.
    [Fact]
    public void Update_AutosaveWithOnlyTheTimeChanged_SavesThePlayer()
    {
        InMemoryPlayerStore players = new();
        NerdcraftGame game = CreateClockGame(new InMemoryWorldClockStore(), players);
        game.Update(default, 0f, 1000f);
        int saved = players.SaveCount;

        game.Update(default, 0.05f, 1000f);

        Assert.Equal(saved + 1, players.SaveCount);
    }

    [Fact]
    public async Task Update_ChunkUnloadedWithoutAPlayerStore_SavesTheClockOnce()
    {
        InMemoryChunkStore store = new();
        ChunkPosition position = new(0, 0, 0);
        VoxelWorld world = new();
        InMemoryWorldClockStore clock = new();
        NerdcraftGame game = new(
            new GameSettings { RenderDistance = 0, Bounds = TestWorlds.OneRow },
            new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher(), store), world, store: store, clockStore: clock);
        game.Update(default, 0f, 0f); // Requests the terrain; the next update installs it.
        game.Update(default, 0f, 0f);
        Assert.True(world.SetBlock(new BlockPosition(1, Chunk.Size - 1, 1), BlockTypes.Stone));
        InputState fly = new(Vector2.Zero, Vector2.Zero, false, false) { ToggleFly = true };
        InputState forward = new(new Vector2(0f, 1f), Vector2.Zero, false, false);
        game.Update(fly, 0f, 0f);

        // Flies until the edited chunk unloads. No real time passes, so no autosave is due.
        for (int frame = 0; frame < 200 && store.SaveCount(position) == 0; frame++)
        {
            game.Update(forward, 0.05f, 0f);
        }

        Assert.Equal(1, store.SaveCount(position));
        int saved = clock.SaveCount;

        game.Update(default, 0.05f, 0f);
        game.Update(default, 0.05f, 0f);

        Assert.Equal(saved, clock.SaveCount);
        await game.DisposeAsync();
    }

    // No chunks are loaded under the player by these updates alone, so the player holds still.
    private static NerdcraftGame CreateClockGame(IWorldClockStore clock, IPlayerStore? players = null)
    {
        GameSettings settings = new() { RenderDistance = 0, Bounds = TestWorlds.OneRow };
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher());
        return new NerdcraftGame(settings, queue, new VoxelWorld(), playerStore: players, clockStore: clock);
    }

    [Fact]
    public async Task Create_WithFactoryWiring_UploadsTerrainAndDisposes()
    {
        FakeRenderer renderer = new();
        NerdcraftGame game = NerdcraftGame.Create(new GameSettings { RenderDistance = 0, WorkerCount = 1 });

        try
        {
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            cts.CancelAfter(Timeout);
            while (renderer.Uploads.Count == 0)
            {
                game.Update(default, 0f);
                game.Render(renderer);
                await Task.Delay(5, cts.Token);
            }

            Assert.Contains(renderer.VertexCounts.Values, count => count > 0);
        }
        finally
        {
            await game.DisposeAsync().AsTask().WaitAsync(Timeout, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void Update_ToggleDebugPressed_ShowsOverlayWithEyePosition()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();

        game.Update(ToggleDebug, 0.016f);
        game.Render(renderer);

        // Spawn is centered on block (8, 8) with the feet at 100 and the eyes 1.62 above them.
        DebugOverlay? overlay = renderer.DebugOverlays[^1];
        Assert.NotNull(overlay);
        Vector3 eye = overlay.Value.CameraPosition;
        Assert.True(Vector3.Distance(new Vector3(8.5f, 101.62f, 8.5f), eye) < 1e-3f);
        Assert.Null(overlay.Value.TargetBlock);
    }

    [Fact]
    public void Update_ToggleDebugPressedAgain_HidesOverlay()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();

        game.Update(ToggleDebug, 0.016f);
        game.Update(ToggleDebug, 0.016f);
        game.Render(renderer);

        Assert.Null(renderer.DebugOverlays[^1]);
    }

    [Fact]
    public void Update_TogglePausePressed_ShowsMenuAndFreezesPlayer()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        InputState walk = new(new Vector2(0f, 1f), Vector2.Zero, false, false, ToggleDebug: true, ScreenSize: Screen);

        game.Update(TogglePause, 0.016f);
        game.Update(walk, 1f);
        game.Render(renderer);

        Assert.True(game.IsPaused);
        Assert.NotNull(renderer.Menus[^1]);
        // Debug toggles still work while paused; the eye stays at the spawn point.
        Vector3 eye = renderer.DebugOverlays[^1]!.Value.CameraPosition;
        Assert.True(Vector3.Distance(new Vector3(8.5f, 101.62f, 8.5f), eye) < 1e-3f);
    }

    private static readonly InputState OpenChat = new(Vector2.Zero, Vector2.Zero, false, false, ScreenSize: Screen, OpenChat: true);

    [Fact]
    public void Update_ChatOpen_PlayerDoesNotMove()
    {
        VoxelWorld world = new();
        (NerdcraftGame game, FakeRenderer renderer) = CreateWalkingGame(world, viewBobbing: false);
        game.Update(OpenChat, 0.05f);
        InputState walk = new(Vector2.UnitY, Vector2.Zero, false, false, ScreenSize: Screen);
        for (int i = 0; i < 20; i++)
        {
            game.Update(walk, 0.05f); // Lets any momentum from before settle.
        }

        game.Render(renderer);
        Vector3 settled = renderer.DebugOverlays[^1]!.Value.CameraPosition;
        for (int i = 0; i < 20; i++)
        {
            game.Update(walk, 0.05f);
        }

        game.Render(renderer);
        Assert.True(game.IsChatOpen);
        // Walking for a second would cover several blocks; what is left is momentum still dying away.
        Assert.True(Vector3.Distance(settled, renderer.DebugOverlays[^1]!.Value.CameraPosition) < 1e-3f);
    }

    [Fact]
    public void Update_EscapeWhileChatOpen_ClosesChatWithoutPausing()
    {
        (NerdcraftGame game, _) = CreateDebugTestGame();
        game.Update(OpenChat, 0.016f);

        game.Update(TogglePause, 0.016f);

        Assert.False(game.IsChatOpen);
        Assert.False(game.IsPaused);
    }

    [Fact]
    public void Update_OpenChatWhilePaused_DoesNothing()
    {
        (NerdcraftGame game, _) = CreateDebugTestGame();
        game.Update(TogglePause, 0.016f);

        game.Update(OpenChat, 0.016f);

        Assert.False(game.IsChatOpen);
    }

    [Fact]
    public void Update_SlashOpensChat_DraftStartsWithSlashOnce()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();

        // The key that opens the box also types its character on the same frame.
        game.Update(OpenChat with { OpenChat = false, OpenCommand = true, TypedText = "/" }, 0.016f);
        game.Render(renderer);

        Assert.Equal("/", renderer.Huds[^1]!.Value.Chat!.Value.Draft);
    }

    [Fact]
    public void Update_TypedLineSubmitted_AppearsAsAPlayerMessageAndClosesChat()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        game.Update(OpenChat with { OpenChat = true, TypedText = "t" }, 0.016f);

        game.Update(OpenChat with { OpenChat = false, TypedText = "hi" }, 0.016f);
        game.Update(OpenChat with { OpenChat = false, Submit = true }, 0.016f);
        game.Render(renderer);

        Assert.False(game.IsChatOpen);
        ChatLineView line = Assert.Single(renderer.Huds[^1]!.Value.Chat!.Value.Lines);
        Assert.Equal("<Player> hi", line.Text);
        Assert.Equal(ChatMessageKind.Player, line.Kind);
    }

    [Fact]
    public void Update_GiveCommandSubmitted_PutsBlocksInTheHotbarAndReportsIt()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        game.Update(OpenChat with { OpenChat = false, OpenCommand = true, TypedText = "/" }, 0.016f);

        game.Update(OpenChat with { OpenChat = false, TypedText = "give stone 64" }, 0.016f);
        game.Update(OpenChat with { OpenChat = false, Submit = true }, 0.016f);
        game.Render(renderer);

        HudView hud = renderer.Huds[^1]!.Value;
        Assert.Equal("stone", hud.Hotbar[0].Icon);
        Assert.Equal(64, hud.Hotbar[0].Count);
        ChatLineView line = Assert.Single(hud.Chat!.Value.Lines);
        Assert.Equal("Gave 64 Stone to Player.", line.Text);
        Assert.Equal(ChatMessageKind.Info, line.Kind);
    }

    [Fact]
    public void Update_TimeSetCommandSubmitted_ChangesTheSky()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        game.Update(OpenChat with { OpenChat = false, OpenCommand = true, TypedText = "/" }, 0.016f);

        game.Update(OpenChat with { OpenChat = false, TypedText = "time set midnight" }, 0.016f);
        game.Update(OpenChat with { OpenChat = false, Submit = true }, 0.016f);
        game.Render(renderer);

        Assert.Equal(SkyView.At(new WorldTime(WorldTime.Midnight)), renderer.Skies[^1]);
    }

    [Fact]
    public void Update_ClickOnQuitWhilePaused_RequestsExit()
    {
        (NerdcraftGame game, _) = CreateDebugTestGame();
        game.Update(TogglePause, 0.016f);

        game.Update(ClickOn(PauseMenu.QuitIndex), 0.016f);

        Assert.True(game.ExitRequested);
    }

    [Fact]
    public void Update_ClickOnResumeWhilePaused_ClosesMenu()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        game.Update(TogglePause, 0.016f);

        game.Update(ClickOn(PauseMenu.ResumeIndex), 0.016f);
        game.Render(renderer);

        Assert.False(game.IsPaused);
        Assert.False(game.ExitRequested);
        Assert.Null(renderer.Menus[^1]);
    }

    [Fact]
    public void Update_AfterResume_IgnoresLookDeltaWhileCursorRecaptures()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        game.Update(TogglePause, 0.016f);
        game.Update(TogglePause, 0.016f);
        InputState spin = new(Vector2.Zero, new Vector2(10_000f, 0f), false, false, ScreenSize: Screen);
        game.Update(spin, 0.016f);
        game.Update(spin, 0.016f);
        game.Render(renderer);
        Vector3 ignored = renderer.CameraForwards[^1];

        game.Update(spin, 0.016f);
        game.Render(renderer);

        // The resume frame and the two after it drop look; the next one applies it.
        Assert.Equal(new Vector3(0f, 0f, -1f), ignored);
        Assert.NotEqual(ignored, renderer.CameraForwards[^1]);
    }

    [Fact]
    public void Update_ClickOnQuitWhileNotPaused_DoesNotRequestExit()
    {
        (NerdcraftGame game, _) = CreateDebugTestGame();

        game.Update(ClickOn(PauseMenu.QuitIndex), 0.016f);

        Assert.False(game.ExitRequested);
    }

    [Fact]
    public void Render_PlayerLookingDownAtGround_OutlinesTopStoneBlockAndShowsCrosshair()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateTargetingGame();

        RenderFrames(game, renderer, LookDown);

        Assert.True(renderer.Crosshairs[^1]);
        Aabb outline = renderer.Outlines[^1];
        Assert.Equal(7f, outline.Min.Y, 0.01f);
        Assert.Equal(8f, outline.Max.Y, 0.01f);
    }

    [Fact]
    public void Render_DebugOverlayWhileLookingAtGround_NamesTargetedBlock()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateTargetingGame();
        game.Update(ToggleDebug, 0f);

        RenderFrames(game, renderer, LookDown);

        Assert.Equal("Stone", Assert.IsType<DebugOverlay>(renderer.DebugOverlays[^1]).TargetBlock);
    }

    [Fact]
    public void Render_DebugOverlayWhilePaused_OmitsTargetBlock()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateTargetingGame();
        game.Update(ToggleDebug, 0f);
        RenderFrames(game, renderer, LookDown);

        game.Update(TogglePause, 0f);
        game.Render(renderer);

        Assert.Null(Assert.IsType<DebugOverlay>(renderer.DebugOverlays[^1]).TargetBlock);
    }

    [Fact]
    public void Render_CustomWorkQueueWithoutBiomes_OmitsBiome()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateTargetingGame();
        game.Update(ToggleDebug, 0f);

        game.Render(renderer);

        Assert.Null(Assert.IsType<DebugOverlay>(renderer.DebugOverlays[^1]).Biome);
    }

    [Fact]
    public async Task Render_CustomBiomeSamplerAtNegativeCoordinates_ShowsBiomeForFlooredPosition()
    {
        const int Seed = 43;
        InMemoryPlayerStore players = new();
        players.Save(NerdcraftGame.LocalPlayerId, FlyingPlayer(new Vector3(-0.25f, 80f, -40.5f)));
        await using NerdcraftGame game = new(
            new GameSettings { Seed = 42, RenderDistance = 0, Bounds = TestWorlds.OneRow },
            new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld(),
            playerStore: players, biomeSampler: new BiomeSampler(Seed));
        FakeRenderer renderer = new();
        game.Update(ToggleDebug, 0f);

        game.Render(renderer);

        DebugOverlay overlay = Assert.IsType<DebugOverlay>(renderer.DebugOverlays[^1]);
        Assert.Equal((-0.25f, -40.5f), (overlay.CameraPosition.X, overlay.CameraPosition.Z));
        Assert.Equal(new BiomeSampler(Seed).Sample(-1, -41), overlay.Biome);
    }

    [Fact]
    public void Render_WalkingWithViewBobbingDisabled_KeepsCameraAtUnbobbedEye()
    {
        VoxelWorld world = new();
        (NerdcraftGame game, FakeRenderer renderer) = CreateWalkingGame(world, viewBobbing: false);

        Vector3 eye = Assert.IsType<DebugOverlay>(renderer.DebugOverlays[^1]).CameraPosition;
        Assert.True(eye.Z < 8.5f);
        Assert.Equal(eye, renderer.Cameras[^1].Position);
    }

    [Fact]
    public void Render_WalkingWhileAimingAtBlockEdge_OutlineAndBreakFollowCameraRay()
    {
        VoxelWorld world = new();
        (NerdcraftGame game, FakeRenderer renderer) = CreateWalkingGame(world, viewBobbing: true);
        Vector3 eye = Assert.IsType<DebugOverlay>(renderer.DebugOverlays[^1]).CameraPosition;
        Vector3 bobbedEye = renderer.Cameras[^1].Position;
        Assert.True(bobbedEye.Y < eye.Y);
        BlockPosition lower = new(8, 8, 4);
        BlockPosition upper = new(8, 9, 4);
        world.SetBlock(lower, BlockTypes.Stone);
        world.SetBlock(upper, BlockTypes.Stone);

        // Aim between the two blocks so the unbobbed ray hits the upper one and the rendered ray hits the lower one.
        float pitch = MathF.Atan2(upper.Y - ((eye.Y + bobbedEye.Y) / 2f), eye.Z - (lower.Z + 1)) * (180f / MathF.PI);
        game.Update(new InputState(Vector2.Zero, new Vector2(0f, -10f * pitch), false, false), 0f);
        renderer.Outlines.Clear();
        game.Render(renderer);

        CameraView camera = renderer.Cameras[^1];
        Vector3 forward = Vector3.Normalize(camera.Target - camera.Position);
        Assert.Equal(upper, VoxelRaycast.Cast(world, eye, forward, LocalPlayer.ReachBlocks)?.Block);
        Assert.Equal(lower, VoxelRaycast.Cast(world, camera.Position, forward, LocalPlayer.ReachBlocks)?.Block);
        Vector3 outlined = Assert.Single(renderer.Outlines).Min;
        Assert.Equal(new Vector3(lower.X, lower.Y, lower.Z), Vector3.Round(outlined));

        game.Update(default(InputState) with { Break = true }, 0f);

        Assert.Equal(BlockId.Air, world.GetBlock(lower));
        Assert.Equal(BlockTypes.Stone, world.GetBlock(upper));
    }

    [Fact]
    public void Render_Paused_HidesOutlineAndCrosshair()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateTargetingGame();
        RenderFrames(game, renderer, LookDown);
        Assert.NotEmpty(renderer.Outlines);
        renderer.Outlines.Clear();

        game.Update(TogglePause, 0f);
        game.Render(renderer);

        Assert.Empty(renderer.Outlines);
        Assert.False(renderer.Crosshairs[^1]);
    }

    [Fact]
    public void Update_PausedHoverText_FadesAndExpiresByUiTime()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateTargetingGame();
        RenderFrames(game, renderer, LookDown);
        game.Update(new InputState(Vector2.Zero, Vector2.Zero, false, false, Break: true), 0f);
        game.Update(new InputState(Vector2.Zero, Vector2.Zero, false, false, SelectSlot: 1, ScreenSize: Screen), 0f);
        game.Update(new InputState(Vector2.Zero, Vector2.Zero, false, false, SelectSlot: 0, ScreenSize: Screen), 0f);
        game.Update(TogglePause, 0f);
        Assert.True(game.IsPaused);

        // The simulation step is clamped to 0.1 s, but the HUD has really been up for 2 s: the end of full opacity.
        game.Update(default, 0.1f, 2f);
        game.Render(renderer);
        HudView hud = renderer.Huds[^1]!.Value;
        Assert.Equal("Stone", hud.HoverText);
        Assert.Equal(1f, hud.HoverOpacity, 0.001f);

        // 0.6 s later only 0.4 s of the 1 s fade remains.
        game.Update(default, 0.1f, 0.6f);
        game.Render(renderer);
        hud = renderer.Huds[^1]!.Value;
        Assert.Equal("Stone", hud.HoverText);
        Assert.Equal(0.4f, hud.HoverOpacity, 0.001f);

        // The simulation stands still; real time alone expires the text.
        game.Update(default, 0f, 0.5f);
        game.Render(renderer);
        Assert.Null(renderer.Huds[^1]!.Value.HoverText);
    }

    [Fact]
    public void Update_ResumeClickStillHeld_DoesNotBreakBlock()
    {
        VoxelWorld world = new();
        GameSettings settings = new() { RenderDistance = 1, Bounds = new WorldBounds(0, Chunk.Size - 1), MaxUploadsPerFrame = 100 };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), world, spawnHeight: 8f);
        FakeRenderer renderer = new();
        RenderFrames(game, renderer, LookDown);
        Vector3 min = renderer.Outlines[^1].Min;
        BlockPosition target = new((int)MathF.Round(min.X), (int)MathF.Round(min.Y), (int)MathF.Round(min.Z));
        Assert.Equal(BlockTypes.Stone, world.GetBlock(target));

        game.Update(TogglePause, 0.016f);
        game.Update(ClickOn(PauseMenu.ResumeIndex) with { Break = true }, 0.016f);
        game.Update(new InputState(Vector2.Zero, Vector2.Zero, false, false, Break: true, ScreenSize: Screen), 0.016f);

        Assert.False(game.IsPaused);
        Assert.Equal(BlockTypes.Stone, world.GetBlock(target));
    }

    [Fact]
    public void IgnoreInputFromMenu_ButtonStillHeld_DoesNotBreakUntilPressedAgain()
    {
        VoxelWorld world = new();
        GameSettings settings = new() { RenderDistance = 1, Bounds = new WorldBounds(0, Chunk.Size - 1), MaxUploadsPerFrame = 100 };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), world, spawnHeight: 8f);
        FakeRenderer renderer = new();
        RenderFrames(game, renderer, LookDown);
        Vector3 min = renderer.Outlines[^1].Min;
        BlockPosition target = new((int)MathF.Round(min.X), (int)MathF.Round(min.Y), (int)MathF.Round(min.Z));
        InputState held = new(Vector2.Zero, Vector2.Zero, false, false, Break: true, ScreenSize: Screen);

        game.IgnoreInputFromMenu();
        game.Update(held, 0.016f);

        Assert.Equal(BlockTypes.Stone, world.GetBlock(target));

        game.Update(held with { Break = false }, 0.016f);
        game.Update(held, 0.016f);

        Assert.Equal(BlockId.Air, world.GetBlock(target));
    }

    [Fact]
    public void Update_ChatClosedWhileBreakHeld_DoesNotBreakUntilPressedAgain()
    {
        VoxelWorld world = new();
        GameSettings settings = new() { RenderDistance = 1, Bounds = new WorldBounds(0, Chunk.Size - 1), MaxUploadsPerFrame = 100 };
        NerdcraftGame game = new(settings, new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), world, spawnHeight: 8f);
        FakeRenderer renderer = new();
        RenderFrames(game, renderer, LookDown);
        Vector3 min = renderer.Outlines[^1].Min;
        BlockPosition target = new((int)MathF.Round(min.X), (int)MathF.Round(min.Y), (int)MathF.Round(min.Z));
        InputState held = new(Vector2.Zero, Vector2.Zero, false, false, Break: true, ScreenSize: Screen);

        game.Update(OpenChat, 0.016f);
        game.Update(held with { TogglePause = true }, 0.016f); // Esc closes the box with the button still down.
        game.Update(held, 0.016f);

        Assert.Equal(BlockTypes.Stone, world.GetBlock(target));

        game.Update(held with { Break = false }, 0.016f);
        game.Update(held, 0.016f);

        Assert.Equal(BlockId.Air, world.GetBlock(target));
    }

    [Fact]
    public void Update_FlyPressedJustBeforeChatOpens_DoesNotFlyWhileChatIsOpen()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        game.Update(ToggleDebug, 0f);
        game.Update(new InputState(Vector2.Zero, Vector2.Zero, false, false, ToggleFly: true), 0f); // No tick yet, so the request waits.
        game.Update(OpenChat, 0f);

        for (int i = 0; i < 10; i++)
        {
            game.Update(new InputState(Vector2.Zero, Vector2.Zero, false, false, ScreenSize: Screen), 0.05f);
        }

        game.Render(renderer);
        Assert.True(renderer.DebugOverlays[^1]!.Value.CameraPosition.Y < 101.6f); // Falling, not hovering at the spawn height.
    }

    [Fact]
    public void IgnoreInputFromMenu_FirstFrames_IgnoreLookWhileCursorRecaptures()
    {
        (NerdcraftGame game, FakeRenderer renderer) = CreateDebugTestGame();
        InputState spin = new(Vector2.Zero, new Vector2(10_000f, 0f), false, false, ScreenSize: Screen);

        game.IgnoreInputFromMenu();
        for (int frame = 0; frame < 3; frame++)
        {
            game.Update(spin, 0.016f);
        }

        game.Render(renderer);
        Vector3 ignored = renderer.CameraForwards[^1];
        game.Update(spin, 0.016f);
        game.Render(renderer);

        Assert.Equal(new Vector3(0f, 0f, -1f), ignored);
        Assert.NotEqual(ignored, renderer.CameraForwards[^1]);
    }

    private static void RenderFrames(NerdcraftGame game, FakeRenderer renderer, InputState firstFrame)
    {
        game.Update(firstFrame, 0f);
        for (int i = 0; i < 3; i++)
        {
            game.Render(renderer);
            game.Update(default, 0f);
        }

        game.Render(renderer);
    }

    // The slab's stone top is at Y = 8; the eye is above it and looks about 60 degrees down, well inside reach.
    private static (NerdcraftGame Game, FakeRenderer Renderer) CreateTargetingGame()
    {
        GameSettings settings = new()
        {
            RenderDistance = 1,
            Bounds = new WorldBounds(0, Chunk.Size - 1),
            MaxUploadsPerFrame = 100,
        };
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher());
        return (new NerdcraftGame(settings, queue, new VoxelWorld(), spawnHeight: 8f), new FakeRenderer());
    }

    private static InputState ClickOn(int buttonIndex)
    {
        UiRect bounds = PauseMenu.Layout(Screen, Vector2.Zero).Buttons[buttonIndex].Bounds;
        Vector2 center = new(bounds.X + (bounds.Width / 2f), bounds.Y + (bounds.Height / 2f));
        return new InputState(Vector2.Zero, Vector2.Zero, false, false, Pointer: center, Click: true, ScreenSize: Screen);
    }

    private static (NerdcraftGame Game, FakeRenderer Renderer) CreateDebugTestGame()
    {
        GameSettings settings = new()
        {
            RenderDistance = 1,
            Bounds = new WorldBounds(0, Chunk.Size - 1),
            MaxUploadsPerFrame = 100,
        };
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher());
        return (new NerdcraftGame(settings, queue, new VoxelWorld(), spawnHeight: 100f), new FakeRenderer());
    }

    private static (NerdcraftGame Game, FakeRenderer Renderer) CreateWalkingGame(VoxelWorld world, bool viewBobbing)
    {
        GameSettings settings = new() { RenderDistance = 1, Bounds = TestWorlds.OneRow, ViewBobbing = viewBobbing };
        InlineChunkWorkQueue queue = new(new HalfSlabGenerator(), new CulledChunkMesher());
        NerdcraftGame game = new(settings, queue, world, spawnHeight: 8f);
        FakeRenderer renderer = new();
        game.Update(ToggleDebug, 0f);
        for (int i = 0; i < 10; i++)
        {
            game.Update(new InputState(Vector2.UnitY, Vector2.Zero, false, false), 0.05f);
        }

        game.Render(renderer);
        return (game, renderer);
    }

    private static GameSettings Invalid(string settingName) => settingName switch
    {
        nameof(GameSettings.RenderDistance) => new GameSettings { RenderDistance = -1 },
        nameof(GameSettings.Bounds) => new GameSettings { Bounds = new WorldBounds(10, 5) },
        nameof(GameSettings.WorkerCount) => new GameSettings { WorkerCount = 0 },
        nameof(GameSettings.MaxUploadsPerFrame) => new GameSettings { MaxUploadsPerFrame = 0 },
        nameof(GameSettings.MaxChunkInstallsPerFrame) => new GameSettings { MaxChunkInstallsPerFrame = 0 },
        nameof(GameSettings.MaxMeshRequestsPerFrame) => new GameSettings { MaxMeshRequestsPerFrame = 0 },
        nameof(GameSettings.FovYDegrees) => new GameSettings { FovYDegrees = 180f },
        nameof(GameSettings.AutosaveSeconds) => new GameSettings { AutosaveSeconds = 0f },
        nameof(GameSettings.MouseSensitivity) => new GameSettings { MouseSensitivity = 0f },
        nameof(GameSettings.MaxFps) => new GameSettings { MaxFps = -1 },
        _ => throw new ArgumentOutOfRangeException(nameof(settingName)),
    };

    private sealed class ThrowingStore : IChunkStore
    {
        public void ReadColumn(int chunkX, int chunkZ, int minChunkY, int maxChunkY, Span<BlockId> blocks, Span<bool> found, CancellationToken cancellationToken)
            => throw new IOException("The disk is full.");

        public void Save(ChunkPosition position, ReadOnlySpan<BlockId> blocks) => throw new IOException("The disk is full.");

        public ValueTask SaveGeneratedAsync(ChunkPosition position, ReadOnlyMemory<BlockId> blocks, CancellationToken cancellationToken)
            => throw new IOException("The disk is full.");
    }

    private sealed class DisposableQueue : IChunkWorkQueue, IAsyncDisposable
    {
        private readonly InlineChunkWorkQueue _inner = new(new HalfSlabGenerator(), new CulledChunkMesher());

        public bool Disposed { get; private set; }

        public bool TryRequestGenerateColumn(int chunkX, int chunkZ, int minChunkY, int maxChunkY)
            => _inner.TryRequestGenerateColumn(chunkX, chunkZ, minChunkY, maxChunkY);

        public bool TryRequestMesh(ChunkSnapshot snapshot) => _inner.TryRequestMesh(snapshot);

        public bool TryTakeGenerated(out GeneratedChunk result) => _inner.TryTakeGenerated(out result);

        public bool TryTakeMeshed(out MeshedChunk result) => _inner.TryTakeMeshed(out result);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
