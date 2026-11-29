// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Ports;

/// <summary>The outcome of loading user settings.</summary>
/// <param name="Settings">The settings to use. Always usable, even when there are problems.</param>
/// <param name="Problems">Human-readable descriptions of what could not be loaded or written; empty when nothing went wrong.</param>
public readonly record struct SettingsLoadResult(GameSettings Settings, IReadOnlyList<string> Problems);

/// <summary>
/// Durable storage for the user's settings, which apply to every world. <see cref="GameSettings.Seed"/> and
/// <see cref="GameSettings.Bounds"/> belong to a world and are neither saved nor loaded.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Returns <paramref name="defaults"/> with the saved settings applied. A setting that is not saved, cannot be understood or is
    /// out of range keeps its default. Missing, unreadable or malformed storage does not throw; the result then holds
    /// <paramref name="defaults"/>, and anything that went wrong is listed in its problems. A first run with nothing saved is not a
    /// problem, and an implementation may then create empty storage for the user to edit; it must not fix any setting at its
    /// current default by doing so. Storage that cannot be read or understood is left unchanged.
    /// </summary>
    /// <param name="defaults">Valid settings that supply every value storage does not.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    ValueTask<SettingsLoadResult> LoadAsync(GameSettings defaults, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the settings, except <see cref="GameSettings.Seed"/> and <see cref="GameSettings.Bounds"/>, replacing earlier ones.
    /// A value equal to that of a new <see cref="GameSettings"/> need not be stored: it then loads as whatever default the caller
    /// supplies, so it follows later changes to the defaults even if the user chose it. An interrupted save leaves the earlier
    /// settings intact rather than a partial result. Before first replacing storage that the latest <see cref="LoadAsync"/> could
    /// not fully use (unavailable, unreadable, malformed, or holding bad values or content it does not
    /// know), it keeps a copy of it, and fails without changing it if it
    /// cannot. Storage reached through a link is updated without replacing the link; a link whose target is missing makes the save
    /// fail. May be called from any thread, but not concurrently with itself or with a load.
    /// </summary>
    /// <param name="settings">The settings to save. Every value must be in range and finite.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="IOException">The settings could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the storage was denied.</exception>
    ValueTask SaveAsync(GameSettings settings, CancellationToken cancellationToken);
}
