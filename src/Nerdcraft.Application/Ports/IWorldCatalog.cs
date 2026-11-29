// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Ports;

/// <summary>A saved world as the world list shows it.</summary>
/// <param name="Id">Identifies the world to the catalog and the host. The catalog chooses it, and renaming does not change it.</param>
/// <param name="Name">The name the player sees. Names need not be unique.</param>
/// <param name="Seed">The terrain seed the world was created with.</param>
/// <param name="LastPlayedUtc">When the world was last opened; for a world never opened, when it was created.</param>
/// <param name="SizeBytes">The storage the world's saved files take, backups included, in bytes, as of the listing. Temporary indexes may be left out.</param>
public sealed record WorldSummary(string Id, string Name, int Seed, DateTimeOffset LastPlayedUtc, long SizeBytes);

/// <summary>
/// The saved worlds: listing, creating, renaming and deleting them. Playing a world is the host's job. The methods are called on the
/// thread that draws, so each must return its task without blocking that thread; slow work belongs on another one.
/// </summary>
public interface IWorldCatalog
{
    /// <summary>The worlds that can be read, the most recently played first. A world that cannot be read is left out.</summary>
    /// <param name="cancellationToken">Abandons the listing.</param>
    /// <exception cref="IOException">The storage cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The storage cannot be accessed.</exception>
    Task<IReadOnlyList<WorldSummary>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Creates a new, never played world and returns its id.</summary>
    /// <param name="name">The world's name, already checked by <see cref="Worlds.WorldNames"/>.</param>
    /// <param name="seed">The terrain seed.</param>
    /// <param name="cancellationToken">Abandons the creation before it starts.</param>
    /// <exception cref="IOException">The world cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The storage cannot be accessed.</exception>
    /// <exception cref="InvalidDataException">The world's storage could not be set up.</exception>
    Task<string> CreateAsync(string name, int seed, CancellationToken cancellationToken);

    /// <summary>Changes a world's name. Its id, seed and contents stay the same.</summary>
    /// <param name="id">The id of a listed world.</param>
    /// <param name="name">The new name, already checked by <see cref="Worlds.WorldNames"/>.</param>
    /// <param name="cancellationToken">Abandons the rename before it starts.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> cannot be a world id.</exception>
    /// <exception cref="IOException">The world is open, no longer exists or cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The storage cannot be accessed.</exception>
    /// <exception cref="InvalidDataException">The world cannot be read or is from a newer version.</exception>
    Task RenameAsync(string id, string name, CancellationToken cancellationToken);

    /// <summary>Permanently deletes a world, including its backups.</summary>
    /// <param name="id">The id of a listed world.</param>
    /// <param name="cancellationToken">Abandons the deletion before it starts.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> cannot be a world id.</exception>
    /// <exception cref="IOException">The world is open, no longer exists or cannot be deleted completely.</exception>
    /// <exception cref="UnauthorizedAccessException">The storage cannot be accessed.</exception>
    Task DeleteAsync(string id, CancellationToken cancellationToken);
}
