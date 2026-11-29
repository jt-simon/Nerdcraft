// SPDX-License-Identifier: AGPL-3.0-or-later

using Microsoft.Data.Sqlite;

using Nerdcraft.Application.Ports;
using Nerdcraft.Domain.World;
using Nerdcraft.Persistence.Sqlite.Tests.Support;

namespace Nerdcraft.Persistence.Sqlite.Tests;

public sealed class SqliteWorldCatalogTests : IDisposable
{
    private static readonly WorldBounds Bounds = new(-50, 200);

    private readonly TempDirectory _directory = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly SqliteWorldCatalog _catalog;

    public SqliteWorldCatalogTests() => _catalog = new SqliteWorldCatalog(_directory.Path, Bounds, _clock);

    public void Dispose() => _directory.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_CreatedWorld_ReturnsItsNameSeedAndCreationTime()
    {
        string id = await _catalog.CreateAsync("My World!", 42, Token);

        WorldSummary world = Assert.Single(await _catalog.ListAsync(Token));

        Assert.Equal(new WorldSummary(id, "My World!", 42, _clock.GetUtcNow(), world.SizeBytes), world);
    }

    [Fact]
    public async Task List_WorldWithBackups_CountsThemInItsSize()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        long before = Assert.Single(await _catalog.ListAsync(Token)).SizeBytes;
        string backups = Path.Combine(_catalog.DirectoryOf(id), "backups");
        Directory.CreateDirectory(backups);
        await File.WriteAllBytesAsync(Path.Combine(backups, "world-backup.db"), new byte[100_000], Token);

        long after = Assert.Single(await _catalog.ListAsync(Token)).SizeBytes;

        Assert.True(before > 0);
        Assert.Equal(before + 100_000, after);
    }

    [Fact]
    public async Task Open_CreatedWorld_KeepsItsSeedAndBounds()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);

        await using SqliteWorld world = await OpenAsync(id);

        Assert.Equal(42, world.Seed);
        Assert.Equal(Bounds, world.Bounds);
    }

    [Fact]
    public async Task List_WorldWithoutAStoredName_IsNamedAfterItsDirectory()
    {
        // A world from before worlds had names: made by opening it.
        SqliteWorld world = await OpenAsync("default");
        await world.DisposeAsync();

        WorldSummary listed = Assert.Single(await _catalog.ListAsync(Token));

        Assert.Equal("default", listed.Name);
    }

    [Fact]
    public async Task List_AfterAnOlderWorldIsPlayed_PutsItFirst()
    {
        string older = await _catalog.CreateAsync("Older", 1, Token);
        _clock.Advance(TimeSpan.FromHours(1));
        string newer = await _catalog.CreateAsync("Newer", 2, Token);
        _clock.Advance(TimeSpan.FromHours(1));

        SqliteWorld world = await OpenAsync(older);
        await world.DisposeAsync();

        Assert.Equal([older, newer], (await _catalog.ListAsync(Token)).Select(listed => listed.Id));
    }

    [Fact]
    public async Task List_DirectoryThatIsNotAWorld_IsLeftOut()
    {
        string junk = Path.Combine(_directory.Path, "junk");
        Directory.CreateDirectory(junk);
        await File.WriteAllTextAsync(Path.Combine(junk, "world.db"), "not a database, but long enough to be read as one", Token);
        Directory.CreateDirectory(Path.Combine(_directory.Path, "empty"));

        Assert.Empty(await _catalog.ListAsync(Token));
    }

    [Fact]
    public async Task List_UnreadableWorld_ReportsItsDirectoryAndTheReason()
    {
        string broken = Path.Combine(_directory.Path, "broken");
        Directory.CreateDirectory(broken);
        await File.WriteAllTextAsync(Path.Combine(broken, "world.db"), "not a database, but long enough to be read as one", Token);
        await _catalog.CreateAsync("Home", 42, Token);
        List<string> reports = [];
        SqliteWorldCatalog catalog = new(_directory.Path, Bounds, _clock, reports.Add);

        Assert.Single(await catalog.ListAsync(Token));

        string report = Assert.Single(reports);
        Assert.Contains(broken, report);
        Assert.Contains("not a database", report);
    }

    [Theory]
    [InlineData("Home", "Home", "Home", "Home-2")]
    [InlineData("../..", "..\\..", "world", "world-2")]
    [InlineData("con", "My base", "world-con", "My-base")]
    public async Task Create_Names_GiveSafeAndDistinctIds(string first, string second, string firstId, string secondId)
    {
        Assert.Equal(firstId, await _catalog.CreateAsync(first, 1, Token));
        Assert.Equal(secondId, await _catalog.CreateAsync(second, 2, Token));
    }

    [Fact]
    public async Task Rename_ClosedWorld_ChangesOnlyTheName()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        WorldSummary before = Assert.Single(await _catalog.ListAsync(Token));

        await _catalog.RenameAsync(id, "Base", Token);

        WorldSummary after = Assert.Single(await _catalog.ListAsync(Token));
        Assert.Equal(before with { Name = "Base", SizeBytes = after.SizeBytes }, after); // Writing may change the file's size.
    }

    [Fact]
    public async Task Delete_ClosedWorld_RemovesItsDirectory()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        SqliteWorld world = await OpenAsync(id);
        await world.DisposeAsync();

        await _catalog.DeleteAsync(id, Token);

        Assert.False(Directory.Exists(_catalog.DirectoryOf(id)));
    }

    [Fact]
    public async Task RenameAndDelete_OpenWorld_ThrowAndLeaveItAlone()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        await using SqliteWorld world = await OpenAsync(id);

        await Assert.ThrowsAsync<IOException>(() => _catalog.RenameAsync(id, "Base", Token));
        await Assert.ThrowsAsync<IOException>(() => _catalog.DeleteAsync(id, Token));

        Assert.Equal("Home", Assert.Single(await _catalog.ListAsync(Token)).Name);
    }

    [Fact]
    public async Task Rename_WorldFromANewerVersion_ThrowsAndLeavesItAlone()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        using (SqliteConnection connection = new($"Data Source={Path.Combine(_catalog.DirectoryOf(id), "world.db")};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => _catalog.RenameAsync(id, "Base", Token));

        Assert.Equal("Home", Assert.Single(await _catalog.ListAsync(Token)).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../elsewhere")]
    [InlineData("/etc")]
    public async Task Delete_IdThatCouldLeaveTheCatalog_IsRefused(string id)
        => await Assert.ThrowsAsync<ArgumentException>(() => _catalog.DeleteAsync(id, Token));

    [Fact]
    public async Task OpenExisting_CreatedWorld_KeepsItsSeed()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);

        await using SqliteWorld world = await SqliteWorld.OpenExistingAsync(_catalog.DirectoryOf(id), _clock, Token);

        Assert.Equal(42, world.Seed);
    }

    [Fact]
    public async Task OpenExisting_DeletedWorld_ThrowsAndCreatesNothing()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        await _catalog.DeleteAsync(id, Token);

        await Assert.ThrowsAsync<IOException>(() => SqliteWorld.OpenExistingAsync(_catalog.DirectoryOf(id), _clock, Token));

        Assert.False(Directory.Exists(_catalog.DirectoryOf(id)));
    }

    [Fact]
    public async Task OpenExisting_DirectoryWithoutAWorld_ThrowsAndCreatesNothing()
    {
        string directory = _catalog.DirectoryOf("half-deleted");
        Directory.CreateDirectory(directory);

        await Assert.ThrowsAsync<IOException>(() => SqliteWorld.OpenExistingAsync(directory, _clock, Token));

        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
    }

    [Theory]
    [InlineData("seed", "abc")]
    [InlineData("min_y", "abc")]
    [InlineData("max_y", "99999999999")]
    [InlineData("max_y", "-1000")] // Below the bottom of the world.
    public async Task OpenExisting_UnusableStoredSetting_ThrowsInvalidData(string key, string value)
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        Run(id, $"UPDATE world_meta SET value = '{value}' WHERE key = '{key}'");

        await Assert.ThrowsAsync<InvalidDataException>(() => SqliteWorld.OpenExistingAsync(_catalog.DirectoryOf(id), _clock, Token));
    }

    [Fact]
    public async Task Delete_BackupThatCannotBeDeleted_KeepsTheWorldListedToRetry()
    {
        string id = await _catalog.CreateAsync("Home", 42, Token);
        string backups = Path.Combine(_catalog.DirectoryOf(id), "backups");
        Directory.CreateDirectory(backups);
        string backup = Path.Combine(backups, "world-backup.db");
        await File.WriteAllBytesAsync(backup, new byte[10], Token);

        using (Block(backups, backup))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => _catalog.DeleteAsync(id, Token));

            Assert.Equal(id, Assert.Single(await _catalog.ListAsync(Token)).Id);
        }

        await _catalog.DeleteAsync(id, Token);
        Assert.False(Directory.Exists(_catalog.DirectoryOf(id)));
    }

    [Fact]
    public async Task Create_FailingPartway_LeavesNothingBehind()
    {
        SqliteWorldCatalog failing = new(_directory.Path, Bounds, new BrokenClock());

        await Assert.ThrowsAsync<IOException>(() => failing.CreateAsync("Home", 42, Token));

        Assert.False(Path.Exists(failing.DirectoryOf("Home")));
        Assert.Equal("Home", await _catalog.CreateAsync("Home", 42, Token));
    }

    // Makes the file impossible to delete until disposed: by holding it open on Windows, elsewhere by making its folder read-only.
    private static IDisposable Block(string directory, string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        }

        UnixFileMode before = File.GetUnixFileMode(directory);
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new Restore(() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(directory, before);
            }
        });
    }

    private void Run(string id, string sql)
    {
        using SqliteConnection connection = new($"Data Source={Path.Combine(_catalog.DirectoryOf(id), "world.db")};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private Task<SqliteWorld> OpenAsync(string id)
        => SqliteWorld.OpenAsync(_catalog.DirectoryOf(id), 7, Bounds, _clock, Token);

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    // Fails when the catalog asks the time, which is after it has made the world's directory and database file.
    private sealed class BrokenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new IOException("The disk is full.");
    }
}
