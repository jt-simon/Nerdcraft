// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Ports;

namespace Nerdcraft.Application.Tests.Support;

/// <summary>A thread-safe in-memory <see cref="ISettingsStore"/> that records every save and can be told to fail.</summary>
public sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly object _gate = new();
    private readonly List<GameSettings> _saved = [];
    private Exception? _failure;
    private int _attempts;

    /// <summary>Thrown by every later save until set back to null.</summary>
    public Exception? Failure
    {
        set
        {
            lock (_gate)
            {
                _failure = value;
            }
        }
    }

    /// <summary>The settings of each successful save, oldest first.</summary>
    public IReadOnlyList<GameSettings> Saved
    {
        get
        {
            lock (_gate)
            {
                return [.. _saved];
            }
        }
    }

    /// <summary>Number of saves started, failed ones included.</summary>
    public int Attempts
    {
        get
        {
            lock (_gate)
            {
                return _attempts;
            }
        }
    }

    public ValueTask<SettingsLoadResult> LoadAsync(GameSettings defaults, CancellationToken cancellationToken)
        => ValueTask.FromResult(new SettingsLoadResult(defaults, []));

    public ValueTask SaveAsync(GameSettings settings, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _attempts++;
            if (_failure is not null)
            {
                return ValueTask.FromException(_failure);
            }

            _saved.Add(settings);
        }

        return ValueTask.CompletedTask;
    }
}
