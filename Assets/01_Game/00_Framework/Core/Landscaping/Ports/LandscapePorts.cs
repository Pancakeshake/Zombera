// Every external dependency of the landscaping runtime, kept as a small port so
// the Unity-free logic can be proven offline with recording fakes.
namespace Zombera.Landscaping
{
    public struct ToolInfo
    {
        public bool HasDig;
        public int DigTier;
        public bool HasBreak;
        public int BreakTier;
        public int Quality;

        public ToolInfo(bool hasDig, int digTier, bool hasBreak, int breakTier, int quality)
        {
            HasDig = hasDig;
            DigTier = digTier;
            HasBreak = hasBreak;
            BreakTier = breakTier;
            Quality = quality < 0 ? 0 : (quality > 4 ? 4 : quality);
        }

        public static ToolInfo Hands => new ToolInfo(false, -1, false, -1, 1);
    }

    public interface ILandscapeMaterialPort
    {
        /// <summary>Deposits up to <paramref name="units"/>; returns how many were accepted.</summary>
        int Deposit(float siteX, float siteZ, MaterialKind kind, int units);

        /// <summary>All-or-nothing take for a raise/berm unit.</summary>
        bool TryTakeDirt(float siteX, float siteZ, int units);
    }

    public interface ILandscapeNoisePort
    {
        void Emit(float x, float y, float z, float radius, long workerId);
    }

    public interface ILandscapeWitnessPort
    {
        void ReportVandalism(long workerId, float x, float y, float z, long ownerKey);
    }

    public interface IForeignLandQuery
    {
        bool TryGetForeignOwner(float x, float z, out long ownerKey);
    }

    public interface INavRegionPort
    {
        void RequestRegionRebake(WorldAabb bounds);
    }

    public interface ILandscapeXpSink
    {
        void Grant(long workerId, float xp);
    }

    public interface IWorkerToolQuery
    {
        ToolInfo Get(long workerId);
    }

    /// <summary>
    ///     Optional wear capability. Kept separate from <see cref="IWorkerToolQuery" /> so the frozen L3 probe's
    ///     FixedTools (which predates the plan's wear hook) does not have to implement it; the handler wears
    ///     only when the query also implements this interface.
    /// </summary>
    public interface IWorkerToolWear
    {
        /// <summary>Consumes <paramref name="uses"/> durability from the tool the worker is using.</summary>
        void Wear(long workerId, int uses);
    }

    public interface IWorkerSkillQuery
    {
        float Eased01(long workerId);
    }

    public interface IProtectionSource
    {
        /// <summary>Stamps this source (roads, buildings, structures, water) into the mask.</summary>
        void Stamp(ProtectionMask mask, HeightPatch rect);
    }

    /// <summary>
    ///     A protection source backed by Base Building's live structure footprints. A player order needs
    ///     one of these with <see cref="IsAvailable"/> true; a road or water source alone never satisfies
    ///     the L4 gate (PLAN §10 item 14).
    /// </summary>
    public interface IStructureProtectionSource : IProtectionSource
    {
        /// <summary>True while a live structure source is registered for this session.</summary>
        bool IsAvailable { get; }
    }
}
