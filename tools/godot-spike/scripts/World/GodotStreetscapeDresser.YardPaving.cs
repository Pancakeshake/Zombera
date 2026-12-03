// Fits driveway, path and loading-court surfaces to the same triangles as the rendered street terrain.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private static void AddYardPaving(Func<float, float, float> ground, Vector2 center, Vector2 across, Vector2 along,
            Color color, List<Transform3D> pieces, List<Color> colors, int depth = 0)
        {
            float Height(Vector2 p) => ground(p.X, p.Y);
            var height = Height(center);
            var left = Height(center - across);
            var right = Height(center + across);
            var rear = Height(center - along);
            var front = Height(center + along);
            var crossRise = (right - left) * 0.5f;
            var forwardRise = (front - rear) * 0.5f;
            var error = MathF.Max(MathF.Abs((left + right) * 0.5f - height), MathF.Abs((rear + front) * 0.5f - height));
            float CornerError(Vector2 delta, float rise) => MathF.Abs(Height(center + delta) - (height + rise));
            error = MathF.Max(error, CornerError(across + along, crossRise + forwardRise));
            error = MathF.Max(error, CornerError(across - along, crossRise - forwardRise));
            error = MathF.Max(error, CornerError(along - across, forwardRise - crossRise));
            error = MathF.Max(error, CornerError(-across - along, -crossRise - forwardRise));

            if (error > 0.075f && depth < 12 && MathF.Max(across.LengthSquared(), along.LengthSquared()) > 0.045f * 0.045f)
            {
                bool splitAcross = across.LengthSquared() >= along.LengthSquared();
                if (splitAcross) across *= 0.5f;
                else along *= 0.5f;
                var offset = splitAcross ? across : along;
                AddYardPaving(ground, center - offset, across, along, color, pieces, colors, depth + 1);
                AddYardPaving(ground, center + offset, across, along, color, pieces, colors, depth + 1);
                return;
            }

            // Vertical sides preserve the full plan footprint on crossfall. The top follows the terrain plane.
            const float thickness = 0.32f;
            var basis = new Basis(new Vector3(across.X, crossRise, across.Y) * 2f, Vector3.Up * thickness,
                new Vector3(along.X, forwardRise, along.Y) * 2f);
            pieces.Add(new Transform3D(basis, new Vector3(center.X, height + 0.075f - thickness * 0.5f, center.Y)));
            colors.Add(color);
        }
    }
}
