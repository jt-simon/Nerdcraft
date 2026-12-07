// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Commands;
using Nerdcraft.Application.Player;
using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.Entities;
using Nerdcraft.Domain.Items;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Tests.Commands;

public class CommandProcessorTests
{
    private static readonly WorldTime StartTime = new((3 * WorldTime.TicksPerDay) + 500);

    private readonly Inventory _inventory = new();
    private readonly LocalPlayer _player = new(
        PlayerState.Spawn(new Vector3(1.5f, 1f, 8.5f)), TestWorlds.Flat(), TestWorlds.OneRow, new PlayerAbilities(true, true));
    private readonly CommandContext _context;

    public CommandProcessorTests()
    {
        _context = new CommandContext("Steve", _inventory, _player, TestWorlds.OneRow, StartTime);
    }

    private CommandResult Run(string line) => CommandProcessor.Execute(line, _context);

    [Fact]
    public void Give_BlockAndCount_AddsThemToTheHotbar()
    {
        CommandResult result = Run("/GIVE Stone 5");

        Assert.True(result.Success);
        Assert.Equal(new ItemStack(BlockTypes.Stone, 5), _inventory.GetSlot(0));
        Assert.Equal("Gave 5 Stone to Steve.", Assert.Single(result.Lines));
    }

    [Fact]
    public void Give_BlockOnly_GivesOne()
    {
        Run("/give dirt");

        Assert.Equal(new ItemStack(BlockTypes.Dirt, 1), _inventory.GetSlot(0));
    }

    [Theory]
    [InlineData("/give steve sand 3", 3)]
    [InlineData("/give STEVE sand", 1)]
    public void Give_PlayerNamingYourself_Gives(string line, int expected)
    {
        CommandResult result = Run(line);

        Assert.True(result.Success);
        Assert.Equal(new ItemStack(BlockTypes.Sand, expected), _inventory.GetSlot(0));
    }

    [Fact]
    public void Give_OtherPlayersName_FailsAndGivesNothing()
    {
        CommandResult result = Run("/give Alex stone 5");

        Assert.False(result.Success);
        Assert.Contains("Alex", Assert.Single(result.Lines));
        Assert.True(_inventory.GetSlot(0).IsEmpty);
    }

    [Fact]
    public void Give_UnknownBlock_FailsAndListsTheBlocks()
    {
        CommandResult result = Run("/give cheese");

        Assert.False(result.Success);
        string line = Assert.Single(result.Lines);
        Assert.Contains("cheese", line);
        Assert.Contains("Stone", line);
        Assert.True(_inventory.GetSlot(0).IsEmpty);
    }

    [Theory]
    [InlineData("/give stone 0")]
    [InlineData("/give stone -1")]
    [InlineData("/give stone 577")]
    [InlineData("/give stone 99999999999")]
    [InlineData("/give steve stone many")]
    public void Give_CountOutOfRange_FailsAndGivesNothing(string line)
    {
        CommandResult result = Run(line);

        Assert.False(result.Success);
        Assert.Contains("count", Assert.Single(result.Lines));
        Assert.True(_inventory.GetSlot(0).IsEmpty);
    }

    [Theory]
    [InlineData("/give")]
    [InlineData("/give a b c d")]
    public void Give_WrongNumberOfArguments_ShowsUsage(string line)
    {
        CommandResult result = Run(line);

        Assert.False(result.Success);
        Assert.Contains("Usage", Assert.Single(result.Lines));
    }

    [Fact]
    public void Give_MoreThanFits_GivesWhatFitsAndSaysSo()
    {
        _inventory.Add(BlockTypes.Dirt, 8 * Inventory.MaxStack);

        CommandResult result = Run("/give stone 100");

        Assert.True(result.Success);
        Assert.Equal(new ItemStack(BlockTypes.Stone, Inventory.MaxStack), _inventory.GetSlot(8));
        Assert.Contains("64 of 100", Assert.Single(result.Lines));
    }

    [Fact]
    public void Give_HotbarFull_Fails()
    {
        _inventory.Add(BlockTypes.Dirt, Inventory.SlotCount * Inventory.MaxStack);

        CommandResult result = Run("/give stone");

        Assert.False(result.Success);
    }

    [Fact]
    public void Execute_UnknownCommand_FailsAndSuggestsHelp()
    {
        CommandResult result = Run("/fly");

        Assert.False(result.Success);
        string line = Assert.Single(result.Lines);
        Assert.Contains("/fly", line);
        Assert.Contains("/help", line);
    }

    [Fact]
    public void Help_ListsTheCommands()
    {
        CommandResult result = Run("/help");

        Assert.True(result.Success);
        Assert.Contains(result.Lines, line => line.StartsWith("/give", StringComparison.Ordinal));
    }

    [Fact]
    public void Clear_NoArguments_EmptiesTheHotbar()
    {
        _inventory.Add(BlockTypes.Dirt, 3 * Inventory.MaxStack);

        CommandResult result = Run("/clear");

        Assert.True(result.Success);
        Assert.All(Enumerable.Range(0, Inventory.SlotCount), slot => Assert.True(_inventory.GetSlot(slot).IsEmpty));
    }

    [Fact]
    public void Clear_Slot_EmptiesOnlyThatSlot()
    {
        _inventory.Add(BlockTypes.Dirt, 3 * Inventory.MaxStack);

        Run("/clear 2");

        Assert.False(_inventory.GetSlot(0).IsEmpty);
        Assert.True(_inventory.GetSlot(1).IsEmpty);
        Assert.False(_inventory.GetSlot(2).IsEmpty);
    }

    [Theory]
    [InlineData("/clear 0")]
    [InlineData("/clear 10")]
    [InlineData("/clear x")]
    [InlineData("/clear 1 2")]
    public void Clear_BadSlot_FailsAndKeepsTheHotbar(string line)
    {
        _inventory.Add(BlockTypes.Dirt, 1);

        CommandResult result = Run(line);

        Assert.False(result.Success);
        Assert.False(_inventory.GetSlot(0).IsEmpty);
    }

    [Theory]
    [InlineData("/tp ~ ~5 ~-2", 1.5f, 6f, 6.5f)]
    [InlineData("/tp 4 10.5 -3", 4f, 10.5f, -3f)]
    [InlineData("/tp ~3 ~ 0", 4.5f, 1f, 0f)]
    public void Tp_Coordinates_MovesThePlayer(string line, float x, float y, float z)
    {
        CommandResult result = Run(line);

        Assert.True(result.Success);
        Assert.Equal(new Vector3(x, y, z), _player.State.Position);
    }

    [Theory]
    [InlineData("/tp 0 16 0")]
    [InlineData("/tp 0 -1 0")]
    [InlineData("/tp 99999999 5 0")]
    [InlineData("/tp 100001 5 0")]
    [InlineData("/tp 0 5 -100001")]
    [InlineData("/tp ~ ~100 ~")]
    public void Tp_OutsideTheWorld_FailsAndStaysPut(string line)
    {
        CommandResult result = Run(line);

        Assert.False(result.Success);
        Assert.Equal(new Vector3(1.5f, 1f, 8.5f), _player.State.Position);
    }

    [Fact]
    public void Tp_AtTheHorizontalLimit_Succeeds()
    {
        CommandResult result = Run("/tp 100000 5 -100000");

        Assert.True(result.Success);
        Assert.Equal(new Vector3(100000f, 5f, -100000f), _player.State.Position);
    }

    [Theory]
    [InlineData("/tp")]
    [InlineData("/tp 1 2")]
    [InlineData("/tp a b c")]
    [InlineData("/tp 1 ~x 3")]
    [InlineData("/tp 1 2 NaN")]
    [InlineData("/tp 1 2 3 4")]
    public void Tp_BadArguments_FailsAndShowsUsage(string line)
    {
        CommandResult result = Run(line);

        Assert.False(result.Success);
        Assert.Contains("Usage", Assert.Single(result.Lines));
        Assert.Equal(new Vector3(1.5f, 1f, 8.5f), _player.State.Position);
    }

    [Theory]
    [InlineData("/time set night", WorldTime.Night)]
    [InlineData("/time set NOON", WorldTime.Noon)]
    [InlineData("/time set day", WorldTime.Day)]
    [InlineData("/time set midnight", WorldTime.Midnight)]
    [InlineData("/time set 12345", 12345)]
    public void Time_Set_ChangesTheTimeOfDayAndKeepsTheDayCount(string line, long tick)
    {
        CommandResult result = Run(line);

        Assert.True(result.Success);
        Assert.Equal(new WorldTime((3 * WorldTime.TicksPerDay) + tick), _context.Time);
    }

    [Theory]
    [InlineData("/time")]
    [InlineData("/time set")]
    [InlineData("/time get night")]
    [InlineData("/time set dusk")]
    [InlineData("/time set -1")]
    [InlineData("/time set 24000")]
    [InlineData("/time set 99999999999999999999")]
    public void Time_BadArguments_FailsAndKeepsTheTime(string line)
    {
        CommandResult result = Run(line);

        Assert.False(result.Success);
        Assert.Contains("Usage", Assert.Single(result.Lines));
        Assert.Equal(StartTime, _context.Time);
    }
}
