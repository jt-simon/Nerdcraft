# Architecture

Nerdcraft uses clean architecture so the renderer can be swapped (raylib-cs today; MonoGame, Godot, or a
custom renderer later) without touching game code.

## Layers

Dependencies point inward; project references enforce it.

```
Nerdcraft.Desktop            composition root (the only place a renderer or a store meets the game)
  -> Nerdcraft.Rendering.Raylib   adapter: IRenderer + input + window for raylib
  -> Nerdcraft.Persistence.Sqlite adapter: IChunkStore, IPlayerStore, IWorldClockStore and IWorldCatalog on SQLite world files (the only project that uses SQLite or zstd)
  -> Nerdcraft.Persistence.Json   adapter: ISettingsStore on a JSON settings file
  -> Nerdcraft.Application        use cases and ports
       -> Nerdcraft.Domain        blocks, chunks, world, terrain generation (no dependencies)
```

- **Domain**: `VoxelWorld`, `Chunk`, `BlockId`, `WorldBounds`, `ITerrainGenerator`, and the player movement
  rules (`PlayerMovement`, `VoxelCollision`), and block targeting (`VoxelRaycast`). Pure C#, no I/O.
- **Application**: `NerdcraftGame` (the host calls `Update` then `Render` each frame), `IRenderer` (the
  port every graphics backend implements), meshing, chunk streaming, `LocalPlayer`, `InputState`.
- **Menus**: menu state, layout (`PauseMenu`, `SettingsMenu`), the values each setting steps through and hit-testing live in
  Application. A renderer only draws the `MenuView` (labels and buttons) it is handed and knows nothing about settings. Clicks
  are resolved against the same layout that is drawn. The adapter owns window concerns: capturing the cursor and F11 maximize.
- **World selection**: at launch the host runs `WorldSelect` (`Update`, then `Render`, like the game) until the player chooses
  a world, then opens it and creates the `NerdcraftGame`. `WorldSelectMenu` lays out its pages; text fields are menu buttons, fed
  by `InputState.TypedText` and `Backspace`. It manages worlds through `IWorldCatalog`.
- **Title screen**: `TitleScreen` lays out the name, the pulsing quote (`Splashes`) and the version, which the host reads from
  its assembly. `MenuLabel` carries size, color, rotation and shadow, and `MenuView` a dim amount and panels, so the renderer
  still only draws what it is handed. `TitleScene` is the landscape behind it: it reuses `ChunkPipeline` and `ChunkStreamer`
  around a fixed point, with no store, while the camera circles. When a world starts, the host calls `TitleScene.Close` on the
  render thread, which frees its meshes, unloads its chunks and starts stopping its workers without waiting; `DisposeAsync` waits for them after
  the window is gone.
- **Rendering.Raylib**: implements `IRenderer`, reads raylib input into `InputState`.
- **Settings**: `GameSettings` (Application) holds the defaults and range checks, and `ISettingsStore` is the port for saving
  them. `Nerdcraft.Persistence.Json` implements it with `settings.json` in the user's configuration folder
  (`~/.config/Nerdcraft` on Linux, `%APPDATA%\Nerdcraft` on Windows). `Program.cs` loads it once at startup.
  A bad value costs only that setting (`GameSettings.ReplaceInvalid`). The seed and height range are not saved here: each world
  keeps its own.
  The settings menu changes `NerdcraftGame.Settings` during play. The game applies its own settings at once (a render distance
  change goes through `ChunkStreamer`'s usual unload and request paths), and the host applies `VSync`, `MaxFps` and `Mipmaps` when
  it sees the settings change. `WorkerCount` waits for a restart. When the player leaves the menu, and on dispose, an internal
  `SettingsSaver` saves on a background task, one save at a time. The frame loop only polls it, so it never waits, and never
  awaits: that could move rendering off the graphics thread. A storage error is shown in the menu and retried at the next chance.

Math uses `System.Numerics`. The core produces plain `MeshData` (positions, normals, texture coordinates, colors, indices) and
its own `Color`, so no engine types leak inward.

Textures: blocks name their textures (`BlockPalette.GetTexture`, one name per face) and never point at files or atlas
slots. `TextureAtlas` (Application) lays the names out as a vertical strip of square tiles, with slot 0 reserved for a
magenta "missing" tile. The mesher writes UVs from that layout and the renderer builds the image from it, so they cannot
disagree. A texture pack is a folder of `textures/<name>.png`; the default one is `assets/texturepacks/default`, copied next
to the Desktop executable. The renderer reads the pack once at startup and draws a missing or unreadable file as magenta.
Vertex colors only tint (white, with alpha for water) and carry the baked shade and ambient occlusion. Artwork is CC BY-SA 4.0;
code is AGPL-3.0-or-later.

Each chunk meshes to a `ChunkMesh`: an opaque `MeshData`, a translucent one (water), and a `ChunkVisibility`
saying which pairs of the chunk's faces are joined by open space (computed on the worker, by flood fill).
`ChunkStreamer.Draw` walks outward from the camera's chunk through those connections, inside the frustum, so chunks
hidden behind solid terrain are skipped; without a camera chunk it falls back to the frustum alone. It
submits every visible opaque mesh first with `IRenderer.DrawMesh`, then the translucent meshes from farthest to
nearest with `IRenderer.DrawTranslucentMesh`, which blends and does not write depth. Which blocks are
translucent is a presentation choice, so it lives in `BlockPalette`, not in the domain.

Targeting is decided in Application (`LocalPlayer.Target` casts from the eye through `VoxelRaycast`, skipping water, within
5 blocks). Walking view bob is interpolated in `LocalPlayer`. The rendered camera, targeting ray, and block reach check share
the bobbed eye position, while chunk loading uses the unbobbed eye. The renderer draws the targeted block outline and the
`HudView` (crosshair, hotbar and chat) given to `EndFrame`.

The host supplies simulation and elapsed UI deltas to `NerdcraftGame.Update`. The Desktop host caps the
simulation delta to limit gameplay steps after a hitch and passes uncapped frame time as the UI delta.
Application advances HUD timers that continue during pause using the UI delta and computes label visibility
and opacity. Renderers draw the resulting `HudView`.

The chat box (`ChatBox`, with `ChatLayout` choosing the lines to show) is Application state. The adapter reports the keys that
open it and send its line (`InputState.OpenChat`, `OpenCommand`, `Submit`); `TextField.Edit` applies typing, as for the world
selection fields. While it is open `NerdcraftGame.Update` strips every gameplay field from the input, so the player gets no input
and nothing toggles, but the world (gravity, momentum, the clock) keeps running; Esc closes it instead of pausing. The host releases the cursor while
`NerdcraftGame.IsChatOpen`, as it does while paused. A line starting with `/` goes to `CommandProcessor.Execute`, which reads and
changes only the `CommandContext` it is given (the username, hotbar, player, world bounds and clock; a command that sets the time changes the context's copy, which `NerdcraftGame` writes back) and returns the lines to show, so commands need no
renderer, store or thread. `BlockTypes.All` lists the blocks a command can name.

## Time of day and lighting

`WorldTime` (Domain) counts the world's ticks; a day is 24000 of them, 20 minutes at 20 Hz. `NerdcraftGame` advances it by the
simulation time of each unpaused update, and it reads no real clock. `SkyView.At` (Application) turns a time into what a renderer
needs: the sky color (also the fog color), the sun's direction (the moon is opposite), the daylight strength and how visible the
stars are. A renderer receives it in `IRenderer.BeginFrame` and decides only how to draw it. The title and world screens use
`SkyView.Noon`.

Each vertex carries two light levels from 0 to 15 (`MeshData.Light`), apart from the face shade and ambient occlusion in its
color: skylight and block light. The shader lights a surface by `max(skylight * daylight, block light)`, with a small floor so
night stays readable. Day and night are therefore one shader value and never remesh a chunk, and light from emitters such as
torches will not dim at night. Light does not spread through the world yet: the mesher gives every vertex full skylight and no
block light, so caves are as bright as open ground. Adding propagation means computing those two values, flood-filled across
chunk borders, without changing the vertex layout or the renderer port.

## Block interaction

Breaking and placing follow the same shape as movement, so a server can reuse the rules. `BlockAction` is a small value
(break or place, a block position, a hotbar slot) and `BlockInteraction.Apply` checks it against the world, an `Inventory`, the
eye position (reach) and the boxes of entities a new block must not overlap. It checks everything before changing anything and
returns a `BlockActionResult`, so a refusal carries its reason. Rules: bedrock, air and water cannot be broken; a block may
replace air or water; it needs a solid neighbor; it cannot overlap an entity.

`Inventory` (a 9-slot hotbar, stacks of 64) is per-player Domain state, saved with the player (see Persistence). `BlockInteractor` in Application owns the local
player's inventory, reads `InputState`, builds the action from `LocalPlayer.Target()` and applies it; sending the action to a
server instead would change only that spot. The hotbar is laid out by `Hud.Layout` (like `PauseMenu`) and a renderer draws the
`HudView` it is handed. `VoxelWorld.SetBlock` marks the chunk and its neighbors dirty, so `ChunkStreamer` remeshes them, and
marks the edited chunk as modified so it is saved (see Persistence).

## Player movement

The rules live in Domain so a future server can run exactly the code a client does: `PlayerMovement.Tick` takes a
`PlayerState` and a `PlayerCommand` and returns the next `PlayerState`. It reads no device, clock or renderer, and
`PlayerAbilities` (fly, noclip) are checked inside it, so an authority can refuse what a client asks for.

- **Fixed 20 Hz tick.** Physics steps in whole ticks (`PlayerMovement.TicksPerSecond`), never by frame time, so two
  machines given the same commands agree. `LocalPlayer` accumulates frame time, runs up to five ticks per frame, and
  interpolates the eye between the last two ticks. Look (yaw, pitch) is applied every frame, not per tick.
- **`PlayerCommand` is the only thing input hands to the simulation:** move axes, held jump and sneak, one-tick
  sprint and toggle requests, and *absolute* yaw and pitch. It is a small value type that can be serialized later.
  Adapters only report keys; `LocalPlayer` turns them into commands (it detects the double-tap on forward that starts a sprint).
- **Collision** (`VoxelCollision`) clips a box against solid blocks one axis at a time (Y, X, Z). Space inside the world's
  vertical bounds whose chunk is not loaded counts as solid, so the player can't walk or fall into terrain that has not
  streamed in; `Tick` also holds still while the chunk under the feet is missing. Solidity is a rule in `BlockTypes`.
- Floating-point results may differ slightly between machines. That is fine for prediction, because the server's
  state wins when the two disagree.

## Threading model (target: 60 FPS on old CPUs and integrated GPUs)

- **The main thread owns the GPU.** Every `IRenderer` call happens inside `NerdcraftGame.Render` or `WorldSelect.Render`,
  on the thread that calls it. Background workers never touch the renderer.
- **The world screen never waits.** `WorldSelect` starts catalog calls and polls them, and the host polls
  `SqliteWorld.OpenExistingAsync` while drawing the screen. While the window exists the host awaits only finished tasks, which carry on
  without changing threads.
- **CPU-heavy work runs on workers.** `ChunkPipeline` generates terrain and meshes chunks on up to 4 tasks
  fed by a bounded `Channel`. Terrain is generated a whole column (every chunk row at one X and Z) per job,
  so each column's 2D shape is computed once. Admission also limits outstanding generation rows and meshes,
  including completed results waiting on the main thread. Shutdown stops workers before returning buffers and
  snapshots left in the channels.
- **Workers never see live chunk data.** Meshing runs on a pooled `ChunkSnapshot` (the chunk plus a
  one-block border from all 26 neighbors, so ambient occlusion works across chunk edges and corners).
  Each chunk has a `Version`. World-owned chunks are exposed through read-only views, and the world controls
  invalidation when chunks are loaded, unloaded, or edited. A mesh built from an outdated version is discarded
  and rebuilt. A dirty chunk can still draw its previous mesh, with open visibility for the culling walk.
- **Per-frame streaming work is bounded.** Each frame processes up to `GameSettings.MaxChunkInstallsPerFrame`
  generated results, starts up to `MaxMeshRequestsPerFrame` mesh requests, and makes up to `MaxUploadsPerFrame`
  native mesh uploads. The release limit is twice the upload budget. The result-processing limit is the sum of
  the mesh request and upload budgets, including stale and empty results. A mixed chunk may stage an opaque
  upload across frames and publishes both materials together.
  The streamer releases superseded staged handles on the render thread and disposes staged CPU results at shutdown.
  The Desktop host disposes the renderer and window on the graphics thread before awaiting worker shutdown.
- `async`/`await` is used for worker loops, background settings saves (see Settings above) and shutdown; the per-frame path
  is synchronous. It may start a settings save and poll it, but never awaits one.

`GameSettings.RenderDistance` is the main knob for weak hardware.

For performance captures, subscribe to the `Nerdcraft.Streaming`, `Nerdcraft.Raylib` and `Nerdcraft.Persistence` .NET meters
(the last reports the writer's queue depth, batch size and commit time, and the time to read a column). Frame duration
is measured between consecutive `Update` calls and includes presentation in the Desktop loop. The upload phase
includes release processing, which also has its own duration and call-count metrics. Raylib reports uploaded bytes
per upload call. Queue metrics cover results awaiting consumption.

For integrated-GPU comparisons, use a Release desktop build and record the GPU, driver, CPU, resolution, seed,
render distance, and presentation settings. Repeat the same settled view with the overlay off, turn over water,
and flight into new terrain before and after each change. Report cold and warm results separately, including median,
p95, and p99 frame times and the share of frames over 16.67 ms. Capture CPU phase times, upload bytes, draw and release
counts, result queue depth and age, and GPU time when available.

## Persistence

`IChunkStore` (Application) is the port: `ReadColumn` for a column of chunks, `Save` for an edited chunk and `SaveGeneratedAsync`
for fresh terrain. `Nerdcraft.Persistence.Sqlite` implements it; only `Program.cs` opens a world for play (`SqliteWorld.OpenExistingAsync`), and the
host passes `world.Chunks(0)` (dimension 0) to `NerdcraftGame.Create`. A server host would wire the same pipeline and store, and
clients would never open the file.

`IPlayerStore` is the port for players: `Load` and `Save` a `SavedPlayer` (dimension, position, look, flight, noclip and
hotbar) by id. The same adapter implements it (`world.Players`), so players live in their world's database and are never
shared between worlds. It is separate from `IChunkStore` because a world has one set of players across all its dimensions. The
single-player game uses the id `NerdcraftGame.LocalPlayerId`; a server would use one id per account.

- **Restore and save.** `NerdcraftGame` loads its player once, while it is constructed (`Create` does so before starting the
  workers), and applies flight and noclip only as far as `PlayerAbilities` allow. An unreadable player stops startup instead of
  being replaced by a new one. It saves the player after the chunks, at each autosave and on dispose, and skips a player that has
  not changed since the game last saved it.
- **Committed together.** A hotbar and the blocks it came from must not disagree after a crash. Player saves go through the
  chunk writer's queue, and once the player store has loaded or saved a player the writer holds each chunk edit until a player
  save follows it, then commits both in one transaction. Dispose commits whatever is held. The game therefore saves the player
  after every chunk save, changed or not: at autosave, on dispose, and in the same `Update` when an edited chunk unloads
  (`ChunkStreamer.ChunksSaved` tells it). Generated terrain is never held, so workers do not wait for a player. Every queued item
  is written in order, since leaving out a superseded save could commit a player without its edits. Pending players and held
  edits stay in their overlays, which reads check first.
- **Recovery.** A saved player below the world who is not flying starts at spawn. Starting the game with `--respawn` does the
  same for any saved player, keeping the hotbar; it is the way out when the saved spot keeps the game from running, for example
  beside an unreadable chunk. Opening a world reads every player before starting a backup, and refuses the world, naming the
  newest backup, if one is unreadable; otherwise backups of the broken world would push out the good ones.
- **Format.** `PlayerCodec` writes a few dozen bytes: a format byte, then the fields, with each hotbar slot as a block id and a
  count. A new field needs a new format number, not a schema change.

- **Every generated chunk is stored.** `ChunkPipeline` reads a column from the store on its worker, generates only the rows
  that are missing and writes them with `SaveGeneratedAsync`, which never replaces a chunk that is already stored or waiting to be
  (a late worker cannot overwrite an edit). Stored worlds therefore stay as they were when terrain generation changes, and a
  server never regenerates what it already made. The block ids in `BlockTypes` are part of the file format: never renumber them.
- **Edits are saved on the main thread, cheaply.** `VoxelWorld` records which chunks were modified. `ChunkStreamer` saves them
  when they unload, and `NerdcraftGame` saves all of them every `GameSettings.AutosaveSeconds` (real time, so also while paused)
  and in `DisposeAsync`. `Save` only copies the blocks and queues them; it never waits for the disk.
- **One writer, many readers.** `SqliteChunkStore` has a single writer task that commits queued chunks in batches of up to 512
  per transaction, and encodes them there. Until an edit's `Save` is committed it also sits in an in-memory overlay that reads
  check first, so a read always sees the latest save. Overlay arrays are never modified once published, so readers copy them
  outside the lock and the main thread's `Save` never waits behind a worker's read. Reads use pooled read-only connections,
  which WAL mode lets run beside the writer. A writer failure is rethrown from the next save, read or dispose, like a pipeline
  worker's, and wakes any worker waiting for room.
- **Backpressure and cancellation.** Microsoft.Data.Sqlite's async methods run synchronously, so SQLite calls stay synchronous on
  background threads and `async` is used where something really waits. `SaveGeneratedAsync` waits (on a `SemaphoreSlim`, so no
  thread is blocked) when 1024 generated chunks, about 8 MB, are already queued; workers therefore generate no faster than the
  disk can take, and a worker stuck waiting is released by the pipeline's cancellation token at shutdown. Edits are not
  limited: they come from the player and must never block the main thread. Tokens reach `ReadColumn`, `SaveGeneratedAsync`,
  the backup and `SqliteWorld.OpenAsync`; they are checked between steps, not inside a running statement. `Save` takes none (it
  only enqueues), `ITerrainGenerator` takes none (pure CPU, checked between rows by the pipeline), and `DisposeAsync` cannot,
  because cancelling the writer's last commits would lose saves.
- **Shutdown order:** dispose the game first (it saves its edits and stops the workers), then the `SqliteWorld` (it commits the
  queue, gives a running backup 2 seconds to finish and then abandons it, empties the log and marks the shutdown clean).

`IWorldClockStore` is the port for the world's time, implemented by `world.Clock` and kept in `world_meta`. `NerdcraftGame`
reads it while it is constructed and saves it, just before the player, whenever it would save the player and the time has
changed. Clock writes share the chunk writer's queue and are held with chunk edits until a player save, so a changed time also
makes the game save an unchanged player. Like an unreadable player, an unreadable time, or one so large that the clock could
overflow, makes opening the world fail before a backup starts, naming the newest backup.

`IWorldCatalog` is the port for managing worlds: list, create, rename and delete. `SqliteWorldCatalog` implements it over
the `worlds` folder, where each subfolder is one world and its name is the world's id. A new folder is named after the world and
keeps that name when the world is renamed. Listing reads each `world.db` without locking, adds up the sizes of the files in each world's folder (backups included), and
leaves out folders it cannot read, reporting each through a callback that the host points at standard error.
Rename and delete take `session.lock`, so they refuse an open world. Playing is not part of the port: the host passes the
world's folder (`SqliteWorldCatalog.DirectoryOf`) to `SqliteWorld.OpenExistingAsync`, which never creates a world, so one
deleted since it was listed fails to open. Delete removes everything else first and the database last, all under the lock, so a
deletion that fails partway can be retried. A failed creation removes what it made. The host then calls
`NerdcraftGame.IgnoreInputFromMenu`, so the click that started the world and the pointer's jump on capture do nothing in it.

The world directory holds `world.db`, `backups/` and `session.lock`. The lock is held while the world is open, so a second
process fails to open it instead of corrupting it. `world.db` has three tables:

- `world_meta`: name, seed, height range, generator name and version, creation, last played and backup times, the world's
  time (`time_ticks`), and a `clean_shutdown` flag, so a world reopens with its own seed and bounds. A world made before worlds had names has none and is
  listed under its folder name. `PRAGMA application_id` marks the file and `user_version` is the schema version;
  a file from a newer version, or one that is not a world, is refused untouched. An older schema is upgraded in one
  transaction when the world is opened (version 2 added `players`), after which older versions of the game refuse it.
- `chunks (key INTEGER PRIMARY KEY, data BLOB)`: a rowid table, not `WITHOUT ROWID`, because compressed chunks are often larger
  than the roughly 200 bytes a `WITHOUT ROWID` row suits. The key packs dimension (8 bits), X (22), Z (22) and Y (12) in that
  order (`ChunkKey`), so a whole column is one key range and `ReadColumn` is one range scan. Coordinates outside about
  +/-2 million chunks horizontally or +/-2048 chunks vertically throw.
- `players (id TEXT PRIMARY KEY, data BLOB NOT NULL) WITHOUT ROWID`: one row per player.
- Each blob (`ChunkCodec`) is a format byte, a compression byte and a palette of the block ids present, then a bit-packed index per
  block, compressed with zstd when that is smaller. A chunk of one block type is a few bytes.

Upkeep is automatic (`SqliteMaintenance`, on the writer or in the background, timed by an injected `TimeProvider`):

- After an unclean shutdown the next open runs `PRAGMA quick_check` and refuses a damaged database, naming the newest backup.
- When the last backup is 24 hours old, `VACUUM INTO` copies the database in the background while the game keeps writing.
  It writes to a `.tmp` name and renames when done, so an abandoned backup leaves no partial file (the next backup deletes the
  leftover). The newest three copies are kept, and the time is recorded only on success, so an abandoned one is retried next launch.
- When the writer has been idle for 2 seconds, at most every 5 minutes, it moves the log into the database without blocking and
  returns a bounded number of free pages to the file system (`auto_vacuum = INCREMENTAL`).
- On dispose it returns free pages, empties the log (`wal_checkpoint(TRUNCATE)`) and marks the shutdown clean, unless a column,
  player or time read failed (unreadable value or damaged page), in which case it stays unclean so the next open runs the integrity check. A read
  failure is never papered over by regenerating the chunk, since that would discard the player's edits; it is reported as an
  `InvalidDataException` (or `IOException` for other database errors) naming the chunk or column. `Program.cs` reports any
  failure of the game loop or of shutdown on the console and in `crash.log`, then still saves and closes the world.

## Third-party code

Terrain noise comes from [FastNoiseLite](https://github.com/Auburn/FastNoiseLite), vendored as a single
`internal` file under `Nerdcraft.Domain/World/Generation/ThirdParty/` rather than added as a package: it is pure
math, so Domain keeps no framework or package dependencies, and the pinned version means a library update can
never silently change what a seed generates. The file records its upstream release and local edits in its header,
its license is in `THIRD-PARTY-NOTICES.md`, and a nested `.editorconfig` exempts only that file from the repo's
style rules. `Generate_FixedSeedRegion_MatchesRecordedHash` pins the generated terrain.

## API documentation

Every public type and member under `src/` carries XML doc comments. `src/Directory.Build.props` turns on
`GenerateDocumentationFile` and warnings are errors, so a missing comment (CS1591) fails the build. The
generated `*.xml` files land next to each assembly in `bin/` for a doc generator such as DocFX to consume.
