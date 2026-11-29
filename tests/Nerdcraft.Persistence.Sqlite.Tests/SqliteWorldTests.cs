// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Microsoft.Data.Sqlite;

using Nerdcraft.Application.Player;
using Nerdcraft.Application.Ports;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.Items;
using Nerdcraft.Domain.World;
using Nerdcraft.Persistence.Sqlite.Tests.Support;

namespace Nerdcraft.Persistence.Sqlite.Tests;

public sealed class SqliteWorldTests : IDisposable
{
    private static readonly WorldBounds Bounds = new(-50, 200);

    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private string DatabasePath => Path.Combine(_directory.Path, "world.db");

    [Fact]
    public async Task Open_NewWorld_UsesWalAndIncrementalAutoVacuum()
    {
        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);

        Assert.Equal("wal", Scalar("PRAGMA journal_mode"));
        Assert.Equal("2", Scalar("PRAGMA auto_vacuum"));
    }

    [Fact]
    public async Task Open_ExistingWorld_ReturnsStoredSeedAndBounds()
    {
        SqliteWorld created = await OpenWorldAsync(_directory.Path, 42, new WorldBounds(-32, 100));
        await created.DisposeAsync();

        await using SqliteWorld reopened = await OpenWorldAsync(_directory.Path, 7, Bounds);

        Assert.Equal(42, reopened.Seed);
        Assert.Equal(new WorldBounds(-32, 100), reopened.Bounds);
    }

    [Fact]
    public async Task Open_WorldAlreadyOpen_ThrowsUntilTheFirstIsDisposed()
    {
        SqliteWorld first = await OpenWorldAsync(_directory.Path, 1, Bounds);

        await Assert.ThrowsAsync<IOException>(() => OpenWorldAsync(_directory.Path, 1, Bounds));

        await first.DisposeAsync();
        await using SqliteWorld second = await OpenWorldAsync(_directory.Path, 1, Bounds);
    }

    [Fact]
    public async Task Players_SavedThenWorldReopened_LoadReturnsTheLatestSave()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        world.Players.Save("local", SamplePlayer() with { SelectedSlot = 0 });
        world.Players.Save("local", SamplePlayer());
        await world.DisposeAsync();

        await using SqliteWorld reopened = await OpenWorldAsync(_directory.Path, 1, Bounds);

        Assert.Equal(SamplePlayer(), reopened.Players.Load("local"));
        Assert.Null(reopened.Players.Load("someone else"));
    }

    [Fact]
    public async Task Load_RightAfterSave_ReturnsTheLatestSave()
    {
        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);

        // No wait for the writer, so most of these loads are answered before the save is committed.
        for (int i = 0; i < 100; i++)
        {
            SavedPlayer player = SamplePlayer() with { YawDegrees = i };
            world.Players.Save("local", player);

            Assert.Equal(player, world.Players.Load("local"));
        }
    }

    [Theory]
    [InlineData("x'0100'")]
    [InlineData("'text'")] // A BLOB column accepts text too.
    public async Task Load_CorruptPlayerRow_ThrowsInvalidDataAndLeavesShutdownUnclean(string stored)
    {
        SqliteWorld created = await OpenWorldAsync(_directory.Path, 1, Bounds);
        created.Players.Save("local", SamplePlayer());
        await created.DisposeAsync();
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        Execute($"UPDATE players SET data = {stored}"); // While open: opening would already reject the row.

        InvalidDataException exception = Assert.Throws<InvalidDataException>(() => world.Players.Load("local"));
        await world.DisposeAsync();

        Assert.Contains("'local'", exception.Message);
        Assert.Equal("0", Scalar("SELECT value FROM world_meta WHERE key = 'clean_shutdown'"));
    }

    [Fact]
    public async Task Open_UnreadablePlayer_ThrowsNamingTheNewestBackupAndWritesNoBackup()
    {
        FakeClock clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds, clock);
        world.Players.Save("local", SamplePlayer());
        await world.DisposeAsync();
        clock.Advance(TimeSpan.FromHours(25));
        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();
        string backups = Path.Combine(_directory.Path, "backups");
        string good = Assert.Single(Directory.GetFiles(backups));
        Execute("UPDATE players SET data = x'0100'");
        clock.Advance(TimeSpan.FromHours(25));

        InvalidDataException exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => OpenWorldAsync(_directory.Path, 1, Bounds, clock));

        Assert.Contains("'local'", exception.Message);
        Assert.Contains(good, exception.Message);
        Assert.Equal(good, Assert.Single(Directory.GetFiles(backups)));
    }

    [Theory]
    [InlineData("dusk")]
    [InlineData("9223372036854775807")] // A number, but the clock would overflow as soon as it advanced.
    public async Task Open_UnusableTime_ThrowsNamingTheNewestBackupAndWritesNoBackup(string stored)
    {
        FakeClock clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();
        clock.Advance(TimeSpan.FromHours(25));
        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();
        string backups = Path.Combine(_directory.Path, "backups");
        string good = Assert.Single(Directory.GetFiles(backups));
        Execute($"INSERT INTO world_meta(key, value) VALUES('time_ticks', '{stored}')");
        clock.Advance(TimeSpan.FromHours(25));

        InvalidDataException exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => OpenWorldAsync(_directory.Path, 1, Bounds, clock));

        Assert.Contains($"'{stored}'", exception.Message);
        Assert.Contains(good, exception.Message);
        Assert.Equal(good, Assert.Single(Directory.GetFiles(backups)));
    }

    [Fact]
    public async Task Save_Player_CommitsEarlierEditsWithItAndHoldsLaterOnes()
    {
        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        IChunkStore chunks = world.Chunks(0);
        BlockId[] stone = Enumerable.Repeat(BlockTypes.Stone, Chunk.Volume).ToArray();
        chunks.Save(new ChunkPosition(1, 0, 0), stone);
        world.Players.Save("local", SamplePlayer());
        chunks.Save(new ChunkPosition(2, 0, 0), stone);

        await WaitUntilAsync(() => Scalar("SELECT count(*) FROM players") == "1");

        // Only the first edit: the second waits for a player save that never comes, yet reads still see it.
        Assert.Equal("1", Scalar("SELECT count(*) FROM chunks"));
        BlockId[] blocks = new BlockId[Chunk.Volume];
        bool[] found = new bool[1];
        chunks.ReadColumn(2, 0, 0, 0, blocks, found, TestContext.Current.CancellationToken);
        Assert.True(found[0]);
    }

    [Fact]
    public async Task Save_ChunkAndPlayerSavedAgain_CommitsEachPlayerWithItsEdits()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        BlockId[] blocks = Enumerable.Repeat(BlockTypes.Stone, Chunk.Volume).ToArray();
        world.Players.Load("local");

        // Another connection holds the write lock, so everything below is still queued when the writer gets to it.
        using (SqliteConnection blocker = new(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString()))
        {
            blocker.Open();
            using SqliteTransaction held = blocker.BeginTransaction(deferred: false);
            world.Chunks(0).Save(new ChunkPosition(1, 0, 0), blocks);
            world.Players.Save("local", SamplePlayer());
            world.Chunks(0).Save(new ChunkPosition(1, 0, 0), blocks); // Replaces the first edit, but has no player yet.
        }

        await WaitUntilAsync(() => Scalar("SELECT count(*) FROM players") == "1");

        Assert.Equal("1", Scalar("SELECT count(*) FROM chunks"));
        await world.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_HeldEdits_AreCommitted()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        world.Players.Save("local", SamplePlayer());
        world.Chunks(0).Save(new ChunkPosition(2, 0, 0), Enumerable.Repeat(BlockTypes.Stone, Chunk.Volume).ToArray());

        await world.DisposeAsync();

        Assert.Equal("1", Scalar("SELECT count(*) FROM chunks"));
    }

    [Fact]
    public async Task Clock_SavedThenWorldReopened_LoadReturnsTheLatestSave()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        Assert.Null(world.Clock.Load());
        world.Clock.Save(new WorldTime(100));
        world.Clock.Save(new WorldTime(30000));
        Assert.Equal(new WorldTime(30000), world.Clock.Load()); // Whether or not it has been written yet.
        await world.DisposeAsync();

        await using SqliteWorld reopened = await OpenWorldAsync(_directory.Path, 1, Bounds);

        Assert.Equal(new WorldTime(30000), reopened.Clock.Load());
    }

    // A clock write is not a chunk write, even though chunk edits share the queue.
    [Fact]
    public async Task Clock_SavedBetweenEditsAndPlayer_IsCommittedWithThem()
    {
        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        world.Players.Load("local");
        world.Chunks(0).Save(new ChunkPosition(1, 0, 0), Enumerable.Repeat(BlockTypes.Stone, Chunk.Volume).ToArray());
        world.Clock.Save(new WorldTime(100));
        world.Players.Save("local", SamplePlayer());

        await WaitUntilAsync(() => Scalar("SELECT count(*) FROM players") == "1");

        Assert.Equal("1", Scalar("SELECT count(*) FROM chunks"));
        Assert.Equal("100", Scalar("SELECT value FROM world_meta WHERE key = 'time_ticks'"));
    }

    [Fact]
    public async Task Clock_UnreadableValue_ThrowsInvalidData()
    {
        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        Execute("INSERT INTO world_meta(key, value) VALUES('time_ticks', 'dusk')");

        Assert.Throws<InvalidDataException>(() => world.Clock.Load());
    }

    [Fact]
    public async Task Save_PlayerThatCouldNotBeReadBack_Throws()
    {
        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);

        Assert.Throws<ArgumentException>(() => world.Players.Save("local", SamplePlayer() with { Position = new Vector3(float.NaN, 0f, 0f) }));
    }

    [Fact]
    public async Task Open_Version1World_AddsPlayersAndKeepsChunks()
    {
        SqliteWorld created = await OpenWorldAsync(_directory.Path, 1, Bounds);
        created.Chunks(0).Save(new ChunkPosition(2, 0, 0), Enumerable.Repeat(BlockTypes.Stone, Chunk.Volume).ToArray());
        await created.DisposeAsync();
        Execute("DROP TABLE players");
        Execute("PRAGMA user_version = 1");

        SqliteWorld upgraded = await OpenWorldAsync(_directory.Path, 1, Bounds);
        upgraded.Players.Save("local", SamplePlayer());
        BlockId[] blocks = new BlockId[Chunk.Volume];
        bool[] found = new bool[1];
        upgraded.Chunks(0).ReadColumn(2, 0, 0, 0, blocks, found, TestContext.Current.CancellationToken);
        await upgraded.DisposeAsync();

        Assert.True(found[0]);
        Assert.Equal(BlockTypes.Stone, blocks[0]);
        Assert.Equal("2", Scalar("PRAGMA user_version"));
        Assert.Equal("1", Scalar("SELECT count(*) FROM players"));
    }

    [Fact]
    public async Task Open_NewerSchemaVersion_Throws()
    {
        await (await OpenWorldAsync(_directory.Path, 1, Bounds)).DisposeAsync();
        Execute("PRAGMA user_version = 99");

        await Assert.ThrowsAsync<InvalidDataException>(() => OpenWorldAsync(_directory.Path, 1, Bounds));
    }

    [Fact]
    public async Task Open_DatabaseThatIsNotAWorld_Throws()
    {
        Directory.CreateDirectory(_directory.Path);
        Execute("CREATE TABLE other (id INTEGER)");

        await Assert.ThrowsAsync<InvalidDataException>(() => OpenWorldAsync(_directory.Path, 1, Bounds));
    }

    [Fact]
    public async Task Open_FileThatIsNotADatabase_ThrowsInvalidData()
    {
        Directory.CreateDirectory(_directory.Path);
        await File.WriteAllTextAsync(DatabasePath, new string('x', 4096), TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidDataException>(() => OpenWorldAsync(_directory.Path, 1, Bounds));
    }

    [Fact]
    public async Task DisposeAsync_EmptiesWalAndMarksShutdownClean()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        world.Chunks(0).Save(new ChunkPosition(0, 0, 0), new BlockId[Chunk.Volume]);

        await world.DisposeAsync();

        FileInfo wal = new(DatabasePath + "-wal");
        Assert.True(!wal.Exists || wal.Length == 0);
        Assert.Equal("1", Scalar("SELECT value FROM world_meta WHERE key = 'clean_shutdown'"));
    }

    [Fact]
    public async Task Open_AfterUncleanShutdown_OpensAnIntactWorld()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        world.Chunks(0).Save(new ChunkPosition(2, 0, 0), Enumerable.Repeat(BlockTypes.Stone, Chunk.Volume).ToArray());
        await world.DisposeAsync();
        Execute("UPDATE world_meta SET value = '0' WHERE key = 'clean_shutdown'");

        await using SqliteWorld reopened = await OpenWorldAsync(_directory.Path, 1, Bounds);

        BlockId[] blocks = new BlockId[Chunk.Volume];
        bool[] found = new bool[1];
        reopened.Chunks(0).ReadColumn(2, 0, 0, 0, blocks, found, TestContext.Current.CancellationToken);
        Assert.True(found[0]);
    }

    [Fact]
    public async Task Open_AfterUncleanShutdownWithDamage_Throws()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        Random random = new(3);
        for (int x = 0; x < 300; x++)
        {
            BlockId[] blocks = new BlockId[Chunk.Volume];
            for (int i = 0; i < blocks.Length; i++)
            {
                blocks[i] = new BlockId((ushort)random.Next(2000));
            }

            world.Chunks(0).Save(new ChunkPosition(x, 0, 0), blocks);
        }

        await world.DisposeAsync();
        Execute("UPDATE world_meta SET value = '0' WHERE key = 'clean_shutdown'");
        using (FileStream file = new(DatabasePath, FileMode.Open, FileAccess.Write))
        {
            file.Seek(5 * 4096, SeekOrigin.Begin); // Past the root pages of the three tables, into chunk data.
            file.Write(Enumerable.Repeat((byte)0xFF, 4096).ToArray());
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => OpenWorldAsync(_directory.Path, 1, Bounds));
    }

    [Fact]
    public async Task ReadColumn_DamagedPage_ThrowsInvalidDataNamingTheColumn()
    {
        await using SqliteWorld world = await OpenDamagedWorldAsync();

        (int column, InvalidDataException exception) = FirstReadFailure(world);

        Assert.Contains($"({column}, 0)", exception.Message);
    }

    [Fact]
    public async Task DisposeAsync_AfterAFailedRead_LeavesShutdownUnclean()
    {
        SqliteWorld world = await OpenDamagedWorldAsync();
        FirstReadFailure(world);

        await world.DisposeAsync();

        // The next open then runs the integrity check instead of trusting the file.
        Assert.Equal("0", Scalar("SELECT value FROM world_meta WHERE key = 'clean_shutdown'"));
    }

    [Fact]
    public async Task Open_BackupDue_WritesBackupAndKeepsNewestThree()
    {
        FakeClock clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds, clock);
        world.Chunks(0).Save(new ChunkPosition(0, 0, 0), new BlockId[Chunk.Volume]);
        await world.DisposeAsync();

        for (int day = 0; day < 4; day++)
        {
            clock.Advance(TimeSpan.FromHours(25));
            await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();
        }

        string[] backups = Directory.GetFiles(Path.Combine(_directory.Path, "backups"), "*.db").Order().Select(Path.GetFileName).ToArray()!;
        Assert.Equal(["world-20260103T140000Z.db", "world-20260104T150000Z.db", "world-20260105T160000Z.db"], backups);
        Assert.Equal("1", Scalar("SELECT count(*) FROM chunks", Path.Combine(_directory.Path, "backups", backups[^1])));
    }

    [Fact]
    public async Task Open_BackupNotDue_WritesNoBackup()
    {
        FakeClock clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();
        clock.Advance(TimeSpan.FromHours(1));

        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();

        Assert.False(Directory.Exists(Path.Combine(_directory.Path, "backups")));
    }

    [Fact]
    public async Task OpenAsync_CancelledToken_ThrowsAndLeavesTheWorldClosed()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SqliteWorld.OpenAsync(_directory.Path, 1, Bounds, cancellationToken: cancelled.Token));

        await using SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
    }

    [Fact]
    public async Task Open_BackupDue_DeletesLeftoverTemporaryBackups()
    {
        FakeClock clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();
        string backups = Path.Combine(_directory.Path, "backups");
        Directory.CreateDirectory(backups);
        string leftover = Path.Combine(backups, "world-20251231T000000Z.db.tmp");
        await File.WriteAllTextAsync(leftover, "half a backup", TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromHours(25));

        await (await OpenWorldAsync(_directory.Path, 1, Bounds, clock)).DisposeAsync();

        Assert.False(File.Exists(leftover));
        Assert.Single(Directory.GetFiles(backups, "*.db"));
    }

    [Fact]
    public async Task BackupAsync_CancelledToken_WritesNoBackup()
    {
        await (await OpenWorldAsync(_directory.Path, 1, Bounds)).DisposeAsync();
        SqliteMaintenance maintenance = new(TimeProvider.System);
        string backups = Path.Combine(_directory.Path, "backups");
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => maintenance.BackupAsync(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString(), backups, cancelled.Token));

        Assert.False(Directory.Exists(backups));
    }

    // A world that was closed cleanly, so it opens without the integrity check, with one page of its chunk data overwritten.
    private async Task<SqliteWorld> OpenDamagedWorldAsync()
    {
        SqliteWorld world = await OpenWorldAsync(_directory.Path, 1, Bounds);
        Random random = new(3);
        for (int x = 0; x < 300; x++)
        {
            BlockId[] blocks = new BlockId[Chunk.Volume];
            for (int i = 0; i < blocks.Length; i++)
            {
                blocks[i] = new BlockId((ushort)random.Next(2000));
            }

            world.Chunks(0).Save(new ChunkPosition(x, 0, 0), blocks);
        }

        await world.DisposeAsync();
        using (FileStream file = new(DatabasePath, FileMode.Open, FileAccess.Write))
        {
            file.Seek(5 * 4096, SeekOrigin.Begin); // Past the root pages of the three tables, into chunk data.
            file.Write(Enumerable.Repeat((byte)0xFF, 4096).ToArray());
        }

        return await OpenWorldAsync(_directory.Path, 1, Bounds);
    }

    private static (int Column, InvalidDataException Exception) FirstReadFailure(SqliteWorld world)
    {
        BlockId[] blocks = new BlockId[Chunk.Volume];
        bool[] found = new bool[1];
        for (int x = 0; x < 300; x++)
        {
            try
            {
                world.Chunks(0).ReadColumn(x, 0, 0, 0, blocks, found, TestContext.Current.CancellationToken);
            }
            catch (InvalidDataException exception)
            {
                return (x, exception);
            }
        }

        throw new InvalidOperationException("No read failed, so the damage was not on any chunk's path.");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    // Every member differs from its default, so a field the blob drops or swaps is noticed.
    private static SavedPlayer SamplePlayer()
    {
        ItemStack[] slots = new ItemStack[Inventory.SlotCount];
        slots[0] = new ItemStack(BlockTypes.Stone, Inventory.MaxStack);
        slots[8] = new ItemStack(new BlockId(300), 1);
        return new SavedPlayer(2, new Vector3(-1234.5f, 70.25f, 99.75f), 725f, -42.5f, Flying: true, Noclip: true, SelectedSlot: 8, slots);
    }

    private Task<SqliteWorld> OpenWorldAsync(string directory, int seed, WorldBounds bounds, TimeProvider? clock = null)
        => SqliteWorld.OpenAsync(directory, seed, bounds, clock, TestContext.Current.CancellationToken);

    private string Scalar(string sql, string? path = null)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path ?? DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private void Execute(string sql)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
