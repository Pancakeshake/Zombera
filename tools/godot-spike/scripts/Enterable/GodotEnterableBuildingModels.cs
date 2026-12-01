// GodotEnterableBuildingModels.cs — Milestone G31 data models for seamless enterable
// streamed buildings (doors, windows, barricading, lockpicking, on-demand roof cutaway & self-test).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public enum EnterableDoorState : byte
    {
        Closed = 0,
        Open = 1,
        Locked = 2,
        Barricaded = 3,
        Broken = 4
    }

    public enum EnterableWindowState : byte
    {
        Intact = 0,
        Open = 1,
        Smashed = 2,
        Barricaded = 3
    }

    public sealed class EnterableDoorRecord
    {
        public const int MaxPlanks = 4;
        public const float HpPerPlank = 65f;

        public int DoorIndex;
        public string Label = "Front Door";
        public Vector3 LocalPos;
        public Vector3 WorldPos;
        public float LocalYawRad;
        public float WidthM = 1.05f;
        public float HeightM = 2.15f;
        public EnterableDoorState State = EnterableDoorState.Closed;
        public int PlankCount;
        public float Hp = 100f;
        public float LockpickProgress;
        public float CurrentAngleRad;
        public float TargetAngleRad;

        public bool BlocksMovement => State is EnterableDoorState.Closed or EnterableDoorState.Locked or EnterableDoorState.Barricaded;
        public bool BlocksZombies => State is EnterableDoorState.Locked or EnterableDoorState.Barricaded;
    }

    public sealed class EnterableWindowRecord
    {
        public const int MaxPlanks = 4;
        public const float HpPerPlank = 55f;

        public int WindowIndex;
        public Vector3 LocalPos;
        public Vector3 WorldPos;
        public float LocalYawRad;
        public float WidthM = 1.35f;
        public float HeightM = 1.15f;
        public float SillY = 0.95f;
        public EnterableWindowState State = EnterableWindowState.Intact;
        public int PlankCount;
        public float Hp = 50f;
        public bool GlassShardDanger;

        public bool CanClimbThrough => State is EnterableWindowState.Open or EnterableWindowState.Smashed;
    }

    public sealed class EnterableBuildingProxy
    {
        public int BuildingIndex = -1;
        public string BuildingUse = "";
        public Vector3 Origin;
        public float YawRad;
        public float WidthM;
        public float DepthM;
        public float HeightM;
        public bool RoofCutawayActive;
        public float CutawayBlend;
        public bool InteriorLootSeeded;
        public bool OwnedByPlayer;
        public readonly List<EnterableDoorRecord> Doors = new(2);
        public readonly List<EnterableWindowRecord> Windows = new(6);

        public Vector3 LocalToWorld(Vector3 localPos)
        {
            var rot = Basis.FromEuler(new Vector3(0f, -YawRad, 0f));
            return Origin + rot * localPos;
        }

        public Vector3 WorldToLocal(Vector3 worldPos)
        {
            var invRot = Basis.FromEuler(new Vector3(0f, YawRad, 0f));
            return invRot * (worldPos - Origin);
        }

        public bool ContainsXZ(Vector2 worldXZ, float marginM)
        {
            var local = WorldToLocal(new Vector3(worldXZ.X, Origin.Y, worldXZ.Y));
            return MathF.Abs(local.X) <= WidthM * 0.5f + marginM
                && MathF.Abs(local.Z) <= DepthM * 0.5f + marginM;
        }
    }

    public sealed class EnterableBuildingSnapshot
    {
        public EnterableDoorState[] DoorStates = Array.Empty<EnterableDoorState>();
        public int[] DoorPlanks = Array.Empty<int>();
        public float[] DoorHp = Array.Empty<float>();
        public EnterableWindowState[] WindowStates = Array.Empty<EnterableWindowState>();
        public int[] WindowPlanks = Array.Empty<int>();
        public bool[] WindowGlassDanger = Array.Empty<bool>();
        public bool InteriorLootSeeded;
    }

    public sealed record EnterableBuildingsSelfTestResult(
        bool Ok, int Buildings, bool CutawayOk, bool DoorStatesOk,
        bool BarricadeOk, bool WindowSmashOk, bool EvictOk,
        bool PlanksOk = true, bool ShardBurstOk = true)
    {
        public string FormatSmokeLine() =>
            $"[EnterableBldgs] SelfTest={(Ok ? "PASS" : "FAIL")} Buildings={Buildings} " +
            $"CutawayOk={CutawayOk} DoorStatesOk={DoorStatesOk} BarricadeOk={BarricadeOk} " +
            $"WindowSmashOk={WindowSmashOk} EvictOk={EvictOk} PlanksOk={PlanksOk} ShardBurstOk={ShardBurstOk}";
    }
}
