// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

using Nerdcraft.Domain.World;

namespace Nerdcraft.Application.Rendering;

/// <summary>Engine-neutral description of the sky and the daylight for one frame.</summary>
/// <param name="SkyColor">Color of the open sky, which distant world meshes also fade toward.</param>
/// <param name="SunDirection">Unit vector in world space from the viewer toward the sun. The moon is in the opposite direction.</param>
/// <param name="Daylight">How much of the skylight reaches surfaces, from 0 at night to 1 in full day. It does not dim block light.</param>
/// <param name="StarOpacity">How visible the stars are, from 0 (not at all) to 1.</param>
public readonly record struct SkyView(Color SkyColor, Vector3 SunDirection, float Daylight, float StarOpacity)
{
    private static readonly Color DayColor = new(135, 190, 235);
    private static readonly Color NightColor = new(10, 12, 28);
    private static readonly Color HorizonColor = new(230, 130, 80);

    // The strongest the sunrise and sunset color gets, so the sky stays partly blue.
    private const float HorizonStrength = 0.7f;

    /// <summary>The sky at noon, for screens that have no world clock.</summary>
    public static SkyView Noon { get; } = At(new WorldTime(WorldTime.TicksPerDay / 4));

    /// <summary>
    /// The sky at <paramref name="time"/>. The sun rises toward +X, passes straight overhead at noon and sets toward -X.
    /// Daylight and colors change smoothly with the sun's height, and the stars appear as it sinks below the horizon.
    /// </summary>
    /// <param name="time">The world's time.</param>
    public static SkyView At(WorldTime time)
    {
        float angle = time.TimeOfDay * MathF.Tau;
        Vector3 sun = new(MathF.Cos(angle), MathF.Sin(angle), 0f);

        // The sun's height: 1 straight overhead, 0 on the horizon, -1 straight below.
        float height = sun.Y;
        float daylight = SmoothStep(-0.2f, 0.25f, height);
        float horizon = HorizonStrength * (1f - SmoothStep(0f, 0.35f, MathF.Abs(height)));
        Color color = Mix(Mix(NightColor, DayColor, daylight), HorizonColor, horizon);
        return new SkyView(color, sun, daylight, 1f - SmoothStep(-0.25f, 0f, height));
    }

    private static float SmoothStep(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private static Color Mix(Color from, Color to, float amount)
    {
        Vector3 mixed = Vector3.Lerp(new Vector3(from.R, from.G, from.B), new Vector3(to.R, to.G, to.B), amount);
        return new Color((byte)MathF.Round(mixed.X), (byte)MathF.Round(mixed.Y), (byte)MathF.Round(mixed.Z));
    }
}
