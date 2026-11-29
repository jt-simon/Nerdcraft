// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.ExceptionServices;

using Nerdcraft.Application.Ports;

namespace Nerdcraft.Application.Settings;

// Saves settings off the calling thread, one save at a time. Everything but the save itself runs on the thread that owns the
// game; the frame loop only starts saves and polls them, so it never waits and never changes threads.
internal sealed class SettingsSaver(ISettingsStore store, GameSettings stored)
{
    // What storage is known to hold; null after a failed save, so the next request always writes.
    private GameSettings? _stored = stored;
    private GameSettings? _pending;
    private Task _save = Task.CompletedTask;
    private volatile Outcome? _outcome;
    private ExceptionDispatchInfo? _unexpected; // Kept apart from _outcome, which a later save overwrites.

    /// <summary>Why the latest finished save failed, or null when it succeeded or none has finished.</summary>
    public string? Error { get; private set; }

    public void SaveIfChanged(GameSettings settings)
    {
        if (settings == (_pending ?? _stored))
        {
            return;
        }

        _pending = settings;
        _save = SaveAfterAsync(_save, settings);
    }

    /// <summary>
    /// Takes in the result of the latest save once it has finished. Rethrows, once, a failure other than a storage error from
    /// any save.
    /// </summary>
    public void Poll()
    {
        if (_pending is not null && _outcome is { } outcome && ReferenceEquals(outcome.Settings, _pending))
        {
            _pending = null;
            _outcome = null;
            Error = outcome.Error;
            _stored = outcome.Succeeded ? outcome.Settings : null;
        }

        Interlocked.Exchange(ref _unexpected, null)?.Throw();
    }

    /// <summary>Records a failure that could not be thrown because another one takes precedence.</summary>
    public void Report(string error) => Error = error;

    /// <summary>Waits for any running save, then saves <paramref name="settings"/> if storage does not hold them yet.</summary>
    public async Task FlushAsync(GameSettings settings)
    {
        await _save;
        Poll();
        SaveIfChanged(settings);
        await _save;
        Poll();
    }

    // The returned task never fails; the result, good or bad, is left in _outcome for Poll.
    private async Task SaveAfterAsync(Task previous, GameSettings settings)
    {
        await previous.ConfigureAwait(false);
        await Task.Run(async () =>
        {
            try
            {
                await store.SaveAsync(settings, CancellationToken.None).ConfigureAwait(false);
                _outcome = new Outcome(settings, true, null);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _outcome = new Outcome(settings, false, exception.Message);
            }
            catch (Exception exception)
            {
                // The first one is kept; set before the outcome, so Poll sees it no later than that.
                Interlocked.CompareExchange(ref _unexpected, ExceptionDispatchInfo.Capture(exception), null);
                _outcome = new Outcome(settings, false, null);
            }
        }).ConfigureAwait(false);
    }

    private sealed record Outcome(GameSettings Settings, bool Succeeded, string? Error);
}
