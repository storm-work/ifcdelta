using Xbim.Ifc4.Interfaces;

namespace IfcDelta.Ifc;

/// <summary>
/// Resolves an IfcLocalPlacement chain to an absolute origin (in model length units),
/// without the xBIM geometry engine. Handles rotated parent placements.
/// </summary>
internal static class PlacementMath
{
    internal readonly record struct Vec(double X, double Y, double Z)
    {
        public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec operator *(Vec a, double s) => new(a.X * s, a.Y * s, a.Z * s);

        public double Dot(Vec b) => (X * b.X) + (Y * b.Y) + (Z * b.Z);

        public Vec Cross(Vec b) => new((Y * b.Z) - (Z * b.Y), (Z * b.X) - (X * b.Z), (X * b.Y) - (Y * b.X));

        public Vec Normalized()
        {
            var len = Math.Sqrt(Dot(this));
            return len < 1e-12 ? this : this * (1.0 / len);
        }
    }

    /// <summary>A rigid transform: origin + orthonormal axes.</summary>
    internal readonly record struct Frame(Vec Origin, Vec XAxis, Vec YAxis, Vec ZAxis)
    {
        public static Frame Identity { get; } = new(default, new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));

        public Vec TransformPoint(Vec p) => Origin + TransformDirection(p);

        public Vec TransformDirection(Vec d) => (XAxis * d.X) + (YAxis * d.Y) + (ZAxis * d.Z);

        /// <summary>Applies <paramref name="local"/> inside this frame (this * local).</summary>
        public Frame Compose(Frame local) => new(
            TransformPoint(local.Origin),
            TransformDirection(local.XAxis),
            TransformDirection(local.YAxis),
            TransformDirection(local.ZAxis));
    }

    private const int MaxDepth = 64;

    public static Vec? AbsoluteOrigin(IIfcObjectPlacement? placement) =>
        AbsoluteFrame(placement)?.Origin;

    public static Frame? AbsoluteFrame(IIfcObjectPlacement? placement)
    {
        if (placement is null)
        {
            return null;
        }

        // Walk up to the root, then compose top-down.
        var chain = new List<Frame>();
        var current = placement;
        for (var depth = 0; current is not null; depth++)
        {
            if (depth > MaxDepth || current is not IIfcLocalPlacement local)
            {
                return null; // cyclic, grid or linear placement: not supported without geometry engine
            }

            chain.Add(ToFrame(local.RelativePlacement));
            current = local.PlacementRelTo;
        }

        var frame = Frame.Identity;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            frame = frame.Compose(chain[i]);
        }

        return frame;
    }

    internal static Frame ToFrame(IIfcAxis2Placement? placement) => placement switch
    {
        IIfcAxis2Placement3D p3 => FromAxes(
            Point(p3.Location),
            p3.Axis is { } z ? Direction(z) : new Vec(0, 0, 1),
            p3.RefDirection is { } x ? Direction(x) : new Vec(1, 0, 0)),
        IIfcAxis2Placement2D p2 => FromAxes(
            Point(p2.Location),
            new Vec(0, 0, 1),
            p2.RefDirection is { } x2 ? Direction(x2) : new Vec(1, 0, 0)),
        _ => Frame.Identity,
    };

    /// <summary>Builds an orthonormal frame per IFC rules: Z = axis, X = ref direction projected onto the plane normal to Z.</summary>
    internal static Frame FromAxes(Vec origin, Vec zAxis, Vec refDirection)
    {
        var z = zAxis.Normalized();
        var x = (refDirection + (z * -refDirection.Dot(z))).Normalized();
        if (Math.Abs(x.Dot(x)) < 1e-12)
        {
            // Ref direction parallel to Z: pick any perpendicular axis.
            x = (Math.Abs(z.X) < 0.9 ? new Vec(1, 0, 0) : new Vec(0, 1, 0));
            x = (x + (z * -x.Dot(z))).Normalized();
        }

        var y = z.Cross(x);
        return new Frame(origin, x, y, z);
    }

    private static Vec Point(IIfcCartesianPoint? p)
    {
        if (p is null)
        {
            return default;
        }

        var c = p.Coordinates;
        return new Vec(
            c.Count > 0 ? (double)c[0] : 0,
            c.Count > 1 ? (double)c[1] : 0,
            c.Count > 2 ? (double)c[2] : 0);
    }

    private static Vec Direction(IIfcDirection d)
    {
        var r = d.DirectionRatios;
        return new Vec(
            r.Count > 0 ? (double)r[0] : 0,
            r.Count > 1 ? (double)r[1] : 0,
            r.Count > 2 ? (double)r[2] : 0);
    }
}
