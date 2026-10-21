// ClearGeneratedAvatars.cs
// Destroy the generated avatar groups so the next build starts from an empty scene.
//
// WHY THIS EXISTS. `UMAGeneratorBuiltin` builds on editor update, and building 60 catalogue avatars in one
// call leaves later builds with `wardrobeSet` set but NO renderer at all - measured: ~FullOutfit and the
// bare reference both reported renderers=0 while single-garment avatars in the same session were fine.
// Clearing the heavy group before building the one under test distinguishes "the generator was saturated"
// from "this avatar is broken".
//
// Run:
//   unity command run_script --file AgentScripts/ClearGeneratedAvatars.cs --entry ClearGeneratedAvatars.All --project-path A:\Zombera

using UnityEngine;

public static class ClearGeneratedAvatars
{
    public static string All()
    {
        var removed = 0;
        var names = new[] { "~AllClothing", "~GarmentLineup", "~FullOutfit" };
        for (var i = 0; i < names.Length; i++)
        {
            var found = GameObject.Find(names[i]);
            if (found == null)
                continue;
            Object.DestroyImmediate(found);
            removed++;
        }

        return "destroyed " + removed + " avatar group(s)";
    }

    public static string AllButFullOutfit()
    {
        var removed = 0;
        var names = new[] { "~AllClothing", "~GarmentLineup" };
        for (var i = 0; i < names.Length; i++)
        {
            var found = GameObject.Find(names[i]);
            if (found == null)
                continue;
            Object.DestroyImmediate(found);
            removed++;
        }

        return "destroyed " + removed + " group(s), kept ~FullOutfit";
    }
}
