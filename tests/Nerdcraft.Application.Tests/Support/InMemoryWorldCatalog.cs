// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Ports;

namespace Nerdcraft.Application.Tests.Support;

/// <summary>An in-memory <see cref="IWorldCatalog"/> whose calls finish at once, and that can be told to fail changes.</summary>
public sealed class InMemoryWorldCatalog : IWorldCatalog
{
    private readonly List<WorldSummary> _worlds = [];
    private int _created;

    /// <summary>Returned as the failure of every later create, rename and delete until set back to null.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Returned as the failure of every later listing until set back to null.</summary>
    public Exception? ListFailure { get; set; }

    /// <summary>The worlds, in the order they were added.</summary>
    public IReadOnlyList<WorldSummary> Worlds => _worlds;

    /// <summary>Adds a world named <paramref name="name"/> whose id is the name.</summary>
    public void Add(string name, int seed = 1) => _worlds.Add(new WorldSummary(name, name, seed, DateTimeOffset.UnixEpoch, 0));

    public Task<IReadOnlyList<WorldSummary>> ListAsync(CancellationToken cancellationToken)
        => ListFailure is null
            ? Task.FromResult<IReadOnlyList<WorldSummary>>([.. _worlds])
            : Task.FromException<IReadOnlyList<WorldSummary>>(ListFailure);

    public Task<string> CreateAsync(string name, int seed, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException<string>(Failure);
        }

        string id = $"world-{++_created}";
        _worlds.Add(new WorldSummary(id, name, seed, DateTimeOffset.UnixEpoch, 0));
        return Task.FromResult(id);
    }

    public Task RenameAsync(string id, string name, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        int index = _worlds.FindIndex(world => world.Id == id);
        _worlds[index] = _worlds[index] with { Name = name };
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        _worlds.RemoveAll(world => world.Id == id);
        return Task.CompletedTask;
    }
}
