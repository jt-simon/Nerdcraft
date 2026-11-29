// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Worlds;

namespace Nerdcraft.Application.Tests.Worlds;

public class WorldSeedsTests
{
    [Theory]
    [InlineData("42", 42)]
    [InlineData(" -7 ", -7)]
    [InlineData("hello", 1335831723)] // FNV-1a; changing it would change the world a typed seed gives.
    [InlineData("  hello  ", 1335831723)]
    public void Parse_TypedSeed_GivesTheSameSeedEveryTime(string text, int expected)
        => Assert.Equal(expected, WorldSeeds.Parse(text, new Random(1)));

    [Fact]
    public void Parse_BlankText_UsesTheRandomSource()
        => Assert.Equal(WorldSeeds.Next(new Random(5)), WorldSeeds.Parse("   ", new Random(5)));
}
