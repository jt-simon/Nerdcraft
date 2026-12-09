// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.Metrics;
using System.Numerics;

using Nerdcraft.Application.Chat;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Ui;
using Nerdcraft.Domain.Physics;

using Raylib_cs;

using Color = Raylib_cs.Color;
using NerdcraftColor = Nerdcraft.Application.Rendering.Color;

namespace Nerdcraft.Rendering.Raylib;

/// <summary>Draws with raylib. Must be created and used on the thread that owns the window.</summary>
public sealed unsafe class RaylibRenderer : IRenderer, IDisposable
{
    private const int TileSize = 16;

    // Full size down to one pixel per tile (log2(TileSize) + 1). Any smaller level would mix neighboring tiles.
    private const int MipLevels = 5;

    // In hundredths of a mip level, as raylib takes it. Negative keeps sharper levels longer; lower values bring shimmer back.
    private const int MipBiasHundredths = -10;

    // Pixels kept clear between a button's text and its left and right edges.
    private const float ButtonTextMargin = 6f;

    private const int StarCount = 600;
    private const int StarSeed = 1;

    // The sky is drawn this fraction of the way to the far plane; sizes below are fractions of that distance.
    private const float SkyDistanceFraction = 0.5f;
    private const float SunHalfSize = 0.07f;
    private const float MoonHalfSize = 0.05f;
    private const float StarHalfSize = 0.0018f;

    // The sun, moon and stars below this height (as a fraction of the sky's radius) are not drawn, so they do not show
    // under the horizon where terrain has not loaded.
    private const float SkyCutoffHeight = -0.15f;

    private const string TerrainVertexShader = """
        #version 330
        in vec3 vertexPosition;
        in vec2 vertexTexCoord;
        in vec4 vertexColor;
        in vec2 vertexTexCoord2;
        uniform mat4 mvp;
        uniform mat4 matModel;
        uniform vec4 fogParameters;
        out vec2 fragTexCoord;
        out vec4 fragColor;
        out vec2 fragLight;
        out vec2 cameraOffset;

        void main()
        {
            vec4 position = vec4(vertexPosition, 1.0);
            gl_Position = mvp * position;
            fragTexCoord = vertexTexCoord;
            fragColor = vertexColor;
            fragLight = vertexTexCoord2;
            cameraOffset = (matModel * position).xz - fogParameters.xy;
        }
        """;

    private const string TerrainFragmentShader = """
        #version 330
        in vec2 fragTexCoord;
        in vec4 fragColor;
        in vec2 fragLight;
        in vec2 cameraOffset;
        uniform sampler2D texture0;
        uniform vec4 colDiffuse;
        uniform vec4 fogParameters;
        uniform vec3 fogColor;
        uniform float daylight;
        out vec4 finalColor;

        void main()
        {
            vec4 surface = texture(texture0, fragTexCoord) * colDiffuse * fragColor;
            // Skylight (x) follows the time of day; block light (y) does not. Unlit surfaces keep a little brightness.
            surface.rgb *= mix(0.15, 1.0, max(fragLight.x * daylight, fragLight.y));
            float distanceSquared = dot(cameraOffset, cameraOffset);
            float fog = smoothstep(fogParameters.z, fogParameters.w, distanceSquared);
            finalColor = vec4(mix(surface.rgb, fogColor, fog), surface.a);
        }
        """;

    private static readonly Meter Metrics = new("Nerdcraft.Raylib");
    private static readonly Histogram<long> UploadBytes = Metrics.CreateHistogram<long>(
        "nerdcraft.mesh.upload.bytes", "By", "Vertex positions, texture coordinates, light, colors and indices sent to the GPU; normals are not uploaded");

    private readonly Dictionary<int, Mesh> _meshes = [];
    private readonly Material _material = Raylib_cs.Raylib.LoadMaterialDefault();
    private readonly TextureAtlas _atlas = BlockPalette.Atlas;
    private readonly Texture2D _atlasTexture;
    private readonly int _fogParametersLocation = -1;
    private readonly int _fogColorLocation;
    private readonly int _daylightLocation;
    private readonly Vector3[] _stars = CreateStars();
    private int _nextId;
    private bool _drawingTranslucent;
    private bool _mipmaps;

    /// <summary>
    /// Builds the texture atlas from a texture pack and makes every block mesh use it. For each name in <see cref="BlockPalette.Atlas"/>
    /// it reads <c>textures/&lt;name&gt;.png</c> from <paramref name="texturePackDirectory"/>, scales it to 16 by 16 pixels if it has another
    /// size, and places it in the tile the atlas assigns. A file that is missing or cannot be read leaves its tile magenta; so do unknown
    /// names. Each such file is reported on standard error, and one message says so if the pack has no <c>textures</c> folder.
    /// The atlas has mipmaps averaged within each tile, down to one pixel per tile, so distant blocks do not pick up
    /// neighboring tiles; <see cref="Mipmaps"/> decides whether they are used.
    /// Uses the default material shader, without fog or day and night lighting, if the terrain shader is unavailable. Must be called on the thread that owns the window,
    /// after the window is created.
    /// </summary>
    /// <param name="texturePackDirectory">The folder of the pack: the one that contains <c>textures</c>.</param>
    /// <param name="mipmaps">The initial value of <see cref="Mipmaps"/>.</param>
    public RaylibRenderer(string texturePackDirectory, bool mipmaps = true)
    {
        if (!Directory.Exists(Path.Combine(texturePackDirectory, "textures")))
        {
            Console.Error.WriteLine($"Texture pack not found: no 'textures' folder in {texturePackDirectory}. Blocks will be magenta.");
        }

        Image atlas = Raylib_cs.Raylib.GenImageColor(TileSize, TileSize * _atlas.TileCount, new Color(255, 0, 255, 255));
        for (int i = 0; i < _atlas.Names.Count; i++)
        {
            string path = Path.Combine(texturePackDirectory, "textures", _atlas.Names[i] + ".png");
            if (!File.Exists(path))
            {
                if (Directory.Exists(Path.Combine(texturePackDirectory, "textures")))
                {
                    Console.Error.WriteLine($"Texture missing: {path}");
                }

                continue;
            }

            Image tile = Raylib_cs.Raylib.LoadImage(path);
            if (!Raylib_cs.Raylib.IsImageValid(tile))
            {
                Console.Error.WriteLine($"Texture unreadable: {path}");
                continue;
            }

            if (tile.Width != TileSize || tile.Height != TileSize)
            {
                Raylib_cs.Raylib.ImageResizeNN(ref tile, TileSize, TileSize);
            }

            Raylib_cs.Raylib.ImageDraw(
                ref atlas,
                tile,
                new Rectangle(0, 0, TileSize, TileSize),
                new Rectangle(0, (i + 1) * TileSize, TileSize, TileSize),
                Color.White);
            Raylib_cs.Raylib.UnloadImage(tile);
        }

        // The levels are always built, so mipmaps can be switched while running.
        AddTileSafeMipmaps(ref atlas);
        _atlasTexture = Raylib_cs.Raylib.LoadTextureFromImage(atlas);
        Raylib_cs.Raylib.UnloadImage(atlas);
        Mipmaps = mipmaps;

        Raylib_cs.Raylib.SetMaterialTexture(ref _material, MaterialMapIndex.Albedo, _atlasTexture);

        Shader shader = Raylib_cs.Raylib.LoadShaderFromMemory(TerrainVertexShader, TerrainFragmentShader);
        // Raylib can return its default shader on failure.
        if (Raylib_cs.Raylib.IsShaderValid(shader) && shader.Id != Rlgl.GetShaderIdDefault())
        {
            int parametersLocation = Raylib_cs.Raylib.GetShaderLocation(shader, "fogParameters");
            int colorLocation = Raylib_cs.Raylib.GetShaderLocation(shader, "fogColor");
            int daylightLocation = Raylib_cs.Raylib.GetShaderLocation(shader, "daylight");
            if (parametersLocation >= 0 && colorLocation >= 0 && daylightLocation >= 0)
            {
                _material.Shader = shader;
                _fogParametersLocation = parametersLocation;
                _fogColorLocation = colorLocation;
                _daylightLocation = daylightLocation;
                return;
            }

            Raylib_cs.Raylib.UnloadShader(shader);
        }

        Console.Error.WriteLine("Terrain shader unavailable. Drawing without distance fog or day and night lighting.");
    }

    /// <summary>
    /// Whether distant blocks are sampled from mipmaps, which reduces shimmer but softens them; otherwise the atlas is
    /// point-sampled at full size. Nearby blocks are pixel-sharp either way. Set it only on the window's thread.
    /// </summary>
    public bool Mipmaps
    {
        get => _mipmaps;
        set
        {
            _mipmaps = value;

            // Raylib limits sampling to the uploaded levels. Both filters are set because loading a mipmapped texture
            // selects linear ones.
            Rlgl.TextureParameters(_atlasTexture.Id, Rlgl.TEXTURE_MAG_FILTER, Rlgl.TEXTURE_FILTER_NEAREST);
            Rlgl.TextureParameters(
                _atlasTexture.Id, Rlgl.TEXTURE_MIN_FILTER, value ? Rlgl.TEXTURE_FILTER_NEAREST_MIP_LINEAR : Rlgl.TEXTURE_FILTER_NEAREST);
            Rlgl.TextureParameters(_atlasTexture.Id, Rlgl.TEXTURE_MIPMAP_BIAS_RATIO, value ? MipBiasHundredths : 0);
        }
    }

    /// <inheritdoc/>
    public float AspectRatio
        => Raylib_cs.Raylib.GetRenderWidth() / (float)Math.Max(1, Raylib_cs.Raylib.GetRenderHeight());

    /// <inheritdoc/>
    /// <remarks>
    /// Retains only the index data on the CPU after upload; the vertex data lives on the GPU. Texture coordinates address the atlas
    /// of <see cref="BlockPalette.Atlas"/>; vertex colors tint the texture. Light levels are uploaded as the second texture
    /// coordinates, scaled to 0..1. Normals are not uploaded:
    /// the terrain shader does not read them, so they would only cost video memory and upload time.
    /// </remarks>
    public MeshHandle UploadMesh(MeshData data)
    {
        Mesh mesh = default;
        mesh.VertexCount = data.VertexCount;
        mesh.TriangleCount = data.IndexCount / 3;
        mesh.Vertices = CopyToRaylibMemory(data.Positions);
        mesh.TexCoords = CopyToRaylibMemory(data.TexCoords);
        mesh.Colors = CopyToRaylibMemory(data.Colors);
        mesh.TexCoords2 = CopyLightToRaylibMemory(data.Light);
        mesh.Indices = CopyToRaylibMemory(data.Indices);

        Raylib_cs.Raylib.UploadMesh(ref mesh, false);

        // The GPU now holds the data; drop the large CPU copies (matters on integrated graphics).
        // Indices must stay: DrawMesh draws non-indexed when mesh.Indices is null. UnloadMesh frees them.
        Raylib_cs.Raylib.MemFree(mesh.Vertices);
        Raylib_cs.Raylib.MemFree(mesh.TexCoords);
        Raylib_cs.Raylib.MemFree(mesh.Colors);
        Raylib_cs.Raylib.MemFree(mesh.TexCoords2);
        mesh.Vertices = null;
        mesh.TexCoords = null;
        mesh.Colors = null;
        mesh.TexCoords2 = null;

        int id = ++_nextId;
        _meshes[id] = mesh;
        UploadBytes.Record(((long)data.VertexCount * ((7 * sizeof(float)) + 4)) + ((long)data.IndexCount * sizeof(ushort)));
        return new MeshHandle(id);
    }

    /// <inheritdoc/>
    public void ReleaseMesh(MeshHandle handle)
    {
        if (_meshes.Remove(handle.Id, out Mesh mesh))
        {
            Raylib_cs.Raylib.UnloadMesh(mesh);
        }
    }

    /// <inheritdoc/>
    public void BeginFrame(CameraView camera, SkyView sky, DistanceFog fog)
    {
        NerdcraftColor clearColor = sky.SkyColor;
        Rlgl.SetClipPlanes(camera.NearPlane, camera.FarPlane);
        Raylib_cs.Raylib.BeginDrawing();
        Raylib_cs.Raylib.ClearBackground(new Color(clearColor.R, clearColor.G, clearColor.B, clearColor.A));
        Raylib_cs.Raylib.BeginMode3D(new Camera3D(
            camera.Position, camera.Target, camera.Up, camera.FovYDegrees, CameraProjection.Perspective));

        if (_fogParametersLocation >= 0)
        {
            Vector4 fogParameters = new(camera.Position.X, camera.Position.Z, fog.StartBlocks * fog.StartBlocks, fog.EndBlocks * fog.EndBlocks);
            Vector3 fogColor = new Vector3(clearColor.R, clearColor.G, clearColor.B) / 255f;
            Raylib_cs.Raylib.SetShaderValue(_material.Shader, _fogParametersLocation, fogParameters, ShaderUniformDataType.Vec4);
            Raylib_cs.Raylib.SetShaderValue(_material.Shader, _fogColorLocation, fogColor, ShaderUniformDataType.Vec3);
            Raylib_cs.Raylib.SetShaderValue(_material.Shader, _daylightLocation, sky.Daylight, ShaderUniformDataType.Float);
        }

        DrawSky(camera, sky);
    }

    // Drawn around the camera without writing depth, before any world mesh, so everything in the world covers it.
    private void DrawSky(CameraView camera, SkyView sky)
    {
        float distance = camera.FarPlane * SkyDistanceFraction;
        Vector3 sun = sky.SunDirection;
        // The axis the sky turns about: the sun moves in the X/Y plane.
        Vector3 axis = Vector3.UnitZ;
        Matrix4x4 turn = Matrix4x4.CreateRotationZ(MathF.Atan2(sun.Y, sun.X));

        Rlgl.DrawRenderBatchActive();
        Rlgl.DisableDepthMask();
        Rlgl.DisableBackfaceCulling();
        Rlgl.Begin(DrawMode.Quads);

        byte starAlpha = (byte)MathF.Round(sky.StarOpacity * 255f);
        if (starAlpha > 0)
        {
            foreach (Vector3 star in _stars)
            {
                Vector3 direction = Vector3.Transform(star, turn);
                if (direction.Y >= SkyCutoffHeight)
                {
                    Vector3 side = Vector3.Normalize(Vector3.Cross(direction, MathF.Abs(direction.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX));
                    EmitSkySquare(camera.Position, direction, side, distance, StarHalfSize, new Color((byte)255, (byte)255, (byte)255, starAlpha));
                }
            }
        }

        // The sun's square keeps one edge along the axis, which is always at right angles to it and to the moon.
        if (sun.Y >= SkyCutoffHeight)
        {
            EmitSkySquare(camera.Position, sun, axis, distance, SunHalfSize, new Color(255, 244, 180, 255));
        }

        if (-sun.Y >= SkyCutoffHeight)
        {
            EmitSkySquare(camera.Position, -sun, axis, distance, MoonHalfSize, new Color(210, 215, 225, 255));
        }

        Rlgl.End();
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableBackfaceCulling();
        Rlgl.EnableDepthMask();
    }

    // A square facing the eye, centered in the unit direction; side is a unit vector at right angles to it.
    private static void EmitSkySquare(Vector3 eye, Vector3 direction, Vector3 side, float distance, float halfSize, Color color)
    {
        Vector3 center = eye + (direction * distance);
        Vector3 u = side * (halfSize * distance);
        Vector3 v = Vector3.Cross(direction, side) * (halfSize * distance);
        Rlgl.Color4ub(color.R, color.G, color.B, color.A);
        EmitVertex(center - u - v);
        EmitVertex(center + u - v);
        EmitVertex(center + u + v);
        EmitVertex(center - u + v);
    }

    private static void EmitVertex(Vector3 position) => Rlgl.Vertex3f(position.X, position.Y, position.Z);

    // Points spread evenly over the unit sphere. Seeded, so the sky is the same at every launch.
    private static Vector3[] CreateStars()
    {
        Random random = new(StarSeed);
        Vector3[] stars = new Vector3[StarCount];
        for (int i = 0; i < stars.Length; i++)
        {
            float z = (random.NextSingle() * 2f) - 1f;
            float around = random.NextSingle() * MathF.Tau;
            float radius = MathF.Sqrt(1f - (z * z));
            stars[i] = new Vector3(radius * MathF.Cos(around), radius * MathF.Sin(around), z);
        }

        return stars;
    }

    /// <inheritdoc/>
    public void DrawMesh(MeshHandle handle, Matrix4x4 transform)
    {
        EndTranslucentPass();
        DrawNativeMesh(handle, transform);
    }

    /// <inheritdoc/>
    /// <remarks>Disables depth writes across consecutive translucent draws and restores them for opaque drawing or frame end.</remarks>
    public void DrawTranslucentMesh(MeshHandle handle, Matrix4x4 transform)
    {
        if (!_drawingTranslucent)
        {
            Rlgl.DrawRenderBatchActive();
            Rlgl.DisableDepthMask();
            _drawingTranslucent = true;
        }

        DrawNativeMesh(handle, transform);
    }

    // System.Numerics is row-major (translation in M41..M43); raylib expects column-major.
    private void DrawNativeMesh(MeshHandle handle, Matrix4x4 transform)
        => Raylib_cs.Raylib.DrawMesh(_meshes[handle.Id], _material, Matrix4x4.Transpose(transform));

    private void EndTranslucentPass()
    {
        if (_drawingTranslucent)
        {
            Rlgl.DrawRenderBatchActive();
            Rlgl.EnableDepthMask();
            _drawingTranslucent = false;
        }
    }

    /// <inheritdoc/>
    public void DrawBoxOutline(Aabb box, NerdcraftColor color)
    {
        EndTranslucentPass();
        Vector3 size = box.Max - box.Min;
        Raylib_cs.Raylib.DrawCubeWires(
            box.Min + (size * 0.5f), size.X, size.Y, size.Z, new Color(color.R, color.G, color.B, color.A));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Draws two short bars centered on the screen when the HUD's crosshair is set, then the hotbar: each slot a dark box with
    /// a white border (thicker when selected), an inset picture of the block's texture and its count when above one. Draws the FPS counter,
    /// camera position, chunks drawn / meshed, and vertices drawn (in millions) when <paramref name="debug"/> is set. Includes
    /// the targeted block's name and a line with biome, temperature, and moisture when supplied.
    /// When <paramref name="menu"/> is set, darkens the frame by its dim amount, then draws its
    /// panels, each label and each button with its text centered, all in raylib's built-in pixel font. Button text and
    /// ordinary labels too wide for their bounds are drawn smaller, down to 10 pixels.
    /// </remarks>
    public void EndFrame(HudView? hud, DebugOverlay? debug, MenuView? menu)
    {
        EndTranslucentPass();
        Raylib_cs.Raylib.EndMode3D();
        if (hud is { } view)
        {
            DrawHud(view);
        }

        if (debug is { } overlay)
        {
            Vector3 position = overlay.CameraPosition;
            Raylib_cs.Raylib.DrawFPS(10, 10);
            Raylib_cs.Raylib.DrawText(
                $"Pos: {position.X:F1} {position.Y:F1} {position.Z:F1}", 10, 34, 20, Color.White);
            Raylib_cs.Raylib.DrawText(
                $"Chunks: {overlay.Stats.ChunksDrawn} / {overlay.Stats.ChunksMeshed}  Verts: {overlay.Stats.VerticesDrawn / 1_000_000d:F2}M",
                10, 58, 20, Color.White);
            if (overlay.TargetBlock is { } target)
            {
                Raylib_cs.Raylib.DrawText($"Looking at: {target}", 10, 82, 20, Color.White);
            }

            if (overlay.Biome is { } biome)
            {
                Raylib_cs.Raylib.DrawText(
                    $"Biome {biome.Biome} | Temp {biome.Temperature:F2} | Moisture {biome.Moisture:F2}",
                    10, overlay.TargetBlock is null ? 82 : 106, 20, Color.White);
            }
        }

        if (menu is { } open)
        {
            DrawMenu(open);
        }

        Raylib_cs.Raylib.EndDrawing();
    }

    private static void DrawMenu(MenuView menu)
    {
        Raylib_cs.Raylib.DrawRectangle(
            0, 0, Raylib_cs.Raylib.GetScreenWidth(), Raylib_cs.Raylib.GetScreenHeight(), new Color((byte)0, (byte)0, (byte)0, menu.DimAlpha));
        foreach (UiRect panel in menu.Panels ?? [])
        {
            Raylib_cs.Raylib.DrawRectangle(
                (int)panel.X, (int)panel.Y, (int)panel.Width, (int)panel.Height, new Color(0, 0, 0, 105));
        }

        foreach (MenuLabel label in menu.Labels)
        {
            DrawLabel(label);
        }

        foreach (MenuButton button in menu.Buttons)
        {
            int x = (int)button.Bounds.X;
            int y = (int)button.Bounds.Y;
            int width = (int)button.Bounds.Width;
            int height = (int)button.Bounds.Height;
            Color fill = !button.Enabled ? new Color(45, 45, 45, 255)
                : button.Hovered ? new Color(110, 110, 110, 255)
                : new Color(70, 70, 70, 255);
            Color ink = button.Enabled ? Color.White : new Color(120, 120, 120, 255);
            Raylib_cs.Raylib.DrawRectangle(x, y, width, height, fill);
            Raylib_cs.Raylib.DrawRectangleLines(x, y, width, height, ink);
            // A text field's contents can be wider than the button, so they are shrunk to fit inside its border.
            DrawCenteredText(button.Label, button.Bounds, ink, FitFontSize(button.Label, button.Bounds.Width - (2 * ButtonTextMargin)));
        }
    }

    // Places text by its center, so it can turn about it and change size smoothly.
    private static void DrawLabel(MenuLabel label)
    {
        Color ink = label.Color is { } color ? new Color(color.R, color.G, color.B, color.A) : Color.White;
        if (label.FontSize == MenuLabel.DefaultFontSize && label.RotationDegrees == 0f && !label.Shadow)
        {
            // Whole pixels, which keeps small text sharp. Text too wide for its bounds, such as a long world name, is shrunk.
            DrawCenteredText(label.Text, label.Bounds, ink, FitFontSize(label.Text, label.Bounds.Width));
            return;
        }

        Font font = Raylib_cs.Raylib.GetFontDefault();
        float spacing = label.FontSize / 10f; // As DrawText spaces the built-in font.
        Vector2 half = Raylib_cs.Raylib.MeasureTextEx(font, label.Text, label.FontSize, spacing) / 2f;
        Vector2 center = new(label.Bounds.X + (label.Bounds.Width / 2f), label.Bounds.Y + (label.Bounds.Height / 2f));
        if (label.Shadow)
        {
            Vector2 offset = new(MathF.Max(1f, MathF.Round(label.FontSize / 14f)));
            Color shade = new((byte)20, (byte)20, (byte)30, (byte)(ink.A * 3 / 4));
            Raylib_cs.Raylib.DrawTextPro(
                font, label.Text, center + offset, half, label.RotationDegrees, label.FontSize, spacing, shade);
        }

        Raylib_cs.Raylib.DrawTextPro(font, label.Text, center, half, label.RotationDegrees, label.FontSize, spacing, ink);
    }

    // The largest size up to the ordinary one at which the text fits the width, down to raylib's smallest, 10 pixels.
    private static int FitFontSize(string text, float width)
    {
        int size = (int)MenuLabel.DefaultFontSize;
        while (size > 10 && Raylib_cs.Raylib.MeasureText(text, size) > width)
        {
            size--;
        }

        return size;
    }

    private static void DrawCenteredText(string text, UiRect bounds, Color color, int fontSize = (int)MenuLabel.DefaultFontSize)
    {
        int x = (int)bounds.X + (((int)bounds.Width - Raylib_cs.Raylib.MeasureText(text, fontSize)) / 2);
        int y = (int)bounds.Y + (((int)bounds.Height - fontSize) / 2);
        Raylib_cs.Raylib.DrawText(text, x, y, fontSize, color);
    }

    private void DrawHud(HudView hud)
    {
        if (hud.Crosshair)
        {
            int centerX = Raylib_cs.Raylib.GetScreenWidth() / 2;
            int centerY = Raylib_cs.Raylib.GetScreenHeight() / 2;
            Color crosshairColor = new(255, 255, 255, 200);
            Raylib_cs.Raylib.DrawRectangle(centerX - 1, centerY - 8, 2, 16, crosshairColor);
            Raylib_cs.Raylib.DrawRectangle(centerX - 8, centerY - 1, 16, 2, crosshairColor);
        }

        TextureAtlas atlas = _atlas;
        foreach (HotbarSlotView slot in hud.Hotbar)
        {
            int x = (int)slot.Bounds.X;
            int y = (int)slot.Bounds.Y;
            int width = (int)slot.Bounds.Width;
            int height = (int)slot.Bounds.Height;
            Raylib_cs.Raylib.DrawRectangle(x, y, width, height, new Color(0, 0, 0, 120));
            if (slot.Icon is { } icon)
            {
                Raylib_cs.Raylib.DrawTexturePro(
                    _atlasTexture,
                    new Rectangle(0, atlas.IndexOf(icon) * TileSize, TileSize, TileSize),
                    new Rectangle(x + 8, y + 8, width - 16, height - 16),
                    Vector2.Zero,
                    0f,
                    Color.White);
            }

            Raylib_cs.Raylib.DrawRectangleLines(x, y, width, height, Color.White);
            if (slot.Selected)
            {
                Raylib_cs.Raylib.DrawRectangleLines(x - 1, y - 1, width + 2, height + 2, Color.White);
                Raylib_cs.Raylib.DrawRectangleLines(x + 1, y + 1, width - 2, height - 2, Color.White);
            }

            if (slot.Count > 1)
            {
                string count = slot.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Raylib_cs.Raylib.DrawText(count, x + width - Raylib_cs.Raylib.MeasureText(count, 20) - 3, y + height - 22, 20, Color.White);
            }
        }

        if (hud.HoverText is { } hoverText && hud.HoverOpacity > 0f)
        {
            foreach (HotbarSlotView slot in hud.Hotbar)
            {
                if (slot.Selected)
                {
                    DrawHoverText(hoverText, slot.Bounds, hud.HoverOpacity);
                    break;
                }
            }
        }

        if (hud.Chat is { } chat)
        {
            DrawChat(chat, hud.Hotbar.Count > 0 ? hud.Hotbar[0].Bounds.Y : Raylib_cs.Raylib.GetScreenHeight());
        }
    }

    // Bottom left, above the hotbar and the hover text so neither is covered: the log's lines, newest at the bottom, each wrapped to
    // the panel, then the line being typed on a darker band. Text is clipped to the panel.
    private static void DrawChat(ChatView chat, float hotbarTop)
    {
        const int FontSize = 20;
        const int LineHeight = 24;
        const int Margin = 10;
        const int Padding = 6;
        const int HoverTextClearance = 36; // The hover text above the hotbar is 24 high, with gaps.
        int width = Math.Min(640, Raylib_cs.Raylib.GetScreenWidth() - (2 * Margin));
        int draftTop = (int)hotbarTop - HoverTextClearance - LineHeight;
        int y = draftTop - 4;
        Raylib_cs.Raylib.BeginScissorMode(Margin, 0, width, Raylib_cs.Raylib.GetScreenHeight());

        for (int i = chat.Lines.Count - 1; i >= 0 && y > 0; i--)
        {
            ChatLineView line = chat.Lines[i];
            List<string> rows = Wrap(line.Text, width - (2 * Padding), FontSize);
            y -= rows.Count * LineHeight;
            byte alpha = (byte)MathF.Round(line.Opacity * 255f);
            Color color = line.Kind switch
            {
                ChatMessageKind.Error => new Color((byte)255, (byte)110, (byte)110, alpha),
                ChatMessageKind.Info => new Color((byte)255, (byte)255, (byte)150, alpha),
                _ => new Color((byte)255, (byte)255, (byte)255, alpha),
            };
            for (int row = 0; row < rows.Count; row++)
            {
                int rowTop = y + (row * LineHeight);
                Raylib_cs.Raylib.DrawRectangle(Margin, rowTop, width, LineHeight, new Color((byte)0, (byte)0, (byte)0, (byte)(alpha * 100 / 255)));
                Raylib_cs.Raylib.DrawText(rows[row], Margin + Padding, rowTop + 2, FontSize, color);
            }
        }

        if (chat.Draft is { } draft)
        {
            Raylib_cs.Raylib.DrawRectangle(Margin, draftTop, width, LineHeight, new Color((byte)0, (byte)0, (byte)0, (byte)160));

            // A line wider than the panel shows its end, where the typing happens.
            string shown = draft + "_";
            while (shown.Length > 1 && Raylib_cs.Raylib.MeasureText(shown, FontSize) > width - (2 * Padding))
            {
                shown = shown[1..];
            }

            Raylib_cs.Raylib.DrawText(shown, Margin + Padding, draftTop + 2, FontSize, Color.White);
        }

        Raylib_cs.Raylib.EndScissorMode();
    }

    // Breaks text into rows no wider than maxWidth pixels, at spaces where it can and inside a word that is wider than a row.
    private static List<string> Wrap(string text, int maxWidth, int fontSize)
    {
        List<string> rows = [];
        string current = string.Empty;
        foreach (string word in text.Split(' '))
        {
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (Raylib_cs.Raylib.MeasureText(candidate, fontSize) <= maxWidth)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
            {
                rows.Add(current);
            }

            string rest = word;
            while (rest.Length > 1 && Raylib_cs.Raylib.MeasureText(rest, fontSize) > maxWidth)
            {
                int cut = rest.Length - 1;
                while (cut > 1 && Raylib_cs.Raylib.MeasureText(rest[..cut], fontSize) > maxWidth)
                {
                    cut--;
                }

                rows.Add(rest[..cut]);
                rest = rest[cut..];
            }

            current = rest;
        }

        rows.Add(current);
        return rows;
    }

    // Centered above the slot, with a one-pixel black shadow.
    private static void DrawHoverText(string text, UiRect slot, float opacity)
    {
        const int FontSize = 24;
        const int Gap = 4;
        int x = (int)(slot.X + (slot.Width / 2f)) - (Raylib_cs.Raylib.MeasureText(text, FontSize) / 2);
        int y = (int)slot.Y - FontSize - Gap;
        byte alpha = (byte)MathF.Round(opacity * 255f);

        Raylib_cs.Raylib.DrawText(text, x + 1, y + 1, FontSize, new Color((byte)0, (byte)0, (byte)0, alpha));
        Raylib_cs.Raylib.DrawText(text, x, y, FontSize, new Color((byte)255, (byte)255, (byte)255, alpha));
    }

    /// <summary>On the graphics thread, unloads remaining meshes and the shared material, including its atlas texture and any custom shader.</summary>
    public void Dispose()
    {
        foreach (Mesh mesh in _meshes.Values)
        {
            Raylib_cs.Raylib.UnloadMesh(mesh);
        }

        _meshes.Clear();
        Raylib_cs.Raylib.UnloadMaterial(_material);
    }

    // Replaces the RGBA8 strip's pixels with MipLevels levels stored back to back, each a 2x2 box average of the one before.
    // Tiles start on multiples of TileSize, so no box crosses a tile edge. Raylib's ImageMipmaps resizes with a wider
    // filter that can. UnloadImage frees the buffer, so it comes from raylib's allocator.
    private static void AddTileSafeMipmaps(ref Image atlas)
    {
        int totalBytes = 0;
        for (int level = 0; level < MipLevels; level++)
        {
            totalBytes += (atlas.Width >> level) * (atlas.Height >> level) * 4;
        }

        byte* data = (byte*)Raylib_cs.Raylib.MemAlloc((uint)totalBytes);
        int baseBytes = atlas.Width * atlas.Height * 4;
        new ReadOnlySpan<byte>(atlas.Data, baseBytes).CopyTo(new Span<byte>(data, baseBytes));

        byte* source = data;
        for (int level = 1; level < MipLevels; level++)
        {
            int sourceStride = (atlas.Width >> (level - 1)) * 4;
            int width = atlas.Width >> level;
            int height = atlas.Height >> level;
            byte* destination = source + (sourceStride * (atlas.Height >> (level - 1)));
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    byte* box = source + (2 * y * sourceStride) + (2 * x * 4);
                    for (int channel = 0; channel < 4; channel++)
                    {
                        int sum = box[channel] + box[channel + 4] + box[channel + sourceStride] + box[channel + sourceStride + 4];
                        destination[(((y * width) + x) * 4) + channel] = (byte)((sum + 2) / 4);
                    }
                }
            }

            source = destination;
        }

        Raylib_cs.Raylib.MemFree(atlas.Data);
        atlas.Data = data;
        atlas.Mipmaps = MipLevels;
    }

    private static float* CopyLightToRaylibMemory(ReadOnlySpan<byte> light)
    {
        float* destination = (float*)Raylib_cs.Raylib.MemAlloc((uint)(light.Length * sizeof(float)));
        for (int i = 0; i < light.Length; i++)
        {
            destination[i] = light[i] / (float)MeshData.MaxLightLevel;
        }

        return destination;
    }

    // Raylib frees mesh memory with its own allocator, so buffers must come from it.
    private static T* CopyToRaylibMemory<T>(ReadOnlySpan<T> source)
        where T : unmanaged
    {
        T* destination = (T*)Raylib_cs.Raylib.MemAlloc((uint)(source.Length * sizeof(T)));
        source.CopyTo(new Span<T>(destination, source.Length));
        return destination;
    }
}
