// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Domain.Items;

namespace Nerdcraft.Application.Player;

/// <summary>
/// What is kept of a player between sessions. Momentary state such as velocity, sneaking and sprinting is not kept.
/// Two values are equal when every member is, comparing <see cref="Slots"/> element by element.
/// </summary>
/// <param name="Dimension">The dimension the player is in; only 0 exists so far.</param>
/// <param name="Position">Center of the player's feet, in blocks.</param>
/// <param name="YawDegrees">Yaw; 0 looks toward -Z and positive turns right.</param>
/// <param name="PitchDegrees">Look elevation; positive looks up.</param>
/// <param name="Flying">True while flight is on.</param>
/// <param name="Noclip">True while the player passes through blocks.</param>
/// <param name="SelectedSlot">The selected hotbar slot.</param>
/// <param name="Slots">The hotbar, one stack per slot in order. The record keeps the list it is given, so do not change it afterwards.</param>
public sealed record SavedPlayer(
    byte Dimension,
    Vector3 Position,
    float YawDegrees,
    float PitchDegrees,
    bool Flying,
    bool Noclip,
    int SelectedSlot,
    IReadOnlyList<ItemStack> Slots)
{
    /// <summary>True when <paramref name="other"/> has the same members, including the same stacks in the same order.</summary>
    /// <param name="other">The player to compare with.</param>
    public bool Equals(SavedPlayer? other)
        => other is not null
            && Dimension == other.Dimension
            && Position == other.Position
            && YawDegrees.Equals(other.YawDegrees)
            && PitchDegrees.Equals(other.PitchDegrees)
            && Flying == other.Flying
            && Noclip == other.Noclip
            && SelectedSlot == other.SelectedSlot
            && Slots.SequenceEqual(other.Slots);

    /// <summary>A hash that agrees with <see cref="Equals(SavedPlayer)"/>.</summary>
    public override int GetHashCode() => HashCode.Combine(Dimension, Position, YawDegrees, PitchDegrees, Flying, Noclip, SelectedSlot);
}
