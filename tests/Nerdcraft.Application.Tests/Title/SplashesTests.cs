// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Title;

namespace Nerdcraft.Application.Tests.Title;

public class SplashesTests
{
    [Fact]
    public void All_EveryQuote_HasTextAndFitsBesideTheTitle()
        => Assert.All(Splashes.All, quote =>
        {
            Assert.False(string.IsNullOrWhiteSpace(quote));
            Assert.InRange(quote.Length, 1, Splashes.MaxLength);
        });
}
