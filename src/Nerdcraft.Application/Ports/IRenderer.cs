// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Ui;
using Nerdcraft.Domain.Physics;

namespace Nerdcraft.Application.Ports;

/// <summary>
/// The seam between the game and a graphics engine. Implementations are called only from the thread
/// that owns the graphics context, never from background workers.
/// </summary>
public interface IRenderer
{
    /// <summary>Viewport width divided by height.</summary>
    float AspectRatio { get; }

    /// <summary>Copies the mesh to the GPU. The caller disposes <paramref name="mesh"/> afterwards.</summary>
    MeshHandle UploadMesh(MeshData mesh);

    /// <summary>Frees the GPU resources behind <paramref name="handle"/>. The handle must not be used afterwards.</summary>
    void ReleaseMesh(MeshHandle handle);

    /// <summary>
    /// Starts a frame: sets up the camera and distance fog, clears the target to <see cref="SkyView.SkyColor"/> and draws the sky.
    /// Call once before any <see cref="DrawMesh"/>.
    /// </summary>
    /// <remarks>
    /// The sky is the stars, at <see cref="SkyView.StarOpacity"/>, which turn with the sun; the sun toward
    /// <see cref="SkyView.SunDirection"/>; and the moon opposite it. It stays centered on the camera and behind every world mesh.
    /// World meshes drawn in the frame are lit per vertex by the larger of the skylight times <see cref="SkyView.Daylight"/> and
    /// the block light (<see cref="MeshData.Light"/>). Surfaces with no light stay dimly visible.
    /// </remarks>
    /// <param name="camera">The view and clip planes for the frame.</param>
    /// <param name="sky">The sky and daylight of the frame.</param>
    /// <param name="fog">Horizontal distances from the camera in world blocks at which world meshes start and finish fading toward <see cref="SkyView.SkyColor"/>.</param>
    void BeginFrame(CameraView camera, SkyView sky, DistanceFog fog);

    /// <summary>Draws an uploaded mesh. Valid only between <see cref="BeginFrame"/> and <see cref="EndFrame"/>.</summary>
    /// <param name="handle">A handle from <see cref="UploadMesh"/>.</param>
    /// <param name="transform">Places the mesh's local coordinates in world space.</param>
    void DrawMesh(MeshHandle handle, Matrix4x4 transform);

    /// <summary>
    /// Draws an uploaded mesh with alpha blending and without writing depth, so what lies behind it shows through.
    /// Valid only between <see cref="BeginFrame"/> and <see cref="EndFrame"/>, and only after every <see cref="DrawMesh"/>
    /// call of the frame. The caller submits translucent meshes from farthest to nearest.
    /// </summary>
    /// <param name="handle">A handle from <see cref="UploadMesh"/>; vertex alpha sets the opacity.</param>
    /// <param name="transform">Places the mesh's local coordinates in world space.</param>
    void DrawTranslucentMesh(MeshHandle handle, Matrix4x4 transform);

    /// <summary>
    /// Draws the twelve edges of a box in world space. Depth-tested, so terrain in front of the box hides it. Valid only
    /// between <see cref="BeginFrame"/> and <see cref="EndFrame"/>, and only after every <see cref="DrawMesh"/> and
    /// <see cref="DrawTranslucentMesh"/> call of the frame, so water does not cover it.
    /// </summary>
    /// <param name="box">The box to outline, in world coordinates.</param>
    /// <param name="color">Line color; alpha sets the opacity.</param>
    void DrawBoxOutline(Aabb box, Color color);

    /// <summary>Finishes the frame and presents it.</summary>
    /// <param name="hud">
    /// When set, draws the heads-up display over the scene and under the overlay and the menu: the crosshair at the center
    /// of the screen when <see cref="HudView.Crosshair"/> is set, each hotbar slot at its pixel bounds, and optional hover
    /// text above the selected slot when <see cref="HudView.HoverText"/> is set with opacity <see cref="HudView.HoverOpacity"/>.
    /// When <see langword="null"/>, draws no HUD.
    /// </param>
    /// <param name="debug">
    /// When set, draws FPS, the camera position, and draw statistics. Includes the targeted block name and the regional biome,
    /// temperature, and moisture when supplied. When <see langword="null"/>, draws no overlay.
    /// </param>
    /// <param name="menu">
    /// When set, draws a menu last, over the scene and the overlay: the scene darkened by <see cref="MenuView.DimAlpha"/>, then each
    /// of <see cref="MenuView.Panels"/> as a translucent dark area, then each label's text centered in its pixel bounds with the
    /// label's size, color, rotation about that center and shadow (an ordinary label wider than its bounds is drawn smaller), and each button at its pixel bounds with its text centered, drawn
    /// smaller when too wide for the button, highlighted when <see cref="MenuButton.Hovered"/> is set and grayed out when <see cref="MenuButton.Enabled"/> is not.
    /// When <see langword="null"/>, draws no menu.
    /// </param>
    void EndFrame(HudView? hud, DebugOverlay? debug, MenuView? menu);
}
