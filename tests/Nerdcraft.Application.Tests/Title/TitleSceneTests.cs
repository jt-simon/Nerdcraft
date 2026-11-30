// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Meshing;
using Nerdcraft.Application.Tests.Support;
using Nerdcraft.Application.Title;
using Nerdcraft.Domain.Blocks;
using Nerdcraft.Domain.World;
using Nerdcraft.Domain.World.Generation;

namespace Nerdcraft.Application.Tests.Title;

public class TitleSceneTests
{
    private readonly TitleScene _scene = new(
        new GameSettings(), new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), new VoxelWorld());

    [Fact]
    public void Camera_OverAWholeTurn_StaysWellAboveTheTerrain()
    {
        DensityTerrainGenerator terrain = new(TitleScene.Seed, TitleScene.Bounds);
        for (int degree = 0; degree < 360; degree++)
        {
            Vector3 eye = _scene.Camera.Position;
            int ground = Math.Max(
                terrain.SurfaceHeight((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Z)), DensityTerrainGenerator.SeaLevel);

            Assert.True(eye.Y - ground > 12f, $"At {degree} degrees the camera at height {eye.Y} is over ground at {ground}.");
            _scene.Update(TitleScene.SecondsPerTurn / 360f);
        }
    }

    [Fact]
    public void Camera_LooksAtASnowyMountain_WhoseTopFitsInTheScene()
    {
        // The seed and the spot the camera circles are only right for one version of the terrain generator.
        DensityTerrainGenerator terrain = new(TitleScene.Seed, TitleScene.Bounds);
        Vector3 target = _scene.Camera.Target;
        BlockId[] blocks = new BlockId[Chunk.Volume];
        int snowy = 0;
        int highest = int.MinValue;

        for (int dz = -48; dz <= 48; dz += 8)
        {
            for (int dx = -48; dx <= 48; dx += 8)
            {
                int x = (int)target.X + dx;
                int z = (int)target.Z + dz;
                BlockPosition top = new(x, terrain.SurfaceHeight(x, z), z);
                terrain.Generate(top.ChunkPosition, blocks);
                snowy += blocks[Chunk.Index(top.LocalX, top.LocalY, top.LocalZ)] == BlockTypes.Snow ? 1 : 0;
                highest = Math.Max(highest, top.Y);
            }
        }

        Assert.True(snowy >= 10, $"Only {snowy} sampled columns around the camera's target are snowy.");
        Assert.InRange(highest, 55, TitleScene.Bounds.MaxY - 1);
    }

    [Fact]
    public void Close_AfterDrawing_ReleasesEveryUploadedMesh()
    {
        FakeRenderer renderer = new();
        for (int frame = 0; frame < 40; frame++)
        {
            _scene.Update(0.016f);
            _scene.Draw(renderer);
        }

        Assert.NotEmpty(renderer.Uploads);

        _scene.Close(renderer);

        Assert.Equal(renderer.Uploads.OrderBy(handle => handle.Id), renderer.Releases.OrderBy(handle => handle.Id));
    }

    [Fact]
    public void Close_AfterStreaming_UnloadsTheLandscape()
    {
        VoxelWorld world = new();
        TitleScene scene = new(new GameSettings(), new InlineChunkWorkQueue(new HalfSlabGenerator(), new CulledChunkMesher()), world);
        FakeRenderer renderer = new();
        for (int frame = 0; frame < 5; frame++)
        {
            scene.Update(0.016f);
        }

        Assert.NotEmpty(world.LoadedChunks);

        scene.Close(renderer);

        Assert.Empty(world.LoadedChunks);
    }
}
