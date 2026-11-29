// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Buffers;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;

using Microsoft.Data.Sqlite;

using Nerdcraft.Application.Player;
using Nerdcraft.Application.Ports;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Persistence.Sqlite;

/// <summary>
/// The chunk and player tables of a world, and its clock. Saves are copied and queued, and one writer task commits them in batches on the writer
/// connection. Until a <see cref="IChunkStore.Save"/> is committed it also sits in an in-memory overlay that reads check first,
/// so a read always sees the latest save. Reads use their own pooled read-only connections, which WAL mode lets run beside the writer.
/// Generated terrain is not kept in the overlay and its queue is bounded, so memory stays bounded when generation outruns the disk.
/// Player and clock saves share the queue and the writer. Once the player store has been used, the writer holds each chunk edit and
/// clock save until a player save follows it and commits them in one transaction (or commits what is held on dispose), so after a
/// crash the saved players, edits and time agree. Generated terrain is never held.
/// </summary>
internal sealed class SqliteChunkStore : IAsyncDisposable
{
    /// <summary>How many generated chunks may wait for the writer by default (about 8 MB).</summary>
    internal const int DefaultMaxPendingGenerated = 1024;

    private const int MaxBatch = 512;

    // Far beyond any time that can be played to, and far enough below the type's limit that the clock never overflows.
    private const long MaxLoadableTicks = long.MaxValue / 2;

    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);

    private readonly SqliteConnection _writer;
    private readonly string _readConnectionString;
    private readonly SqliteMaintenance _maintenance;
    private readonly TimeProvider _time;
    private readonly ChunkCodec _codec = new();
    private readonly Channel<WriteItem> _queue = Channel.CreateUnbounded<WriteItem>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _gate = new();
    private readonly Dictionary<long, Pending> _pending = [];
    private readonly Dictionary<string, PendingPlayer> _pendingPlayers = new(StringComparer.Ordinal);
    private PendingTime? _pendingTime; // Guarded by _gate.
    private readonly SemaphoreSlim _generatedSlots;
    private readonly int _maxPendingGenerated;
    private readonly Task _writerTask;
    private long _sequence;
    private int _queued;
    private int _pendingGenerated;
    private int _peakPendingGenerated;
    private int _readFailed;
    private int _playersInUse;
    private ExceptionDispatchInfo? _fault;
    private Task? _disposal;

    /// <summary>Starts the writer task, which is the only user of <paramref name="writer"/> until <see cref="DisposeAsync"/> completes.</summary>
    public SqliteChunkStore(
        SqliteConnection writer, string readConnectionString, SqliteMaintenance maintenance, TimeProvider time, int maxPendingGenerated = DefaultMaxPendingGenerated)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPendingGenerated, 1);
        _writer = writer;
        _readConnectionString = readConnectionString;
        _maintenance = maintenance;
        _time = time;
        _maxPendingGenerated = maxPendingGenerated;
        _generatedSlots = new SemaphoreSlim(maxPendingGenerated);
        _writerTask = Task.Run(RunWriterAsync);
    }

    /// <summary>True once any column, player or clock read failed because the stored data could not be read, so the file should be checked at the next open.</summary>
    internal bool ReadFailed => Volatile.Read(ref _readFailed) != 0;

    /// <summary>The most generated chunks that were ever waiting for the writer at once.</summary>
    internal int PeakPendingGenerated => Volatile.Read(ref _peakPendingGenerated);

    /// <summary>A store for one dimension; all dimensions share this store's writer.</summary>
    public IChunkStore ForDimension(byte dimension) => new DimensionStore(this, dimension);

    /// <summary>The player store of this world, which shares this store's writer.</summary>
    public IPlayerStore Players => new PlayerStore(this);

    /// <summary>The clock store of this world, which shares this store's writer.</summary>
    public IWorldClockStore Clock => new ClockStore(this);

    /// <summary>Stops accepting saves, commits everything queued, and stops the writer. Rethrows the exception that stopped the writer, if any.</summary>
    public ValueTask DisposeAsync() => new(_disposal ??= DisposeCoreAsync());

    private async Task DisposeCoreAsync()
    {
        _queue.Writer.TryComplete();
        await _writerTask;
        _codec.Dispose();
        ThrowIfFaulted();
    }

    private void ReadColumn(
        byte dimension, int chunkX, int chunkZ, int minChunkY, int maxChunkY, Span<BlockId> blocks, Span<bool> found, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFaulted();
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChunkY, minChunkY);
        long first = ChunkKey.Pack(dimension, chunkX, minChunkY, chunkZ);
        long last = ChunkKey.Pack(dimension, chunkX, maxChunkY, chunkZ);
        int rows = maxChunkY - minChunkY + 1;
        if (blocks.Length != rows * Chunk.Volume || found.Length != rows)
        {
            throw new ArgumentException("The destination does not match the number of rows.");
        }

        long started = PersistenceMetrics.Start(PersistenceMetrics.ReadTime);
        BlockId[]?[] saved = ArrayPool<BlockId[]?>.Shared.Rent(rows);
        try
        {
            // Saves not yet committed come first: they are newer than anything in the table. They are never modified once
            // published, so only the lookup is under the lock and the copying is not.
            int remaining = rows;
            lock (_gate)
            {
                for (int row = 0; row < rows; row++)
                {
                    saved[row] = _pending.TryGetValue(first + row, out Pending pending) ? pending.Blocks : null;
                }
            }

            for (int row = 0; row < rows; row++)
            {
                if (saved[row] is { } overlay)
                {
                    overlay.CopyTo(blocks.Slice(row * Chunk.Volume, Chunk.Volume));
                    found[row] = true;
                    remaining--;
                }
                else
                {
                    found[row] = false;
                }
            }

            if (remaining > 0)
            {
                try
                {
                    ReadStored(chunkX, chunkZ, minChunkY, first, last, blocks, found, cancellationToken);
                }
                catch (Exception exception) when (exception is InvalidDataException or IOException)
                {
                    Volatile.Write(ref _readFailed, 1);
                    throw;
                }
            }
        }
        finally
        {
            ArrayPool<BlockId[]?>.Shared.Return(saved, clearArray: true);
            PersistenceMetrics.RecordElapsed(PersistenceMetrics.ReadTime, started);
        }
    }

    // Corruption is reported as InvalidDataException and any other database failure as IOException, each naming the column.
    private void ReadStored(int chunkX, int chunkZ, int minChunkY, long first, long last, Span<BlockId> blocks, Span<bool> found, CancellationToken cancellationToken)
    {
        try
        {
            using SqliteConnection connection = new(_readConnectionString);
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT key, data FROM chunks WHERE key BETWEEN $first AND $last";
            command.Parameters.AddWithValue("$first", first);
            command.Parameters.AddWithValue("$last", last);
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                int row = (int)(reader.GetInt64(0) - first);
                if (!found[row])
                {
                    try
                    {
                        _codec.Decode(reader.GetFieldValue<byte[]>(1), blocks.Slice(row * Chunk.Volume, Chunk.Volume));
                    }
                    catch (InvalidDataException exception)
                    {
                        // Never regenerated in its place: that would silently discard what the player built there.
                        throw new InvalidDataException($"The saved chunk ({chunkX}, {minChunkY + row}, {chunkZ}) is unreadable: {exception.Message}", exception);
                    }

                    found[row] = true;
                }
            }
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is 11 or 26)
        {
            throw new InvalidDataException($"The saved column ({chunkX}, {chunkZ}) is damaged: {exception.Message}", exception);
        }
        catch (SqliteException exception)
        {
            throw new IOException($"The saved column ({chunkX}, {chunkZ}) could not be read: {exception.Message}", exception);
        }
    }

    private void Save(byte dimension, ChunkPosition position, ReadOnlySpan<BlockId> blocks)
    {
        ThrowIfFaulted();
        if (blocks.Length != Chunk.Volume)
        {
            throw new ArgumentException($"A chunk requires exactly {Chunk.Volume} blocks.", nameof(blocks));
        }

        long key = ChunkKey.Pack(dimension, position.X, position.Y, position.Z);

        // A fresh array that nothing modifies afterwards: the overlay's readers and the writer share it without copying.
        BlockId[] copy = blocks.ToArray();
        bool queued;
        lock (_gate)
        {
            long sequence = ++_sequence;
            queued = TryEnqueue(new WriteItem(key, copy, sequence, OnlyIfAbsent: false));
            if (queued)
            {
                _pending[key] = new Pending(copy, sequence);
            }
        }

        if (!queued)
        {
            ThrowIfFaulted();
            throw new ObjectDisposedException(nameof(SqliteChunkStore));
        }
    }

    private async ValueTask SaveGeneratedAsync(byte dimension, ChunkPosition position, ReadOnlyMemory<BlockId> blocks, CancellationToken cancellationToken)
    {
        ThrowIfFaulted();
        if (blocks.Length != Chunk.Volume)
        {
            throw new ArgumentException($"A chunk requires exactly {Chunk.Volume} blocks.", nameof(blocks));
        }

        long key = ChunkKey.Pack(dimension, position.X, position.Y, position.Z);

        // Waits here, off the main thread, while the writer is too far behind.
        await _generatedSlots.WaitAsync(cancellationToken);
        BlockId[]? copy = null;
        bool queued = false;
        try
        {
            ThrowIfFaulted(); // A writer failure releases the waiters so they can see it.
            copy = ArrayPool<BlockId>.Shared.Rent(Chunk.Volume);
            blocks.Span.CopyTo(copy);
            lock (_gate)
            {
                if (_pending.ContainsKey(key))
                {
                    return; // An edit is waiting to be written and wins.
                }

                int pending = Interlocked.Increment(ref _pendingGenerated);
                queued = TryEnqueue(new WriteItem(key, copy, 0, OnlyIfAbsent: true));
                if (queued)
                {
                    RecordPeak(pending);
                }
                else
                {
                    Interlocked.Decrement(ref _pendingGenerated);
                }
            }

            if (!queued)
            {
                throw new ObjectDisposedException(nameof(SqliteChunkStore));
            }
        }
        finally
        {
            if (!queued)
            {
                _generatedSlots.Release();
                if (copy is not null)
                {
                    ArrayPool<BlockId>.Shared.Return(copy);
                }
            }
        }
    }

    private void SavePlayer(string playerId, SavedPlayer player)
    {
        ThrowIfFaulted();
        ArgumentNullException.ThrowIfNull(playerId);
        byte[] data = PlayerCodec.Encode(player); // Encoding here is the copy; a player is only a few dozen bytes.
        Volatile.Write(ref _playersInUse, 1);
        bool queued;
        lock (_gate)
        {
            long sequence = ++_sequence;
            queued = TryEnqueue(new WriteItem(0, [], sequence, OnlyIfAbsent: false, new PlayerWrite(playerId, data)));
            if (queued)
            {
                _pendingPlayers[playerId] = new PendingPlayer(data, sequence);
            }
        }

        if (!queued)
        {
            ThrowIfFaulted();
            throw new ObjectDisposedException(nameof(SqliteChunkStore));
        }
    }

    private SavedPlayer? LoadPlayer(string playerId)
    {
        ThrowIfFaulted();
        ArgumentNullException.ThrowIfNull(playerId);

        // Already on load: a game loads its player before it edits anything, so no edit is committed ahead of the first save.
        Volatile.Write(ref _playersInUse, 1);
        byte[]? data;
        lock (_gate)
        {
            data = _pendingPlayers.TryGetValue(playerId, out PendingPlayer pending) ? pending.Data : null;
        }

        try
        {
            data ??= ReadStoredPlayer(playerId);
            return data is null ? null : PlayerCodec.Decode(data);
        }
        catch (InvalidDataException exception)
        {
            // Never replaced by a new player: that would silently discard the player's inventory.
            Volatile.Write(ref _readFailed, 1);
            throw new InvalidDataException($"The saved player '{playerId}' is unreadable: {exception.Message}", exception);
        }
        catch (SqliteException exception)
        {
            Volatile.Write(ref _readFailed, 1);
            string message = $"The saved player '{playerId}' could not be read: {exception.Message}";
            throw exception.SqliteErrorCode is 11 or 26 ? new InvalidDataException(message, exception) : new IOException(message, exception);
        }
    }

    private byte[]? ReadStoredPlayer(string playerId)
    {
        using SqliteConnection connection = new(_readConnectionString);
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM players WHERE id = $id";
        command.Parameters.AddWithValue("$id", playerId);
        return PlayerCodec.Blob(command.ExecuteScalar());
    }

    private void SaveTime(WorldTime time)
    {
        ThrowIfFaulted();
        ArgumentOutOfRangeException.ThrowIfNegative(time.Ticks, nameof(time));
        bool queued;
        lock (_gate)
        {
            long sequence = ++_sequence;
            queued = TryEnqueue(new WriteItem(0, [], sequence, OnlyIfAbsent: false, Time: time));
            if (queued)
            {
                _pendingTime = new PendingTime(time, sequence);
            }
        }

        if (!queued)
        {
            ThrowIfFaulted();
            throw new ObjectDisposedException(nameof(SqliteChunkStore));
        }
    }

    private WorldTime? LoadTime()
    {
        ThrowIfFaulted();
        lock (_gate)
        {
            if (_pendingTime is { } pending)
            {
                return pending.Time;
            }
        }

        try
        {
            using SqliteConnection connection = new(_readConnectionString);
            connection.Open();
            return ReadStoredTime(connection);
        }
        catch (InvalidDataException)
        {
            Volatile.Write(ref _readFailed, 1);
            throw;
        }
        catch (SqliteException exception)
        {
            Volatile.Write(ref _readFailed, 1);
            string message = $"The saved world time could not be read: {exception.Message}";
            throw exception.SqliteErrorCode is 11 or 26 ? new InvalidDataException(message, exception) : new IOException(message, exception);
        }
    }

    // The time in the table, or null when none was ever saved. Opening a world checks it with this too.
    internal static WorldTime? ReadStoredTime(SqliteConnection connection)
    {
        string? stored = WorldMeta.Get(connection, WorldMeta.TimeTicks);
        if (stored is null)
        {
            return null;
        }

        return long.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) && ticks <= MaxLoadableTicks
            ? new WorldTime(ticks)
            : throw new InvalidDataException($"The saved world time '{stored}' is not a usable tick count.");
    }

    private bool TryEnqueue(WriteItem item)
    {
        Interlocked.Increment(ref _queued);
        if (_queue.Writer.TryWrite(item))
        {
            return true;
        }

        Interlocked.Decrement(ref _queued);
        return false;
    }

    private void RecordPeak(int value)
    {
        int peak;
        while ((peak = Volatile.Read(ref _peakPendingGenerated)) < value
            && Interlocked.CompareExchange(ref _peakPendingGenerated, value, peak) != peak)
        {
        }
    }

    private async Task RunWriterAsync()
    {
        ChannelReader<WriteItem> reader = _queue.Reader;
        List<WriteItem> batch = new(MaxBatch);
        List<WriteItem> heldEdits = []; // Waiting for the player save they are committed with.
        try
        {
            while (true)
            {
                bool available;
                using (CancellationTokenSource idle = new(IdleDelay, _time))
                {
                    try
                    {
                        available = await reader.WaitToReadAsync(idle.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        _maintenance.RunIdle(_writer);
                        available = await reader.WaitToReadAsync();
                    }
                }

                if (!available)
                {
                    if (heldEdits.Count > 0)
                    {
                        WriteBatch(heldEdits); // Disposing: no further player save is coming.
                    }

                    return;
                }

                PersistenceMetrics.QueueDepth.Record(Volatile.Read(ref _queued));
                while (batch.Count < MaxBatch && reader.TryRead(out WriteItem item))
                {
                    Sort(item, batch, heldEdits);
                }

                if (batch.Count > 0)
                {
                    WriteBatch(batch);
                    batch.Clear();
                }
            }
        }
        catch (Exception exception)
        {
            // Surfaced on the next save, read or dispose rather than lost with the task.
            Interlocked.CompareExchange(ref _fault, ExceptionDispatchInfo.Capture(exception), null);
            _queue.Writer.TryComplete();
            while (reader.TryRead(out WriteItem item))
            {
                if (item.OnlyIfAbsent)
                {
                    ArrayPool<BlockId>.Shared.Return(item.Blocks);
                }
            }

            // Wake workers waiting for room; they find the fault and stop.
            _generatedSlots.Release(_maxPendingGenerated);
        }
    }

    // Puts an item into the next batch, or holds it back. A player takes the held edits with it, even past MaxBatch, because they
    // must be committed together. Generated terrain always goes straight in, so workers waiting for room never wait for a player.
    private void Sort(WriteItem item, List<WriteItem> batch, List<WriteItem> heldEdits)
    {
        if (item.Player is not null)
        {
            batch.AddRange(heldEdits);
            heldEdits.Clear();
        }
        else if (!item.OnlyIfAbsent && Volatile.Read(ref _playersInUse) != 0)
        {
            heldEdits.Add(item);
            return;
        }

        batch.Add(item);
    }

    private void WriteBatch(List<WriteItem> batch)
    {
        long started = PersistenceMetrics.Start(PersistenceMetrics.CommitTime);
        using (SqliteTransaction transaction = _writer.BeginTransaction())
        {
            using SqliteCommand upsert = CreateInsert(transaction, "ON CONFLICT(key) DO UPDATE SET data = excluded.data");
            using SqliteCommand insertNew = CreateInsert(transaction, "ON CONFLICT(key) DO NOTHING");
            // Every item is written, even one with a newer save queued: leaving it out could commit a player without its edits.
            foreach (WriteItem item in batch)
            {
                if (item.Player is { } player)
                {
                    WritePlayer(transaction, player);
                    continue;
                }

                if (item.Time is { } time)
                {
                    WorldMeta.Set(_writer, WorldMeta.TimeTicks, time.Ticks.ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                SqliteCommand command = item.OnlyIfAbsent ? insertNew : upsert;
                command.Parameters["$key"].Value = item.Key;
                command.Parameters["$data"].Value = _codec.Encode(item.Blocks.AsSpan(0, Chunk.Volume));
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        // Committed: reads can find these in the table now. A save that was replaced meanwhile keeps its newer overlay entry.
        int generated = 0;
        lock (_gate)
        {
            foreach (WriteItem item in batch)
            {
                if (item.Player is { } written)
                {
                    if (_pendingPlayers.TryGetValue(written.Id, out PendingPlayer latest) && latest.Sequence == item.Sequence)
                    {
                        _pendingPlayers.Remove(written.Id);
                    }
                }
                else if (item.Time is not null)
                {
                    if (_pendingTime is { } latestTime && latestTime.Sequence == item.Sequence)
                    {
                        _pendingTime = null;
                    }
                }
                else if (item.Sequence != 0 && _pending.TryGetValue(item.Key, out Pending pending) && pending.Sequence == item.Sequence)
                {
                    _pending.Remove(item.Key);
                }
            }
        }

        foreach (WriteItem item in batch)
        {
            if (item.OnlyIfAbsent)
            {
                ArrayPool<BlockId>.Shared.Return(item.Blocks);
                generated++;
            }
        }

        Interlocked.Add(ref _queued, -batch.Count);
        if (generated > 0)
        {
            Interlocked.Add(ref _pendingGenerated, -generated);
            _generatedSlots.Release(generated);
        }

        PersistenceMetrics.BatchSize.Record(batch.Count);
        PersistenceMetrics.RecordElapsed(PersistenceMetrics.CommitTime, started);
    }

    private void WritePlayer(SqliteTransaction transaction, PlayerWrite player)
    {
        using SqliteCommand command = _writer.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO players(id, data) VALUES($id, $data) ON CONFLICT(id) DO UPDATE SET data = excluded.data";
        command.Parameters.AddWithValue("$id", player.Id);
        command.Parameters.AddWithValue("$data", player.Data);
        command.ExecuteNonQuery();
    }

    private SqliteCommand CreateInsert(SqliteTransaction transaction, string conflictClause)
    {
        SqliteCommand command = _writer.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO chunks(key, data) VALUES($key, $data) " + conflictClause;
        command.Parameters.Add("$key", SqliteType.Integer);
        command.Parameters.Add("$data", SqliteType.Blob);
        return command;
    }

    private void ThrowIfFaulted() => Volatile.Read(ref _fault)?.Throw();

    // Sequence 0 marks generated terrain, which is not kept in the overlay. A generated item's array is pooled and owned by the
    // queue until it is written; an edit's array is a plain one shared with the overlay and never returned. A player item has a
    // Player, and a clock item a Time, instead of a chunk key and blocks.
    private readonly record struct WriteItem(
        long Key, BlockId[] Blocks, long Sequence, bool OnlyIfAbsent, PlayerWrite? Player = null, WorldTime? Time = null);

    private sealed record PlayerWrite(string Id, byte[] Data);

    private readonly record struct Pending(BlockId[] Blocks, long Sequence);

    private readonly record struct PendingPlayer(byte[] Data, long Sequence);

    private readonly record struct PendingTime(WorldTime Time, long Sequence);

    private sealed class PlayerStore(SqliteChunkStore core) : IPlayerStore
    {
        public SavedPlayer? Load(string playerId) => core.LoadPlayer(playerId);

        public void Save(string playerId, SavedPlayer player) => core.SavePlayer(playerId, player);
    }

    private sealed class ClockStore(SqliteChunkStore core) : IWorldClockStore
    {
        public WorldTime? Load() => core.LoadTime();

        public void Save(WorldTime time) => core.SaveTime(time);
    }

    private sealed class DimensionStore(SqliteChunkStore core, byte dimension) : IChunkStore
    {
        public void ReadColumn(int chunkX, int chunkZ, int minChunkY, int maxChunkY, Span<BlockId> blocks, Span<bool> found, CancellationToken cancellationToken)
            => core.ReadColumn(dimension, chunkX, chunkZ, minChunkY, maxChunkY, blocks, found, cancellationToken);

        public void Save(ChunkPosition position, ReadOnlySpan<BlockId> blocks) => core.Save(dimension, position, blocks);

        public ValueTask SaveGeneratedAsync(ChunkPosition position, ReadOnlyMemory<BlockId> blocks, CancellationToken cancellationToken)
            => core.SaveGeneratedAsync(dimension, position, blocks, cancellationToken);
    }
}
