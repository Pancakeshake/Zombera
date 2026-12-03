// Exercises the complete ground-contact modifier on disposable copies of the two player rigs.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotSurvivorFootingSmoke
    {
        internal static bool Run(Node3D host, ZomberaAssetPaths paths)
        {
            try
            {
                var male = CheckRig(host, paths.PlayerGlbPath, false);
                var female = CheckRig(host, paths.FemaleGlbPath, true);
                GD.Print($"[SurvivorFooting] SelfTest=PASS MaxIdleErrorMm={1000f * MathF.Max(male, female):F2} Rigs=2 Slopes=3 SwingPreserved=True");
                return true;
            }
            catch (InvalidOperationException error)
            {
                GD.Print($"[SurvivorFooting] SelfTest=FAIL {error.Message}");
                return false;
            }
        }

        private static float CheckRig(Node3D host, string path, bool female)
        {
            var actor = new Node3D { Visible = false };
            host.AddChild(actor);
            try
            {
                var model = GodotGlbMeshExtractor.LoadScene(path) ?? throw new InvalidOperationException($"Missing rig {path}");
                actor.AddChild(model);
                actor.GlobalTransform = new Transform3D(new Basis(Vector3.Up, 0.55f).Scaled(Vector3.One * 1.12f), new Vector3(21f, 4f, -11f));
                var skeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(model);
                var anim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(model);
                Require(skeleton != null && anim != null, $"Missing skeleton or animations in {path}");
                var modifier = new GodotSurvivorFooting();
                skeleton.AddChild(modifier);
                modifier.Bind(skeleton, actor, female, "");
                Require(modifier.Active, $"Unbound footing on {path}");
                var origin = actor.GlobalPosition;
                var maxError = 0f;
                foreach (float grade in new[] { 0f, 0.32f, -0.32f })
                {
                    float Ground(float x, float z) => origin.Y + grade * (x - origin.X);
                    Seek(anim, "Idle", 0.35f);
                    var before = Gaps(skeleton, female, Ground).Abs();
                    modifier.ApplyPose(skeleton, Ground);
                    var after = Gaps(skeleton, female, Ground).Abs();
                    var error = MathF.Max(after.X, after.Y);
                    Require(error < 0.015f, $"{path} grade={grade:F2} shoe gaps {after} m");
                    if (grade != 0f) Require(MathF.Max(before.X, before.Y) > 0.035f, "Slope fixture needs independent foot correction");
                    maxError = MathF.Max(maxError, error);
                }
                CheckSwing(skeleton, anim, modifier, female, origin);
                GodotSurvivorFootplantSmoke.Check(actor, skeleton, anim, modifier, female);
                return maxError;
            }
            finally { actor.Free(); }
        }

        private static void CheckSwing(Skeleton3D skeleton, AnimationPlayer anim, GodotSurvivorFooting modifier, bool female, Vector3 origin)
        {
            float Flat(float x, float z) => origin.Y;
            float Slope(float x, float z) => origin.Y + 0.25f * (x - origin.X);
            for (int frame = 0; frame < 24; frame++)
            {
                Seek(anim, "Jog", frame / 24f);
                var gap = Gaps(skeleton, female, Flat);
                bool leftHigh = gap.X > gap.Y;
                if (MathF.Max(gap.X, gap.Y) < 0.17f || MathF.Min(gap.X, gap.Y) > 0.035f) continue;
                var hips = skeleton.FindBone("Hips");
                var foot = skeleton.FindBone(leftHigh ? "LeftFoot" : "RightFoot");
                Vector3 RelativeAnkle() => skeleton.GlobalBasis * (skeleton.GetBoneGlobalPose(foot).Origin - skeleton.GetBoneGlobalPose(hips).Origin);
                var before = RelativeAnkle();
                modifier.ApplyPose(skeleton, Slope);
                Require(before.DistanceTo(RelativeAnkle()) < 0.002f, "Raised foot pulled out of its authored swing");
                var after = Gaps(skeleton, female, Slope);
                Require(MathF.Abs(leftHigh ? after.Y : after.X) < 0.02f, $"Support-foot gap {after} m during jog");
                return;
            }
            throw new InvalidOperationException("Jog has no sampled single-support pose");
        }

        private static Vector2 Gaps(Skeleton3D skeleton, bool female, Func<float, float, float> ground)
        {
            float Clearance(Vector3 point) => point.Y - ground(point.X, point.Z);
            float Gap(string side, bool left)
            {
                var sole = GodotSurvivorSole.Resolve(female, left, "");
                var ankle = skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(skeleton.FindBone(side + "Foot"));
                var toe = skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(skeleton.FindBone(side + "ToeBase"));
                return MathF.Min(Clearance(ankle * sole.Heel), MathF.Min(Clearance(toe * sole.Ball), Clearance(toe * sole.Tip)));
            }
            return new Vector2(Gap("Left", true), Gap("Right", false));
        }

        private static void Seek(AnimationPlayer anim, string name, float phase)
        {
            anim.Play(name, 0);
            anim.Seek(phase * anim.GetAnimation(name).Length, true);
        }

        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
