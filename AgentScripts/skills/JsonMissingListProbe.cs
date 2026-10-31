// Skills S1: proves what native JsonUtility does with a List field whose key is absent, at the nesting a save uses.
// REAL lines use the shipped GameSaveData, whose weaponRuntime.reserves and equipment fields are the same pattern
// as UnitStatsSaveData.extendedStats (a List with a new() initialiser, in the Zombera.Gameplay assembly), so this
// needs none of the S1 code on live. MIRROR lines repeat it with types local to this script's own assembly, to
// explain why the first version of this probe threw. No indexing without a count check, so it cannot throw on a
// short list. Touches no asset, no scene and no save. Read-only: returns one result line.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;

public static class JsonMissingListProbe
{
    [Serializable]
    public sealed class Entry
    {
        public int key;
    }

    [Serializable]
    public sealed class Stats
    {
        public int melee;
        public List<Entry> extendedStats = new();
    }

    [Serializable]
    public sealed class Member
    {
        public string unitId;
        public Stats stats = new();
    }

    [Serializable]
    public sealed class Save
    {
        public Stats player = new();
        public List<Member> squad = new();
    }

    // No reserves or equipment keys anywhere; retired toughness key kept to match real old saves.
    private const string RealOld =
        "{\"player\":{\"stats\":{\"melee\":60,\"toughness\":9},\"weaponRuntime\":{\"currentAmmo\":3}}," +
        "\"squad\":[{\"unitId\":\"a\",\"stats\":{\"melee\":40},\"weaponRuntime\":{\"currentAmmo\":4}}]}";

    private const string RealNew =
        "{\"player\":{\"weaponRuntime\":{\"reserves\":[{\"weaponId\":\"r\",\"rounds\":7}]}}," +
        "\"squad\":[{\"unitId\":\"a\",\"weaponRuntime\":{\"reserves\":[]}}]}";

    private const string MirrorOld = "{\"player\":{\"melee\":60},\"squad\":[{\"unitId\":\"a\",\"stats\":{\"melee\":40}}]}";

    public static string Run()
    {
        var result = "JSONPROBE " + Real() + " | " + Mirror();
        Debug.Log(result);
        return result;
    }

    private static string Real()
    {
        var old = JsonUtility.FromJson<GameSaveData>(RealOld);
        var fresh = JsonUtility.FromJson<GameSaveData>(RealNew);
        var again = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(fresh));

        var line = $"REAL oldMelee={old.player.stats.melee} oldReserves={Describe(old.player.weaponRuntime.reserves)} " +
                   $"oldEquipment={Describe(old.player.equipment)} oldSquad={Describe(old.squad)}";
        if (old.squad != null && old.squad.Count > 0)
            line += $" squadMelee={old.squad[0].stats.melee} squadReserves={Describe(old.squad[0].weaponRuntime.reserves)}" +
                    $" squadEquipment={Describe(old.squad[0].equipment)}";

        line += $" newReserves={Describe(fresh.player.weaponRuntime.reserves)} roundTrip={Describe(again.player.weaponRuntime.reserves)}";
        if (again.player.weaponRuntime.reserves is { Count: > 0 })
            line += $" rounds={again.player.weaponRuntime.reserves[0].rounds}";

        return line;
    }

    private static string Mirror()
    {
        var old = JsonUtility.FromJson<Save>(MirrorOld);
        return $"MIRROR melee={old.player.melee} list={Describe(old.player.extendedStats)} squad={Describe(old.squad)}";
    }

    private static string Describe<T>(List<T> list)
    {
        return list == null ? "null" : "count" + list.Count;
    }
}
