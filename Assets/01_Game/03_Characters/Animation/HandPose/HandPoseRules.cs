// Pure hand-pose policy. This file deliberately has no UnityEngine dependency so the offline
// rules suite can link it without a Unity reference.
namespace Zombera.Characters.Animation.HandPose
{
    public enum HeldKind
    {
        None = 0,
        Pistol = 1,
        Rifle = 2,
        Melee1H = 3,
        Melee2H = 4,
        Tool = 5,
        Bow = 6
    }

    /// <summary>
    ///     Pure clip expectations shared by the play-mode probe and the offline suite. Talk01 must animate
    ///     the body and the fingers. Rifle_Aim01 is a mostly static aim pose: it passes when it is human
    ///     motion, it actually plays, and the LEFT support Index.1 is more curled than the step-1 Relaxed
    ///     sample. A trigger finger naturally extends, so the right Index.1 is recorded but never asserted.
    /// </summary>
    public static class HandPoseClipRule
    {
        public const float RifleMinBodyRange = 0.005f;
        public const float TalkMinBodyRange = 0.05f;
        public const float TalkMinFingerRange = 0.05f;

        public static bool TalkPasses(int frames, float bodyRange, float fingerRange)
        {
            return frames > 0 && bodyRange > TalkMinBodyRange && fingerRange > TalkMinFingerRange;
        }

        public static bool RifleAimPasses(
            bool humanMotion,
            int frames,
            float bodyRange,
            float meanLeftIndex,
            float relaxedLeftIndex)
        {
            return humanMotion && frames > 0 && bodyRange > RifleMinBodyRange &&
                   meanLeftIndex < relaxedLeftIndex;
        }
    }

    /// <summary>One frame of facts the driver resolves from its cached gameplay components.</summary>
    public readonly struct HandPoseInput
    {
        public readonly HeldKind HeldKind;
        public readonly bool Drawn;
        public readonly bool Reloading;
        public readonly bool Riding;
        public readonly bool HeavyCarry;
        public readonly bool Dead;
        public readonly bool LeftClipAnimates;
        public readonly bool RightClipAnimates;
        public readonly bool FistStance;
        public readonly HandPoseId OverrideLeft;
        public readonly HandPoseId OverrideRight;
        public readonly float OverrideWeight;

        public HandPoseInput(
            HeldKind heldKind,
            bool drawn,
            bool reloading,
            bool riding,
            bool heavyCarry,
            bool dead,
            bool leftClipAnimates,
            bool rightClipAnimates,
            bool fistStance = false,
            HandPoseId overrideLeft = HandPoseId.None,
            HandPoseId overrideRight = HandPoseId.None,
            float overrideWeight = 1f)
        {
            HeldKind = heldKind;
            Drawn = drawn;
            Reloading = reloading;
            Riding = riding;
            HeavyCarry = heavyCarry;
            Dead = dead;
            LeftClipAnimates = leftClipAnimates;
            RightClipAnimates = rightClipAnimates;
            FistStance = fistStance;
            OverrideLeft = overrideLeft;
            OverrideRight = overrideRight;
            OverrideWeight = overrideWeight;
        }
    }

    public readonly struct HandPoseResult
    {
        public readonly HandPoseId Left;
        public readonly HandPoseId Right;
        public readonly float LeftWeight;
        public readonly float RightWeight;

        public HandPoseResult(HandPoseId left, HandPoseId right, float leftWeight, float rightWeight)
        {
            Left = left;
            Right = right;
            LeftWeight = leftWeight;
            RightWeight = rightWeight;
        }
    }

    /// <summary>
    ///     Priority: dead, drawn bow, explicit override, held item, free-hand yield/reins/fist/carry/idle.
    ///     A hand holding something always wins over that hand's clip animation.
    /// </summary>
    public static class HandPoseRules
    {
        public static HandPoseResult Resolve(in HandPoseInput input)
        {
            if (input.Dead)
            {
                return new HandPoseResult(HandPoseId.None, HandPoseId.None, 0f, 0f);
            }

            if (input.Drawn && input.HeldKind == HeldKind.Bow)
            {
                return new HandPoseResult(HandPoseId.None, HandPoseId.None, 0f, 0f);
            }

            var left = ResolveHand(in input, true, input.OverrideLeft);
            var right = ResolveHand(in input, false, input.OverrideRight);
            return new HandPoseResult(left.Pose, right.Pose, left.Weight, right.Weight);
        }

        private static HandPoseChoice ResolveHand(in HandPoseInput input, bool left, HandPoseId overridePose)
        {
            if (overridePose != HandPoseId.None)
            {
                return new HandPoseChoice(overridePose, Clamp01(input.OverrideWeight));
            }

            if (TryResolveHeld(in input, left, out var heldPose))
            {
                return new HandPoseChoice(heldPose, 1f);
            }

            if (left ? input.LeftClipAnimates : input.RightClipAnimates)
            {
                return new HandPoseChoice(HandPoseId.Relaxed, 0f);
            }

            if (input.Riding && !input.Drawn)
            {
                return new HandPoseChoice(HandPoseId.Reins, 1f);
            }

            if (input.FistStance)
            {
                return new HandPoseChoice(HandPoseId.Fist, 1f);
            }

            if (input.HeavyCarry)
            {
                return new HandPoseChoice(HandPoseId.Open, 1f);
            }

            return new HandPoseChoice(HandPoseId.Relaxed, 1f);
        }

        private static bool TryResolveHeld(in HandPoseInput input, bool left, out HandPoseId pose)
        {
            pose = HandPoseId.Relaxed;
            if (!input.Drawn || input.HeldKind == HeldKind.None || input.HeldKind == HeldKind.Bow)
            {
                return false;
            }

            switch (input.HeldKind)
            {
                case HeldKind.Pistol:
                    // A pistol is held one-handed, so the off hand stays free (Relaxed) and only
                    // reaches for the magazine while reloading. If a catalog entry ever has a
                    // support grip, WeaponSystem's grasp writes that hand at weight 1 and owns it
                    // anyway.
                    pose = left
                        ? (input.Reloading ? HandPoseId.Grip : HandPoseId.Relaxed)
                        : HandPoseId.TriggerGrip;
                    return true;
                case HeldKind.Rifle:
                    pose = left
                        ? (input.Reloading ? HandPoseId.Grip : HandPoseId.SupportGrip)
                        : HandPoseId.TriggerGrip;
                    return true;
                case HeldKind.Melee1H:
                case HeldKind.Tool:
                    if (left)
                    {
                        return false;
                    }

                    pose = HandPoseId.Grip;
                    return true;
                case HeldKind.Melee2H:
                    pose = HandPoseId.Grip;
                    return true;
                default:
                    return false;
            }
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value <= 0f)
            {
                return 0f;
            }

            return value >= 1f ? 1f : value;
        }

        private readonly struct HandPoseChoice
        {
            public readonly HandPoseId Pose;
            public readonly float Weight;

            public HandPoseChoice(HandPoseId pose, float weight)
            {
                Pose = pose;
                Weight = weight;
            }
        }
    }
}
