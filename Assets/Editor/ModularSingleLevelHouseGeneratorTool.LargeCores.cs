#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     One fixed stair shaft. The flights sit in the back band (z=2), so the corridor row
        ///     (z=1) stays clear and the two side columns are joined through the middle column.
        ///     A core carries the cell and rotation of its own even- and odd-level flights.
        /// </summary>
        internal readonly struct LargeCoreRect
        {
            internal readonly int X0;
            internal readonly int Z0;
            internal readonly int X1;
            internal readonly int Z1;
            internal readonly (int ix, int iz) EvenStair;
            internal readonly (int ix, int iz) OddStair;
            internal readonly float EvenStairRotation;
            internal readonly float OddStairRotation;

            internal LargeCoreRect(int x0, int z0, int x1, int z1)
                : this(x0, z0, x1, z1, (x0, z0 + 2), 0f, (x0 + 2, z0 + 2), 0f)
            {
            }

            internal LargeCoreRect(int x0, int z0, int x1, int z1,
                (int ix, int iz) evenStair, float evenStairRotation,
                (int ix, int iz) oddStair, float oddStairRotation)
            {
                X0 = x0;
                Z0 = z0;
                X1 = x1;
                Z1 = z1;
                EvenStair = evenStair;
                OddStair = oddStair;
                EvenStairRotation = evenStairRotation;
                OddStairRotation = oddStairRotation;
            }

            internal bool Contains(int ix, int iz) =>
                ix >= X0 && ix < X1 && iz >= Z0 && iz < Z1;
        }

        /// <summary>
        ///     Two 3x4 shafts, one at each end. A third shaft in the middle appears once the long axis
        ///     is wide enough for a 12-cell travel radius.
        /// </summary>
        internal static List<LargeCoreRect> LargeCoresForWidth(int width)
        {
            var cores = new List<LargeCoreRect>(3);
            if (width < 6)
                return cores;

            cores.Add(new LargeCoreRect(0, 0, 3, 4));
            cores.Add(new LargeCoreRect(width - 3, 0, width, 4));
            // 26 is the first width whose 12-cell travel radius cannot be met from two end cores.
            if (width >= 26)
            {
                var middleX = (width - 3) / 2;
                cores.Add(new LargeCoreRect(middleX, 0, middleX + 3, 4));
            }

            return cores;
        }

        /// <summary>Hospital, house and tower plans keep their cores; police, gas stations, pharmacies and schools have none.</summary>
        private static List<LargeCoreRect> LargeCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) =>
            UsesTowerProgram(template) ? TowerCoresFor(plan)
            : UsesPoliceProgram(template) ? PoliceCoresFor(plan, template) // police-station dispatch
            : UsesBankProgram(template) ? BankCoresFor(plan, template) // bank dispatch
            : UsesGasStationProgram(template) ? GasStationCoresFor(plan, template) // gas-station dispatch
            : UsesWarehouseProgram(template) ? WarehouseCoresFor(plan, template) // warehouse dispatch
            : UsesFactoryProgram(template) ? new List<LargeCoreRect>() // factory dispatch
            : UsesPharmacyProgram(template) ? PharmacyCoresFor(plan, template) // pharmacy dispatch
            : template != null && template.LotType == Zombera.World.City.CityDistrictType.Hospital ? HospitalCoresFor(plan, template) // hospital-layout dispatch
            : UsesRestaurantProgram(template) ? RestaurantCoresFor(plan, template) // restaurant dispatch
            : UsesPostOfficeProgram(template) ? PostOfficeCoresFor(plan, template) // post-office dispatch
            : UsesSupermarketProgram(template) ? SupermarketCoresFor(plan, template) // supermarket dispatch
            : UsesGymProgram(template) ? GymCoresFor(plan, template) // gym dispatch
            : UsesPrisonProgram(template) ? PrisonCoresFor(plan, template) // prison-campus dispatch
            : UsesMallProgram(template) ? MallCoresFor(plan, template) // shopping-mall dispatch
            : UsesGunStoreProgram(template) ? GunStoreCoresFor(plan, template) // gun-store dispatch
            : UsesFireStationProgram(template) ? new List<LargeCoreRect>() // fire-station dispatch
            : UsesHardwareStoreProgram(template) ? HardwareStoreCoresFor(plan, template) // hardware-store dispatch
            : UsesHotelProgram(template) ? HotelCoresFor(plan, template) // hotel dispatch
            : UsesMotelProgram(template) ? new List<LargeCoreRect>()
            : UsesOfficeProgram(template) ? OfficeCoresFor(plan) // office-building dispatch
            : UsesSchoolProgram(template) ? SchoolCoresFor(plan, template) // high-school dispatch
            : UsesLibraryProgram(template) ? LibraryCoresFor(plan, template) // library dispatch
            : UsesChurchProgram(template) ? ChurchCoresFor(plan, template) // church dispatch
            : LargeCoresForWidth(plan.Width);

        /// <summary>The flight alternates between the core's two stored cells.</summary>
        internal static (int ix, int iz) LargeStairCell(LargeCoreRect core, int level) =>
            (level & 1) == 0 ? core.EvenStair : core.OddStair;

        internal static float LargeStairRotation(LargeCoreRect core, int level) =>
            (level & 1) == 0 ? core.EvenStairRotation : core.OddStairRotation;

        private static bool TryPlanLargeCores(GenerationPlan plan, ResidentialHouseTemplate template,
            out StairTransition[] transitions)
        {
            transitions = System.Array.Empty<StairTransition>();
            if (plan == null || !UsesLargeProgram(template))
                return false;

            return TryPlanLargeCores(plan, LargeCoresFor(plan, template), out transitions);
        }

        /// <summary>
        ///     Plans one transition per core per level pair, using each core's own stair pattern.
        /// </summary>
        private static bool TryPlanLargeCores(GenerationPlan plan, IReadOnlyList<LargeCoreRect> cores,
            out StairTransition[] transitions)
        {
            transitions = System.Array.Empty<StairTransition>();
            if (plan != null && plan.FloorCount <= 1)
                return true;
            if (plan == null || cores == null || !CoresFit(plan, cores))
                return false;

            var planned = new List<StairTransition>(cores.Count * plan.FloorCount);
            for (var level = 0; level < plan.FloorCount - 1; level++)
            {
                for (var c = 0; c < cores.Count; c++)
                {
                    var cell = LargeStairCell(cores[c], level);
                    planned.Add(new StairTransition(level, cell.ix, cell.iz,
                        LargeStairRotation(cores[c], level)));
                }
            }

            transitions = planned.ToArray();
            return true;
        }

        private static bool CoresFit(GenerationPlan plan, IReadOnlyList<LargeCoreRect> cores)
        {
            if (cores.Count == 0)
                return false;

            for (var c = 0; c < cores.Count; c++)
            {
                var core = cores[c];
                if (core.X0 < 0 || core.Z0 < 0 || core.X1 > plan.Width || core.Z1 > plan.Depth ||
                    core.X1 <= core.X0 || core.Z1 <= core.Z0)
                    return false;
            }

            return true;
        }
    }
}
#endif
