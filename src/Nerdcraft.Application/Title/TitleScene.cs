// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Meshing;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Streaming;
using Nerdcraft.Domain.World;
using Nerdcraft.Domain.World.Generation;

namespace Nerdcraft.Application.Title;

/// <summary>
/// The landscape behind the title screen: real generated terrain with the camera slowly circling a snowy mountain. It is never
/// saved. Use it on the thread that draws; call <see cref="Close"/> before another scene takes over the renderer.
/// </summary>
public sealed class TitleScene : IAsyncDisposable
{
    /// <summary>The terrain seed of the landscape.</summary>
    public const int Seed = 56;

    /// <summary>How long the camera takes to circle once, in seconds.</summary>
    public const float SecondsPerTurn = 240f;

    /// <summary>The vertical extent of the landscape; narrower than a game world's, so it loads quickly.</summary>
    public static readonly WorldBounds Bounds = new(-16, 95);

    // The mountain the camera circles. Chunks stream around this fixed point, so they load only once.
    private static readonly Vector3 Center = new(-576f, 0f, -576f);

    private const float OrbitRadius = 85f;
    private const float EyeHeight = 72f;
    private const float LookAtHeight = 30f;
    private const float FovYDegrees = 70f;
    private const float StartAngle = 3f * MathF.PI / 2f;

    // The least keeps the whole orbit inside loaded terrain; the most keeps the screen quick to load.
    private const int MinRenderDistance = 9;
    private const int MaxRenderDistance = 10;

    private readonly ChunkStreamer _streamer;
    private readonly IAsyncDisposable? _workQueue;
    private readonly float _farPlane;
    private readonly DistanceFog _fog;
    private float _angle = StartAngle;
    private Task? _shutdown;

    /// <summary>Creates the scene over the given work queue and an empty world.</summary>
    /// <param name="settings">
    /// Supplies the streaming budgets and the render distance, which is kept between 9 and 10 chunks. Its seed and world bounds are
    /// not used.
    /// </param>
    /// <param name="workQueue">
    /// Generates and meshes chunks; it should generate the terrain of <see cref="Seed"/> within <see cref="Bounds"/>. When it is
    /// <see cref="IAsyncDisposable"/>, the scene disposes it.
    /// </param>
    /// <param name="world">An empty world to stream into.</param>
    public TitleScene(GameSettings settings, IChunkWorkQueue workQueue, VoxelWorld world)
    {
        GameSettings scene = SceneSettings(settings);
        _workQueue = workQueue as IAsyncDisposable;
        _streamer = new ChunkStreamer(world, workQueue, scene);
        (_farPlane, _fog) = NerdcraftGame.ViewDistance(scene.RenderDistance);
    }

    /// <summary>Creates the scene with the default wiring: heightmap terrain, culled meshing, and a threaded <see cref="ChunkPipeline"/>.</summary>
    /// <param name="settings">As for the constructor; also supplies the number of workers.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value in <paramref name="settings"/> is out of range.</exception>
    public static TitleScene Create(GameSettings settings)
    {
        settings.Validate();
        ChunkPipeline pipeline = new(new HeightmapTerrainGenerator(Seed, Bounds), new CulledChunkMesher(), settings.WorkerCount, Bounds);
        return new TitleScene(settings, pipeline, new VoxelWorld());
    }

    /// <summary>The camera as it is now.</summary>
    public CameraView Camera
    {
        get
        {
            Vector3 eye = Center + new Vector3(OrbitRadius * MathF.Cos(_angle), EyeHeight, OrbitRadius * MathF.Sin(_angle));
            return new CameraView(eye, Center + new Vector3(0f, LookAtHeight, 0f), Vector3.UnitY, FovYDegrees, 0.1f, _farPlane);
        }
    }

    /// <summary>Moves the camera along its circle and streams in the landscape. Makes no renderer calls. Does nothing once closed.</summary>
    /// <param name="deltaSeconds">Time since the previous frame, in seconds.</param>
    public void Update(float deltaSeconds)
    {
        if (_shutdown is not null)
        {
            return;
        }

        _angle = (_angle + (deltaSeconds * MathF.Tau / SecondsPerTurn)) % MathF.Tau;
        _streamer.Update(Center);
    }

    /// <summary>
    /// Uploads finished meshes, begins a frame and draws the landscape. The caller ends the frame. Must run on the graphics thread,
    /// before <see cref="Close"/>.
    /// </summary>
    /// <param name="renderer">The renderer to draw with.</param>
    /// <exception cref="InvalidOperationException">The scene is closed.</exception>
    public void Draw(IRenderer renderer)
    {
        if (_shutdown is not null)
        {
            throw new InvalidOperationException("The title scene is closed.");
        }

        _streamer.UploadCompleted(renderer);
        CameraView camera = Camera;
        renderer.BeginFrame(camera, NerdcraftGame.SkyColor, _fog);
        Frustum frustum = Frustum.FromViewProjection(camera.CreateViewProjection(renderer.AspectRatio));
        _streamer.Draw(renderer, frustum, camera.Position, countMeshedChunks: false);
    }

    /// <summary>
    /// Frees every mesh the scene uploaded, unloads the landscape from its world so its blocks can be collected, and starts
    /// stopping its workers, without waiting for them; <see cref="DisposeAsync"/> does. Must run on the graphics thread, outside a frame. Safe to call more than once.
    /// </summary>
    /// <param name="renderer">The renderer the scene was drawn with.</param>
    public void Close(IRenderer renderer)
    {
        if (_shutdown is not null)
        {
            return;
        }

        _streamer.ReleaseAll(renderer);
        _shutdown = StopWorkersAsync();
    }

    /// <summary>
    /// Waits for the workers to stop, stopping them first if the scene was not closed. Makes no renderer calls, so a scene that was
    /// not closed relies on the renderer's own disposal to free its meshes.
    /// </summary>
    /// <exception cref="Exception">Rethrows a failure of the work queue's disposal.</exception>
    public async ValueTask DisposeAsync()
    {
        if (_shutdown is null)
        {
            _streamer.DiscardStagedMesh();
            _shutdown = StopWorkersAsync();
        }

        await _shutdown;
    }

    private static GameSettings SceneSettings(GameSettings settings)
        => settings with
        {
            Bounds = Bounds,
            RenderDistance = Math.Clamp(settings.RenderDistance, MinRenderDistance, MaxRenderDistance),
        };

    private Task StopWorkersAsync() => _workQueue?.DisposeAsync().AsTask() ?? Task.CompletedTask;
}
