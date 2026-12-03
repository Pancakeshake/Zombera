// Bone-local surface samples for the authored zombie fall on the dressed UMA rigs.
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcFallContacts
    {
        private readonly record struct Marker(string Bone, Vector3 Male, Vector3 Female);
        private readonly record struct BoundPoint(int Bone, Vector3 Offset);

        // Markers follow source mesh skin binds. Their offsets are in bone units.
        private static readonly Marker[] Markers =
        {
            new("SpineAdjust", new(35.29f, 11.59f, 2.48f), new(23.47f, 12.40f, 1.22f)),
            new("SpineAdjust", new(35.23f, 8.23f, 6.05f), new(22.27f, 13.15f, 6.02f)),
            new("Spine1Adjust", new(13.76f, 4.35f, 14.91f), new(9.62f, 3.68f, 10.87f)),
            new("LowerBackAdjust", new(16.17f, -9.28f, 13.60f), new(17.49f, -6.56f, 13.20f)),
            new("LowerBackAdjust", new(21.36f, -8.70f, 7.24f), new(18.97f, -3.54f, 5.77f)),
            new("HeadAdjust", new(6.28f, 16.49f, 2.48f), new(6.15f, 15.76f, 2.21f)),
            new("HeadAdjust", new(7.15f, 13.49f, 4.13f), new(7.17f, 12.59f, 4.36f)),
            new("HeadAdjust", new(5.46f, 13.71f, 6.05f), new(5.77f, 12.77f, 6.39f)),
            new("RightArmAdjust", new(1.08f, 14.67f, 8.11f), new(-0.23f, 7.38f, 7.50f)),
            new("RightArmAdjust", new(6.34f, 22.20f, 2.24f), new(6.07f, 8.99f, 4.77f)),
            new("RightForeArmAdjust", new(-2.11f, 7.33f, 7.31f), new(-2.46f, 24.81f, -1.24f)),
            new("RightForeArmAdjust", new(-4.73f, -2.41f, 4.89f), new(-2.46f, 24.81f, -1.24f)),
            new("RightHand", new(-2.31f, -0.11f, 1.85f), new(-0.84f, -0.86f, 1.43f)),
            new("RightHand", new(1.18f, -1.48f, -3.96f), new(1.34f, -1.38f, -2.43f)),
            new("RightUpLegAdjust", new(-8.24f, 22.99f, -4.25f), new(-8.88f, 16.40f, -4.32f)),
            new("RightUpLegAdjust", new(-12.28f, -11.06f, -1.08f), new(-8.86f, -18.84f, -3.58f)),
            new("RightLegAdjust", new(-8.54f, -10.04f, 0.85f), new(-8.82f, -20.26f, 1.23f)),
            new("LeftArmAdjust", new(-7.01f, 16.27f, 3.69f), new(-3.74f, 8.92f, 5.64f)),
            new("LeftShoulderAdjust", new(-4.03f, 8.35f, 12.63f), new(-2.86f, 7.07f, 10.98f)),
            new("LeftForeArmAdjust", new(-2.60f, 8.65f, 7.03f), new(-0.57f, 24.69f, -1.87f)),
            new("LeftForeArmTwistAdjust", new(-0.53f, 6.05f, 4.74f), new(-0.57f, 9.69f, -1.87f)),
            new("LeftHandFinger03_03", new(1.59f, 2.16f, 0.50f), new(1.68f, 1.85f, -0.09f)),
            new("LeftHandFinger01_03", new(1.22f, 1.53f, -0.35f), new(1.45f, 0.99f, -0.24f)),
            new("LeftUpLegAdjust", new(-9.94f, 22.88f, 3.41f), new(-8.31f, 17.05f, 5.20f)),
            new("LeftUpLegAdjust", new(-11.12f, 17.31f, 4.63f), new(-9.41f, 12.24f, 6.09f)),
            new("LeftLegAdjust", new(-7.56f, -12.05f, 0.69f), new(-6.52f, -20.45f, 1.39f)),
            // Palm entry and the outside of the lower limbs as the torso rolls onto the curb.
            new("RightHandFinger03_03", new(-0.84f, 2.66f, 0.19f), new(-1.16f, 2.36f, -0.37f)),
            new("RightForeArmAdjust", new(-6.94f, -9.07f, -0.04f), new(-5.16f, -14.00f, -1.72f)),
            new("LeftLegAdjust", new(5.40f, -7.94f, -3.57f), new(6.81f, -17.57f, -2.92f)),
            new("RightForeArmAdjust", new(-5.74f, 11.21f, 5.14f), new(-2.46f, 24.81f, -1.24f)),
            new("RightForeArmAdjust", new(-7.09f, -2.03f, 1.50f), new(-1.14f, 24.51f, -2.75f)),
        };

        private readonly Skeleton3D _rig;
        private readonly BoundPoint[] _points = new BoundPoint[Markers.Length];
        public int Count { get; }

        public GodotNpcFallContacts(Skeleton3D rig, bool female = false)
        {
            _rig = rig;
            int count = 0;
            foreach (var marker in Markers)
            {
                int bone = rig.FindBone(marker.Bone);
                if (bone >= 0) _points[count++] = new(bone, female ? marker.Female : marker.Male);
            }
            Count = count;
        }

        public void Pose(Vector3[] worldPoints)
        {
            var rigTransform = _rig.GlobalTransform;
            var transform = Transform3D.Identity;
            int previousBone = -1;
            for (int i = 0; i < Count; i++)
            {
                var point = _points[i];
                if (point.Bone != previousBone)
                {
                    transform = rigTransform * _rig.GetBoneGlobalPose(point.Bone);
                    previousBone = point.Bone;
                }
                worldPoints[i] = transform * point.Offset;
            }
        }
    }
}
