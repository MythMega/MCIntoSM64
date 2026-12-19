using MCintoSM64.Core.Mesh;

namespace MCintoSM64.Core.Render;

/// <summary>Layer clipping used by both previews (port of preview.layer_faces).</summary>
public static class PreviewClipper
{
    /// <summary>
    /// Keep the faces of the visible block layers. A face is kept when its
    /// vertical span enters the slice; top faces on the upper boundary stay
    /// (they are the surface of the last visible layer), faces ending at the
    /// lower boundary are dropped (that is the cut).
    /// </summary>
    public static List<Face> LayerFaces(IEnumerable<Face> faces, int layerMin = 0, int? layerMax = null)
    {
        var source = faces as IReadOnlyList<Face> ?? faces.ToList();
        if (layerMin <= 0 && layerMax is null)
        {
            return new List<Face>(source);
        }

        double low = Math.Max(0, layerMin);
        double? high = layerMax is null ? null : layerMax.Value + 1;
        const double eps = 1e-6;
        var kept = new List<Face>(source.Count);
        foreach (Face face in source)
        {
            double topY = double.MinValue;
            double bottomY = double.MaxValue;
            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                double y = point.Y / units;
                topY = Math.Max(topY, y);
                bottomY = Math.Min(bottomY, y);
            }

            if (topY <= low + eps)
            {
                continue;
            }

            if (high is not null)
            {
                double upper = high.Value;
                if (bottomY > upper + eps)
                {
                    continue;
                }

                if (bottomY >= upper - eps && topY > upper + eps)
                {
                    continue;
                }

                if (Math.Abs(bottomY - upper) <= eps && topY <= upper + eps
                    && face.Normal().Y <= eps)
                {
                    continue;
                }
            }

            kept.Add(face);
        }

        return kept;
    }
}
