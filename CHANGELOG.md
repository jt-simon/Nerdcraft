# Changelog

All notable changes to Nerdcraft are recorded here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). While the version is 0.x, a minor bump may
contain breaking changes.

## [Unreleased]

### Added

- The F3 overlay shows the region's surface biome (Grassland or Woodland), temperature, and moisture. The world seed and horizontal position determine the readout. Hosts that construct `NerdcraftGame` with their own work queue can supply a `biomeSampler` for that world.
- A chat box. Press T, or / to start with a slash typed, to type a line; Enter sends it and Esc closes the box without sending. Sent lines appear at the bottom left as `<name> text`, with your username, and disappear after 10 seconds, fading during the last 2; the box shows the last 10 lines while it is open. The world keeps running while you type, but your controls do nothing. Lines that start with `/` are commands (see below). `InputState` takes optional `OpenChat`, `OpenCommand` and `Submit` values, `HudView` and `Hud.Layout` an optional chat, and `NerdcraftGame.IsChatOpen` tells the host to release the cursor. `ChatBox`, `ChatLayout`, `ChatView`, `ChatMessage` and `ChatMessageKind` (Application) and `TextField` (shared with the world selection fields) are new.
- Slash commands, typed in the chat box. `/give [player] <block> [count]` puts blocks in your hotbar: `/give stone 64`, or `/give Player dirt 10` with your own username (the name is only checked, since the game is single-player). Block names are those shown on hover, in any case, with `_` for a space; the count is 1 by default and at most 576, and what does not fit in the hotbar is reported, not lost silently. `/clear [slot]` empties the hotbar, or one slot from 1 to 9. `/tp <x> <y> <z>` teleports you; each coordinate is a number, or `~` for your own or `~5` for five blocks from it, Y must be inside the world, and a place inside solid ground is not checked, so use flight. You hold still until the chunk there has loaded. `/time set <day|noon|night|midnight|0 to 23999>` sets the time of day and keeps the day count; the world remembers it. `/help` lists the commands. `CommandProcessor`, `CommandContext` and `CommandResult` (Application), `Inventory.Add`, `LocalPlayer.Teleport`, `WorldTime.AtTickOfDay` and its `Day`, `Noon`, `Night` and `Midnight` ticks, `BlockTypes.All` (Domain: every block type but air, to be extended with each new block) and `BlockPalette.TryFindBlock` are new.
- A username setting, `Username` in `settings.json`, which defaults to `Player`. It is 3 to 16 letters, digits or underscores, and a value that is not usable falls back to the default and is reported on standard error. It is the same in every world and does not change how your player is saved. Commands will use it. `GameSettings.Username` and `PlayerNames` (Application) hold it and its rules.

### Changed

- Saved chunks now use .NET 11's built-in Zstandard compression. Existing worlds open without conversion.
- New terrain, shaped more like modern block worlds. Continents, coasts, wide level plains and mountain ranges are formed separately, peaks are taller and sharper, and mountains have cliffs and overhangs. Caves gain patches of thin, winding "noodle" tunnels. Every seed now makes a different world than before. In a world saved by an earlier version, saved chunks keep their old terrain and newly generated ones use the new terrain, so expect sudden walls and gaps where they meet. Generating terrain takes somewhat longer.
- `HeightmapTerrainGenerator` is replaced by `DensityTerrainGenerator`. Its `SurfaceHeight` returns the topmost solid block before caves; there can be open space below it. New worlds record their generator as `density`.

## [0.4.0] - 2026-11-29

### Changed

- Nerdcraft now runs on .NET 11. Building from source needs the .NET 11 SDK. The bundled SQLite is updated to 3.54.1.
- The processor must now support `x86-64-v2` (which includes SSE4.2 and POPCNT), because .NET 11 does not run on older ones. On a processor without `x86-64-v3` support (which includes AVX2), the game might start more slowly.

## [0.3.0] - 2026-11-29

### Added

- Releases come with ready-to-run downloads for 64-bit Linux (an AppImage or a `.tar.gz`) and Windows, with SHA-256 checksums, and a GitHub build attestation for releases made while the repository is public. .NET does not need to be installed; the README lists what Linux still needs.
- A day and night cycle. A full day takes 20 minutes of play. The sun and moon cross the sky, stars come out at night, the sky turns orange at sunrise and sunset, and the terrain darkens at night. Time stands still while the game is paused, and each world remembers its time of day. Caves are not yet darker than open ground.
- `WorldTime` (Domain), `SkyView` and the `IWorldClockStore` port (Application), implemented by `SqliteWorld.Clock`. `NerdcraftGame` and `NerdcraftGame.Create` take an optional clock store. `IRenderer.BeginFrame` now takes a `SkyView` in place of the clear color, and `MeshData` carries skylight and block light per vertex (`Light`), so `MeshData.CopyFrom` takes them too.
- A title screen. The world selection screen has the game's name, a pulsing quote picked at each launch, the version in a corner, and a landscape made by the game's own terrain generator, slowly circled by the camera. World names too long for their column, and text too wide for a button or text field, are shrunk to fit.
- `TitleScene` and `Splashes` (Application) and `TitleScreen`, the title layout. `MenuLabel` takes an optional size, color, rotation and shadow, and `MenuView` an optional dim amount and background panels; the pause and settings menus look as before.
- Multiple worlds. The game now starts on a world selection screen where you can play a saved world, create one, rename one, or delete one (with its backups) after confirming. The most recently played world is listed first, and each world shows its seed and the disk space it uses, backups included. Your existing world is listed as `default`. A world that is open in another copy of the game cannot be played, renamed or deleted, and a world that fails to open shows its error on the screen without closing the game. A world that cannot be read at all is not listed; the terminal says which, why, and where its newest backup is. If the list itself cannot be read, the screen offers to retry.
- A new world has a name of up to 32 characters and a seed. A whole number is used as typed, any other text always gives the same world, and a blank seed (or **Random seed**) picks one at random.
- `IWorldCatalog` and `WorldSummary` (Application), the port for managing saved worlds, with `SqliteWorldCatalog`, its SQLite implementation. `WorldSelect`, `WorldChoice`, `WorldNames`, `WorldSeeds` and `WorldSelectMenu` (Application) are the screen and its rules. `InputState` takes optional `TypedText` and `Backspace` values for text fields. `SqliteWorld.OpenExistingAsync` opens a world without ever creating one, and `NerdcraftGame.IgnoreInputFromMenu` keeps the click that started a game, and the pointer's jump, from acting in it.

### Changed

- The game's executable is now `Nerdcraft` (`Nerdcraft.exe` on Windows) instead of `Nerdcraft.Desktop`, and on Windows its properties show the product name, company, copyright and version.

### Fixed

- Turning a `ChunkPosition` or `BlockPosition` into text, as an error message does, no longer overflows the stack and crashes. Each now shows only its X, Y and Z.

## [0.2.0] - 2026-11-29

### Added

- Your player is saved in the world: position, view direction, flight and noclip, the hotbar with its stacks, and the selected slot. It is saved every `GameSettings.AutosaveSeconds` and on quit, and restored on the next launch. Edited chunks and the player are committed together, including when a chunk unloads, so after a crash the blocks and your hotbar agree. Each world keeps its own player. A player saved below the world and not flying starts at spawn, and so does anyone who starts the game with `--respawn`, which keeps the hotbar. A world whose saved player is unreadable does not open; the message names the newest backup, and no new backup is made.
- `IPlayerStore` (Application), the port for player storage, with `SavedPlayer`, and `SqliteWorld.Players`, its SQLite implementation. `NerdcraftGame.Create` and the constructor take an optional `IPlayerStore`; `NerdcraftGame.LocalPlayerId` is the id of the single-player game's player. `Inventory.SetSlot` (Domain) fills a hotbar slot. `NerdcraftGame.Create` and the constructor also take an optional `respawn` flag, and `ChunkStreamer.ChunksSaved` counts saved chunks.
- `dotnet publish -c Release -r linux-x64` (or `win-x64`) on the Desktop project produces a self-contained ReadyToRun build that runs without .NET installed (not Native AOT).
- A settings menu, opened with **Settings** in the pause menu, with a page for player settings and an Advanced page. Changes apply immediately (worker threads after a restart) and are saved when you leave the menu. If saving fails, the menu says so and the game carries on. A settings file the game could not fully use is copied to `settings.json.bak` before it is first replaced, and a linked settings file is updated without replacing the link.
- An **Invert mouse Y** setting (`GameSettings.InvertMouseY`, off by default), and a **Reset page** button that returns the settings on the current menu page to their defaults.
- `SettingsMenu`, `SettingsPage`, `SettingsMenuLayout`, `SettingsMenuAction` and `MenuLabel` (Application), `NerdcraftGame.Settings` and `SettingsSaveError`, an optional settings store for `NerdcraftGame`, `RaylibWindow.Apply` and `RaylibRenderer.Mipmaps`.
- Settings are saved in `settings.json` (`~/.config/Nerdcraft` on Linux, `%APPDATA%\Nerdcraft` on Windows), which is created on first launch, can be edited by hand and is read at startup. It only needs the settings you change; the rest follow the current defaults. A value that cannot be used falls back to its default and is reported on standard error; a file that cannot be read or parsed is left unchanged. The seed and world height are not stored there.
- New settings `GameSettings.MouseSensitivity`, `VSync`, `MaxFps` and `Mipmaps`. Mipmaps are on by default and can be turned off for sharper but more shimmery distant textures (`RaylibRenderer` takes an optional `mipmaps` argument).
- `ISettingsStore`, `SettingsLoadResult` and `GameSettings.ReplaceInvalid` (Application), and the new `Nerdcraft.Persistence.Json` project (`JsonSettingsStore`).
- The F3 debug overlay names the block under the crosshair, using the same targeting as the block outline (`DebugOverlay.TargetBlock`).
- Subtle camera bob and sway during grounded movement, with a softer, staggered dip and sway while sprinting and gentler motion while sneaking. Hosts can disable it with `GameSettings.ViewBobbing`.
- Distance fog fades terrain and water into the sky. Lower render distances bring the fade closer.
- Textured blocks. Every block face is drawn with a 16 by 16 texture from the new default texture pack in `assets/texturepacks/default` (grass has its own top, side and bottom), and the hotbar shows the block's texture instead of a flat color. A texture pack is a folder of `textures/<name>.png`; a missing or unreadable file shows as magenta and is reported on standard error. Lighting and ambient occlusion are unchanged.
- `TextureAtlas`, `UvRect`, `BlockPalette.GetTexture`, `BlockPalette.TextureNames` and `BlockPalette.Atlas` (Application): texture names and the atlas layout shared by the mesher and the renderer. `MeshData.TexCoords`; `MeshData.CopyFrom` takes texture coordinates.
- Licensing: artwork, textures, documentation and other non-code text are licensed under Creative Commons Attribution-ShareAlike 4.0 International (CC BY-SA 4.0), see `LICENSE-CC-BY-SA-4.0.txt`. Code stays AGPL-3.0-or-later.
- The world is saved. Every generated chunk and every edit is stored in a SQLite database (WAL mode, one compressed row per chunk, keyed by dimension, X, Z and Y), so edits survive chunk unloading and restarts, and the same terrain and edits come back on the next launch. It lives in `~/.local/share/Nerdcraft/worlds/default/world.db` on Linux (`%LOCALAPPDATA%` on Windows) and keeps the seed and height range it was created with. Edited chunks are saved every 5 seconds (`GameSettings.AutosaveSeconds`), when they unload and on quit; after a crash at most the last few seconds are lost.
- Automatic upkeep: a daily backup in `backups/` (newest three kept), an integrity check after an unclean shutdown, and trimming of the write-ahead log and free pages. A second copy of the game cannot open the same world.
- Saving never slows the game down: edits are queued for a single writer, generated terrain waits for the disk when too much is queued (so memory stays bounded), a backup still running when you quit is abandoned after 2 seconds and retried next launch, and Ctrl+C in the terminal quits and saves like Esc > Quit does (or cancels the open if the world is still opening). If the game stops because of an error (for example an unreadable chunk), it prints a short message naming the problem, writes the details to `crash.log` in the world folder, saves what it can and exits with code 1. After a failed read the world is left marked unclean, so the next launch checks the database. New `Nerdcraft.Persistence` meter for the writer's queue depth, batch size and commit time.
- `IChunkStore` (Application), the port for chunk storage, and `Nerdcraft.Persistence.Sqlite` (`SqliteWorld.OpenAsync`), its adapter. New packages: `Microsoft.Data.Sqlite` and `ZstdSharp.Port`.
- `VoxelWorld.ModifiedChunks` and `VoxelWorld.MarkSaved` (Domain) track which chunks changed since they were last stored. `NerdcraftGame.Create` and the constructor take an optional `IChunkStore`; `ChunkPipeline` and `ChunkStreamer` take one too.
- Hotbar hover text: when the selected slot changes (keys 1–9 or mouse wheel), the block's name appears above the slot for 3 seconds, fading out over the last second. Empty slots show no text.
- `BlockPalette.GetDisplayName` maps block types to display names for the hover text.
- `NerdcraftGame.Update(input, deltaSeconds, uiDeltaSeconds)`: HUD timers run on the uncapped frame time, so they keep running while paused or when the host clamps the simulation step. The two-argument overload uses one delta for both. `Hud.ComputeHoverOpacity` and `Hud.HoverDuration` compute the fade.
- Block breaking and placing. Left button breaks the targeted block into a 9-slot hotbar; right button places the selected block against the targeted face; held buttons repeat every 0.25 s. Keys 1-9 and the mouse wheel select a slot. Bedrock cannot be broken, water is replaced when placed into, and a block cannot be placed in mid-air or inside the player. Breaking is instant, and a block broken with a full hotbar is lost.
- A hotbar HUD (`Hud`, `HudView`, `HotbarSlotView`), drawn over the scene and kept visible while paused.
- `BlockInteraction.Apply`, `BlockAction` and `BlockActionResult` (Domain): the break and place rules as a pure function over a serializable request, so a server can run them and say why it refused. `Inventory` and `ItemStack` (Domain), `BlockInteractor` (Application), `BlockTypes.IsBreakable` and `IsReplaceable`.
- `InputState.Break`, `Place`, `SelectSlot` and `HotbarScroll`.
- A crosshair, and an outline on the solid block the player is looking at within 5 blocks (`LocalPlayer.Target()`, `LocalPlayer.ReachBlocks`). Water is looked through, not targeted.
- `VoxelRaycast` and `RaycastHit` (Domain), a block raycast that returns the hit block and the face it was entered through.
- `IRenderer.DrawBoxOutline`.
- Esc opens a pause menu with Resume and Quit buttons and releases the mouse; the player stands still while it is open. F11 toggles maximize.
- `PauseMenu`, `PauseMenuView`, `MenuButton` and `UiRect` (Application), and `NerdcraftGame.IsPaused` / `ExitRequested`.
- `InputState.TogglePause`, `Pointer`, `Click` and `ScreenSize`.
- Player movement instead of a free camera: walking with gravity and block collision, jumping, sneaking (slower, lower eyes, no stepping off ledges), double-tap W sprinting, swimming in water, flight (F; still collides, ends on landing) and noclip (N). Controls are WASD, Space, Shift, F and N.
- The movement rules are a pure, fixed-rate (20 Hz) simulation in Domain (`PlayerMovement`, `VoxelCollision`, `PlayerState`, `PlayerCommand`, `PlayerAbilities`), so a server can run the same code later.
- `BlockTypes.IsSolid` and `BlockTypes.IsLiquid`.
- Procedural terrain from layered simplex noise (continents, mountain ranges and hills) around sea level at Y = 0.
- World height range of Y = -50 to Y = 200, set by `GameSettings.Bounds`.
- Bedrock block that always fills the bottom layer of the world.
- `Chunk.IsEmpty`, which reports whether a chunk holds only air.
- Ambient occlusion: block faces darken in corners and creases, including across chunk borders.
- Caves: large caverns and winding tunnels carved from 3D noise, sealed below the surface except for occasional openings. The layers just above bedrock are never carved.
- F3 toggles a debug overlay showing FPS and the camera position.
- The F3 overlay also shows chunks drawn / meshed and the vertices drawn per frame (`DebugOverlay`, `DrawStats`).
- Cave culling: chunks hidden behind solid terrain are no longer drawn. Each chunk records which of its faces are joined by open space (`ChunkVisibility`), and `ChunkStreamer.Draw` walks outward from the camera's chunk through those connections.

- Translucent water fills the terrain up to sea level (`HeightmapTerrainGenerator.SeaLevel`, Y = 0).
- Surface materials by height: gravel on the deep seabed, sand on the shallow seabed and beaches, grass over dirt in between, bare stone on high ground and snow on the peaks. Band edges are shifted by noise so they wander. New block types `Sand`, `Gravel`, `Snow` and `Water`.
- `IRenderer.DrawTranslucentMesh`, a blended draw pass without depth writes, and `BlockPalette.IsTranslucent`.
- `VoxelWorld.Revision`, a counter that increases whenever a chunk is loaded or unloaded or a block changes.
- `GameSettings.MaxChunkInstallsPerFrame` (default 64) and `MaxMeshRequestsPerFrame` (default 16), which spread the main-thread work of a burst of finished chunks over several frames instead of stalling one.

### Fixed

- Malformed chunk loads leave the world untouched, and unloading a chunk invalidates its neighbors' geometry and ambient occlusion.
- On Linux, the world is no longer saved relative to the launch folder when `~/.local/share` does not exist yet.
- Timed autosave no longer stalls at very high frame rates with a long autosave interval.
- Collision and liquid queries keep working far from spawn, and long camera jumps release chunks that are out of range.
- Stopping the chunk pipeline returns pooled buffers from abandoned work.

### Changed

- World databases are now format 2, which adds a `players` table. A format 1 world is upgraded when opened and keeps its chunks; builds that only read format 1 refuse it afterwards.
- Distant block textures should shimmer less while moving: the texture atlas now has mipmaps. Nearby blocks stay pixel-sharp.
- `PauseMenuView` is replaced by `MenuView` (labels and buttons), and `MenuButton` gains `Enabled`. `IRenderer.EndFrame` takes a `MenuView?`; custom renderers must draw its labels and gray out disabled buttons. The pause menu has a new Settings button, so `PauseMenu.QuitIndex` moved.
- `RaylibWindow` takes an optional `vsync` argument (default on).
- `GameSettings` now has upper limits, and `NerdcraftGame` rejects values above them: `RenderDistance` 32, `WorkerCount` 64, `MaxUploadsPerFrame` 256, `MaxChunkInstallsPerFrame` 1024, `MaxMeshRequestsPerFrame` 256, `AutosaveSeconds` 3600, `MouseSensitivity` 10 and `MaxFps` 1000.
- `HotbarSlotView.Swatch` (a color) is now `Icon` (a texture name), `BlockPalette.GetColor` returns a tint (white, or white with alpha for water) instead of the block's color, and `RaylibRenderer` takes the texture pack folder in its constructor.
- `HudView` has two new members, `HoverText` and `HoverOpacity`, and `Hud.Layout` takes optional hover arguments. Custom renderers must draw the hover text above the selected slot at that opacity.
- `IRenderer.EndFrame` takes a `HudView?` instead of the `crosshair` flag; the crosshair is `HudView.Crosshair`. `LocalPlayer.ReachBlocks` now equals `BlockInteraction.ReachBlocks`.
- Esc no longer quits the game directly; use the pause menu's Quit.
- `IRenderer.EndFrame` now takes a `PauseMenuView?` to draw the pause menu.
- `IRenderer.EndFrame` takes a leading `crosshair` flag. Custom renderers must draw a centered crosshair when it is set.
- `ChunkPipeline`'s constructor takes the `WorldBounds`, which size its outstanding-generation limit.
- World-owned chunks are exposed as read-only views. Block edits go through `VoxelWorld.SetBlock` so streaming sees every change.
- Streaming bounds outstanding results and budgets individual mesh uploads, including water. Mixed chunks appear after both uploads are ready, and stale results and mesh releases are spread across frames.
- Meshing allocates material buffers on demand, the debug mesh count is computed only when displayed, and Raylib batches depth-write changes across the water pass.
- `InputState` now has `Move` as a `Vector2` and `Jump`, `Sneak`, `ToggleFly` and `ToggleNoclip` in place of `Sprint`; `FlyCamera` is replaced by `LocalPlayer`.
- `NerdcraftGame`'s `spawnHeight` is now the height of the player's feet, and the player spawns standing on the terrain instead of 20 blocks above it.
- `IRenderer.EndFrame` now takes an optional `DebugOverlay` (camera position plus `DrawStats`) and draws the debug overlay when it is set (`RaylibRenderer.ShowFps` is removed); `ChunkStreamer.Draw` returns the `DrawStats`.
- `ChunkMesh` gains a `Visibility` member, and `IChunkMesher.Mesh` must set it.
- `IChunkMesher.Mesh` returns a `ChunkMesh` (opaque and translucent meshes) instead of a `MeshData`, and `MeshedChunk.Mesh` has the same type.
- `ChunkStreamer.Draw` takes the camera position, to draw translucent meshes from farthest to nearest.
- Every seed generates a different world than before, and caves no longer open into the seabed.
- The camera spawns above sea level even over a seabed.
- `GameSettings.WorldHeightInChunks` is replaced by `GameSettings.Bounds`.
- Default `GameSettings.RenderDistance` is now 12 chunks (was 6).
- `HeightmapTerrainGenerator` now requires a `WorldBounds` argument in its constructor.
- The camera starts 20 blocks above the terrain surface instead of at a fixed height. `NerdcraftGame`'s constructor takes an optional `spawnHeight`.
- Chunks with no solid blocks are no longer meshed, and terrain generation skips noise sampling for chunks above the highest possible surface.
- Terrain noise now uses FastNoiseLite (OpenSimplex2), vendored under `Nerdcraft.Domain`. Every seed generates a different world than before.
- Terrain now sits higher: about 30% of columns are below sea level (Y = 0), down from about two-thirds, so a future ocean covers a minority of the map.
- Terrain is generated a whole column at a time, so the heightmap is computed once per column instead of once per chunk, which is about 2x faster. `IChunkWorkQueue.TryRequestGenerate` is replaced by `TryRequestGenerateColumn`, and `ITerrainGenerator` gains `GenerateColumn` (the default implementation calls `Generate` per chunk).
- The chunk streamer skips its per-frame scan of every chunk in range unless the camera crossed a chunk border, the world changed, or a mesh request finished or was refused.
- Meshing is about 20% faster: the ambient occlusion lookups for each face corner use precomputed offsets. The meshes are unchanged.
- `RaylibRenderer` no longer uploads vertex normals, which the default material does not use, saving about 40% of each mesh's video memory and upload size.
- Default `GameSettings.MaxUploadsPerFrame` is now 8 (was 4), which roughly halves the time to fill the view at the default render distance.
- Startup is smoother: the worst frame while the first chunks load dropped from about 40-60 ms to about 12-22 ms in a headless simulation.

## [0.1.0] - 2026-11-22

### Added

- Domain layer: blocks, chunks, voxel world and terrain generation.
- Application layer: game loop, chunk meshing and streaming, and the ports the game needs from the outside world.
- Raylib renderer adapter and desktop host with a fly camera (WASD, mouse look, Esc to quit).
- Continuous integration, CodeQL and Dependabot workflows.
- README, architecture docs, contributing guide, security policy and agent instructions.

[Unreleased]: https://github.com/jt-simon/Nerdcraft/compare/v0.4.0...HEAD
[0.4.0]: https://github.com/jt-simon/Nerdcraft/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/jt-simon/Nerdcraft/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/jt-simon/Nerdcraft/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/jt-simon/Nerdcraft/releases/tag/v0.1.0
