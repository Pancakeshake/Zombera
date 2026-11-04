// Reusable decal geometry buffers. The shell and the lab both own ONE of these and rebuild into it, so a
// pointer-move rebuild allocates nothing (the protection mask is reset in place). Capacity covers the
// 64 m hard cap: a 64 m circle is 385 vertices, a 64 m rect at a 2 m step is 33x33 = 1089.
namespace Zombera.Landscaping
{
    public sealed class LandscapeDecalBuffers
    {
        public const int MaxVertices = 2048;
        public const int MaxTriangles = 4096;
        public const int MaxOutlinePoints = 256;
        public const int MaxSamples = 4096;

        public readonly float[] Positions = new float[MaxVertices * 3];
        public readonly float[] Weights = new float[MaxVertices];
        public readonly float[] Protection = new float[MaxVertices];
        public readonly int[] Triangles = new int[MaxTriangles * 3];
        public readonly float[] OutlineXZ = new float[MaxOutlinePoints * 2];
        public readonly float[] FalloffRingXZ = new float[MaxOutlinePoints * 2];
        public readonly float[] Heights = new float[MaxSamples];
        public readonly float[] TileScratch = new float[MaxSamples];
        public readonly ProtectionMask Mask = new(0, 0, 1, 1);

        /// <summary>Reset in place by the builder; only the first build (or a size change) allocates.</summary>
        public HeightPatch Patch;

        public int VertexCount;
        public int TriangleIndexCount;
        public int OutlinePointCount;
        public int FalloffRingPointCount;
        public float MinX;
        public float MinZ;
        public float MaxX;
        public float MaxZ;
        public float PipX;
        public float PipY;
        public float PipZ;
        public LandscapeOp Op = LandscapeOp.Lower;
        public BrushShape Brush;
    }
}
