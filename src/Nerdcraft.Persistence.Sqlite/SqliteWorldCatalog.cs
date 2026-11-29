// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;

using Microsoft.Data.Sqlite;

using Nerdcraft.Application.Ports;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Persistence.Sqlite;

/// <summary>
/// The <see cref="IWorldCatalog"/> of the world directories under one folder: each world is a subdirectory that
/// <see cref="SqliteWorld"/> can open, and its id is the subdirectory's name. All work runs on pool threads.
/// </summary>
public sealed class SqliteWorldCatalog : IWorldCatalog
{
    private const int MaxFolderNameLength = 32;
    private const string FallbackFolderName = "world";

    private static readonly string[] ReservedOnWindows =
    [
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];

    private readonly string _root;
    private readonly WorldBounds _bounds;
    private readonly TimeProvider _time;
    private readonly Action<string>? _reportUnreadable;

    /// <summary>A catalog of the worlds in <paramref name="rootDirectory"/>, which need not exist yet.</summary>
    /// <param name="rootDirectory">The folder that holds one directory per world.</param>
    /// <param name="newWorldBounds">The vertical extent of worlds this catalog creates.</param>
    /// <param name="timeProvider">The clock for creation times; the system clock when null.</param>
    /// <param name="reportUnreadable">
    /// Told, on a pool thread, about each world a listing leaves out because it cannot be read: a message with its directory, the
    /// reason, and where its backups are if it has any. A world is reported again by every listing. May be null.
    /// </param>
    public SqliteWorldCatalog(
        string rootDirectory, WorldBounds newWorldBounds, TimeProvider? timeProvider = null, Action<string>? reportUnreadable = null)
    {
        _root = rootDirectory;
        _bounds = newWorldBounds;
        _time = timeProvider ?? TimeProvider.System;
        _reportUnreadable = reportUnreadable;
    }

    /// <summary>The directory of the world with <paramref name="id"/>, to pass to <see cref="SqliteWorld.OpenExistingAsync"/>.</summary>
    /// <param name="id">A world id.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not a plain directory name, so it could point outside the catalog.</exception>
    public string DirectoryOf(string id)
    {
        if (string.IsNullOrEmpty(id) || id is "." or ".." || Path.GetFileName(id) != id)
        {
            throw new ArgumentException($"'{id}' is not a world id.", nameof(id));
        }

        return Path.Combine(_root, id);
    }

    /// <summary>
    /// Every subdirectory holding a readable world, the most recently played first. A world without a stored name, from before
    /// worlds had names, is named after its directory. Reads without locking, so open worlds are listed too.
    /// </summary>
    /// <inheritdoc cref="IWorldCatalog.ListAsync" path="/param"/>
    /// <inheritdoc cref="IWorldCatalog.ListAsync" path="/exception"/>
    public Task<IReadOnlyList<WorldSummary>> ListAsync(CancellationToken cancellationToken)
        => Task.Run<IReadOnlyList<WorldSummary>>(
            () =>
            {
                if (!Directory.Exists(_root))
                {
                    return [];
                }

                List<WorldSummary> worlds = [];
                foreach (string directory in Directory.EnumerateDirectories(_root))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TryRead(directory) is { } world)
                    {
                        worlds.Add(world);
                    }
                }

                return [.. worlds.OrderByDescending(world => world.LastPlayedUtc).ThenBy(world => world.Id, StringComparer.Ordinal)];
            },
            cancellationToken);

    /// <summary>
    /// Creates a world in a new directory named after <paramref name="name"/>: ASCII letters and digits are kept and other
    /// characters become hyphens, with a number added when the name is taken.
    /// </summary>
    /// <inheritdoc cref="IWorldCatalog.CreateAsync" path="/param"/>
    /// <inheritdoc cref="IWorldCatalog.CreateAsync" path="/returns"/>
    /// <inheritdoc cref="IWorldCatalog.CreateAsync" path="/exception"/>
    public Task<string> CreateAsync(string name, int seed, CancellationToken cancellationToken)
        => Task.Run(
            () =>
            {
                string id = FreeId(name);
                string directory = DirectoryOf(id);
                Directory.CreateDirectory(directory);
                bool created = false;
                bool ownsDatabase = false;
                try
                {
                    using (SqliteWorld.AcquireLock(directory))
                    {
                        if (File.Exists(Path.Combine(directory, SqliteWorld.DatabaseFile)))
                        {
                            throw new IOException($"Another process just created a world in '{directory}'.");
                        }

                        ownsDatabase = true;
                        Write(directory, SqliteOpenMode.ReadWriteCreate, connection =>
                        {
                            DateTimeOffset now = _time.GetUtcNow();
                            SqliteWorld.CreateSchema(connection, seed, _bounds, now);
                            WorldMeta.Set(connection, WorldMeta.Name, name);
                            WorldMeta.Set(connection, WorldMeta.LastPlayedUtc, now.ToString("O", CultureInfo.InvariantCulture));
                            WorldMeta.Set(connection, WorldMeta.CleanShutdown, "1"); // There is nothing to check on the first open.
                        });
                    }

                    created = true;
                    return id;
                }
                finally
                {
                    if (!created)
                    {
                        RemovePartialWorld(directory, ownsDatabase);
                    }
                }
            },
            cancellationToken);

    /// <inheritdoc/>
    public Task RenameAsync(string id, string name, CancellationToken cancellationToken)
    {
        string directory = DirectoryOf(id);
        return Task.Run(
            () =>
            {
                SqliteWorld.RequireWorld(directory);
                using FileStream sessionLock = SqliteWorld.AcquireLock(directory);
                Write(directory, SqliteOpenMode.ReadWrite, connection =>
                {
                    if (SqliteWorld.IsNew(connection))
                    {
                        throw new InvalidDataException($"There is no world in '{directory}'.");
                    }

                    SqliteWorld.CheckVersion(connection); // A newer version's world is left untouched.
                    WorldMeta.Set(connection, WorldMeta.Name, name);
                });
            },
            cancellationToken);
    }

    /// <summary>
    /// Permanently deletes a world and everything in its directory. The database goes last, so a world whose deletion fails partway,
    /// possibly without some of its backups, is still listed and can be deleted again.
    /// </summary>
    /// <inheritdoc cref="IWorldCatalog.DeleteAsync" path="/param"/>
    /// <inheritdoc cref="IWorldCatalog.DeleteAsync" path="/exception"/>
    public Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        string directory = DirectoryOf(id);
        return Task.Run(
            () =>
            {
                SqliteWorld.RequireWorld(directory);
                using (SqliteWorld.AcquireLock(directory))
                {
                    // All of this happens under the lock, so the world cannot be opened while it is partly deleted. Once the
                    // database is gone it cannot be opened at all, since the host opens only existing worlds.
                    DeleteAllButDatabaseAndLock(directory);
                    File.Delete(Path.Combine(directory, SqliteWorld.DatabaseFile));
                }

                // The lock file can only be removed once it is released.
                Directory.Delete(directory, recursive: true);
            },
            cancellationToken);
    }

    // The database's own working files are left too: until the database is gone they may hold part of the world.
    private static void DeleteAllButDatabaseAndLock(string directory)
    {
        string[] kept =
            [SqliteWorld.DatabaseFile, SqliteWorld.DatabaseFile + "-wal", SqliteWorld.DatabaseFile + "-shm", SqliteWorld.LockFile];
        foreach (FileSystemInfo entry in new DirectoryInfo(directory).GetFileSystemInfos())
        {
            if (entry is DirectoryInfo subdirectory)
            {
                subdirectory.Delete(recursive: true); // A linked directory loses only the link.
            }
            else if (!kept.Contains(entry.Name, StringComparer.Ordinal))
            {
                entry.Delete();
            }
        }
    }

    // Best effort, so the failure that got here is the one reported. Removes only what creating a world makes, and the
    // directory only when that leaves it empty.
    private static void RemovePartialWorld(string directory, bool ownsDatabase)
    {
        try
        {
            if (ownsDatabase)
            {
                foreach (string suffix in new[] { string.Empty, "-wal", "-shm", "-journal" })
                {
                    File.Delete(Path.Combine(directory, SqliteWorld.DatabaseFile + suffix));
                }

                File.Delete(Path.Combine(directory, SqliteWorld.LockFile));
            }

            Directory.Delete(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What is left holds no world, so it is not listed.
        }
    }

    private static SqliteConnection Connect(string directory, SqliteOpenMode mode)
    {
        SqliteConnectionStringBuilder builder = new()
        {
            DataSource = Path.Combine(directory, SqliteWorld.DatabaseFile),
            Mode = mode,
            Pooling = false, // A pooled connection would keep the files open after a delete.
            DefaultTimeout = 5,
        };
        return new SqliteConnection(builder.ToString());
    }

    private static void Write(string directory, SqliteOpenMode mode, Action<SqliteConnection> write)
    {
        try
        {
            using SqliteConnection connection = Connect(directory, mode);
            connection.Open();
            write(connection);
        }
        catch (SqliteException exception)
        {
            throw new InvalidDataException($"The world database in '{directory}' could not be written: {exception.Message}", exception);
        }
    }

    // Null for a directory that is not a world or cannot be read; the latter is reported.
    private WorldSummary? TryRead(string directory)
    {
        if (!File.Exists(Path.Combine(directory, SqliteWorld.DatabaseFile)))
        {
            return null;
        }

        try
        {
            long size = SizeOf(directory); // Before connecting, which can add working files.
            using SqliteConnection connection = Connect(directory, SqliteOpenMode.ReadOnly);
            connection.Open();
            if (SqliteWorld.IsNew(connection))
            {
                return Unreadable(directory, "The world database is empty.");
            }

            if (!int.TryParse(WorldMeta.Get(connection, WorldMeta.Seed), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int seed))
            {
                return Unreadable(directory, "The world database has no usable seed.");
            }

            string id = Path.GetFileName(directory);
            string? played = WorldMeta.Get(connection, WorldMeta.LastPlayedUtc) ?? WorldMeta.Get(connection, WorldMeta.CreatedUtc);
            if (!DateTimeOffset.TryParse(played, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset lastPlayed))
            {
                lastPlayed = DateTimeOffset.MinValue;
            }

            return new WorldSummary(id, WorldMeta.Get(connection, WorldMeta.Name) ?? id, seed, lastPlayed, size);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Unreadable(directory, exception.Message);
        }
    }

    // Always null: the world is left out of the list.
    private WorldSummary? Unreadable(string directory, string reason)
    {
        if (_reportUnreadable is null)
        {
            return null;
        }

        string backups;
        try
        {
            string? newest = SqliteMaintenance.NewestBackup(Path.Combine(directory, SqliteWorld.BackupDirectory));
            backups = newest is null ? "There is no backup." : $"The newest backup is {newest}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            backups = "Its backups could not be looked up.";
        }

        _reportUnreadable($"The world in '{directory}' is not listed because it could not be read: {reason} {backups}");
        return null;
    }

    // The total length of the files in the directory and below it. Links are not followed. SQLite's shared-memory file is left
    // out: it is a rebuildable index that holds none of the world, and reading a world can leave one behind.
    private static long SizeOf(string directory)
    {
        EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        long size = 0;
        foreach (FileInfo file in new DirectoryInfo(directory).EnumerateFiles("*", options))
        {
            if (file.Name == SqliteWorld.DatabaseFile + "-shm")
            {
                continue;
            }

            try
            {
                size += file.Length;
            }
            catch (FileNotFoundException)
            {
                // An open world's working files come and go.
            }
        }

        return size;
    }

    private string FreeId(string name)
    {
        StringBuilder folder = new();
        foreach (char character in name)
        {
            folder.Append(char.IsAsciiLetterOrDigit(character) ? character : '-');
        }

        string stem = folder.ToString().Trim('-');
        if (stem.Length > MaxFolderNameLength)
        {
            stem = stem[..MaxFolderNameLength];
        }

        if (stem.Length == 0)
        {
            stem = FallbackFolderName;
        }
        else if (ReservedOnWindows.Contains(stem, StringComparer.OrdinalIgnoreCase))
        {
            stem = $"{FallbackFolderName}-{stem}";
        }

        string id = stem;
        for (int number = 2; Path.Exists(Path.Combine(_root, id)); number++)
        {
            id = string.Create(CultureInfo.InvariantCulture, $"{stem}-{number}");
        }

        return id;
    }
}
