// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Numerics;
using System.Runtime.ExceptionServices;

using Nerdcraft.Application.Chat;
using Nerdcraft.Application.Commands;
using Nerdcraft.Application.Input;
using Nerdcraft.Application.Meshing;
using Nerdcraft.Application.Player;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Settings;
using Nerdcraft.Application.Streaming;
using Nerdcraft.Application.Ui;
using Nerdcraft.Domain.Entities;
using Nerdcraft.Domain.Items;
using Nerdcraft.Domain.Physics;
using Nerdcraft.Domain.World;
using Nerdcraft.Domain.World.Generation;

namespace Nerdcraft.Application;

/// <summary>
/// The game as seen by a host. The host owns the main loop and calls <see cref="Update(InputState, float, float)"/> then
/// <see cref="Render"/> once per frame, on the thread that owns the graphics context.
/// </summary>
public sealed class NerdcraftGame : IAsyncDisposable
{
    private static readonly Histogram<double> FrameTime = StreamingMetrics.Meter.CreateHistogram<double>("nerdcraft.frame.duration", "ms");
    private static readonly Histogram<double> UpdateTime = StreamingMetrics.Meter.CreateHistogram<double>("nerdcraft.update.duration", "ms");
    private static readonly Histogram<double> UploadTime = StreamingMetrics.Meter.CreateHistogram<double>("nerdcraft.upload.duration", "ms");
    private static readonly Histogram<double> DrawTime = StreamingMetrics.Meter.CreateHistogram<double>("nerdcraft.draw.duration", "ms");

    private static readonly Color OutlineColor = new(0, 0, 0, 160);

    // Grows the outline a little past the block so its lines do not fight the block's own faces for depth.
    private const float OutlineMargin = 0.002f;

    /// <summary>The id under which the player of a single-player game is stored in an <see cref="IPlayerStore"/>.</summary>
    public const string LocalPlayerId = "local";

    private GameSettings _settings;
    private readonly int _startupWorkerCount;
    private readonly SettingsSaver? _settingsSaver;
    private SettingsPage? _settingsPage; // Null unless the settings menu is open, which only happens while paused.
    private readonly VoxelWorld _world;
    private readonly BiomeSampler? _biomes;
    private readonly LocalPlayer _player;
    private readonly BlockInteractor _interactor;
    private readonly ChunkStreamer _streamer;
    private readonly IAsyncDisposable? _workQueue;
    private readonly IPlayerStore? _playerStore;
    private SavedPlayer? _lastSavedPlayer; // What the player store holds; null when it holds nothing for this player.
    private long _chunksSavedWithPlayer; // The streamer's count of saved chunks at the last player save.
    private readonly IWorldClockStore? _clockStore;
    private WorldTime _time;
    private WorldTime? _lastSavedTime; // What the clock store holds; null when it holds nothing.
    private double _tickLeftover; // The part of a tick not yet added to the clock.
    private float _farPlane;
    private DistanceFog _distanceFog;
    private bool _showDebug;
    private readonly ChatBox _chat = new();
    private int _ignoreLookFrames;
    private Vector2 _screenSize;
    private Vector2 _pointer;
    private long _previousFrame;
    private double _secondsSinceSave; // A float total stops growing when frames are very short and the interval is long.

    /// <summary>Creates a game over the supplied work queue and world. If <paramref name="workQueue"/> is <see cref="IAsyncDisposable"/>, this game disposes it.</summary>
    /// <param name="settings">Configuration for streaming and the camera.</param>
    /// <param name="workQueue">Background worker port used for terrain generation and meshing.</param>
    /// <param name="world">The world to populate and draw.</param>
    /// <param name="spawnHeight">World Y of the player's feet at the start, above the block column at X = 8, Z = 8. Must clear the terrain there; the player holds still until the chunk under them has loaded, then falls. A saved player from <paramref name="playerStore"/> starts where it was saved instead, except as described there and under <paramref name="respawn"/>.</param>
    /// <param name="store">
    /// Optional chunk storage. Edited chunks are saved to it every <see cref="GameSettings.AutosaveSeconds"/>, when they unload, and on
    /// <see cref="DisposeAsync"/>. The caller owns the store and disposes it after this game; it should be the same store the work queue reads.
    /// </param>
    /// <param name="settingsStore">
    /// Optional settings storage, assumed to hold <paramref name="settings"/>. Changes made in the settings menu are saved to it,
    /// off the calling thread, when the player leaves that menu and on <see cref="DisposeAsync"/>.
    /// </param>
    /// <param name="playerStore">
    /// Optional player storage for this world. The player saved under <see cref="LocalPlayerId"/> is read here, on the calling thread,
    /// and restored: position, look direction, flight and noclip (as far as the player's abilities allow) and the hotbar. The player is
    /// saved to it every <see cref="GameSettings.AutosaveSeconds"/> and on <see cref="DisposeAsync"/> when something saved has changed,
    /// and also whenever edited chunks have been saved, including as they unload. A saved player who is below the world and not flying
    /// starts at the spawn point instead.
    /// The caller owns the store and disposes it after this game.
    /// </param>
    /// <param name="respawn">
    /// True to start a saved player at the spawn point, standing and looking the default way, but with their saved hotbar. A way out
    /// when the place they were saved keeps the game from running.
    /// </param>
    /// <param name="clockStore">
    /// Optional clock storage for this world. The time is read here, on the calling thread; with no store, or nothing saved, it is
    /// <see cref="WorldTime.NewWorld"/>. It is saved whenever the player would be and it has changed since its last save, just before
    /// the player, which is then saved even if unchanged. The caller owns the store and disposes it after this game.
    /// </param>
    /// <param name="biomeSampler">
    /// Optional sampler for the world generated by <paramref name="workQueue"/>. Use that world's seed when creating it.
    /// When <see langword="null"/>, the debug overlay omits biome and climate data.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A value in <paramref name="settings"/> is out of range.</exception>
    /// <exception cref="InvalidDataException">The saved player or time is unreadable.</exception>
    /// <exception cref="IOException">The saved player or time cannot be read.</exception>
    public NerdcraftGame(
        GameSettings settings, IChunkWorkQueue workQueue, VoxelWorld world, float spawnHeight = 56f, IChunkStore? store = null,
        ISettingsStore? settingsStore = null, IPlayerStore? playerStore = null, bool respawn = false, IWorldClockStore? clockStore = null,
        BiomeSampler? biomeSampler = null)
        : this(
            settings, workQueue, world, spawnHeight, store, settingsStore, playerStore, playerStore?.Load(LocalPlayerId), respawn,
            clockStore, clockStore?.Load(), biomeSampler)
    {
    }

    private NerdcraftGame(
        GameSettings settings, IChunkWorkQueue workQueue, VoxelWorld world, float spawnHeight, IChunkStore? store,
        ISettingsStore? settingsStore, IPlayerStore? playerStore, SavedPlayer? saved, bool respawn,
        IWorldClockStore? clockStore, WorldTime? savedTime, BiomeSampler? biomeSampler)
    {
        settings.Validate();
        _settings = settings;
        _startupWorkerCount = settings.WorkerCount;
        _settingsSaver = settingsStore is null ? null : new SettingsSaver(settingsStore, settings);
        _world = world;
        _biomes = biomeSampler;
        _workQueue = workQueue as IAsyncDisposable;
        _streamer = new ChunkStreamer(world, workQueue, settings, store);
        _playerStore = playerStore;
        _lastSavedPlayer = saved;
        _clockStore = clockStore;
        _lastSavedTime = savedTime;
        _time = savedTime ?? WorldTime.NewWorld;
        PlayerAbilities abilities = new(CanFly: true, CanNoclip: true);
        _player = new LocalPlayer(StartingState(saved, spawnHeight, settings.Bounds, abilities, respawn), world, settings.Bounds, abilities);
        _player.ApplySettings(settings.ViewBobbing, settings.MouseSensitivity, settings.InvertMouseY);
        _interactor = new BlockInteractor(world);
        if (saved is not null)
        {
            RestoreHotbar(_interactor.Inventory, saved);
        }

        (_farPlane, _distanceFog) = ViewDistance(settings.RenderDistance);
    }

    private static PlayerState StartingState(
        SavedPlayer? saved, float spawnHeight, WorldBounds bounds, PlayerAbilities abilities, bool respawn)
    {
        PlayerState spawn = PlayerState.Spawn(new Vector3(8.5f, spawnHeight, 8.5f));
        if (saved is null || respawn)
        {
            return spawn;
        }

        bool noclip = saved.Noclip && abilities.CanNoclip;
        bool flying = noclip || (saved.Flying && abilities.CanFly);

        // Nothing is below the world, so a player there who is not flying would fall forever.
        if (!flying && saved.Position.Y < bounds.MinY)
        {
            return spawn;
        }

        PlayerState restored = PlayerState.Spawn(saved.Position, saved.YawDegrees, saved.PitchDegrees);
        return restored with { Noclip = noclip, Flying = flying };
    }

    private static void RestoreHotbar(Inventory inventory, SavedPlayer saved)
    {
        for (int slot = 0; slot < saved.Slots.Count; slot++)
        {
            inventory.SetSlot(slot, saved.Slots[slot]);
        }

        inventory.Select(saved.SelectedSlot);
    }

    // The clock goes first, because the player save that follows is what commits it.
    private void SaveClockAndPlayer()
    {
        bool timeChanged = false;
        if (_clockStore is { } clock && _time != _lastSavedTime)
        {
            clock.Save(_time);
            _lastSavedTime = _time;
            timeChanged = true;
        }

        SavePlayer(commit: timeChanged);
    }

    private void SavePlayer(bool commit)
    {
        if (_playerStore is null)
        {
            // Still noted as handled, or every later update would take these chunks as new and save the clock again.
            _chunksSavedWithPlayer = _streamer.ChunksSaved;
            return;
        }

        Inventory inventory = _interactor.Inventory;
        ItemStack[] slots = new ItemStack[Inventory.SlotCount];
        for (int slot = 0; slot < slots.Length; slot++)
        {
            slots[slot] = inventory.GetSlot(slot);
        }

        SavedPlayer current = new(
            Dimension: 0, _player.State.Position, _player.YawDegrees, _player.PitchDegrees, _player.State.Flying,
            _player.State.Noclip, inventory.SelectedSlot, slots);

        // An unchanged player is not saved again, so a paused game leaves the store idle. After a chunk or clock save it is saved
        // anyway, because the store may hold those back until then.
        long chunksSaved = _streamer.ChunksSaved;
        if (commit || chunksSaved != _chunksSavedWithPlayer || !current.Equals(_lastSavedPlayer))
        {
            _playerStore.Save(LocalPlayerId, current);
            _lastSavedPlayer = current;
            _chunksSavedWithPlayer = chunksSaved;
        }
    }

    internal static (float FarPlane, DistanceFog Fog) ViewDistance(int renderDistance)
    {
        // Chunk columns are centered on the camera's chunk, so leave room for movement within it.
        // At small radii keep enough clear space to interact with nearby blocks.
        float fogEnd = MathF.Max(0.5f + (0.25f * renderDistance), renderDistance - 1.5f) * Chunk.Size;
        return ((renderDistance + 1) * Chunk.Size * 1.5f, new DistanceFog(0.75f * fogEnd, fogEnd));
    }

    /// <summary>
    /// Creates a game with the default wiring: density terrain, culled meshing, and a threaded <see cref="ChunkPipeline"/>.
    /// The debug overlay samples biomes using the same seed as the terrain generator.
    /// A new player starts standing on the terrain surface, or on the sea if that is higher, at X = 8, Z = 8; a saved one is restored.
    /// </summary>
    /// <param name="settings">Configuration for streaming and the camera.</param>
    /// <param name="store">Optional chunk storage to load chunks from and save them to; the caller owns it and disposes it after the game.</param>
    /// <param name="settingsStore">Optional settings storage that menu changes are saved to; see the constructor.</param>
    /// <param name="playerStore">Optional player storage of the same world as <paramref name="store"/>; see the constructor.</param>
    /// <param name="respawn">True to start a saved player at the spawn point with their saved hotbar; see the constructor.</param>
    /// <param name="clockStore">Optional clock storage of the same world as <paramref name="store"/>; see the constructor.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value in <paramref name="settings"/> is out of range.</exception>
    /// <exception cref="InvalidDataException">The saved player or time is unreadable.</exception>
    /// <exception cref="IOException">The saved player or time cannot be read.</exception>
    public static NerdcraftGame Create(
        GameSettings settings, IChunkStore? store = null, ISettingsStore? settingsStore = null, IPlayerStore? playerStore = null,
        bool respawn = false, IWorldClockStore? clockStore = null)
    {
        settings.Validate();
        SavedPlayer? saved = playerStore?.Load(LocalPlayerId); // Before the workers start, so a failure leaves none running.
        WorldTime? savedTime = clockStore?.Load();
        DensityTerrainGenerator generator = new(settings.Seed, settings.Bounds);
        ChunkPipeline pipeline = new(generator, new CulledChunkMesher(), settings.WorkerCount, settings.Bounds, store: store);
        return new NerdcraftGame(
            settings, pipeline, new VoxelWorld(), Math.Max(generator.SurfaceHeight(8, 8), DensityTerrainGenerator.SeaLevel) + 1, store,
            settingsStore, playerStore, saved, respawn, clockStore, savedTime, new BiomeSampler(settings.Seed));
    }

    /// <summary>True while the pause or settings menu is open. The host should release the cursor then, and capture it otherwise.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>
    /// True while the player is typing in the chat box. The host should release the cursor then, as for <see cref="IsPaused"/>.
    /// The world keeps running, but the player and the interactor get no input.
    /// </summary>
    public bool IsChatOpen => _chat.IsOpen;

    /// <summary>
    /// The settings in effect, which the settings menu changes. The host must apply <see cref="GameSettings.VSync"/>,
    /// <see cref="GameSettings.MaxFps"/> and <see cref="GameSettings.Mipmaps"/> when they change. A new
    /// <see cref="GameSettings.WorkerCount"/> takes effect only in a new game.
    /// </summary>
    public GameSettings Settings => _settings;

    /// <summary>
    /// Why the latest finished save of the settings failed, or <see langword="null"/> when it succeeded or there has been none.
    /// The menus say so while it is set.
    /// </summary>
    public string? SettingsSaveError => _settingsSaver?.Error;

    /// <summary>True once the player chose Quit in the pause menu. The host should then stop its loop.</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>
    /// Advances the player by <paramref name="deltaSeconds"/> and requests any chunks they now need. Does not touch the renderer.
    /// Uses <paramref name="deltaSeconds"/> for HUD timers too; a host that clamps the simulation step must call the overload
    /// that also takes the uncapped elapsed time.
    /// </summary>
    /// <param name="input">This frame's input. See the three-argument overload for how each field is used.</param>
    /// <param name="deltaSeconds">Time since the previous frame, in seconds.</param>
    public void Update(InputState input, float deltaSeconds) => Update(input, deltaSeconds, deltaSeconds);

    /// <summary>
    /// Advances the player by <paramref name="deltaSeconds"/> and requests any chunks they now need. Every <see cref="GameSettings.AutosaveSeconds"/>
    /// of real time it also saves edited chunks to the chunk store, then the time to the clock store and the player to the player
    /// store, where there is one. When edited chunks are saved as they unload, it saves the time and the player in the same call.
    /// Leaving the settings menu after a change starts saving the settings, without waiting for it. Does not touch the renderer.
    /// </summary>
    /// <param name="input">
    /// This frame's input. Toggles the debug overlay when <see cref="InputState.ToggleDebug"/> is set, and flight and noclip likewise.
    /// <see cref="InputState.TogglePause"/> opens or closes the pause menu, or goes back to it from the settings menu; while a menu
    /// is open the player stands still, chunks keep streaming, and a <see cref="InputState.Click"/> on an enabled button acts on it,
    /// at most one button per click. Otherwise <see cref="InputState.Break"/> and
    /// <see cref="InputState.Place"/> change the targeted block and the hotbar keys change the selected slot; a button held
    /// when the menu closes does nothing until released. Look input is ignored on the frame the menu closes and the two after it,
    /// because the host re-captures the cursor then and the pointer jumps.
    /// <see cref="InputState.OpenChat"/> or <see cref="InputState.OpenCommand"/> opens the chat box unless a menu is open. While it
    /// is open (<see cref="IsChatOpen"/>) only <see cref="InputState.TypedText"/>, <see cref="InputState.Backspace"/> and
    /// <see cref="InputState.Submit"/> are used: the player and the targeting get no input, nothing toggles,
    /// <see cref="InputState.TogglePause"/> closes the box instead of pausing, and the world keeps running. The frame that opens
    /// the box ignores <see cref="InputState.TypedText"/>, so the key that opened it is not typed. Submitting sends the line: one that
    /// starts with a slash runs a command, any other becomes the player's chat message. Look input is ignored for three frames
    /// after the box closes, as after a menu.
    /// </param>
    /// <param name="deltaSeconds">
    /// Simulation time since the previous frame, in seconds. The host may clamp it so a hitch does not fling the camera.
    /// Also advances the world's clock, which stands still while a menu is open.
    /// </param>
    /// <param name="uiDeltaSeconds">
    /// Real time since the previous frame, in seconds, before any clamp. Drives HUD timers such as the hotbar hover text, the fading of chat lines and the
    /// autosave interval, so they keep real time while paused or when <paramref name="deltaSeconds"/> is clamped. A host that always
    /// passes 0 never autosaves.
    /// </param>
    /// <exception cref="Exception">
    /// Rethrows a failure of the chunk, clock or player store (for example a full disk) when saving or unloading, and a settings store
    /// failure other than <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>, which are reported in
    /// <see cref="SettingsSaveError"/> instead.
    /// </exception>
    public void Update(InputState input, float deltaSeconds, float uiDeltaSeconds)
    {
        long started = StreamingMetrics.Start(UpdateTime);
        if (FrameTime.Enabled)
        {
            long now = Stopwatch.GetTimestamp();
            if (_previousFrame != 0)
            {
                FrameTime.Record(Stopwatch.GetElapsedTime(_previousFrame, now).TotalMilliseconds);
            }

            _previousFrame = now;
        }
        else
        {
            _previousFrame = 0;
        }

        _chat.Advance(uiDeltaSeconds);
        input = UpdateChat(input);

        if (input.ToggleDebug)
        {
            _showDebug = !_showDebug;
        }

        _screenSize = input.ScreenSize;
        _pointer = input.Pointer;

        // HUD timers use real time, so they keep running while the simulation is paused or clamped.
        _interactor.UpdateHover(uiDeltaSeconds);

        _settingsSaver?.Poll();

        if (input.TogglePause)
        {
            if (_settingsPage is not null)
            {
                CloseSettings();
            }
            else
            {
                SetPaused(!IsPaused);
            }
        }
        else if (IsPaused && input.Click)
        {
            if (_settingsPage is { } page)
            {
                ClickSettingsMenu(page);
            }
            else
            {
                ClickPauseMenu();
            }
        }

        if (!IsPaused)
        {
            if (_ignoreLookFrames > 0)
            {
                _ignoreLookFrames--;
                input = input with { LookDelta = Vector2.Zero };
            }

            _player.Update(input, deltaSeconds);
            _interactor.Update(input, deltaSeconds, _player);
            AdvanceClock(deltaSeconds);
        }

        _streamer.Update(_player.EyePosition);

        // Real time, so edits are saved while paused and a long frame does not skip a save.
        _secondsSinceSave += uiDeltaSeconds;
        if (_secondsSinceSave >= _settings.AutosaveSeconds)
        {
            _secondsSinceSave = 0f;
            _streamer.SaveModified();
            SaveClockAndPlayer();
        }
        else if (_streamer.ChunksSaved != _chunksSavedWithPlayer)
        {
            SaveClockAndPlayer(); // Chunks were saved as they unloaded; the player is committed with them.
        }

        StreamingMetrics.RecordElapsed(UpdateTime, started);
    }

    // Opens, edits and closes the chat box. Returns the input the rest of the frame sees: on a frame that starts or ends with the
    // box open, only the pointer and screen size remain, so typing does not also move the player or toggle anything.
    private InputState UpdateChat(InputState input)
    {
        if (_chat.IsOpen)
        {
            bool closed = false;
            if (input.TogglePause)
            {
                _chat.Close();
                closed = true;
            }
            else if (_chat.Update(input) is { } line)
            {
                SubmitChatLine(line);
                closed = true;
            }

            InputState filtered = WithoutGameplay(input);
            if (!closed)
            {
                return filtered;
            }

            // A button still held when the box closes must reach the interactor as held: with it cleared, the frame would count as
            // a release and lift the guard that IgnoreInputFromMenu sets, so the block under the cursor would break.
            IgnoreInputFromMenu();
            return filtered with { Break = input.Break, Place = input.Place };
        }

        if (!IsPaused && (input.OpenChat || input.OpenCommand))
        {
            _chat.Open(input.OpenCommand ? "/" : string.Empty);
            _player.ClearPendingInput(); // A fly, noclip or jump request still waiting for a tick must not act while typing.
            return WithoutGameplay(input);
        }

        return input;
    }

    private static InputState WithoutGameplay(InputState input) => input with
    {
        Move = Vector2.Zero,
        LookDelta = Vector2.Zero,
        Jump = false,
        Sneak = false,
        ToggleDebug = false,
        ToggleFly = false,
        ToggleNoclip = false,
        TogglePause = false,
        Click = false,
        Break = false,
        Place = false,
        SelectSlot = null,
        HotbarScroll = 0,
    };

    private void SubmitChatLine(string line)
    {
        string text = line.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (text[0] == '/')
        {
            CommandContext context = new(_settings.Username, _interactor.Inventory, _player, _settings.Bounds, _time);
            CommandResult result = CommandProcessor.Execute(text, context);
            _time = context.Time;
            foreach (string message in result.Lines)
            {
                _chat.AddMessage(message, result.Success ? ChatMessageKind.Info : ChatMessageKind.Error);
            }
        }
        else
        {
            _chat.AddMessage($"<{_settings.Username}> {text}", ChatMessageKind.Player);
        }
    }

    private void AdvanceClock(float deltaSeconds)
    {
        _tickLeftover += deltaSeconds * (double)PlayerMovement.TicksPerSecond;
        long ticks = (long)_tickLeftover;
        _tickLeftover -= ticks;
        _time = _time.Advance(ticks);
    }

    /// <summary>Uploads finished meshes and draws one frame. Must run on the thread that owns the graphics context.</summary>
    public void Render(IRenderer renderer)
    {
        long uploadStarted = StreamingMetrics.Start(UploadTime);
        _streamer.UploadCompleted(renderer);
        StreamingMetrics.RecordElapsed(UploadTime, uploadStarted);

        long drawStarted = StreamingMetrics.Start(DrawTime);

        CameraView view = _player.ToView(_settings.FovYDegrees, nearPlane: 0.1f, _farPlane);
        Frustum frustum = Frustum.FromViewProjection(view.CreateViewProjection(renderer.AspectRatio));

        renderer.BeginFrame(view, SkyView.At(_time), _distanceFog);
        DrawStats stats = _streamer.Draw(renderer, frustum, view.Position, countMeshedChunks: _showDebug);
        string? targetName = null;
        if (!IsPaused && _player.Target() is { } hit)
        {
            targetName = BlockPalette.GetDisplayName(_world.GetBlock(hit.Block));
            Vector3 corner = new(hit.Block.X, hit.Block.Y, hit.Block.Z);
            renderer.DrawBoxOutline(
                new Aabb(corner - new Vector3(OutlineMargin), corner + Vector3.One + new Vector3(OutlineMargin)), OutlineColor);
        }

        DebugOverlay? debug = null;
        if (_showDebug)
        {
            Vector3 eye = _player.EyePosition;
            BiomeSample? biome = _biomes?.Sample((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Z));
            debug = new DebugOverlay(eye, stats, targetName, biome);
        }

        renderer.EndFrame(
            Hud.Layout(_screenSize, _interactor.Inventory, crosshair: !IsPaused, _interactor.HoverText, _interactor.HoverTimer, ChatLayout.Create(_chat)),
            debug,
            CurrentMenu());
        StreamingMetrics.RecordElapsed(DrawTime, drawStarted);
    }

    private MenuView? CurrentMenu()
    {
        if (!IsPaused)
        {
            return null;
        }

        return _settingsPage is { } page
            ? LayoutSettingsMenu(page).View
            : PauseMenu.Layout(_screenSize, _pointer, SaveFailureNote);
    }

    private string? SaveFailureNote => SettingsSaveError is null ? null : "Could not save settings";

    private SettingsMenuLayout LayoutSettingsMenu(SettingsPage page)
    {
        List<string> notes = [];
        if (page == SettingsPage.Advanced && _settings.WorkerCount != _startupWorkerCount)
        {
            notes.Add("Restart to apply worker threads");
        }

        if (SaveFailureNote is { } failure)
        {
            notes.Add(failure);
        }

        return SettingsMenu.Layout(_settings, page, _screenSize, _pointer, notes);
    }

    private void ClickPauseMenu()
    {
        MenuView menu = PauseMenu.Layout(_screenSize, _pointer);
        if (menu.Buttons[PauseMenu.ResumeIndex].Bounds.Contains(_pointer))
        {
            SetPaused(false);
        }
        else if (menu.Buttons[PauseMenu.SettingsIndex].Bounds.Contains(_pointer))
        {
            _settingsPage = SettingsPage.General;
        }
        else if (menu.Buttons[PauseMenu.QuitIndex].Bounds.Contains(_pointer))
        {
            ExitRequested = true;
        }
    }

    private void ClickSettingsMenu(SettingsPage page)
    {
        // Resolved against the same layout that is drawn. A disabled button's action has nothing set.
        SettingsMenuLayout menu = LayoutSettingsMenu(page);
        for (int i = 0; i < menu.Actions.Count; i++)
        {
            if (!menu.View.Buttons[i].Bounds.Contains(_pointer))
            {
                continue;
            }

            SettingsMenuAction action = menu.Actions[i];
            if (action.Change is { } next)
            {
                Apply(next);
            }
            else if (action.OpenPage is { } other)
            {
                _settingsPage = other;
            }
            else if (action.Done)
            {
                CloseSettings();
            }

            return;
        }
    }

    private void CloseSettings()
    {
        _settingsPage = null;
        _settingsSaver?.SaveIfChanged(_settings);
    }

    /// <summary>
    /// For a game that starts straight from a menu: a break or place button held now does nothing until it is released, and look
    /// input is ignored on the next three <see cref="Update(InputState, float, float)"/> calls, because the host captures the cursor
    /// then and the pointer jumps. Closing the pause menu does the same. Call before the first update.
    /// </summary>
    public void IgnoreInputFromMenu()
    {
        _ignoreLookFrames = 3;
        _player.ClearPendingInput();
        _interactor.ClearPendingInput();
    }

    private void Apply(GameSettings next)
    {
        next.Validate();
        _settings = next;
        _player.ApplySettings(next.ViewBobbing, next.MouseSensitivity, next.InvertMouseY);
        (_farPlane, _distanceFog) = ViewDistance(next.RenderDistance);
        _streamer.ApplySettings(next);
    }

    private void SetPaused(bool paused)
    {
        IsPaused = paused;
        if (!paused)
        {
            IgnoreInputFromMenu();
        }
    }

    /// <summary>
    /// Saves edited chunks to the chunk store, then the time to the clock store and the player to the player store, discards any
    /// staged CPU mesh, stops background workers and waits for them to finish.
    /// Call when frames have stopped. The renderer's owner is responsible for releasing its remaining GPU resources, and the
    /// stores' owner for disposing them afterwards. Unsaved settings changes are saved too, after the world, and waited for;
    /// check <see cref="SettingsSaveError"/> afterwards.
    /// </summary>
    /// <exception cref="Exception">
    /// Rethrows a failure of the chunk, clock or player store while saving, after the workers have stopped, and a settings store failure other than
    /// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>. When both the world and the settings fail, the
    /// world's failure is thrown and the settings failure is left in <see cref="SettingsSaveError"/>.
    /// </exception>
    public async ValueTask DisposeAsync()
    {
        // The world comes first: its failure is the one thrown, even if saving the settings then fails too.
        ExceptionDispatchInfo? worldFailure = null;
        try
        {
            await SaveWorldAndStopAsync();
        }
        catch (Exception exception)
        {
            worldFailure = ExceptionDispatchInfo.Capture(exception);
        }

        if (_settingsSaver is not null)
        {
            try
            {
                await _settingsSaver.FlushAsync(_settings);
            }
            catch (Exception exception) when (worldFailure is not null)
            {
                _settingsSaver.Report(exception.Message);
            }
        }

        worldFailure?.Throw();
    }

    private async ValueTask SaveWorldAndStopAsync()
    {
        try
        {
            // The player goes after the chunks, so it is not stored ahead of the ground it stands on.
            _streamer.SaveModified();
            SaveClockAndPlayer();
        }
        finally
        {
            // Workers stop even when the store failed; the store's exception is still thrown to the caller.
            _streamer.DiscardStagedMesh();
            if (_workQueue is not null)
            {
                await _workQueue.DisposeAsync();
            }
        }
    }
}
