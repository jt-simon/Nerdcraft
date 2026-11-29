// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace Nerdcraft.Application.Worlds;

/// <summary>Turns what a player types as a seed into a terrain seed.</summary>
public static class WorldSeeds
{
    private const uint FnvOffsetBasis = 2166136261;
    private const uint FnvPrime = 16777619;

    /// <summary>
    /// The seed for <paramref name="text"/>, ignoring surrounding white space. A whole number that fits an <see cref="int"/> is used
    /// as it is. Other text gives the 32-bit FNV-1a hash of its UTF-8 bytes, the same on every run and machine. Blank text gives a
    /// random seed.
    /// </summary>
    /// <param name="text">The seed as typed.</param>
    /// <param name="random">The source of random seeds; used only when <paramref name="text"/> is blank.</param>
    public static int Parse(string text, Random random)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return Next(random);
        }

        if (int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number))
        {
            return number;
        }

        // Not string.GetHashCode, which differs from one run to the next.
        uint hash = FnvOffsetBasis;
        foreach (byte value in Encoding.UTF8.GetBytes(trimmed))
        {
            hash = unchecked((hash ^ value) * FnvPrime);
        }

        return unchecked((int)hash);
    }

    /// <summary>A random seed.</summary>
    /// <param name="random">The source of randomness.</param>
    public static int Next(Random random) => random.Next(int.MinValue, int.MaxValue);
}
