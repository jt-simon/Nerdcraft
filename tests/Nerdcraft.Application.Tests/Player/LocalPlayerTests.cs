// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Input;
using Nerdcraft.Application.Player;
using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.Entities;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Tests.Player;

public class LocalPlayerTests
{
    private const float Frame = 0.05f;

    private static readonly InputState Idle = new(Vector2.Zero, Vector2.Zero, false, false);
    private static readonly InputState Forward = Idle with { Move = new Vector2(0f, 1f) };

    private static LocalPlayer CreatePlayer(VoxelWorld? world = null)
    {
        PlayerState standing = PlayerState.Spawn(new Vector3(1.5f, 1f, 8.5f), yawDegrees: 90f) with { OnGround = true };
        return new LocalPlayer(standing, world ?? TestWorlds.Flat(), TestWorlds.OneRow, new PlayerAbilities(true, true));
    }

    [Fact]
    public void Teleport_WhileFalling_MovesAtOnceAndClearsVelocity()
    {
        LocalPlayer player = CreatePlayer();
        player.Teleport(new Vector3(8.5f, 12f, 8.5f));
        for (int i = 0; i < 4; i++)
        {
            player.Update(Idle, Frame); // Falls, so it has velocity.
        }

        Vector3 target = new(3.5f, 14f, 3.5f);
        player.Teleport(target);

        Assert.Equal(target, player.State.Position);
        Assert.Equal(Vector3.Zero, player.State.Velocity);
        Assert.Equal(player.State.EyePosition, player.EyePosition); // No interpolation from the old place.
    }

    [Fact]
    public void Update_DoubleTapForward_Sprints()
    {
        LocalPlayer player = CreatePlayer();

        player.Update(Forward, Frame);
        player.Update(Idle, Frame);
        player.Update(Forward, Frame);

        Assert.True(player.State.Sprinting);
    }

    [Fact]
    public void Update_SlowSecondTap_DoesNotSprint()
    {
        LocalPlayer player = CreatePlayer();

        player.Update(Forward, Frame);
        player.Update(Idle, 0.5f);
        player.Update(Forward, Frame);

        Assert.False(player.State.Sprinting);
    }

    [Fact]
    public void Update_TogglePressedOnFrameWithoutTick_AppliesOnNextTick()
    {
        LocalPlayer player = CreatePlayer();

        player.Update(Idle with { ToggleFly = true }, 0.01f);
        Assert.False(player.State.Flying);
        player.Update(Idle, Frame);

        Assert.True(player.State.Flying);
    }

    [Fact]
    public void Update_ToggleWhileFeetChunkUnloaded_AppliesOnceLoaded()
    {
        VoxelWorld world = new();
        PlayerState standing = PlayerState.Spawn(new Vector3(1.5f, 1f, 8.5f)) with { OnGround = true };
        LocalPlayer player = new(standing, world, TestWorlds.OneRow, new PlayerAbilities(true, true));

        player.Update(Idle with { ToggleFly = true }, Frame);
        world.LoadChunk(new ChunkPosition(0, 0, 0), new BlockId[Chunk.Volume]);
        player.Update(Idle, Frame);

        Assert.True(player.State.Flying);
    }

    [Fact]
    public void Update_JumpTappedBetweenTicks_StillJumps()
    {
        LocalPlayer player = CreatePlayer();

        player.Update(Idle with { Jump = true }, 0.02f);
        player.Update(Idle, Frame);

        Assert.True(player.State.Position.Y > 1.3f);
    }

    [Fact]
    public void Update_LongFrame_RunsAtMostFiveTicks()
    {
        LocalPlayer player = CreatePlayer();

        player.Update(Forward, 10f);

        // Five ticks of walking from rest cover under 1.5 blocks; ten seconds would cover far more.
        Assert.InRange(player.State.Position.X - 1.5f, 0.01f, 1.5f);
    }

    [Fact]
    public void Update_LookBeyondLimits_ClampsPitch()
    {
        LocalPlayer player = CreatePlayer();

        player.Update(Idle with { LookDelta = new Vector2(0f, -100_000f) }, 0.016f);
        Assert.Equal(LocalPlayer.MaxPitchDegrees, player.PitchDegrees);

        player.Update(Idle with { LookDelta = new Vector2(0f, 200_000f) }, 0.016f);
        Assert.Equal(-LocalPlayer.MaxPitchDegrees, player.PitchDegrees);
    }

    [Fact]
    public void ToView_Walking_BobsDownAndSwaysSideways()
    {
        LocalPlayer player = CreatePlayer();
        player.Update(Forward, 5 * Frame);

        Vector3 offset = BobOffset(player);

        Assert.Equal(0f, offset.X, 0.0001f);
        Assert.InRange(offset.Y, -0.035f, -0.001f);
        Assert.InRange(MathF.Abs(offset.Z), 0.001f, 0.025f);
    }

    [Fact]
    public void ToView_SteadySprint_SoftensDipAndSway()
    {
        Vector3[] offsets = SampleSteadySprint();

        Assert.InRange(offsets.Max(offset => -offset.Y), 0.037f, 0.040f);
        Assert.InRange(offsets.Max(offset => MathF.Abs(offset.Z)), 0.025f, 0.027f);
    }

    [Fact]
    public void ToView_SteadySprint_DipAndSwayPeakAtDifferentTimes()
    {
        Vector3[] offsets = SampleSteadySprint();
        Vector3 swayPeak = offsets.MaxBy(offset => MathF.Abs(offset.Z));
        float deepestDip = offsets.Min(offset => offset.Y);

        Assert.True(swayPeak.Y - deepestDip > 0.004f);
    }

    [Fact]
    public void ToView_WalkingIntoWall_SettlesToNeutral()
    {
        VoxelWorld world = TestWorlds.Flat();
        world.SetBlock(new BlockPosition(3, 1, 8), BlockTypes.Stone);
        LocalPlayer player = CreatePlayer(world);
        player.Update(Forward, 5 * Frame);
        Assert.NotEqual(Vector3.Zero, BobOffset(player));

        for (int i = 0; i < 20; i++)
        {
            player.Update(Forward, Frame);
        }

        Assert.Equal(2.7f, player.State.Position.X, 0.0001f);
        Assert.Equal(Vector3.Zero, BobOffset(player));
    }

    [Fact]
    public void ToView_JumpingAfterWalking_SettlesWhileAirborne()
    {
        LocalPlayer player = CreatePlayer();
        player.Update(Forward, 5 * Frame);
        Assert.NotEqual(Vector3.Zero, BobOffset(player));

        player.Update(Forward with { Jump = true }, 5 * Frame);
        player.Update(Forward, Frame);

        Assert.False(player.State.OnGround);
        Assert.Equal(Vector3.Zero, BobOffset(player));
    }

    [Fact]
    public void ToView_MovingAlongPoolFloor_DoesNotBob()
    {
        VoxelWorld world = TestWorlds.Flat();
        for (int x = 1; x <= 5; x++)
        {
            world.SetBlock(new BlockPosition(x, 1, 8), BlockTypes.Water);
            world.SetBlock(new BlockPosition(x, 2, 8), BlockTypes.Water);
        }

        LocalPlayer player = CreatePlayer(world);
        for (int i = 0; i < 10; i++)
        {
            player.Update(Forward, Frame);
        }

        Assert.True(player.State.OnGround);
        Assert.True(player.State.InLiquid);
        Assert.True(player.State.Position.X > 1.5f);
        Assert.Equal(Vector3.Zero, BobOffset(player));
    }

    [Fact]
    public void ToView_SameTravelAtDifferentFrameCadences_HasSameInterpolatedBob()
    {
        LocalPlayer slow = CreatePlayer();
        LocalPlayer fast = CreatePlayer();
        for (int i = 0; i < 25; i++)
        {
            slow.Update(Forward, Frame);
            fast.Update(Forward, Frame / 2f);
            fast.Update(Forward, Frame / 2f);
        }

        slow.Update(Forward, Frame / 2f);
        fast.Update(Forward, Frame / 2f);

        Vector3 slowOffset = BobOffset(slow);
        Assert.NotEqual(Vector3.Zero, slowOffset);
        Assert.Equal(0f, Vector3.Distance(slowOffset, BobOffset(fast)), 0.0001f);
    }

    private static Vector3[] SampleSteadySprint()
    {
        LocalPlayer player = CreatePlayer();
        player.Update(Forward, Frame);
        player.Update(Idle, Frame);
        for (int i = 0; i < 20; i++)
        {
            player.Update(Forward, Frame);
        }

        Vector3[] offsets = new Vector3[100];
        for (int i = 0; i < offsets.Length; i++)
        {
            player.Update(Forward, Frame / 5f);
            offsets[i] = BobOffset(player);
        }

        Assert.True(player.State.Sprinting);
        return offsets;
    }

    private static Vector3 BobOffset(LocalPlayer player) => player.ToView(70f, 0.1f, 100f).Position - player.EyePosition;
}
