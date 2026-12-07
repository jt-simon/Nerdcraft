// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json;

using Nerdcraft.Application;
using Nerdcraft.Application.Ports;

namespace Nerdcraft.Persistence.Json;

/// <summary>
/// Stores user settings in one JSON file that players can edit: a flat object with camelCase names and a <c>version</c> number.
/// Saving writes only the settings that differ from those of a new <see cref="GameSettings"/>, so the rest follow the defaults
/// of whichever version and machine load the file. Loading reports names it does not know, and a <c>version</c> other than the
/// one it writes, as problems; it still applies the settings it knows. The next save drops unknown names, after keeping a copy.
/// </summary>
/// <param name="path">
/// The settings file. Saving creates its folder if needed. While writing, it uses a <c>.tmp</c> file beside the file being
/// written: <c>&lt;path&gt;.tmp</c>, or one beside the target when <paramref name="path"/> is a link.
/// </param>
public sealed class JsonSettingsStore(string path) : ISettingsStore
{
    private const int FormatVersion = 1;
    private const string VersionName = "version";

    private static readonly HashSet<string> SavedNames = new(
        new[]
        {
            nameof(GameSettings.RenderDistance), nameof(GameSettings.FovYDegrees), nameof(GameSettings.ViewBobbing),
            nameof(GameSettings.MouseSensitivity), nameof(GameSettings.VSync), nameof(GameSettings.MaxFps),
            nameof(GameSettings.Mipmaps), nameof(GameSettings.InvertMouseY), nameof(GameSettings.WorkerCount), nameof(GameSettings.MaxUploadsPerFrame),
            nameof(GameSettings.MaxChunkInstallsPerFrame), nameof(GameSettings.MaxMeshRequestsPerFrame),
            nameof(GameSettings.AutosaveSeconds), nameof(GameSettings.Username),
        }.Select(Name),
        StringComparer.Ordinal);

    // Set when a load could not use all of the file, so the next save copies it before replacing it.
    private bool _keepCopy;

    /// <inheritdoc/>
    /// <remarks>
    /// A missing file is created holding only the version number. A symbolic link whose target is missing is reported as a
    /// problem and left in place.
    /// </remarks>
    public async ValueTask<SettingsLoadResult> LoadAsync(GameSettings defaults, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _keepCopy = false;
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
                return Incomplete(new SettingsLoadResult(defaults, [$"{path} links to {target}, which was not found, using default settings."]));
            }

            return await CreateAsync(defaults, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Incomplete(new SettingsLoadResult(defaults, [$"Could not read {path}, using default settings: {exception.Message}"]));
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Incomplete(new SettingsLoadResult(defaults, [$"{path} does not hold a JSON object, using default settings."]));
            }

            SettingsLoadResult result = Read(document.RootElement, defaults);
            return result.Problems.Count == 0 ? result : Incomplete(result);
        }
        catch (JsonException exception)
        {
            return Incomplete(new SettingsLoadResult(defaults, [$"{path} is not valid JSON, using default settings: {exception.Message}"]));
        }
    }

    private SettingsLoadResult Incomplete(SettingsLoadResult result)
    {
        _keepCopy = true;
        return result;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Through a symbolic link, writes the link's target and keeps the link. The copy of a file the last load could not fully
    /// use is <c>&lt;path&gt;.bak</c>, replacing any earlier one.
    /// </remarks>
    /// <exception cref="ArgumentException">A number in <paramref name="settings"/> is not finite.</exception>
    public async ValueTask SaveAsync(GameSettings settings, CancellationToken cancellationToken)
    {
        byte[] content = Serialize(settings);
        string destination = ResolveDestination();
        string? directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (_keepCopy && File.Exists(destination))
        {
            File.Copy(destination, path + ".bak", overwrite: true);
        }

        // Written beside the destination and then moved over it, so the file is never seen half written.
        string temporary = destination + ".tmp";
        await using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await stream.WriteAsync(content, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, destination, overwrite: true);
        _keepCopy = false;
    }

    // Moving a file over a link would replace the link, so a link is followed to the file it names.
    private string ResolveDestination()
    {
        if (new FileInfo(path).LinkTarget is null)
        {
            return path;
        }

        FileSystemInfo? target = File.ResolveLinkTarget(path, returnFinalTarget: true);
        return target is { Exists: true }
            ? target.FullName
            : throw new IOException($"{path} links to a file that was not found.");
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
            // A file may still turn up there, for example when a linked folder's drive is mounted.
            return Incomplete(new SettingsLoadResult(defaults, [$"Could not create {path}: {exception.Message}"]));
        }
    }

    private static byte[] Serialize(GameSettings settings)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            GameSettings standard = new();
            writer.WriteStartObject();
            writer.WriteNumber(VersionName, FormatVersion);
            WriteChanged(writer, nameof(GameSettings.RenderDistance), settings.RenderDistance, standard.RenderDistance);
            WriteChanged(writer, nameof(GameSettings.FovYDegrees), settings.FovYDegrees, standard.FovYDegrees);
            WriteChanged(writer, nameof(GameSettings.ViewBobbing), settings.ViewBobbing, standard.ViewBobbing);
            WriteChanged(writer, nameof(GameSettings.MouseSensitivity), settings.MouseSensitivity, standard.MouseSensitivity);
            WriteChanged(writer, nameof(GameSettings.InvertMouseY), settings.InvertMouseY, standard.InvertMouseY);
            WriteChanged(writer, nameof(GameSettings.VSync), settings.VSync, standard.VSync);
            WriteChanged(writer, nameof(GameSettings.MaxFps), settings.MaxFps, standard.MaxFps);
            WriteChanged(writer, nameof(GameSettings.Mipmaps), settings.Mipmaps, standard.Mipmaps);
            WriteChanged(writer, nameof(GameSettings.WorkerCount), settings.WorkerCount, standard.WorkerCount);
            WriteChanged(writer, nameof(GameSettings.MaxUploadsPerFrame), settings.MaxUploadsPerFrame, standard.MaxUploadsPerFrame);
            WriteChanged(writer, nameof(GameSettings.MaxChunkInstallsPerFrame), settings.MaxChunkInstallsPerFrame, standard.MaxChunkInstallsPerFrame);
            WriteChanged(writer, nameof(GameSettings.MaxMeshRequestsPerFrame), settings.MaxMeshRequestsPerFrame, standard.MaxMeshRequestsPerFrame);
            WriteChanged(writer, nameof(GameSettings.AutosaveSeconds), settings.AutosaveSeconds, standard.AutosaveSeconds);
            WriteChanged(writer, nameof(GameSettings.Username), settings.Username, standard.Username);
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

    private static void WriteChanged(Utf8JsonWriter writer, string setting, string value, string standard)
    {
        if (value != standard)
        {
            writer.WriteString(Name(setting), value);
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
            InvertMouseY = ReadBool(root, nameof(GameSettings.InvertMouseY), defaults.InvertMouseY, problems),
            VSync = ReadBool(root, nameof(GameSettings.VSync), defaults.VSync, problems),
            MaxFps = ReadInt(root, nameof(GameSettings.MaxFps), defaults.MaxFps, problems),
            Mipmaps = ReadBool(root, nameof(GameSettings.Mipmaps), defaults.Mipmaps, problems),
            WorkerCount = ReadInt(root, nameof(GameSettings.WorkerCount), defaults.WorkerCount, problems),
            MaxUploadsPerFrame = ReadInt(root, nameof(GameSettings.MaxUploadsPerFrame), defaults.MaxUploadsPerFrame, problems),
            MaxChunkInstallsPerFrame = ReadInt(root, nameof(GameSettings.MaxChunkInstallsPerFrame), defaults.MaxChunkInstallsPerFrame, problems),
            MaxMeshRequestsPerFrame = ReadInt(root, nameof(GameSettings.MaxMeshRequestsPerFrame), defaults.MaxMeshRequestsPerFrame, problems),
            AutosaveSeconds = ReadFloat(root, nameof(GameSettings.AutosaveSeconds), defaults.AutosaveSeconds, problems),
            Username = ReadString(root, nameof(GameSettings.Username), defaults.Username, problems),
        };

        ReportUnknown(root, problems);
        settings = settings.ReplaceInvalid(defaults, out IReadOnlyList<string> replaced);
        foreach (string setting in replaced)
        {
            problems.Add($"{path}: '{Name(setting)}' is out of range, using the default.");
        }

        return new SettingsLoadResult(settings, problems);
    }

    // Names are case-sensitive, so a misspelled one would otherwise be lost without a word at the next save.
    private void ReportUnknown(JsonElement root, List<string> problems)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Name == VersionName)
            {
                if (property.Value.ValueKind != JsonValueKind.Number
                    || !property.Value.TryGetInt32(out int version)
                    || version != FormatVersion)
                {
                    problems.Add($"{path}: '{VersionName}' is not {FormatVersion}, so some settings may not be understood.");
                }
            }
            else if (!SavedNames.Contains(property.Name))
            {
                problems.Add($"{path}: '{property.Name}' is not a known setting, ignoring it.");
            }
        }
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

    private string ReadString(JsonElement root, string setting, string fallback, List<string> problems)
    {
        if (!root.TryGetProperty(Name(setting), out JsonElement element))
        {
            return fallback;
        }

        if (element.ValueKind == JsonValueKind.String && element.GetString() is { } value)
        {
            return value;
        }

        problems.Add($"{path}: '{Name(setting)}' must be text, using the default.");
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
