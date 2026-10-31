// Every balance constant for the wanted system, in one plain serialisable-by-hand object.
namespace Zombera.Wanted
{
    public sealed class WantedTuning
    {
        // Star thresholds; index 0 is unused so star number == array index.
        public int[] StarThresholds = { 0, 10, 30, 60, 100, 160 };
        public int HeatCap = 200;

        // Heat per crime.
        public int TrespassHeat = 8;
        public int RestrictedTrespassHeat = 15;
        public int ForcedEntryHeat = 15;
        public int PickpocketHeat = 10;
        public int FailedPickpocketHeat = 12;
        public int ContainerTheftHeat = 10;
        public int VehicleTheftHeat = 25;
        public int AssaultHeat = 20;
        public int KnockoutHeat = 30;
        public int MurderHeat = 60;
        public int AssaultPoliceHeat = 40;
        public int KillPoliceHeat = 100;
        public int VandalismHeat = 10;
        public int PoliceVehicleTheftHeat = 40;
        public int GunDischargeHeat = 6;

        // Assault combo and grouping, plus the quieter gun-discharge stack.
        public int AssaultPerExtraActHeat = 5;
        public int AssaultExtraCap = 20;
        public float AssaultWindowSeconds = 10f;
        public int GunDischargePerExtraActHeat = 1;
        public int GunDischargeExtraCap = 6;
        public float GunDischargeWindowSeconds = 10f;
        public float DedupeWindowSeconds = 5f;
        public float TrespassGraceSeconds = 10f;

        // Report paths.
        public float PoliceReportSeconds = 0f;
        public float PhoneSeconds = 8f;
        public float FleeSeconds = 25f;
        public float FleeDistanceMeters = 60f;
        public float PhoneShare = 0.6f;
        public float CollapsedPhoneShare = 0.3f;
        public float CollapsePhoneThreshold = 0.5f;

        // Sub-star heat (below the 1-star threshold) lingers this long after the last report, then clears.
        public float SubStarDecaySeconds = 120f;

        // Response arrival.
        public int[] ResponseBaseSeconds = { 0, 90, 60, 45, 30, 20 };
        public float FreeRouteMeters = 300f;
        public float RouteSpeedMetersPerSecond = 10f;
        public float ArrivalClampSeconds = 300f;
        public float StraightLineRouteFactor = 1.4f;

        // Presence bands and their effect.
        public float PresenceStrained01 = 0.25f;
        public float PresenceCollapsing01 = 0.5f;
        public float PresenceGone01 = 0.75f;
        public float[] PresenceMultiplier = { 1f, 1.5f, 2.5f, 0f };
        public int[] PresenceMaxPackageStars = { 5, 4, 2, 0 };

        // Units, escalation, waves.
        public int[] CarsPerStar = { 0, 1, 2, 3, 4, 4 };
        public int[] OfficersPerStar = { 0, 2, 4, 6, 8, 8 };
        public float WaveSeconds = 60f;

        // Officers (w3b). Shoot on sight starts at 4 stars (PLAN 6.1); a sidearm is carried at 1-3,
        // a rifle at 4 and the 5-star package is the heavy armed response.
        public int OfficerShootOnSightStars = 4;
        public int OfficerRifleStars = 4;
        public int OfficerHeavyWeaponStars = 5;
        public float OfficerStopRadiusMeters = 6f;
        public float OfficerArrestRadiusMeters = 3f;
        public float OfficerDespawnDistanceMeters = 140f;
        public float OfficerRetreatDistanceMeters = 12f;
        public float OfficerRetreatHealth01 = 0.25f;
        public float OfficerZombieRadiusMeters = 10f;
        public float OfficerTickSeconds = 0.2f;
        public float OfficerSpawnMinMeters = 40f;
        public float OfficerSpawnMaxMeters = 60f;
        public int OfficerMaxActive = 16;
        public float OfficerSeatStaggerSeconds = 0.35f;
        public int OfficerSpawnDirections = 12;

        // Search.
        public int[] SearchSecondsByStar = { 0, 30, 45, 60, 90, 120 };
        public float SearchRadiusStartMeters = 15f;
        public float SearchRadiusGrowthMetersPerSecond = 2f;
        public float SearchRadiusMaxMeters = 80f;
        public int HouseSearchStars = 3;

        // Cooldown and memory; cooldown index is the star being left.
        public int[] CooldownSecondsByStar = { 0, 45, 60, 90, 120, 180 };
        public float MemorySeconds = 300f;

        // Stop consequences.
        public int FinePerStar = 50;
        public int BribePerStar = 100;
        public float JailHoursPerStar = 4f;
        public float DetentionHours = 1f;

        // Law standing.
        public int LawStandingAssaultPolice = -10;
        public int LawStandingKillPolice = -25;
        public int LawStandingFinePaid = 5;
        public int LawStandingIntimidate = -5;
        public int LawAtWarThreshold = -50;

        // Fixed capacities.
        public int MaxPerpetrators = 32;
        public int MaxPendingReports = 64;
        public int MaxReportsPerGroup = 8;
        public int MaxGroups = 64;
        public int EventCapacity = 128;
        public int FeedBatch = 64;

        // CrimeKind-indexed snapshot of the heat fields above; CrimeCatalog.BaseHeat is one array read.
        internal readonly int[] BaseHeatByCrime;

        public WantedTuning()
        {
            BaseHeatByCrime = new int[(int)CrimeKind.GunDischarge + 1];
            RebuildBaseHeat();
        }

        /// <summary>
        /// Re-snapshots the heat fields into <see cref="BaseHeatByCrime"/>. The constructor calls this;
        /// call it again after changing any heat field, because BaseHeat reads only the table.
        /// </summary>
        public void RebuildBaseHeat()
        {
            BaseHeatByCrime[(int)CrimeKind.None] = 0;
            BaseHeatByCrime[(int)CrimeKind.Trespass] = TrespassHeat;
            BaseHeatByCrime[(int)CrimeKind.RestrictedTrespass] = RestrictedTrespassHeat;
            BaseHeatByCrime[(int)CrimeKind.ForcedEntry] = ForcedEntryHeat;
            BaseHeatByCrime[(int)CrimeKind.Pickpocket] = PickpocketHeat;
            BaseHeatByCrime[(int)CrimeKind.FailedPickpocket] = FailedPickpocketHeat;
            BaseHeatByCrime[(int)CrimeKind.ContainerTheft] = ContainerTheftHeat;
            BaseHeatByCrime[(int)CrimeKind.VehicleTheft] = VehicleTheftHeat;
            BaseHeatByCrime[(int)CrimeKind.Assault] = AssaultHeat;
            BaseHeatByCrime[(int)CrimeKind.Knockout] = KnockoutHeat;
            BaseHeatByCrime[(int)CrimeKind.Murder] = MurderHeat;
            BaseHeatByCrime[(int)CrimeKind.AssaultPolice] = AssaultPoliceHeat;
            BaseHeatByCrime[(int)CrimeKind.KillPolice] = KillPoliceHeat;
            BaseHeatByCrime[(int)CrimeKind.Vandalism] = VandalismHeat;
            BaseHeatByCrime[(int)CrimeKind.PoliceVehicleTheft] = PoliceVehicleTheftHeat;
            BaseHeatByCrime[(int)CrimeKind.GunDischarge] = GunDischargeHeat;
        }

        public static WantedTuning CreateDefault()
        {
            return new WantedTuning();
        }
    }
}
