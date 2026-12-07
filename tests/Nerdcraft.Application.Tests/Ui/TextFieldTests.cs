// SPDX-License-Identifier: AGPL-3.0-or-later

using Nerdcraft.Application.Ui;

namespace Nerdcraft.Application.Tests.Ui;

public class TextFieldTests
{
    [Fact]
    public void Edit_BackspaceAfterSurrogatePair_RemovesTheWholePair()
    {
        Assert.Equal("A", TextField.Edit("A\U0001F600", null, backspace: true, maxLength: 16));
    }
}
