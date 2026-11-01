// Shell-casing data: which calibers exist, their real dimensions, and the mesh each one draws.
// Unity-free by construction so the offline tests and the simulation link this exact file.
using System;

namespace Zombera.Combat.Firearms
{
    /// <summary>Ejecting calibers only. There is deliberately no Revolver357: a revolver ejects none.</summary>
    public enum CasingCaliber : byte
    {
        None = 0,
        P9 = 1,
        R556 = 2,
        R762 = 3,
        Sg = 4,
        B50 = 5
    }

    /// <summary>Four procedural meshes; 5.56 and 7.62 share the rifle mesh and are scaled per instance.</summary>
    public enum CasingMeshClass : byte
    {
        Pistol = 0,
        Rifle = 1,
        Shotgun = 2,
        Fifty = 3
    }

    /// <summary>Real case size in metres. The world scale is applied per instance, never inherited.</summary>
    public readonly struct CasingDimensions
    {
        public readonly float LengthMeters;
        public readonly float DiameterMeters;

        public CasingDimensions(float lengthMeters, float diameterMeters)
        {
            LengthMeters = lengthMeters;
            DiameterMeters = diameterMeters;
        }
    }

    public static class CasingSpec
    {
        public const int MeshClassCount = 4;
        public const float ShotgunEjectDelaySeconds = 0.10f;

        /// <summary>The ammo id is the only weapon-to-caliber mapping; there is no per-gun code.</summary>
        public static bool TryForAmmoId(string ammoId, out CasingCaliber caliber)
        {
            if (string.Equals(ammoId, "ammo_9mm", StringComparison.Ordinal)) { caliber = CasingCaliber.P9; return true; }
            if (string.Equals(ammoId, "ammo_556", StringComparison.Ordinal)) { caliber = CasingCaliber.R556; return true; }
            if (string.Equals(ammoId, "ammo_762", StringComparison.Ordinal)) { caliber = CasingCaliber.R762; return true; }
            if (string.Equals(ammoId, "ammo_12_gauge", StringComparison.Ordinal)) { caliber = CasingCaliber.Sg; return true; }
            if (string.Equals(ammoId, "ammo_50bmg", StringComparison.Ordinal)) { caliber = CasingCaliber.B50; return true; }
            caliber = CasingCaliber.None;
            return false;
        }

        public static bool HasCasing(CasingCaliber caliber) => caliber != CasingCaliber.None;

        public static CasingDimensions Dimensions(CasingCaliber caliber)
        {
            switch (caliber)
            {
                case CasingCaliber.P9: return new CasingDimensions(0.01915f, 0.00993f);
                case CasingCaliber.R556: return new CasingDimensions(0.0447f, 0.0096f);
                case CasingCaliber.R762: return new CasingDimensions(0.0512f, 0.0119f);
                case CasingCaliber.Sg: return new CasingDimensions(0.0700f, 0.0203f);
                case CasingCaliber.B50: return new CasingDimensions(0.0990f, 0.0204f);
                default: return new CasingDimensions(0f, 0f);
            }
        }

        public static CasingMeshClass MeshClass(CasingCaliber caliber)
        {
            switch (caliber)
            {
                case CasingCaliber.Sg: return CasingMeshClass.Shotgun;
                case CasingCaliber.B50: return CasingMeshClass.Fifty;
                case CasingCaliber.R556:
                case CasingCaliber.R762: return CasingMeshClass.Rifle;
                default: return CasingMeshClass.Pistol;
            }
        }

        /// <summary>A shotgun drops its hull 0.10 s after the shot (approved ruling, plan section 8).</summary>
        public static float EjectDelaySeconds(CasingCaliber caliber)
        {
            return caliber == CasingCaliber.Sg ? ShotgunEjectDelaySeconds : 0f;
        }

        /// <summary>Minimum port distance behind the muzzle, metres. The probe's portCheck uses it too.</summary>
        public const float MinPortBehindMeters = 0.10f;

        /// <summary>
        /// The ejection frame built from WORLD up and the barrel: up = world up squared to the barrel,
        /// right = up x barrel. The view's up is deliberately NOT an input: the grip's
        /// handLocalRotation rolls the Glock's view about its local x, so view-up points down on both
        /// races and a view-up frame drops the port 4 cm under the muzzle. Pure floats.
        /// </summary>
        public static bool TryResolveFrame(
            float forwardX, float forwardY, float forwardZ,
            out float upX, out float upY, out float upZ,
            out float rightX, out float rightY, out float rightZ)
        {
            upX = 0f;
            upY = 1f;
            upZ = 0f;
            rightX = 0f;
            rightY = 0f;
            rightZ = 0f;
            if (!TryOrthonormalFrame(ref forwardX, ref forwardY, ref forwardZ, ref upX, ref upY, ref upZ))
            {
                return false;
            }

            rightX = (upY * forwardZ) - (upZ * forwardY);
            rightY = (upZ * forwardX) - (upX * forwardZ);
            rightZ = (upX * forwardY) - (upY * forwardX);
            return true;
        }

        /// <summary>
        /// Port in the MUZZLE's world-up frame: x = metres behind the muzzle along the barrel, y = up,
        /// z = the barrel-based right. The frame is rebuilt from the barrel direction, so a -x muzzle
        /// (Glock) resolves correctly without a per-gun sign. Pure floats: the offline tests link it.
        /// </summary>
        public static bool TryResolvePort(
            float muzzleX, float muzzleY, float muzzleZ,
            float forwardX, float forwardY, float forwardZ,
            float behind, float rise, float right,
            out float portX, out float portY, out float portZ)
        {
            portX = muzzleX;
            portY = muzzleY;
            portZ = muzzleZ;
            if (!TryNormalize(ref forwardX, ref forwardY, ref forwardZ))
            {
                return false;
            }

            if (!TryResolveFrame(forwardX, forwardY, forwardZ,
                    out var upX, out var upY, out var upZ,
                    out var rightX, out var rightY, out var rightZ))
            {
                return false;
            }

            portX = muzzleX - (forwardX * behind) + (upX * rise) + (rightX * right);
            portY = muzzleY - (forwardY * behind) + (upY * rise) + (rightY * right);
            portZ = muzzleZ - (forwardZ * behind) + (upZ * rise) + (rightZ * right);
            return true;
        }

        /// <summary>True when the resolved port is behind the muzzle and on the gun's right.</summary>
        public static bool PortPasses(float behindMeters, float rightMeters)
        {
            return behindMeters >= MinPortBehindMeters && rightMeters > 0f;
        }

        private static bool TryOrthonormalFrame(
            ref float forwardX, ref float forwardY, ref float forwardZ,
            ref float upX, ref float upY, ref float upZ)
        {
            if (!TryNormalize(ref forwardX, ref forwardY, ref forwardZ))
            {
                return false;
            }

            var dot = (upX * forwardX) + (upY * forwardY) + (upZ * forwardZ);
            upX -= forwardX * dot;
            upY -= forwardY * dot;
            upZ -= forwardZ * dot;
            if (TryNormalize(ref upX, ref upY, ref upZ))
            {
                return true;
            }

            // A barrel exactly along the supplied up: pick a world axis that cannot be parallel.
            upX = (forwardY > 0.9f || forwardY < -0.9f) ? 1f : 0f;
            upY = (forwardY > 0.9f || forwardY < -0.9f) ? 0f : 1f;
            upZ = 0f;
            dot = (upX * forwardX) + (upY * forwardY) + (upZ * forwardZ);
            upX -= forwardX * dot;
            upY -= forwardY * dot;
            upZ -= forwardZ * dot;
            return TryNormalize(ref upX, ref upY, ref upZ);
        }

        private static bool TryNormalize(ref float x, ref float y, ref float z)
        {
            var lengthSquared = (x * x) + (y * y) + (z * z);
            if (lengthSquared < 0.0000001f)
            {
                return false;
            }

            var length = (float)Math.Sqrt(lengthSquared);
            x /= length;
            y /= length;
            z /= length;
            return true;
        }

        /// <summary>Caliber fallback port (muzzle frame: behind, up, right), used when the data is zero.</summary>
        public static void DefaultPortLocal(CasingCaliber caliber, out float x, out float y, out float z)
        {
            switch (caliber)
            {
                case CasingCaliber.P9: x = 0.15f; y = 0.030f; z = 0.040f; return;
                case CasingCaliber.Sg: x = 0.43f; y = 0.030f; z = 0.040f; return;
                case CasingCaliber.B50: x = 0.72f; y = 0.035f; z = 0.045f; return;
                default: x = 0.44f; y = 0.030f; z = 0.040f; return;
            }
        }

        /// <summary>Eject direction hint (muzzle frame): up, to the gun's right and slightly back.</summary>
        public static void DefaultEjectDirection(out float x, out float y, out float z)
        {
            x = 0.20f; y = 1f; z = 0.50f;
        }
    }
}
