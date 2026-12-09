// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Streaming;
using Nerdcraft.Domain.World.Generation;

namespace Nerdcraft.Application.Rendering;

/// <summary>What a renderer shows in the F3 debug overlay, besides its own frame rate.</summary>
/// <param name="CameraPosition">Camera position in world space.</param>
/// <param name="Stats">What the frame's chunk draw submitted.</param>
/// <param name="TargetBlock">
/// Display name of the block the crosshair targets (see <see cref="Player.LocalPlayer.Target"/>), or <see langword="null"/> when
/// nothing is targeted, the game is paused, or the block has no name.
/// </param>
/// <param name="Biome">
/// The regional surface biome and normalized base climate at the camera's horizontal block coordinate.
/// This is <see langword="null"/> when the caller has no biome sampler for the world.
/// </param>
public readonly record struct DebugOverlay(Vector3 CameraPosition, DrawStats Stats, string? TargetBlock, BiomeSample? Biome = null);
