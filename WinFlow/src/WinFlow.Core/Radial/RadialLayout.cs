namespace WinFlow.Core.Radial;

/// <summary>
/// Geometry of the radial menu (same proportions as MacFlow: outer radius
/// 128, inner radius 57, 3.5 px gap). Angles are measured clockwise from
/// the top in screen coordinates (y grows downwards); segment 0 is centred
/// at the top.
/// </summary>
public sealed record RadialLayout(int SegmentCount, double OuterRadius = 128, double InnerRadius = 57, double Gap = 3.5)
{
    /// <summary>Angular size of one segment in radians.</summary>
    public double Slice => SegmentCount > 0 ? 2 * Math.PI / SegmentCount : 0;

    /// <summary>Clockwise angle from the top for a point relative to the centre.</summary>
    public static double Angle(double dx, double dy)
    {
        var angle = Math.Atan2(dx, -dy);           // 0 = top, clockwise positive
        return angle < 0 ? angle + 2 * Math.PI : angle;
    }

    /// <summary>
    /// Index of the segment under a point relative to the centre, or -1 for
    /// the centre (cancel) and outside the ring. The ring is generous
    /// outwards (pointer overshoot) but the centre stays a safe cancel zone.
    /// </summary>
    public int SegmentAt(double dx, double dy, double outerTolerance = 60)
    {
        if (SegmentCount <= 0) return -1;
        var r = Math.Sqrt(dx * dx + dy * dy);
        if (r < InnerRadius || r > OuterRadius + outerTolerance) return -1;
        var shifted = Angle(dx, dy) + Slice / 2;   // segment 0 spans [-slice/2, slice/2)
        return (int)(shifted / Slice) % SegmentCount;
    }

    /// <summary>Start and end angle of a segment, gaps already removed.</summary>
    public (double Start, double End) SegmentAngles(int index)
    {
        var gap = Gap / OuterRadius;
        return (index * Slice - Slice / 2 + gap, (index + 1) * Slice - Slice / 2 - gap);
    }

    /// <summary>Centre of a segment's label (middle of the band).</summary>
    public (double X, double Y) LabelCenter(int index)
    {
        var mid = index * Slice;
        var r = (InnerRadius + OuterRadius) / 2 + 2;
        return (r * Math.Sin(mid), -r * Math.Cos(mid));
    }
}
