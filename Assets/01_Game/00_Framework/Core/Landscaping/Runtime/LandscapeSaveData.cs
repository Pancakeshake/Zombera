// Plain serializable save DTOs. Every member is a public field and every
// collection is a List/array, so Unity's JsonUtility can round-trip it.
using System;
using System.Collections.Generic;

namespace Zombera.Landscaping
{
    [Serializable]
    public sealed class LandscapeJobState
    {
        public long jobId;
        public int op;
        public int brushKind;
        public float brushCentreX;
        public float brushCentreZ;
        public float brushRadius;
        public float brushWidth;
        public float brushHeight;
        public float brushYaw;
        public float brushFalloff;
        public float paramAmount;
        public float paramTargetHeight;
        public float paramStrength;
        public float limitMaxDepth;
        public float limitMaxHeight;
        public float limitMaxVolume;
        public float limitMaxBrushSide;
        public float limitEased;
        public int planOriginX;
        public int planOriginZ;
        public int planWidth;
        public int planHeight;
        public float[] planTargetDelta;
        public int[] doneUnits;
        public bool requiresBreakTool;
        public int surfaceFamily;
        public float distanceToWater;
        public float nominalCutM3;
        public float nominalFillM3;
        public float workAmountGameMinutes;
        public bool treesCleared;
        public bool completed;
        public float committedCutM3;
        public float committedFillM3;
        public int spoilUnits;
        public double dirtTakeCarry;
        public int dirtTakenUnits;
        public double yieldDirtCarry;
        public double yieldStoneCarry;
        public double yieldClayCarry;
        public int yieldDirtUnits;
        public int yieldStoneUnits;
        public int yieldClayUnits;
        public long[] xpWorkers;
        public float[] xpTotals;
        public long[] claimWorkers;
        public int[] claimUnits;
        public float[] claimProgress;
        public bool[] unitDirtPaid;
        public float[] claimNoiseAccumulator;
        public bool[] claimNoisePulse;
        public int[] touchedTileX;
        public int[] touchedTileZ;
        public float jobMinOldY;
        public float jobMaxOldY;
        public float jobMinNewY;
        public float jobMaxNewY;

        public LandscapeJobState Copy()
        {
            var copy = (LandscapeJobState)MemberwiseClone();
            copy.planTargetDelta = Copy(planTargetDelta);
            copy.doneUnits = Copy(doneUnits);
            copy.xpWorkers = Copy(xpWorkers);
            copy.xpTotals = Copy(xpTotals);
            copy.claimWorkers = Copy(claimWorkers);
            copy.claimUnits = Copy(claimUnits);
            copy.claimProgress = Copy(claimProgress);
            copy.unitDirtPaid = Copy(unitDirtPaid);
            copy.claimNoiseAccumulator = Copy(claimNoiseAccumulator);
            copy.claimNoisePulse = Copy(claimNoisePulse);
            copy.touchedTileX = Copy(touchedTileX);
            copy.touchedTileZ = Copy(touchedTileZ);
            return copy;
        }

        private static float[] Copy(float[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new float[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static int[] Copy(int[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new int[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static long[] Copy(long[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new long[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static bool[] Copy(bool[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new bool[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }
    }

    [Serializable]
    public sealed class LandscapeXpLedgerState
    {
        public long[] cellKeys;
        public long[] lastJobIds;
        public int[] jobVisits;
        public float[] lastGameHours;
        public bool[] used;

        public LandscapeXpLedgerState Copy()
        {
            var copy = (LandscapeXpLedgerState)MemberwiseClone();
            copy.cellKeys = Copy(cellKeys);
            copy.lastJobIds = Copy(lastJobIds);
            copy.jobVisits = Copy(jobVisits);
            copy.lastGameHours = Copy(lastGameHours);
            copy.used = Copy(used);
            return copy;
        }

        private static long[] Copy(long[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new long[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static int[] Copy(int[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new int[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static float[] Copy(float[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new float[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static bool[] Copy(bool[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new bool[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }
    }

    [Serializable]
    public sealed class LandscapeTileRecord
    {
        public int tileX;
        public int tileZ;
        public int seed;
        public int format;
        public string fingerprint;
        public string payload;

        public LandscapeTileRecord Copy()
        {
            return new LandscapeTileRecord
            {
                tileX = tileX,
                tileZ = tileZ,
                seed = seed,
                format = format,
                fingerprint = fingerprint,
                payload = payload,
            };
        }
    }

    [Serializable]
    public sealed class LandscapeSaveData
    {
        public List<LandscapeTileRecord> tiles = new();
        public List<LandscapeJobState> jobs = new();
        public LandscapeXpLedgerState xpLedger = new();

        public LandscapeSaveData Copy()
        {
            var copy = new LandscapeSaveData();
            if (xpLedger != null)
            {
                copy.xpLedger = xpLedger.Copy();
            }
            if (tiles != null)
            {
                for (int i = 0; i < tiles.Count; i++)
                {
                    copy.tiles.Add(tiles[i] != null ? tiles[i].Copy() : null);
                }
            }

            if (jobs != null)
            {
                for (int i = 0; i < jobs.Count; i++)
                {
                    copy.jobs.Add(jobs[i] != null ? jobs[i].Copy() : null);
                }
            }

            return copy;
        }
    }
}
