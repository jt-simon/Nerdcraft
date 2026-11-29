// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Buffers.Binary;
using System.Numerics;

using Nerdcraft.Application.Player;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.Items;

namespace Nerdcraft.Persistence.Sqlite;

/// <summary>
/// Converts a saved player to and from the stored blob. Format 1, little-endian: a format byte, a dimension byte, five floats
/// (position X, Y and Z, yaw, pitch), a flags byte (1 flying, 2 noclip), the selected slot, a slot count, then each slot as a
/// 16-bit block id and a count byte. A blob may hold fewer slots than the hotbar has; the rest are empty.
/// </summary>
internal static class PlayerCodec
{
    private const byte FormatVersion = 1;
    private const byte FlyingFlag = 1;
    private const byte NoclipFlag = 2;
    private const int Floats = 5;
    private const int HeaderSize = 2 + (Floats * sizeof(float)) + 3;
    private const int SlotSize = sizeof(ushort) + 1;

    /// <summary>Returns the blob for <paramref name="player"/>.</summary>
    /// <exception cref="ArgumentException">The player holds a value that could not be read back.</exception>
    public static byte[] Encode(SavedPlayer player)
    {
        if (player.Slots.Count != Inventory.SlotCount || player.SelectedSlot < 0 || player.SelectedSlot >= Inventory.SlotCount
            || player.Slots.Any(stack => stack.Count < 0 || stack.Count > Inventory.MaxStack)
            || !IsFinite(player.Position, player.YawDegrees, player.PitchDegrees))
        {
            throw new ArgumentException("The player holds a value that cannot be stored.", nameof(player));
        }

        byte[] data = new byte[HeaderSize + (player.Slots.Count * SlotSize)];
        data[0] = FormatVersion;
        data[1] = player.Dimension;
        ReadOnlySpan<float> floats = [player.Position.X, player.Position.Y, player.Position.Z, player.YawDegrees, player.PitchDegrees];
        int offset = 2;
        foreach (float value in floats)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(offset), value);
            offset += sizeof(float);
        }

        data[offset++] = (byte)((player.Flying ? FlyingFlag : 0) | (player.Noclip ? NoclipFlag : 0));
        data[offset++] = (byte)player.SelectedSlot;
        data[offset++] = (byte)player.Slots.Count;
        foreach (ItemStack stack in player.Slots)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), stack.Block.Value);
            data[offset + sizeof(ushort)] = (byte)stack.Count;
            offset += SlotSize;
        }

        return data;
    }

    /// <summary>Returns the blob in <paramref name="value"/>, a stored <c>data</c> value; null for null, which means there is no row.</summary>
    /// <exception cref="InvalidDataException">The value is not binary. SQLite lets a BLOB column hold text or numbers.</exception>
    public static byte[]? Blob(object? value) => value switch
    {
        null => null,
        byte[] data => data,
        _ => throw new InvalidDataException("The stored value is not binary data."),
    };

    /// <summary>Returns the player stored in <paramref name="data"/>.</summary>
    /// <exception cref="InvalidDataException">The blob is not a readable player.</exception>
    public static SavedPlayer Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
        {
            throw new InvalidDataException("The data is too short.");
        }

        if (data[0] != FormatVersion)
        {
            throw new InvalidDataException($"Unknown player format {data[0]}.");
        }

        Span<float> floats = stackalloc float[Floats];
        int offset = 2;
        for (int i = 0; i < Floats; i++)
        {
            floats[i] = BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);
            offset += sizeof(float);
        }

        byte flags = data[offset++];
        int selected = data[offset++];
        int count = data[offset++];
        Vector3 position = new(floats[0], floats[1], floats[2]);
        if (count > Inventory.SlotCount || selected >= Inventory.SlotCount || data.Length != HeaderSize + (count * SlotSize)
            || !IsFinite(position, floats[3], floats[4]))
        {
            throw new InvalidDataException("The data holds an impossible value.");
        }

        ItemStack[] slots = new ItemStack[Inventory.SlotCount];
        for (int slot = 0; slot < count; slot++)
        {
            ushort block = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
            int amount = data[offset + sizeof(ushort)];
            if (amount > Inventory.MaxStack)
            {
                throw new InvalidDataException($"Slot {slot} holds {amount} blocks.");
            }

            slots[slot] = new ItemStack(new BlockId(block), amount);
            offset += SlotSize;
        }

        return new SavedPlayer(
            data[1], position, floats[3], floats[4], (flags & FlyingFlag) != 0, (flags & NoclipFlag) != 0, selected, slots);
    }

    private static bool IsFinite(Vector3 position, float yaw, float pitch)
        => float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z)
            && float.IsFinite(yaw) && float.IsFinite(pitch);
}
