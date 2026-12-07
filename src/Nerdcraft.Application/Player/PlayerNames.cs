// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Nerdcraft.Application.Player;

/// <summary>The rules for player usernames.</summary>
public static class PlayerNames
{
    /// <summary>The fewest characters a username may have.</summary>
    public const int MinLength = 3;

    /// <summary>The most characters a username may have.</summary>
    public const int MaxLength = 16;

    /// <summary>
    /// Whether <paramref name="name"/> is a usable username: from <see cref="MinLength"/> to <see cref="MaxLength"/>
    /// characters, each an ASCII letter, an ASCII digit or an underscore.
    /// </summary>
    /// <param name="name">The username to check.</param>
    public static bool IsValid(string name)
    {
        if (name.Length is < MinLength or > MaxLength)
        {
            return false;
        }

        foreach (char c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return true;
    }
}
