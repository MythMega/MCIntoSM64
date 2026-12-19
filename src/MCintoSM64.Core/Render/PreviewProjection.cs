using MCintoSM64.Core.Mesh;

namespace MCintoSM64.Core.Render;

/// <summary>
/// Camera framing shared by the software renderer, the OpenGL renderer and the
/// marker overlay. It follows <c>preview.render</c> exactly: the rotation
/// centre is the bounding box of every clipped face (hidden ones included) and
/// the fit uses the projected outline of the visible faces plus the markers.
/// </summary>
public sealed class PreviewProjection
{
    private PreviewProjection(
        List<Face> clipped,
        List<Face> visible,
        double cx,
        double cy,
        double cz,
        double scale,
        double ox,
        double oy)
    {
        Clipped = clipped;
        Visible = visible;
        CentreX = cx;
        CentreY = cy;
        CentreZ = cz;
        Scale = scale;
        Ox = ox;
        Oy = oy;
    }

    public List<Face> Clipped { get; }

    public List<Face> Visible { get; }

    public double CentreX { get; }

    public double CentreY { get; }

    public double CentreZ { get; }

    public double Scale { get; }

    public double Ox { get; }

    public double Oy { get; }

    public static (double X, double Y, double Z) Rotate(double x, double y, double z, double yaw, double pitch)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        double rx = (x * cy) - (z * sy);
        double rz = (x * sy) + (z * cy);
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        return (rx, (y * cp) + (rz * sp), (-y * sp) + (rz * cp));
    }

    public (double X, double Y) ToScreen(double x, double y, double z)
    {
        var rotated = Rotate(x - CentreX, y - CentreY, z - CentreZ, Yaw, Pitch);
        return (Ox + (rotated.X * Scale), Oy - (rotated.Y * Scale));
    }

    public double Yaw { get; private init; }

    public double Pitch { get; private init; }

    /// <summary>Build the projection, or null when there is nothing visible.</summary>
    public static PreviewProjection? Compute(PreviewScene scene)
    {
        List<Face> clipped = PreviewClipper.LayerFaces(
            scene.Faces,
            scene.LayerMin,
            scene.LayerMax >= 0 ? scene.LayerMax : null);
        List<Face> visible = clipped.Where(f => f.Layer != "hidden").ToList();
        if (visible.Count == 0)
        {
            return null;
        }

        double loX = double.MaxValue, loY = double.MaxValue, loZ = double.MaxValue;
        double hiX = double.MinValue, hiY = double.MinValue, hiZ = double.MinValue;
        foreach (Face face in clipped)
        {
            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                double x = point.X / units, y = point.Y / units, z = point.Z / units;
                loX = Math.Min(loX, x);
                loY = Math.Min(loY, y);
                loZ = Math.Min(loZ, z);
                hiX = Math.Max(hiX, x);
                hiY = Math.Max(hiY, y);
                hiZ = Math.Max(hiZ, z);
            }
        }

        double cx = (loX + hiX) / 2.0;
        double cy = (loY + hiY) / 2.0;
        double cz = (loZ + hiZ) / 2.0;

        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        foreach (PreviewMarker marker in scene.Markers)
        {
            var rotated = Rotate(marker.X - cx, marker.Y - cy, marker.Z - cz, scene.Yaw, scene.Pitch);
            minX = Math.Min(minX, rotated.X);
            maxX = Math.Max(maxX, rotated.X);
            minY = Math.Min(minY, rotated.Y);
            maxY = Math.Max(maxY, rotated.Y);
        }

        bool any = false;
        foreach (Face face in visible)
        {
            Vec3d normal = face.Normal();
            var rotatedNormal = Rotate(normal.X, normal.Y, normal.Z, scene.Yaw, scene.Pitch);
            if (rotatedNormal.Z >= -1e-6)
            {
                continue;
            }

            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                var rotated = Rotate(
                    (point.X / units) - cx,
                    (point.Y / units) - cy,
                    (point.Z / units) - cz,
                    scene.Yaw,
                    scene.Pitch);
                minX = Math.Min(minX, rotated.X);
                maxX = Math.Max(maxX, rotated.X);
                minY = Math.Min(minY, rotated.Y);
                maxY = Math.Max(maxY, rotated.Y);
                any = true;
            }
        }

        if (!any)
        {
            return null;
        }

        double spanX = Math.Max(1e-6, maxX - minX);
        double spanY = Math.Max(1e-6, maxY - minY);
        double scale = Math.Min(scene.Width * 0.92 / spanX, scene.Height * 0.92 / spanY)
                       * Math.Max(0.05, scene.Zoom);
        double ox = (scene.Width / 2.0) - (scale * (minX + maxX) / 2.0) + scene.PanX;
        double oy = (scene.Height / 2.0) + (scale * (minY + maxY) / 2.0) + scene.PanY;
        return new PreviewProjection(clipped, visible, cx, cy, cz, scale, ox, oy)
        {
            Yaw = scene.Yaw,
            Pitch = scene.Pitch,
            BottomY = loY,
        };
    }

    public double BottomY { get; private init; }

    /// <summary>Projected grid outline on the base plane (empty when disabled).</summary>
    public IReadOnlyList<(double X, double Y)> GridOutline(PreviewScene scene)
    {
        if (!scene.ShowGrid)
        {
            return Array.Empty<(double, double)>();
        }

        double loX = double.MaxValue, loZ = double.MaxValue;
        double hiX = double.MinValue, hiZ = double.MinValue;
        foreach (Face face in Clipped)
        {
            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                loX = Math.Min(loX, point.X / units);
                loZ = Math.Min(loZ, point.Z / units);
                hiX = Math.Max(hiX, point.X / units);
                hiZ = Math.Max(hiZ, point.Z / units);
            }
        }

        double baseY = BottomY;
        var corners = new[]
        {
            (loX, baseY, loZ),
            (hiX, baseY, loZ),
            (hiX, baseY, hiZ),
            (loX, baseY, hiZ),
        };
        var result = new List<(double, double)>(4);
        foreach (var corner in corners)
        {
            var rotated = Rotate(corner.Item1 - CentreX, corner.Item2 - CentreY, corner.Item3 - CentreZ, Yaw, Pitch);
            result.Add((Ox + (rotated.X * Scale), Oy - (rotated.Y * Scale)));
        }

        return result;
    }
}
