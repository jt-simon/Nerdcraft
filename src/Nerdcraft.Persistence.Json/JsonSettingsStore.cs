// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json;

using Nerdcraft.Application;
using Nerdcraft.Application.Ports;

namespace Nerdcraft.Persistence.Json;

/// <summary>
/// Stores user settings in one JSON file that players can edit: a flat object with camelCase names and a <c>version</c> number.
/// Saving writes only the settings that differ from those of a new <see cref="GameSettings"/>, so the rest follow the defaults
/// of whichever version and machine load the file. Names it does not know, including <c>version</c>, are ignored when loading,
/// and are dropped by the next save.
/// </summary>
/// <param name="path">The settings file. Saving creates its folder if needed and uses <c>&lt;path&gt;.tmp</c> while writing.</param>
public sealed class JsonSettingsStore(string path) : ISettingsStore
{
    private const int FormatVersion = 1;

    /// <inheritdoc/>
    /// <remarks>
    /// A missing file is created holding only the version number. A symbolic link whose target is missing is reported as a
    /// problem and left in place.
    /// </remarks>
    public async ValueTask<SettingsLoadResult> LoadAsync(GameSettings defaults, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string text;
        try
        {
            text = await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Creating the file would replace a link, for example one into a drive that is not mounted.
            if (new FileInfo(path).LinkTarget is { } target)
            {
                return new SettingsLoadResult(defaults, [$"{path} links to {target}, which was not found, using default settings."]);
            }

            return await CreateAsync(defaults, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new SettingsLoadResult(defaults, [$"Could not read {path}, using default settings: {exception.Message}"]);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new SettingsLoadResult(defaults, [$"{path} does not hold a JSON object, using default settings."]);
            }

            return Read(document.RootElement, defaults);
        }
        catch (JsonException exception)
        {
            return new SettingsLoadResult(defaults, [$"{path} is not valid JSON, using default settings: {exception.Message}"]);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A number in <paramref name="settings"/> is not finite.</exception>
    public async ValueTask SaveAsync(GameSettings settings, CancellationToken cancellationToken)
    {
        byte[] content = Serialize(settings);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Written beside the target and then moved over it, so the file is never seen half written.
        string temporary = path + ".tmp";
        await using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await stream.WriteAsync(content, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    private async ValueTask<SettingsLoadResult> CreateAsync(GameSettings defaults, CancellationToken cancellationToken)
    {
        try
        {
            await SaveAsync(new GameSettings(), cancellationToken); // Unchanged settings, so no value is written.
            return new SettingsLoadResult(defaults, []);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new SettingsLoadResult(defaults, [$"Could not create {path}: {exception.Message}"]);
        }
    }

    private static byte[] Serialize(GameSettings settings)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            GameSettings standard = new();
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            WriteChanged(writer, nameof(GameSettings.RenderDistance), settings.RenderDistance, standard.RenderDistance);
            WriteChanged(writer, nameof(GameSettings.FovYDegrees), settings.FovYDegrees, standard.FovYDegrees);
            WriteChanged(writer, nameof(GameSettings.ViewBobbing), settings.ViewBobbing, standard.ViewBobbing);
            WriteChanged(writer, nameof(GameSettings.MouseSensitivity), settings.MouseSensitivity, standard.MouseSensitivity);
            WriteChanged(writer, nameof(GameSettings.VSync), settings.VSync, standard.VSync);
            WriteChanged(writer, nameof(GameSettings.MaxFps), settings.MaxFps, standard.MaxFps);
            WriteChanged(writer, nameof(GameSettings.Mipmaps), settings.Mipmaps, standard.Mipmaps);
            WriteChanged(writer, nameof(GameSettings.WorkerCount), settings.WorkerCount, standard.WorkerCount);
            WriteChanged(writer, nameof(GameSettings.MaxUploadsPerFrame), settings.MaxUploadsPerFrame, standard.MaxUploadsPerFrame);
            WriteChanged(writer, nameof(GameSettings.MaxChunkInstallsPerFrame), settings.MaxChunkInstallsPerFrame, standard.MaxChunkInstallsPerFrame);
            WriteChanged(writer, nameof(GameSettings.MaxMeshRequestsPerFrame), settings.MaxMeshRequestsPerFrame, standard.MaxMeshRequestsPerFrame);
            WriteChanged(writer, nameof(GameSettings.AutosaveSeconds), settings.AutosaveSeconds, standard.AutosaveSeconds);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void WriteChanged(Utf8JsonWriter writer, string setting, int value, int standard)
    {
        if (value != standard)
        {
            writer.WriteNumber(Name(setting), value);
        }
    }

    private static void WriteChanged(Utf8JsonWriter writer, string setting, float value, float standard)
    {
        if (value != standard)
        {
            writer.WriteNumber(Name(setting), value);
        }
    }

    private static void WriteChanged(Utf8JsonWriter writer, string setting, bool value, bool standard)
    {
        if (value != standard)
        {
            writer.WriteBoolean(Name(setting), value);
        }
    }

    // Read one property at a time, so a value of the wrong type costs only that setting.
    private SettingsLoadResult Read(JsonElement root, GameSettings defaults)
    {
        List<string> problems = [];
        GameSettings settings = defaults with
        {
            RenderDistance = ReadInt(root, nameof(GameSettings.RenderDistance), defaults.RenderDistance, problems),
            FovYDegrees = ReadFloat(root, nameof(GameSettings.FovYDegrees), defaults.FovYDegrees, problems),
            ViewBobbing = ReadBool(root, nameof(GameSettings.ViewBobbing), defaults.ViewBobbing, problems),
            MouseSensitivity = ReadFloat(root, nameof(GameSettings.MouseSensitivity), defaults.MouseSensitivity, problems),
            VSync = ReadBool(root, nameof(GameSettings.VSync), defaults.VSync, problems),
            MaxFps = ReadInt(root, nameof(GameSettings.MaxFps), defaults.MaxFps, problems),
            Mipmaps = ReadBool(root, nameof(GameSettings.Mipmaps), defaults.Mipmaps, problems),
            WorkerCount = ReadInt(root, nameof(GameSettings.WorkerCount), defaults.WorkerCount, problems),
            MaxUploadsPerFrame = ReadInt(root, nameof(GameSettings.MaxUploadsPerFrame), defaults.MaxUploadsPerFrame, problems),
            MaxChunkInstallsPerFrame = ReadInt(root, nameof(GameSettings.MaxChunkInstallsPerFrame), defaults.MaxChunkInstallsPerFrame, problems),
            MaxMeshRequestsPerFrame = ReadInt(root, nameof(GameSettings.MaxMeshRequestsPerFrame), defaults.MaxMeshRequestsPerFrame, problems),
            AutosaveSeconds = ReadFloat(root, nameof(GameSettings.AutosaveSeconds), defaults.AutosaveSeconds, problems),
        };

        settings = settings.ReplaceInvalid(defaults, out IReadOnlyList<string> replaced);
        foreach (string setting in replaced)
        {
            problems.Add($"{path}: '{Name(setting)}' is out of range, using the default.");
        }

        return new SettingsLoadResult(settings, problems);
    }

    private int ReadInt(JsonElement root, string setting, int fallback, List<string> problems)
    {
        if (!root.TryGetProperty(Name(setting), out JsonElement element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int value))
        {
            return value;
        }

        problems.Add($"{path}: '{Name(setting)}' must be a whole number, using the default.");
        return fallback;
    }

    // A number too large for a float reads as infinity, which could not be saved again.
    private float ReadFloat(JsonElement root, string setting, float fallback, List<string> problems)
    {
        if (!root.TryGetProperty(Name(setting), out JsonElement element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetSingle(out float value) && float.IsFinite(value))
        {
            return value;
        }

        problems.Add($"{path}: '{Name(setting)}' must be a finite number, using the default.");
        return fallback;
    }

    private bool ReadBool(JsonElement root, string setting, bool fallback, List<string> problems)
    {
        if (!root.TryGetProperty(Name(setting), out JsonElement element))
        {
            return fallback;
        }

        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return element.GetBoolean();
        }

        problems.Add($"{path}: '{Name(setting)}' must be true or false, using the default.");
        return fallback;
    }

    private static string Name(string setting) => JsonNamingPolicy.CamelCase.ConvertName(setting);
}
