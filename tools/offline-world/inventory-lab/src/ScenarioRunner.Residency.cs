using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        /// <summary>
        /// S6 on a real sandbox residents-final.ndjson: every house gets a household-owned
        /// container and TheftRules must call it lapsed when living==0 while residents>0.
        /// </summary>
        private static ScenarioResult Run6Sandbox(LabData data, int[] seeds, string residentsPath)
        {
            var residency = SandboxResidency.Load(residentsPath);
            var houses = 0;
            var lapsed = 0;
            var owned = 0;
            var empty = 0;
            for (var i = 0; i < residency.Houses.Count; i++)
            {
                var house = residency.Houses[i];
                if (house.Residents < 0 || house.Living < 0 || house.Living > house.Residents)
                {
                    return Fail(
                        "S6",
                        "D4 lapse",
                        "sandbox counts are consistent",
                        "bad counts for " + house.StableKey + ": residents=" + house.Residents +
                        " living=" + house.Living);
                }

                var owner = ItemOwner.Household(house.StableKey);
                var fixture = LabFixtures.Create(
                    data,
                    ContainerIds.House(house.StableKey, 0),
                    ContainerKind.Fridge,
                    owner,
                    (uint)seeds[0],
                    new WorldPoint(0f, 0f, 0f),
                    "Kitchen",
                    "Food",
                    "lab");
                LabFixtures.Add(fixture, "food_canned", 1);
                var decision = TheftRules.Decide(
                    owner,
                    residency.AllResidentsDeadOrTurned(house.StableKey));
                var expectedTheft = house.Living > 0;
                if (decision.IsTheft != expectedTheft ||
                    (decision.IsTheft && decision.OwnerKey != owner.StolenKey))
                {
                    return Fail(
                        "S6",
                        "D4 lapse",
                        "sandbox living/residents match D4",
                        "house=" + house.StableKey + " residents=" + house.Residents +
                        " living=" + house.Living + " theft=" + decision.IsTheft);
                }

                houses++;
                if (house.Residents == 0)
                {
                    empty++;
                }
                else if (house.Living == 0)
                {
                    lapsed++;
                }
                else
                {
                    owned++;
                }
            }

            return Pass(
                "S6",
                "D4 lapse",
                "living==0 & residents>0 not theft; living>0 theft; residents==0 not theft",
                "houses=" + houses + ", lapsed=" + lapsed + ", owned=" + owned + ", empty=" + empty);
        }
    }
}
