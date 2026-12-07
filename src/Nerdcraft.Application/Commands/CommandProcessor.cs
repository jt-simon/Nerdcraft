// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;

using Nerdcraft.Application.Rendering;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.Items;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Commands;

/// <summary>Runs the slash commands typed in the chat box. Pure: it changes only what its <see cref="CommandContext"/> holds.</summary>
public static class CommandProcessor
{
    private const int MaxGiveCount = Inventory.SlotCount * Inventory.MaxStack;
    private const float MaxHorizontalBlocks = 100_000f; // A float there still resolves 0.01 of a block, finer than a ledge step (0.05).

    private static readonly Command[] Commands =
    [
        new("give", "/give [player] <block> [count]", "Gives yourself blocks; the count is 1 by default.", Give),
        new("clear", "/clear [slot]", "Empties the hotbar, or one slot from 1 to 9.", Clear),
        new("tp", "/tp <x> <y> <z>", "Teleports you; ~ means your own coordinate, and ~5 five blocks from it.", Teleport),
        new("time", "/time set <day|noon|night|midnight|ticks>", "Sets the time of day, keeping the day count.", Time),
        new("help", "/help", "Lists the commands.", Help),
    ];

    /// <summary>Runs one command line.</summary>
    /// <param name="line">The line as typed, with its leading slash. Names are not case-sensitive; arguments are separated by white space.</param>
    /// <param name="context">The player running it.</param>
    /// <returns>The outcome. An unknown command or bad arguments give a failure, not an exception.</returns>
    public static CommandResult Execute(string line, CommandContext context)
    {
        string[] words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words[0] == "/")
        {
            return Fail("Type /help for a list of commands.");
        }

        string name = words[0].TrimStart('/');
        foreach (Command command in Commands)
        {
            if (string.Equals(command.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return command.Run(words[1..], context);
            }
        }

        return Fail($"Unknown command /{name}. Type /help for a list of commands.");
    }

    private static CommandResult Help(string[] arguments, CommandContext context)
        => new(true, [.. Commands.Select(command => $"{command.Usage} - {command.Description}")]);

    // Forms: <block>, <block> <count>, <player> <block>, <player> <block> <count>. With two arguments, a whole number second
    // makes it <block> <count>.
    private static CommandResult Give(string[] arguments, CommandContext context)
    {
        string? player = null;
        string blockName;
        string? countText = null;
        switch (arguments.Length)
        {
            case 1:
                blockName = arguments[0];
                break;
            case 2 when IsWholeNumber(arguments[1]):
                (blockName, countText) = (arguments[0], arguments[1]);
                break;
            case 2:
                (player, blockName) = (arguments[0], arguments[1]);
                break;
            case 3:
                (player, blockName, countText) = (arguments[0], arguments[1], arguments[2]);
                break;
            default:
                return Fail("Usage: /give [player] <block> [count]");
        }

        if (player is not null && !string.Equals(player, context.Username, StringComparison.OrdinalIgnoreCase))
        {
            return Fail($"No player named {player}.");
        }

        if (!BlockPalette.TryFindBlock(blockName, out BlockId block))
        {
            string known = string.Join(", ", BlockTypes.All.Select(candidate => BlockPalette.GetDisplayName(candidate)));
            return Fail($"Unknown block {blockName}. Blocks: {known}.");
        }

        int count = 1;
        if (countText is not null
            && (!int.TryParse(countText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out count) || count is < 1 or > MaxGiveCount))
        {
            return Fail($"The count must be a whole number from 1 to {MaxGiveCount}.");
        }

        string display = BlockPalette.GetDisplayName(block) ?? blockName;
        int left = context.Inventory.Add(block, count);
        int given = count - left;
        if (given == 0)
        {
            return Fail("The hotbar is full.");
        }

        return Ok(left == 0
            ? $"Gave {given} {display} to {context.Username}."
            : $"Gave {given} of {count} {display} to {context.Username}; the hotbar is full.");
    }

    private static CommandResult Clear(string[] arguments, CommandContext context)
    {
        if (arguments.Length == 0)
        {
            for (int slot = 0; slot < Inventory.SlotCount; slot++)
            {
                context.Inventory.SetSlot(slot, default);
            }

            return Ok("Cleared the hotbar.");
        }

        if (arguments.Length > 1
            || !int.TryParse(arguments[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)
            || number is < 1 or > Inventory.SlotCount)
        {
            return Fail($"Usage: /clear [slot], with the slot from 1 to {Inventory.SlotCount}.");
        }

        context.Inventory.SetSlot(number - 1, default);
        return Ok($"Cleared slot {number}.");
    }

    private static CommandResult Teleport(string[] arguments, CommandContext context)
    {
        Vector3 feet = context.Player.State.Position;
        if (arguments.Length != 3
            || !TryParseCoordinate(arguments[0], feet.X, out float x)
            || !TryParseCoordinate(arguments[1], feet.Y, out float y)
            || !TryParseCoordinate(arguments[2], feet.Z, out float z))
        {
            return Fail("Usage: /tp <x> <y> <z>, each a number, or ~ or ~offset from where you are.");
        }

        if (MathF.Abs(x) > MaxHorizontalBlocks || MathF.Abs(z) > MaxHorizontalBlocks
            || y < context.Bounds.MinY || y > context.Bounds.MaxY)
        {
            return Fail($"Y must be from {context.Bounds.MinY} to {context.Bounds.MaxY}, and X and Z within {MaxHorizontalBlocks:0} blocks of the origin.");
        }

        context.Player.Teleport(new Vector3(x, y, z));
        return Ok(string.Create(CultureInfo.InvariantCulture, $"Teleported {context.Username} to {x:0.##} {y:0.##} {z:0.##}."));
    }

    private static CommandResult Time(string[] arguments, CommandContext context)
    {
        string usage = $"Usage: /time set <day|noon|night|midnight|0 to {WorldTime.TicksPerDay - 1}>";
        if (arguments.Length != 2 || !string.Equals(arguments[0], "set", StringComparison.OrdinalIgnoreCase))
        {
            return Fail(usage);
        }

        long tick;
        if (arguments[1].Equals("day", StringComparison.OrdinalIgnoreCase))
        {
            tick = WorldTime.Day;
        }
        else if (arguments[1].Equals("noon", StringComparison.OrdinalIgnoreCase))
        {
            tick = WorldTime.Noon;
        }
        else if (arguments[1].Equals("night", StringComparison.OrdinalIgnoreCase))
        {
            tick = WorldTime.Night;
        }
        else if (arguments[1].Equals("midnight", StringComparison.OrdinalIgnoreCase))
        {
            tick = WorldTime.Midnight;
        }
        else if (!long.TryParse(arguments[1], NumberStyles.None, CultureInfo.InvariantCulture, out tick) || tick >= WorldTime.TicksPerDay)
        {
            return Fail(usage);
        }

        context.Time = context.Time.AtTickOfDay(tick);
        return Ok($"Set the time to {arguments[1].ToLowerInvariant()} ({tick}).");
    }

    // A number, "~" for the current value, or "~" followed by an offset from it.
    private static bool TryParseCoordinate(string text, float current, out float value)
    {
        if (text[0] != '~')
        {
            return TryParseNumber(text, out value);
        }

        value = current;
        if (text.Length == 1)
        {
            return true;
        }

        if (!TryParseNumber(text[1..], out float offset))
        {
            return false;
        }

        value = current + offset;
        return float.IsFinite(value);
    }

    private static bool TryParseNumber(string text, out float value)
        => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    // Digits with an optional sign, however large, so a count that is too big is reported as one, not read as a player name.
    private static bool IsWholeNumber(string text)
    {
        ReadOnlySpan<char> digits = text.AsSpan().TrimStart("+-");
        return text.Length - digits.Length <= 1 && !digits.IsEmpty && digits.IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private static CommandResult Ok(string line) => new(true, [line]);

    private static CommandResult Fail(string line) => new(false, [line]);

    private sealed record Command(string Name, string Usage, string Description, Func<string[], CommandContext, CommandResult> Run);
}
