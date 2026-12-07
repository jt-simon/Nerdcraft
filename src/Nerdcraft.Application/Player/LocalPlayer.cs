// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Input;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Domain.Entities;
using Nerdcraft.Domain.Physics;
using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Player;

/// <summary>
/// The player this game instance controls. It turns per-frame <see cref="InputState"/> into <see cref="PlayerCommand"/>s
/// and runs <see cref="PlayerMovement.Tick"/> at a fixed <see cref="PlayerMovement.TicksPerSecond"/>, whatever the frame rate.
/// Look follows the pointer every frame; the eye position is interpolated between ticks so motion stays smooth.
/// </summary>
public sealed class LocalPlayer
{
    /// <summary>Largest allowed pitch in either direction, just short of straight up or down.</summary>
    public const float MaxPitchDegrees = 89f;

    /// <summary>How far, in blocks, the player can target a block.</summary>
    public const float ReachBlocks = BlockInteraction.ReachBlocks;

    private const float DefaultDegreesPerPixel = 0.1f;
    private const float DoubleTapSeconds = 0.3f;
    private const int MaxTicksPerFrame = 5;
    private const float TickSeconds = 1f / PlayerMovement.TicksPerSecond;
    private const float BobCycleBlocks = 2.8f;
    private const float WalkBlocksPerTick = 0.22f;
    private const float MaxBobStrength = 1.3f;
    private const float BobStrengthStep = 1f / 3f;
    private const float BobSwayBlocks = 0.025f;
    private const float BobDipBlocks = 0.035f;
    private const float SprintBobBlendStep = 1f / 3f;
    private const float SprintBobDipLag = MathF.Tau / 12f;
    private const float SprintBobDipScale = 0.85f;
    private const float SprintBobSwayScale = 0.80f;

    private readonly VoxelWorld _world;
    private readonly WorldBounds _bounds;
    private readonly PlayerAbilities _abilities;
    private bool _viewBobbing = true;
    private float _degreesPerPixel = DefaultDegreesPerPixel;
    private bool _invertMouseY;

    private PlayerState _previous;
    private PlayerState _current;
    private float _yawDegrees;
    private float _pitchDegrees;
    private float _tickLeftoverSeconds;
    private float _previousBobPhase;
    private float _bobPhase;
    private float _previousBobStrength;
    private float _bobStrength;
    private float _previousSprintBobBlend;
    private float _sprintBobBlend;
    private Vector3 _bobOffset;

    private Vector2 _move;
    private bool _jumpHeld;
    private bool _sneak;
    private bool _forwardHeld;
    private float _secondsSinceForwardPress = float.PositiveInfinity;

    // Requests made on a frame without a tick are kept until a tick acts on them, so none are lost.
    private bool _jumpTapped;
    private bool _sprintRequested;
    private bool _toggleFly;
    private bool _toggleNoclip;

    /// <summary>Creates a player standing, or falling, in <paramref name="world"/>.</summary>
    /// <param name="initial">Where the player starts; its yaw and pitch are the starting look direction.</param>
    /// <param name="world">The world to move through. Read only; use it from the thread that owns it.</param>
    /// <param name="bounds">The world's vertical extent.</param>
    /// <param name="abilities">What the player may do.</param>
    public LocalPlayer(PlayerState initial, VoxelWorld world, WorldBounds bounds, PlayerAbilities abilities)
    {
        _previous = initial;
        _current = initial;
        _world = world;
        _bounds = bounds;
        _abilities = abilities;
        _yawDegrees = initial.YawDegrees;
        _pitchDegrees = Math.Clamp(initial.PitchDegrees, -MaxPitchDegrees, MaxPitchDegrees);
    }

    /// <summary>The player as of the latest movement tick.</summary>
    public PlayerState State => _current;

    /// <summary>Yaw 0 looks toward -Z; positive yaw turns right.</summary>
    public float YawDegrees => _yawDegrees;

    /// <summary>Look elevation in degrees; positive looks up, within ±<see cref="MaxPitchDegrees"/>.</summary>
    public float PitchDegrees => _pitchDegrees;

    /// <summary>Unit vector in the direction the player is looking.</summary>
    public Vector3 Forward
    {
        get
        {
            float yaw = _yawDegrees * (MathF.PI / 180f);
            float pitch = _pitchDegrees * (MathF.PI / 180f);
            float horizontal = MathF.Cos(pitch);
            return new Vector3(MathF.Sin(yaw) * horizontal, MathF.Sin(pitch), -MathF.Cos(yaw) * horizontal);
        }
    }

    /// <summary>Unbobbed eye position in world space, interpolated between the last two movement ticks.</summary>
    public Vector3 EyePosition
        => Vector3.Lerp(_previous.EyePosition, _current.EyePosition, TickFraction);

    internal Vector3 ViewEyePosition => EyePosition + _bobOffset;

    internal void ApplySettings(bool viewBobbing, float degreesPerPixel, bool invertMouseY)
    {
        _degreesPerPixel = degreesPerPixel;
        _invertMouseY = invertMouseY;
        _viewBobbing = viewBobbing;
        if (!viewBobbing)
        {
            // Settle at once; nothing updates the bob while it is off.
            _previousBobPhase = _bobPhase = 0f;
            _previousBobStrength = _bobStrength = 0f;
            _previousSprintBobBlend = _sprintBobBlend = 0f;
            _bobOffset = Vector3.Zero;
        }
    }

    private float TickFraction => Math.Clamp(_tickLeftoverSeconds / TickSeconds, 0f, 1f);

    /// <summary>
    /// Applies look immediately, then runs as many movement ticks as <paramref name="deltaSeconds"/> allows (at most five;
    /// time beyond that is dropped). A jump tapped between two ticks still counts, and toggle and sprint requests wait for a tick that can act on them.
    /// Tapping forward twice within 0.3 s requests sprinting.
    /// </summary>
    /// <param name="input">This frame's input.</param>
    /// <param name="deltaSeconds">Time since the previous frame, in seconds.</param>
    public void Update(InputState input, float deltaSeconds)
    {
        _yawDegrees = (_yawDegrees + (input.LookDelta.X * _degreesPerPixel)) % 360f;
        // Pointer Y grows downward, so by default moving the mouse up raises the view.
        float pointerUp = _invertMouseY ? input.LookDelta.Y : -input.LookDelta.Y;
        _pitchDegrees = Math.Clamp(_pitchDegrees + (pointerUp * _degreesPerPixel), -MaxPitchDegrees, MaxPitchDegrees);

        _secondsSinceForwardPress += deltaSeconds;
        bool forward = input.Move.Y > 0f;
        if (forward && !_forwardHeld)
        {
            _sprintRequested |= _secondsSinceForwardPress <= DoubleTapSeconds;
            _secondsSinceForwardPress = 0f;
        }

        _forwardHeld = forward;
        _toggleFly |= input.ToggleFly;
        _toggleNoclip |= input.ToggleNoclip;
        _move = input.Move;
        _jumpHeld = input.Jump;
        _jumpTapped |= input.Jump;
        _sneak = input.Sneak;

        _tickLeftoverSeconds += deltaSeconds;
        int ticks = 0;
        while (_tickLeftoverSeconds >= TickSeconds && ticks < MaxTicksPerFrame)
        {
            Tick();
            _tickLeftoverSeconds -= TickSeconds;
            ticks++;
        }

        _tickLeftoverSeconds = Math.Min(_tickLeftoverSeconds, TickSeconds);
        if (_viewBobbing)
        {
            UpdateBobOffset();
        }
    }

    /// <summary>
    /// Moves the player at once, without interpolating from where they were. Velocity is cleared and the look direction is kept.
    /// Like at the start of a game, the player then holds still until the chunk holding their feet has loaded.
    /// </summary>
    /// <param name="feet">The new position of the player's feet. The caller checks it against the world's bounds.</param>
    public void Teleport(Vector3 feet)
    {
        _current = _current with { Position = feet, Velocity = Vector3.Zero, OnGround = false };
        _previous = _current;
    }

    /// <summary>
    /// Forgets held keys, the double-tap timer and any request still waiting for a tick, so input from before a pause can't act
    /// after it. Look direction and position are kept.
    /// </summary>
    public void ClearPendingInput()
    {
        _move = Vector2.Zero;
        _jumpHeld = false;
        _sneak = false;
        _forwardHeld = false;
        _secondsSinceForwardPress = float.PositiveInfinity;
        _jumpTapped = false;
        _sprintRequested = false;
        _toggleFly = false;
        _toggleNoclip = false;
    }

    /// <summary>Builds the view from the current look direction, interpolated eye position, and grounded movement bob when enabled.</summary>
    public CameraView ToView(float fovYDegrees, float nearPlane, float farPlane)
    {
        Vector3 eye = ViewEyePosition;
        return new CameraView(eye, eye + Forward, Vector3.UnitY, fovYDegrees, nearPlane, farPlane);
    }

    /// <summary>
    /// The solid block the player is looking at within <see cref="ReachBlocks"/>, or <see langword="null"/> when there is none.
    /// Water is looked through, and the block the eye is in is ignored, so in noclip inside terrain the target is the block
    /// ahead, not the one around the camera. The ray uses the same eye position and direction as <see cref="ToView"/>, including
    /// grounded movement bob.
    /// </summary>
    public RaycastHit? Target() => VoxelRaycast.Cast(_world, ViewEyePosition, Forward, ReachBlocks, ignoreStartBlock: true);

    private void Tick()
    {
        PlayerCommand command = new(
            _move, _yawDegrees, _pitchDegrees, _jumpHeld || _jumpTapped, _sneak, _sprintRequested, _toggleFly, _toggleNoclip);
        _jumpTapped = false;

        // While the chunk under the player is missing the tick ignores the command, so keep the one-tick requests for later.
        if (PlayerMovement.IsReady(_current, _world, _bounds))
        {
            _sprintRequested = false;
            _toggleFly = false;
            _toggleNoclip = false;
        }

        _previous = _current;
        _current = PlayerMovement.Tick(_current, command, _world, _bounds, _abilities);

        if (_viewBobbing)
        {
            TickBob();
        }
    }

    private void TickBob()
    {
        _previousBobPhase = _bobPhase;
        _previousBobStrength = _bobStrength;
        _previousSprintBobBlend = _sprintBobBlend;
        float travel = 0f;
        if (_previous.OnGround && _current.OnGround
            && !_previous.InLiquid && !_current.InLiquid && !_previous.Flying && !_current.Flying)
        {
            Vector3 displacement = _current.Position - _previous.Position;
            travel = new Vector2(displacement.X, displacement.Z).Length();
            _bobPhase += travel * (MathF.Tau / BobCycleBlocks);
            if (_bobPhase >= MathF.Tau)
            {
                // Wrap both samples together so interpolation still follows the step forward.
                _bobPhase -= MathF.Tau;
                _previousBobPhase -= MathF.Tau;
            }
        }

        float target = MathF.Min(travel / WalkBlocksPerTick, MaxBobStrength);
        _bobStrength = Math.Clamp(target, _bobStrength - BobStrengthStep, _bobStrength + BobStrengthStep);

        float sprintTarget = _current.Sprinting && travel > 0f ? 1f : 0f;
        _sprintBobBlend = Math.Clamp(sprintTarget, _sprintBobBlend - SprintBobBlendStep, _sprintBobBlend + SprintBobBlendStep);
    }

    private void UpdateBobOffset()
    {
        float fraction = TickFraction;
        float strength = float.Lerp(_previousBobStrength, _bobStrength, fraction);
        if (strength == 0f)
        {
            _bobOffset = Vector3.Zero;
            return;
        }

        float phase = float.Lerp(_previousBobPhase, _bobPhase, fraction);
        float sprintBlend = float.Lerp(_previousSprintBobBlend, _sprintBobBlend, fraction);
        float sway = BobSwayBlocks * strength * float.Lerp(1f, SprintBobSwayScale, sprintBlend) * MathF.Sin(phase);
        float dipWave = MathF.Sin(phase - (SprintBobDipLag * sprintBlend));
        float dip = BobDipBlocks * strength * float.Lerp(1f, SprintBobDipScale, sprintBlend) * dipWave * dipWave;
        (float sinYaw, float cosYaw) = MathF.SinCos(_yawDegrees * (MathF.PI / 180f));
        _bobOffset = new Vector3(cosYaw * sway, -dip, sinYaw * sway);
    }
}
