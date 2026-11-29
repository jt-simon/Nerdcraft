// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application;
using Nerdcraft.Application.Ports;
using Nerdcraft.Persistence.Json;
using Nerdcraft.Persistence.Sqlite;
using Nerdcraft.Rendering.Raylib;

// Composition root: the only place the game core, the settings and world storage and a rendering library meet.
// The loop runs on the main thread, which owns the graphics context; background workers never touch it.
// DoNotVerify: without it these paths come back empty when the base folder does not exist yet.
string worldDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
    "Nerdcraft", "worlds", "default");
string settingsPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Nerdcraft", "settings.json");
JsonSettingsStore settingsStore = new(settingsPath);
bool respawn = args.Contains("--respawn"); // The way out when the saved spot keeps the game from running.
GameSettings settings;
SqliteWorld world;

// Ctrl+C asks the game to quit like Esc > Quit does, so edits are saved. While the world opens (the integrity check can take a
// while) it cancels the open instead.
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
        world = await SqliteWorld.OpenAsync(worldDirectory, settings.Seed, settings.Bounds, cancellationToken: interrupt.Token);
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

    // A saved world keeps the seed and height range it was created with.
    NerdcraftGame game;
    try
    {
        game = NerdcraftGame.Create(
            settings with { Seed = world.Seed, Bounds = world.Bounds }, world.Chunks(0), settingsStore, world.Players, respawn);
    }
    catch (Exception exception)
    {
        // For example an unreadable saved player. The world is still closed properly.
        Report(exception);
        await GuardAsync(world.DisposeAsync);
        return 1;
    }

    int exitCode = Guard(() =>
    {
        using RaylibWindow window = new("Nerdcraft", 1280, 720, settings.MaxFps, settings.VSync);
        using RaylibRenderer renderer = new(Path.Combine(AppContext.BaseDirectory, "assets", "texturepacks", "default"), settings.Mipmaps);
        GameSettings applied = game.Settings;
        while (!window.ShouldClose && !game.ExitRequested && !interrupt.IsCancellationRequested)
        {
            // Clamp so a hitch (window drag, debugger) doesn't fling the camera. HUD timers still get the uncapped frame time.
            game.Update(RaylibInput.Read(), Math.Min(window.FrameSeconds, 0.1f), window.FrameSeconds);
            window.Update(captureCursor: !game.IsPaused);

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
    if (exitCode != 0)
    {
        Console.Error.WriteLine("If this keeps happening where you are, start the game with --respawn to return to spawn.");
    }

    // Whatever happened above, the game saves its edits and stops its workers first; only then is the world closed.
    exitCode |= await GuardAsync(game.DisposeAsync);
    exitCode |= await GuardAsync(world.DisposeAsync);
    if (game.SettingsSaveError is { } saveError)
    {
        Console.Error.WriteLine($"Your settings could not be saved to {settingsPath}: {saveError}");
    }

    return exitCode;
}
finally
{
    Console.CancelKeyPress -= onInterrupt;
}

// Runs the game; a failure is reported (console and crash.log) instead of ending in an unhandled-exception dump. Returns 1 on failure.
int Guard(Action action)
{
    try
    {
        action();
        return 0;
    }
    catch (Exception exception)
    {
        return Report(exception);
    }
}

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

// Prints a short message on the console and writes the full details to crash.log in the world's folder, which is
// still there when the game was started without a terminal.
int Report(Exception exception)
{
    string log = Path.Combine(worldDirectory, "crash.log");
    Console.Error.WriteLine($"Nerdcraft stopped because of an error: {exception.Message}");
    try
    {
        File.AppendAllText(log, $"[{DateTimeOffset.UtcNow:O}]{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        Console.Error.WriteLine($"Details were written to {log}");
    }
    catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"The details could not be written to {log}: {logFailure.Message}{Environment.NewLine}{exception}");
    }

    return 1;
}
