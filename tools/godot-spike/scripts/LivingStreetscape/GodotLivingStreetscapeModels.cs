// GodotLivingStreetscapeModels.cs — Milestone G55 WorldBuilder 55-Stage Living Streetscape models:
// Stage 24/26 road markings, signs, district blades & guardrails; Stage 25 live traffic signal FSMs
// + G38 outage brownout-flicker states; Stage 27/31/42 parks, footpaths & wilderness POIs;
// Stage 29 sagging catenary overhead power spans & street lamps.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum StreetSignalPhase : byte { Green = 0, Yellow = 1, Red = 2, FlashingRedOutage = 3 }
    public enum PowerOutageFlickerState : byte { SteadyPowered = 0, BrownoutFlicker = 1, FlashingRedBackup = 2, BlackoutDark = 3 }
    public enum StreetSignKind : byte { Stop = 0, SpeedLimit = 1, OneWay = 2, Crosswalk = 3, HighwayExit = 4, DistrictStreetName = 5 }
    public enum ParkWildernessPoiKind : byte { CityParkBench = 0, FootpathTrail = 1, RangerWatchtower = 2, CampsiteClearing = 3, PicnicShelter = 4 }

    public struct TrafficSignalJunction
    {
        public int JunctionId;
        public Vector2 PosXZ;
        public float GroundY;
        public Vector2 MastPosXZ;
        public Vector2 NsApproach;
        public Vector2 EwApproach;
        public float MastGroundY;
        public StreetSignalPhase NsPhase;
        public StreetSignalPhase EwPhase;
        public float TimerSec;
        public bool IsGridPowered;
    }

    public struct StreetSignRecord
    {
        public StreetSignKind SignKind;
        public Vector2 PosXZ;
        public float GroundY;
        public float YawRad;
        public byte DistrictIdx;
        public byte StreetNameIdx;
        public byte SpeedKmh;
    }

    public struct GuardrailSegmentRecord
    {
        public Vector3 StartPos;
        public Vector3 EndPos;
    }

    public struct ParkAndWildernessPoiRecord
    {
        public ParkWildernessPoiKind PoiKind;
        public Vector2 PosXZ;
        public float GroundY;
        public float YawRad;
    }

    public struct OverheadPowerSpan
    {
        public Vector3 PoleA;
        public Vector3 PoleB;
        public float SagM;
        public bool Energized;
    }

    public struct StreetLampRecord
    {
        public Vector2 PosXZ;
        public float GroundY;
        public float YawRad;
    }

    public readonly struct LivingStreetscapeSelfTestResult
    {
        public readonly bool Pass, SignalFsmOk, PowerOutageOk, OutageFlickerOk, MultiMeshBatched;
        public readonly int Signals, SignalLenses, Signs, ReadableSigns, DistrictSigns;
        public readonly int Guardrails, Pois, PowerSpans, StreetLamps;
        public readonly int RealGlbBatches, RealGlbProps, GlbPropsLoaded, RoadClearanceViolations;

        public LivingStreetscapeSelfTestResult(
            bool pass, int signals, bool signalFsmOk, bool powerOutageOk,
            int signs, int guardrails, int pois, int powerSpans,
            int signalLenses = 0, int readableSigns = 0,
            bool outageFlickerOk = true, int districtSigns = 0, int streetLamps = 0,
            int realGlbBatches = 0, int realGlbProps = 0, int glbPropsLoaded = 0,
            int roadClearanceViolations = 0, bool multiMeshBatched = true)
        {
            Pass = pass; Signals = signals; SignalFsmOk = signalFsmOk; PowerOutageOk = powerOutageOk;
            OutageFlickerOk = outageFlickerOk; MultiMeshBatched = multiMeshBatched;
            Signs = signs; ReadableSigns = readableSigns; DistrictSigns = districtSigns;
            Guardrails = guardrails; Pois = pois; PowerSpans = powerSpans; StreetLamps = streetLamps;
            SignalLenses = signalLenses; RealGlbBatches = realGlbBatches; RealGlbProps = realGlbProps;
            GlbPropsLoaded = glbPropsLoaded; RoadClearanceViolations = roadClearanceViolations;
        }
    }

    public static class StreetscapeSignalTiming
    {
        public const float GreenSec = 14.0f;
        public const float YellowSec = 3.0f;
        public const float AllRedSec = 1.0f;
        public const float HalfCycleSec = GreenSec + YellowSec + AllRedSec; // 18.0 s
        public const float FullCycleSec = HalfCycleSec * 2.0f;              // 36.0 s
        public const float OutageFlashHalfSec = 0.5f;
        public const float BrownoutFlickerSec = 1.8f;

        private static readonly string[] StreetNames =
        {
            "MAIN ST", "OAK AVE", "CEDAR BLVD", "RIVER RD", "MILL LN", "PINE ST",
            "MARKET AVE", "HARBOR DR", "ELM ST", "MAPLE RD", "STATION WAY", "UNION BLVD"
        };

        public static void EvaluateOrthogonalPhases(
            float cycleTimeSec, bool gridPowered, out StreetSignalPhase nsPhase, out StreetSignalPhase ewPhase)
        {
            if (!gridPowered)
            {
                nsPhase = StreetSignalPhase.FlashingRedOutage;
                ewPhase = StreetSignalPhase.FlashingRedOutage;
                return;
            }

            var t = ((cycleTimeSec % FullCycleSec) + FullCycleSec) % FullCycleSec;
            if (t < GreenSec) { nsPhase = StreetSignalPhase.Green; ewPhase = StreetSignalPhase.Red; }
            else if (t < GreenSec + YellowSec) { nsPhase = StreetSignalPhase.Yellow; ewPhase = StreetSignalPhase.Red; }
            else if (t < HalfCycleSec) { nsPhase = StreetSignalPhase.Red; ewPhase = StreetSignalPhase.Red; }
            else if (t < HalfCycleSec + GreenSec) { nsPhase = StreetSignalPhase.Red; ewPhase = StreetSignalPhase.Green; }
            else if (t < HalfCycleSec + GreenSec + YellowSec) { nsPhase = StreetSignalPhase.Red; ewPhase = StreetSignalPhase.Yellow; }
            else { nsPhase = StreetSignalPhase.Red; ewPhase = StreetSignalPhase.Red; }
        }

        public static PowerOutageFlickerState EvaluateOutageState(bool gridPowered, float outageElapsedSec)
        {
            if (gridPowered) return PowerOutageFlickerState.SteadyPowered;
            return outageElapsedSec < BrownoutFlickerSec
                ? PowerOutageFlickerState.BrownoutFlicker
                : PowerOutageFlickerState.FlashingRedBackup;
        }

        public static float EvaluateFlickerFactor(int seedIdx, float outageElapsedSec)
        {
            var tick = (int)(outageElapsedSec * 12.0f);
            var h = unchecked((uint)(seedIdx * 73856093 ^ tick * 19349663));
            h ^= h >> 13;
            h *= 1274126177u;
            var norm = (h & 255u) * (1f / 255f);
            return norm < 0.38f ? 0.12f : (norm < 0.72f ? 0.62f : 1.0f);
        }

        public static Color LampColor(StreetSignalPhase phase, bool flashOn) => phase switch
        {
            StreetSignalPhase.Green => new Color(0.18f, 0.96f, 0.42f),
            StreetSignalPhase.Yellow => new Color(1.00f, 0.78f, 0.14f),
            StreetSignalPhase.Red => new Color(0.96f, 0.18f, 0.16f),
            _ => flashOn ? new Color(1.00f, 0.14f, 0.12f) : new Color(0.20f, 0.05f, 0.05f)
        };

        /// <summary>Per-lens emissive color for stacked 3-lens signal head (0=Red top, 1=Amber mid, 2=Green bottom).</summary>
        public static Color LensColor(StreetSignalPhase phase, int lensIndex, bool flashOn) =>
            LensColorWithOutage(phase, lensIndex, flashOn, PowerOutageFlickerState.SteadyPowered, 1f);

        public static Color LensColorWithOutage(
            StreetSignalPhase phase, int lensIndex, bool flashOn,
            PowerOutageFlickerState outageState, float flickerFactor)
        {
            var mult = outageState == PowerOutageFlickerState.BrownoutFlicker ? Math.Clamp(flickerFactor, 0.12f, 1f) : 1f;
            if (outageState == PowerOutageFlickerState.BlackoutDark)
                return new Color(0.08f, 0.05f, 0.05f);

            return lensIndex switch
            {
                0 => phase == StreetSignalPhase.Red || (phase == StreetSignalPhase.FlashingRedOutage && flashOn)
                    ? new Color(1.00f * mult, 0.14f * mult, 0.12f * mult) : new Color(0.16f, 0.04f, 0.04f),
                1 => phase == StreetSignalPhase.Yellow
                    ? new Color(1.00f * mult, 0.76f * mult, 0.10f * mult) : new Color(0.16f, 0.12f, 0.03f),
                _ => phase == StreetSignalPhase.Green
                    ? new Color(0.12f * mult, 0.98f * mult, 0.42f * mult) : new Color(0.03f, 0.14f, 0.06f)
            };
        }

        public static Color StreetLampGlobeColor(bool gridPowered, PowerOutageFlickerState outageState, float flickerFactor)
        {
            if (gridPowered) return new Color(1.00f, 0.84f, 0.56f);
            if (outageState == PowerOutageFlickerState.BrownoutFlicker)
            {
                var m = Math.Clamp(flickerFactor, 0.15f, 0.95f);
                return new Color(0.95f * m, 0.68f * m, 0.34f * m);
            }
            return new Color(0.24f, 0.27f, 0.30f);
        }

        public static string SignLabelText(StreetSignKind kind, int index) =>
            SignLabelText(kind, index, "DOWNTOWN");

        public static string SignLabelText(StreetSignKind kind, int index, string districtName)
        {
            var dist = string.IsNullOrWhiteSpace(districtName) ? "DOWNTOWN" : districtName;
            var street = StreetNames[Math.Abs(index) % StreetNames.Length];
            return kind switch
            {
                StreetSignKind.Stop => "STOP",
                StreetSignKind.SpeedLimit => (index & 1) == 0 ? "SPEED\n35" : "SPEED\n45",
                StreetSignKind.OneWay => "ONE WAY ->",
                StreetSignKind.Crosswalk => "XING",
                StreetSignKind.DistrictStreetName => $"{street}\n{dist}",
                _ => $"EXIT {12 + (Math.Abs(index) % 7)}\n{dist}"
            };
        }

        public static Color SignTextColor(StreetSignKind kind) => kind switch
        {
            StreetSignKind.SpeedLimit => new Color(0.10f, 0.10f, 0.12f),
            StreetSignKind.Crosswalk => new Color(0.10f, 0.10f, 0.12f),
            _ => new Color(0.96f, 0.96f, 0.94f)
        };

        public static Color SignColor(StreetSignKind kind) => kind switch
        {
            StreetSignKind.Stop => new Color(0.82f, 0.14f, 0.14f),
            StreetSignKind.SpeedLimit => new Color(0.92f, 0.92f, 0.90f),
            StreetSignKind.OneWay => new Color(0.16f, 0.18f, 0.22f),
            StreetSignKind.Crosswalk => new Color(0.94f, 0.76f, 0.16f),
            StreetSignKind.DistrictStreetName => new Color(0.10f, 0.44f, 0.24f),
            _ => new Color(0.12f, 0.50f, 0.26f)
        };

        public static Color PoiColor(ParkWildernessPoiKind kind) => kind switch
        {
            ParkWildernessPoiKind.CityParkBench => new Color(0.46f, 0.30f, 0.18f),
            ParkWildernessPoiKind.FootpathTrail => new Color(0.76f, 0.62f, 0.34f),
            ParkWildernessPoiKind.RangerWatchtower => new Color(0.54f, 0.38f, 0.24f),
            ParkWildernessPoiKind.CampsiteClearing => new Color(0.84f, 0.44f, 0.18f),
            _ => new Color(0.42f, 0.48f, 0.34f)
        };
    }
}
