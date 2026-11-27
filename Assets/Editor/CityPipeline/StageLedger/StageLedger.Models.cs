// StageLedger.Models.cs
// Ledger and per-stage fingerprint records shared by the JSON, record and diff paths.
using System;
using System.Collections.Generic;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    internal sealed class StageSnapshot
    {
        public WorldBuildStageId Id;
        public ulong Fingerprint;
        public ulong CodeHash;
        public int ClosureMethods;
        public bool Unmapped;
        public Dictionary<string, ulong> Methods = new Dictionary<string, ulong>(StringComparer.Ordinal);
        public ulong ProfileHash;
        public ulong AssetHash;
        public ulong ChainProfileHash;
        public ulong ChainFingerprint;
        public int Seed;
        public List<string> ProfileFields = new List<string>();
        public Dictionary<string, ulong> ProfileFieldHashes = new Dictionary<string, ulong>(StringComparer.Ordinal);
        public Dictionary<string, ulong> Assets = new Dictionary<string, ulong>(StringComparer.Ordinal);
    }

    internal sealed class LedgerSnapshot
    {
        public string Utc;
        public int Seed;
        public ulong ProfileHash;
        public List<StageSnapshot> Stages = new List<StageSnapshot>();
        public Dictionary<string, ulong> Methods = new Dictionary<string, ulong>(StringComparer.Ordinal);
        public Dictionary<WorldBuildStageId, StageSnapshot> StageById =
            new Dictionary<WorldBuildStageId, StageSnapshot>();
    }
}
