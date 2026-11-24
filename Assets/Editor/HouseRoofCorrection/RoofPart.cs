#if UNITY_EDITOR
// Placed kit part: plain doubles mirror the template's float64 fields, no UnityEngine.
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal sealed class RoofPart
    {
        public string Id = "";
        public string Key = "";
        public string Family = "";
        public RoofBox Box = new RoofBox();
        public double[] Scale = { 1.0, 1.0, 1.0 };
        public double[] Pos = { 0.0, 0.0, 0.0 };
        public double[] Rot = { 0.0, 0.0, 0.0, 1.0 };
        public double[] Bounds;              // null when the template had none
        public string Side;
        public RoofInfo Roof;
        public List<double[]> Profile;
        public List<double[]> Clip;          // local x/z polygon, when the template has one

        public RoofPart Clone()
        {
            var copy = new RoofPart();
            copy.CopyFrom(this);
            return copy;
        }

        public void CopyFrom(RoofPart other)
        {
            Id = other.Id;
            Key = other.Key;
            Family = other.Family;
            Box = new RoofBox { Size = Copy(other.Box.Size), Pivot = Copy(other.Box.Pivot) };
            Scale = Copy(other.Scale);
            Pos = Copy(other.Pos);
            Rot = Copy(other.Rot);
            Bounds = other.Bounds == null ? null : Copy(other.Bounds);
            Side = other.Side;
            Roof = other.Roof == null ? null : new RoofInfo
            {
                Pitch = other.Roof.Pitch == null ? null : Copy(other.Roof.Pitch),
                LowEdge = CopyEdges(other.Roof.LowEdge),
            };
            Profile = CopyEdges(other.Profile);
            Clip = CopyEdges(other.Clip);
        }

        private static double[] Copy(double[] values)
        {
            return values == null ? null : (double[])values.Clone();
        }

        private static List<double[]> CopyEdges(List<double[]> edges)
        {
            if (edges == null) return null;
            var copy = new List<double[]>(edges.Count);
            foreach (var edge in edges) copy.Add(Copy(edge));
            return copy;
        }
    }

    internal sealed class RoofBox
    {
        public double[] Size = { 0.0, 0.0, 0.0 };
        public double[] Pivot = { 0.0, 0.0, 0.0 };
    }

    internal sealed class RoofInfo
    {
        public double[] Pitch;
        public List<double[]> LowEdge;
    }
}
#endif
