// Outsole sample points for the lead survivor's shipped shoe meshes.
using Godot;

namespace Zombera.GodotSpike
{
    internal readonly record struct GodotSurvivorSole(Vector3 Heel, Vector3 Ball, Vector3 Tip,
        Vector3? ToeEdge = null, Vector3? FallEdge = null, Vector3? FallToeSide = null, Vector3? FallToeFront = null)
    {
        // Heel is local to Foot. Ball and Tip are local to ToeBase. These vertices were
        // fitted against the skinned soles through six gait clips on level and tilted planes.
        private static readonly GodotSurvivorSole[] Samples =
        {
            // Base rig shoes, male L/R then female L/R.
            new(new(-1.66f, -0.70f, -12.31f), new(-3.66f, 1.79f, -2.78f), new(4.12f, 6.32f, 6.19f)),
            new(new(1.67f, -0.70f, -12.31f), new(4.45f, 1.79f, 1.15f), new(-7.41f, 6.32f, 0.60f)),
            new(new(-1.34f, -0.12f, -11.49f), new(-5.23f, -2.88f, -1.21f), new(5.76f, 7.81f, -0.03f)),
            new(new(1.34f, -0.12f, -11.49f), new(5.23f, -2.88f, -1.21f), new(-5.76f, 7.81f, -0.03f)),
            // Black_Canvas_Shoes, male L/R then female L/R.
            // FallEdge is a Foot-local sidewall vertex that meets the road when the ankle rolls over.
            new(new(-4.22f, 2.11f, -12.35f), new(-3.54f, -0.77f, -6.02f), new(3.04f, 8.22f, 7.48f),
                FallEdge: new Vector3(3.389f, 1.412f, -11.829f),
                FallToeSide: new Vector3(7.18f, -0.15f, 3.03f), FallToeFront: new Vector3(5.94f, 4.70f, 5.57f)),
            // The right canvas toe rolls onto this additional ToeBase vertex during a bent-knee lunge.
            new(new(4.10f, 1.94f, -12.46f), new(5.48f, 2.74f, 0.63f), new(-7.41f, 7.99f, 2.34f),
                new Vector3(0.136f, 8.760f, 5.062f), new Vector3(7.296f, 13.031f, -2.230f)),
            new(new(-3.19f, 2.27f, -11.37f), new(-4.93f, 2.50f, -1.50f), new(5.58f, 9.52f, 0.63f),
                FallEdge: new Vector3(3.919f, 1.746f, -10.765f),
                FallToeSide: new Vector3(7.205f, 0.788f, -1.705f), FallToeFront: new Vector3(7.122f, 5.344f, -0.729f)),
            new(new(1.96f, 0.65f, -11.99f), new(4.79f, 2.13f, -1.80f), new(-4.69f, 9.83f, 0.36f),
                FallEdge: new Vector3(6.217f, 12.643f, -1.923f)),
            // Black_Dress_Shoes, male L/R then female L/R.
            new(new(-4.48f, 1.45f, -13.54f), new(8.68f, -0.92f, 2.44f), new(3.70f, 9.05f, 8.01f)),
            new(new(3.02f, 0.83f, -14.57f), new(7.19f, 3.21f, 1.35f), new(-8.23f, 8.53f, 2.13f)),
            new(new(-4.25f, 3.16f, -11.86f), new(-7.23f, -0.15f, -1.72f), new(6.81f, 9.78f, 0.10f)),
            new(new(3.81f, 4.86f, -11.04f), new(5.97f, -0.50f, -1.83f), new(-6.17f, 9.78f, 0.08f)),
            // Brown_Cowboy_Boots, male L/R then female L/R.
            new(new(-2.94f, 5.73f, -13.93f), new(9.11f, 2.43f, 4.16f), new(3.55f, 8.61f, 6.95f)),
            new(new(3.06f, 6.76f, -12.42f), new(-7.48f, -0.25f, -5.53f), new(-8.55f, 8.39f, 2.25f)),
            new(new(-4.41f, 2.68f, -11.30f), new(9.41f, 2.37f, -2.16f), new(7.31f, 9.57f, 0.03f)),
            new(new(2.31f, 1.77f, -16.79f), new(-9.18f, 1.03f, -2.72f), new(-4.87f, 11.39f, -0.01f)),
            // Camo_boots, male L/R then female L/R.
            new(new(-7.13f, 1.19f, -13.99f), new(6.12f, 3.62f, 0.96f), new(3.14f, 9.91f, 6.74f)),
            new(new(5.94f, 2.56f, -11.14f), new(-0.64f, 2.57f, -1.13f), new(-9.37f, 6.13f, -0.05f)),
            new(new(-5.64f, 1.87f, -11.54f), new(3.53f, 1.73f, -2.23f), new(5.69f, 11.01f, 0.51f)),
            new(new(2.06f, 0.68f, -11.68f), new(2.92f, -2.55f, -2.71f), new(-7.93f, 8.27f, 0.12f)),
            // Red_Joggers, male L/R then female L/R.
            new(new(-5.17f, 4.64f, -11.32f), new(7.45f, 4.23f, 4.90f), new(1.94f, 8.25f, 6.66f)),
            new(new(4.67f, 3.00f, -11.77f), new(7.82f, -3.86f, -2.86f), new(-8.92f, 8.25f, 0.88f)),
            new(new(-4.73f, 3.70f, -11.09f), new(1.61f, 1.76f, -2.13f), new(6.78f, 8.71f, -0.11f)),
            new(new(4.73f, 3.86f, -11.48f), new(-5.96f, -6.17f, -2.94f), new(-5.71f, 9.25f, -0.73f)),
            // Swat_Boots, male L/R then female L/R.
            new(new(-5.56f, 4.43f, -11.06f), new(7.30f, 3.32f, 4.87f), new(-1.34f, 9.98f, 7.98f)),
            new(new(4.07f, -0.79f, -13.69f), new(7.75f, -1.43f, -0.95f), new(-8.62f, 7.83f, 1.84f)),
            new(new(-4.02f, 6.41f, -9.32f), new(8.09f, 3.64f, -1.89f), new(2.64f, 12.33f, 2.24f)),
            new(new(3.18f, -0.47f, -12.45f), new(-8.71f, 3.82f, -1.94f), new(-2.65f, 12.33f, 2.24f)),
        };

        internal static GodotSurvivorSole Resolve(bool female, bool left, string shoeName)
        {
            var model = shoeName switch
            {
                "G_Feet_Black_Canvas_Shoes" => 1,
                "G_Feet_Black_Dress_Shoes" => 2,
                "G_Feet_Brown_Cowboy_Boots" => 3,
                "G_Feet_Camo_boots" => 4,
                "G_Feet_Red_Joggers" => 5,
                "G_Feet_Swat_Boots" => 6,
                _ => 0
            };
            return Samples[model * 4 + (female ? 2 : 0) + (left ? 0 : 1)];
        }
    }
}
