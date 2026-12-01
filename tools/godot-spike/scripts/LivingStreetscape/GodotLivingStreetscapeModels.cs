// GodotLivingStreetscapeModels.cs — Milestone G55 WorldBuilder 55-Stage Living Streetscape models:
// Stage 24/26 road markings, signs & guardrails; Stage 25 live traffic signal FSMs + G38 outage mode;
// Stage 27/31/42 parks, footpaths & wilderness POIs; Stage 29 sagging catenary overhead power spans.

using Godot;

namespace Zombera.GodotSpike
{
    public enum StreetSignalPhase : byte { Green = 0, Yellow = 1, Red = 2, FlashingRedOutage = 3 }
    public enum StreetSignKind : byte { Stop = 0, SpeedLimit = 1, OneWay = 2, Crosswalk = 3, HighwayExit = 4 }
    public enum ParkWildernessPoiKind : byte { CityParkBench = 0, FootpathTrail = 1, RangerWatchtower = 2, CampsiteClearing = 3, PicnicShelter = 4 }

    public struct TrafficSignalJunction
    {
        public int JunctionId;
        public Vector2 PosXZ;
        public float GroundY;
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

    public readonly struct LivingStreetscapeSelfTestResult
    {
        public readonly bool Pass, SignalFsmOk, PowerOutageOk;
        public readonly int Signals, SignalLenses, Signs, ReadableSigns, Guardrails, Pois, PowerSpans;

        public LivingStreetscapeSelfTestResult(
            bool pass, int signals, bool signalFsmOk, bool powerOutageOk,
            int signs, int guardrails, int pois, int powerSpans,
            int signalLenses = 0, int readableSigns = 0)
        {
            Pass = pass; Signals = signals; SignalFsmOk = signalFsmOk; PowerOutageOk = powerOutageOk;
            Signs = signs; Guardrails = guardrails; Pois = pois; PowerSpans = powerSpans;
            SignalLenses = signalLenses; ReadableSigns = readableSigns;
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

        public static Color LampColor(StreetSignalPhase phase, bool flashOn) => phase switch
        {
            StreetSignalPhase.Green => new Color(0.18f, 0.96f, 0.42f),
            StreetSignalPhase.Yellow => new Color(1.00f, 0.78f, 0.14f),
            StreetSignalPhase.Red => new Color(0.96f, 0.18f, 0.16f),
            _ => flashOn ? new Color(1.00f, 0.14f, 0.12f) : new Color(0.20f, 0.05f, 0.05f)
        };

        /// <summary>Per-lens emissive color for stacked 3-lens signal head (0=Red top, 1=Amber mid, 2=Green bottom).</summary>
        public static Color LensColor(StreetSignalPhase phase, int lensIndex, bool flashOn) => lensIndex switch
        {
            0 => phase == StreetSignalPhase.Red || (phase == StreetSignalPhase.FlashingRedOutage && flashOn)
                ? new Color(1.00f, 0.14f, 0.12f) : new Color(0.16f, 0.04f, 0.04f),
            1 => phase == StreetSignalPhase.Yellow
                ? new Color(1.00f, 0.76f, 0.10f) : new Color(0.16f, 0.12f, 0.03f),
            _ => phase == StreetSignalPhase.Green
                ? new Color(0.12f, 0.98f, 0.42f) : new Color(0.03f, 0.14f, 0.06f)
        };

        public static string SignLabelText(StreetSignKind kind, int index) => kind switch
        {
            StreetSignKind.Stop => "STOP",
            StreetSignKind.SpeedLimit => (index & 1) == 0 ? "SPEED\n35" : "SPEED\n45",
            StreetSignKind.OneWay => "ONE WAY ->",
            StreetSignKind.Crosswalk => "XING",
            _ => $"EXIT {12 + (index % 7)}\nDOWNTOWN"
        };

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
