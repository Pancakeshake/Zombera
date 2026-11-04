// R3: the pack horse (Horse_LP) on the clear run, one-press gait steps and its seat shots.
// Needs the merged file: the spawn reuses ClearRun's search and Seat's shot helper.
namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const string LpPrefabPath = "Assets/01_Game/02_World/Riding/Resources/Riding/Horse_LP.prefab";

        public static string SpawnLpHorseOnClearRun() => SpawnPrefabOnClearRun(LpPrefabPath);

        /// <summary>One gait press up from the current gait: halt, walk, trot, canter, gallop.</summary>
        public static string GaitUp() => Ride(1, 0f);

        /// <summary>
        ///     The controlled unit's own move speeds: its NavMeshAgent speed, then every serialized float whose name
        ///     says speed on its components. Reads only; run it unmounted so no riding override is in effect.
        /// </summary>
        public static string PlayerSpeeds()
        {
            var unit = DirectControlRegistry.Current;
            if (unit == null) return "[FAIL] no controlled unit";

            var sb = new System.Text.StringBuilder(512);
            var agent = unit.GetComponentInParent<UnityEngine.AI.NavMeshAgent>();
            sb.Append("unit=" + unit.name + " agentSpeed=" + (agent != null ? agent.speed.ToString("F2") : "none"));
            foreach (var component in unit.GetComponentsInParent<MonoBehaviour>(true))
            {
                if (component == null) continue;
                var so = new SerializedObject(component);
                var property = so.GetIterator();
                while (property.NextVisible(true))
                {
                    if (property.propertyType != SerializedPropertyType.Float) continue;
                    if (property.name.IndexOf("speed", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    sb.Append(" | " + component.GetType().Name + "." + property.propertyPath + "=" +
                              property.floatValue.ToString("F2"));
                }
            }
            return sb.ToString();
        }

        public static string ShotLpSide() => SeatShot("lp", false);
        public static string ShotLpBehind() => SeatShot("lp", true);
    }
}
