// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Worlds;

/// <summary>The rules for world names.</summary>
public static class WorldNames
{
    /// <summary>The most characters a name may have, not counting surrounding white space.</summary>
    public const int MaxLength = 32;

    /// <summary>
    /// <paramref name="name"/> without surrounding white space, or <see langword="null"/> when that is empty or longer than
    /// <see cref="MaxLength"/>.
    /// </summary>
    /// <param name="name">The name as typed.</param>
    public static string? Normalize(string name)
    {
        string trimmed = name.Trim();
        return trimmed.Length is > 0 and <= MaxLength ? trimmed : null;
    }
}
