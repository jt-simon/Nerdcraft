// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Player;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application;

/// <summary>
/// Tunable game configuration. All values have defaults suited to modest hardware.
/// <see cref="NerdcraftGame"/> rejects out-of-range values with <see cref="ArgumentOutOfRangeException"/>.
/// <see cref="Seed"/> and <see cref="Bounds"/> are used to create a world, which then keeps its own; they are not user settings and
/// <see cref="Ports.ISettingsStore"/> does not save them.
/// </summary>
public sealed record GameSettings
{
    // Each range rule appears once here, for both Validate and ReplaceInvalid.
    private static readonly Rule[] Rules =
    [
        new(nameof(RenderDistance), s => s.RenderDistance is >= 0 and <= 32, s => s.RenderDistance,
            "The render distance must be from 0 to 32.", (s, d) => s with { RenderDistance = d.RenderDistance }),
        new(nameof(Bounds), s => s.Bounds.MaxY > s.Bounds.MinY, s => s.Bounds,
            "The top of the world must be above its bottom.", (s, d) => s with { Bounds = d.Bounds }),
        new(nameof(WorkerCount), s => s.WorkerCount is >= 1 and <= 64, s => s.WorkerCount,
            "The worker count must be from 1 to 64.", (s, d) => s with { WorkerCount = d.WorkerCount }),
        new(nameof(MaxUploadsPerFrame), s => s.MaxUploadsPerFrame is >= 1 and <= 256, s => s.MaxUploadsPerFrame,
            "The upload budget must be from 1 to 256.", (s, d) => s with { MaxUploadsPerFrame = d.MaxUploadsPerFrame }),
        new(nameof(MaxChunkInstallsPerFrame), s => s.MaxChunkInstallsPerFrame is >= 1 and <= 1024, s => s.MaxChunkInstallsPerFrame,
            "The chunk install budget must be from 1 to 1024.", (s, d) => s with { MaxChunkInstallsPerFrame = d.MaxChunkInstallsPerFrame }),
        new(nameof(MaxMeshRequestsPerFrame), s => s.MaxMeshRequestsPerFrame is >= 1 and <= 256, s => s.MaxMeshRequestsPerFrame,
            "The mesh request budget must be from 1 to 256.", (s, d) => s with { MaxMeshRequestsPerFrame = d.MaxMeshRequestsPerFrame }),
        new(nameof(AutosaveSeconds), s => s.AutosaveSeconds is > 0f and <= 3600f, s => s.AutosaveSeconds,
            "The autosave interval must be greater than 0 and at most 3600 seconds.", (s, d) => s with { AutosaveSeconds = d.AutosaveSeconds }),
        new(nameof(FovYDegrees), s => s.FovYDegrees is > 0f and < 180f, s => s.FovYDegrees,
            "Field of view must be between 0 and 180 degrees, exclusive.", (s, d) => s with { FovYDegrees = d.FovYDegrees }),
        new(nameof(MouseSensitivity), s => s.MouseSensitivity is > 0f and <= 10f, s => s.MouseSensitivity,
            "Mouse sensitivity must be greater than 0 and at most 10.", (s, d) => s with { MouseSensitivity = d.MouseSensitivity }),
        new(nameof(MaxFps), s => s.MaxFps is >= 0 and <= 1000, s => s.MaxFps,
            "The frame rate cap must be from 0 to 1000.", (s, d) => s with { MaxFps = d.MaxFps }),
        new(nameof(Username), s => s.Username is not null && PlayerNames.IsValid(s.Username), s => s.Username ?? string.Empty,
            "The username must be 3 to 16 letters, digits or underscores.", (s, d) => s with { Username = d.Username }),
    ];

    /// <summary>Horizontal radius, in chunks, kept loaded around the camera. Also controls the distance fog range. From 0 to 32.</summary>
    public int RenderDistance { get; init; } = 12;

    /// <summary>Vertical extent of the world in blocks, with sea level at Y = 0. <c>MaxY</c> must be above <c>MinY</c>.</summary>
    public WorldBounds Bounds { get; init; } = WorldBounds.Default;

    /// <summary>Background workers for generation and meshing. The default is capped at 4 so weak machines keep a core free. From 1 to 64. Read once, when a game is created.</summary>
    public int WorkerCount { get; init; } = Math.Clamp(Environment.ProcessorCount - 1, 1, 4);

    /// <summary>
    /// Maximum individual mesh uploads per frame, counting opaque and translucent meshes separately. From 1 to 256.
    /// </summary>
    public int MaxUploadsPerFrame { get; init; } = 8;

    /// <summary>
    /// Maximum generated results processed per frame, including stale results. Installing a chunk copies it and
    /// invalidates its neighbors, so results beyond the budget wait for the next frame. From 1 to 1024.
    /// </summary>
    public int MaxChunkInstallsPerFrame { get; init; } = 64;

    /// <summary>
    /// Meshing requests started per frame. Each copies a chunk and its borders on the main thread before a worker meshes
    /// it, so starting hundreds in one frame would stall it; the rest wait for the next. Together with <see cref="MaxUploadsPerFrame"/>
    /// it also caps the finished meshes taken per frame, including stale ones that are discarded. From 1 to 256.
    /// </summary>
    public int MaxMeshRequestsPerFrame { get; init; } = 16;

    /// <summary>Seed for terrain generation; the same seed produces the same world.</summary>
    public int Seed { get; init; } = 1337;

    /// <summary>Vertical field of view of the camera, in degrees. Greater than 0 and less than 180.</summary>
    public float FovYDegrees { get; init; } = 70f;

    /// <summary>Whether the camera bobs and sways during grounded movement.</summary>
    public bool ViewBobbing { get; init; } = true;

    /// <summary>
    /// Real seconds between saves of edited chunks to the chunk store, counted on the uncapped UI time so it also runs while
    /// paused. Greater than 0 and at most 3600. Has no effect without a store.
    /// </summary>
    public float AutosaveSeconds { get; init; } = 5f;

    /// <summary>Degrees the view turns per pixel of mouse movement. Greater than 0 and at most 10.</summary>
    public float MouseSensitivity { get; init; } = 0.1f;

    /// <summary>Whether moving the mouse up looks down instead of up.</summary>
    public bool InvertMouseY { get; init; }

    /// <summary>
    /// Whether the window waits for the display's vertical sync. Applied by the host, at startup and when
    /// <see cref="NerdcraftGame.Settings"/> changes.
    /// </summary>
    public bool VSync { get; init; } = true;

    /// <summary>
    /// Frame rate cap in frames per second; 0 means no cap, though <see cref="VSync"/> may still limit the rate. From 0 to 1000.
    /// Applied by the host, at startup and when <see cref="NerdcraftGame.Settings"/> changes.
    /// </summary>
    public int MaxFps { get; init; } = 60;

    /// <summary>
    /// Whether distant textures use mipmaps, which reduce shimmer but soften them. Applied by the host to its renderer, at
    /// startup and when <see cref="NerdcraftGame.Settings"/> changes.
    /// </summary>
    public bool Mipmaps { get; init; } = true;

    /// <summary>
    /// The player's name, which commands use to address them. From 3 to 16 characters, each an ASCII letter, an ASCII digit or an
    /// underscore (see <see cref="PlayerNames.IsValid"/>). The same in every world; it does not change how the player is saved.
    /// </summary>
    public string Username { get; init; } = "Player";

    /// <summary>
    /// Returns a copy of these settings in which every out-of-range value is replaced by the value from
    /// <paramref name="defaults"/>. Replacement values are not checked, so <paramref name="defaults"/> should be valid.
    /// </summary>
    /// <param name="defaults">Where replacement values come from.</param>
    /// <param name="replaced">The property names of the replaced settings; empty when every value was in range.</param>
    public GameSettings ReplaceInvalid(GameSettings defaults, out IReadOnlyList<string> replaced)
    {
        GameSettings result = this;
        List<string> names = [];
        foreach (Rule rule in Rules)
        {
            if (!rule.IsValid(this))
            {
                result = rule.Reset(result, defaults);
                names.Add(rule.Name);
            }
        }

        replaced = names;
        return result;
    }

    internal void Validate()
    {
        foreach (Rule rule in Rules)
        {
            if (!rule.IsValid(this))
            {
                throw new ArgumentOutOfRangeException(rule.Name, rule.Value(this), rule.Message);
            }
        }
    }

    private sealed record Rule(
        string Name,
        Func<GameSettings, bool> IsValid,
        Func<GameSettings, object> Value,
        string Message,
        Func<GameSettings, GameSettings, GameSettings> Reset);
}
