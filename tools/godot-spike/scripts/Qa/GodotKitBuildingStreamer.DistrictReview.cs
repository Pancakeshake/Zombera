// Compare emitted district meshes, all assignment fields and suppression after each measured streaming move.
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        internal object ReviewDistrict()
        {
            using var assigned = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            assigned.AppendData(MemoryMarshal.AsBytes(_assign.AsSpan()));
            assigned.AppendData(MemoryMarshal.AsBytes(_suppressed.AsSpan()));
            using var drawn = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var groups in _nearBatches)
            foreach (var batch in groups)
            {
                if (!batch.Node.Visible || batch.Records.Count == 0) continue;
                var mm = batch.Node.Multimesh;
                drawn.AppendData(MemoryMarshal.AsBytes(mm.Buffer.AsSpan()));
                using var a = mm.Mesh.SurfaceGetArrays(0);
                drawn.AppendData(MemoryMarshal.AsBytes(a[(int)Mesh.ArrayType.Vertex].AsVector3Array().AsSpan()));
                drawn.AppendData(MemoryMarshal.AsBytes(a[(int)Mesh.ArrayType.Normal].AsVector3Array().AsSpan()));
                drawn.AppendData(MemoryMarshal.AsBytes(a[(int)Mesh.ArrayType.Color].AsColorArray().AsSpan()));
                drawn.AppendData(MemoryMarshal.AsBytes(a[(int)Mesh.ArrayType.TexUV].AsVector2Array().AsSpan()));
                drawn.AppendData(MemoryMarshal.AsBytes(a[(int)Mesh.ArrayType.TexUV2].AsVector2Array().AsSpan()));
                drawn.AppendData(MemoryMarshal.AsBytes(a[(int)Mesh.ArrayType.Index].AsInt32Array().AsSpan()));
            }
            return new { buildings = RenderedCount, kits = LoadedKitCount, resident = _lib.ReviewResidentExteriors(),
                assignments = Convert.ToHexString(assigned.GetHashAndReset()),
                visible = Convert.ToHexString(drawn.GetHashAndReset()) };
        }
    }

    public sealed partial class GodotKitLibrary
    {
        internal object ReviewResidentExteriors()
        {
            long vertices = 0, indices = 0;
            foreach (var mesh in _exterior.Values)
                if (mesh is ArrayMesh am && am.GetSurfaceCount() > 0)
                {
                    vertices += am.SurfaceGetArrayLen(0);
                    indices += am.SurfaceGetArrayIndexLen(0);
                }
            return new { meshes = _exterior.Count, vertices, indices };
        }
    }
}
