// Pack exterior transforms and write the district's foundation and rooftop instances.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private static void PackTransform(float[] buffer, int offset, in Transform3D t)
        {
            buffer[offset] = t.Basis.X.X; buffer[offset + 1] = t.Basis.Y.X; buffer[offset + 2] = t.Basis.Z.X; buffer[offset + 3] = t.Origin.X;
            buffer[offset + 4] = t.Basis.X.Y; buffer[offset + 5] = t.Basis.Y.Y; buffer[offset + 6] = t.Basis.Z.Y; buffer[offset + 7] = t.Origin.Y;
            buffer[offset + 8] = t.Basis.X.Z; buffer[offset + 9] = t.Basis.Y.Z; buffer[offset + 10] = t.Basis.Z.Z; buffer[offset + 11] = t.Origin.Z;
        }

        private static void WriteBuildingParts(MultiMesh mm, List<BuildingPartInstance> parts)
        {
            if (mm.InstanceCount != parts.Count) mm.InstanceCount = parts.Count;
            for (int i = 0; i < parts.Count; i++)
            {
                mm.SetInstanceTransform(i, parts[i].Xform);
                mm.SetInstanceColor(i, parts[i].SrgbColor.SrgbToLinear());
            }
        }
    }
}
