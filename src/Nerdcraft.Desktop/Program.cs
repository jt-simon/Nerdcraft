// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Reflection;

using Nerdcraft.Application;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Title;
using Nerdcraft.Application.Worlds;
using Nerdcraft.Persistence.Json;
using Nerdcraft.Persistence.Sqlite;
using Nerdcraft.Rendering.Raylib;

// Composition root: the only place the game core, the settings and world storage and a rendering library meet.
// The loop runs on the main thread, which owns the graphics context; background workers never touch it.
// DoNotVerify: without it these paths come back empty when the base folder does not exist yet.
string worldsDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
    "Nerdcraft", "worlds");
string settingsPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Nerdcraft", "settings.json");
JsonSettingsStore settingsStore = new(settingsPath);
bool respawn = args.Contains("--respawn"); // The way out when the saved spot keeps the game from running.
string crashDirectory = worldsDirectory; // The chosen world's directory once there is one.
GameSettings settings;

// Ctrl+C asks the game to quit like Esc > Quit does, so edits are saved. While a world opens (the integrity check can take a
// while) it cancels the open too.
using CancellationTokenSource interrupt = new();
ConsoleCancelEventHandler onInterrupt = (_, e) =>
{
    e.Cancel = true;
    interrupt.Cancel();
};
Console.CancelKeyPress += onInterrupt;
try
{
    try
    {
        SettingsLoadResult loaded = await settingsStore.LoadAsync(new GameSettings(), interrupt.Token);
        foreach (string problem in loaded.Problems)
        {
            Console.Error.WriteLine(problem);
        }

        settings = loaded.Settings;
    }
    catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
    catch (OperationCanceledException)
    {
        Console.Error.WriteLine("Startup cancelled.");
        return 1;
    }

    SqliteWorldCatalog catalog = new(worldsDirectory, settings.Bounds, reportUnreadable: Console.Error.WriteLine);

    // The build appends "+<commit>" to the version; players only need the number.
    string version = "v" + typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
    TitleScene scene = TitleScene.Create(settings);
    WorldSelect select = new(catalog, new Random(), version, scene);
    Task<SqliteWorld>? opening = null;
    SqliteWorld? world = null;
    NerdcraftGame? game = null;

    // The window must stay on one thread, so while it exists only finished tasks are awaited: such an await carries straight on.
    int exitCode = await GuardAsync(async () =>
    {
        using RaylibWindow window = new("Nerdcraft", 1280, 720, settings.MaxFps, settings.VSync);
        using RaylibRenderer renderer = new(Path.Combine(AppContext.BaseDirectory, "assets", "texturepacks", "default"), settings.Mipmaps);

        // The world selection screen, until a world is open.
        while (game is null && !window.ShouldClose && !select.ExitRequested && !interrupt.IsCancellationRequested)
        {
            select.Update(RaylibInput.Read(), Math.Min(window.FrameSeconds, 0.1f));
            window.Update(captureCursor: false);
            if (opening is null && select.Chosen is { } choice)
            {
                crashDirectory = catalog.DirectoryOf(choice.Id);
                // Never creates a world: one deleted since it was listed fails to open instead.
                opening = SqliteWorld.OpenExistingAsync(crashDirectory, cancellationToken: interrupt.Token);
            }

            if (opening is { IsCompleted: true } finished)
            {
                opening = null;
                try
                {
                    world = await finished;

                    // A saved world keeps the seed and height range it was created with.
                    game = NerdcraftGame.Create(
                        settings with { Seed = world.Seed, Bounds = world.Bounds }, world.Chunks(0), settingsStore, world.Players, respawn,
                        world.Clock);
                    // The click on Play may still be held, and the game loop's capture of the cursor makes the pointer jump. The
                    // cursor is not captured here: a second window update in one frame would act on an F11 press twice.
                    game.IgnoreInputFromMenu();
                }
                catch (Exception exception) when (world is null && exception is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine(exception.Message);
                    crashDirectory = worldsDirectory;
                    select.Fail(exception.Message);
                }
                catch (OperationCanceledException) when (interrupt.IsCancellationRequested)
                {
                    // The loop ends.
                }
            }

            select.Render(renderer);
        }

        if (game is null)
        {
            return;
        }

        scene.Close(renderer); // Frees the title landscape's meshes; its workers wind down in the background.
        GameSettings applied = game.Settings;
        while (!window.ShouldClose && !game.ExitRequested && !interrupt.IsCancellationRequested)
        {
            // Clamp so a hitch (window drag, debugger) doesn't fling the camera. HUD timers still get the uncapped frame time.
            game.Update(RaylibInput.Read(), Math.Min(window.FrameSeconds, 0.1f), window.FrameSeconds);
            window.Update(captureCursor: !game.IsPaused && !game.IsChatOpen);

            // The settings menu can change what the window and renderer were created with.
            if (!ReferenceEquals(applied, game.Settings))
            {
                applied = game.Settings;
                window.Apply(applied.MaxFps, applied.VSync);
                renderer.Mipmaps = applied.Mipmaps;
            }

            game.Render(renderer);
        }
    });
    if (exitCode != 0 && game is not null)
    {
        Console.Error.WriteLine("If this keeps happening where you are, start the game with --respawn to return to spawn.");
    }

    // The window closed while a world was still opening: give up on the open, and close the world if it opened anyway.
    if (opening is not null)
    {
        await interrupt.CancelAsync();
        exitCode |= await GuardAsync(async () =>
        {
            try
            {
                world = await opening;
            }
            catch (OperationCanceledException)
            {
                // It stopped in time.
            }
        });
    }

    // Whatever happened above, the game saves its edits and stops its workers first; only then is the world closed.
    if (game is not null)
    {
        exitCode |= await GuardAsync(game.DisposeAsync);
    }

    if (world is not null)
    {
        exitCode |= await GuardAsync(world.DisposeAsync);
    }

    exitCode |= await GuardAsync(select.DisposeAsync); // Lets a rename or deletion finish.
    exitCode |= await GuardAsync(scene.DisposeAsync);
    if (game?.SettingsSaveError is { } saveError)
    {
        Console.Error.WriteLine($"Your settings could not be saved to {settingsPath}: {saveError}");
    }

    return exitCode;
}
finally
{
    Console.CancelKeyPress -= onInterrupt;
}

// Runs a step; a failure is reported (console and crash.log) instead of ending in an unhandled-exception dump. Returns 1 on failure.
async Task<int> GuardAsync(Func<ValueTask> action)
{
    try
    {
        await action();
        return 0;
    }
    catch (Exception exception)
    {
        return Report(exception);
    }
}

// Prints a short message on the console and writes the full details to crash.log in the world's folder (the worlds folder when no
// world was chosen), which is still there when the game was started without a terminal.
int Report(Exception exception)
{
    string log = Path.Combine(crashDirectory, "crash.log");
    Console.Error.WriteLine($"Nerdcraft stopped because of an error: {exception.Message}");
    try
    {
        Directory.CreateDirectory(crashDirectory);
        File.AppendAllText(log, $"[{DateTimeOffset.UtcNow:O}]{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        Console.Error.WriteLine($"Details were written to {log}");
    }
    catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"The details could not be written to {log}: {logFailure.Message}{Environment.NewLine}{exception}");
    }

    return 1;
}
