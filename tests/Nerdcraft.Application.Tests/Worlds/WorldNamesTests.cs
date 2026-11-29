// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Worlds;

namespace Nerdcraft.Application.Tests.Worlds;

public class WorldNamesTests
{
    [Theory]
    [InlineData("  Home  ", "Home")]
    [InlineData("   ", null)]
    [InlineData("123456789012345678901234567890123", null)]
    [InlineData(" 12345678901234567890123456789012 ", "12345678901234567890123456789012")]
    public void Normalize_Name_IsTrimmedAndRejectedWhenBlankOrTooLong(string name, string? expected)
        => Assert.Equal(expected, WorldNames.Normalize(name));
}
