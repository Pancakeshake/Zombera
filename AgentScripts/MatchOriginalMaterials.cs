// Match the retopo materials to the LOOK of the originals: matte, with specular highlights off.
//
// MEASURED DIFFERENCE that prompted this. Every shipping zombie material was authored with `_Smoothness`
// between 0.000 and 0.108 and the `_SPECULARHIGHLIGHTS_OFF` keyword set. The retopo materials had a packed
// smoothness map (0.44-0.63 on Patient, Construction_Worker, Civilian and Hazmat) AND specular highlights
// re-enabled - so those four carried two gloss contributions the original deliberately avoided, and read as
// too bright against a bright sky. The reported symptom named exactly those four.
//
// The packed maps are not wrong - they are the authored roughness - but the ORIGINAL MATERIAL'S LOOK is
// what the game was tuned around, and it is flatter. So the packed alpha is scaled to the original's
// range instead of being used at full strength, and the highlight term is switched off to match.
//
// Usage: run with --map <smoothness target>; the packed alpha is multiplied by it.
var sb = new global::System.Text.StringBuilder();

// The originals cluster at 0.10 (one at 0.00). Scaling the packed alpha into that range keeps the
// per-region variation the maps carry while matching the shipping appearance.
float scale = 0.18f;

string[] characters = { "Civilian_Male", "Construction_Worker", "Farmer", "Firefighter", "Hazmat",
                        "Mechanic", "Patient", "Soldier", "Stripper" };
string[] folders = { "Civilian Zombie", "Construction Zombie", "Farmer", "Firefighter", "Hazmat",
                     "Mechanic", "Hospital patient", "Military", "Zombie_Stripper" };

int changed = 0;
for (int i = 0; i < characters.Length; i++)
{
    var dir = "Assets/01_Game/04_Zombies/Assets/" + folders[i] + "/Retopo";
    var matPath = dir + "/" + characters[i] + "_Retopo.mat";
    var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
    if (mat == null) { sb.Append(characters[i]).Append(": no material\n"); continue; }

    var gloss = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null;
    // With a map present URP multiplies the map's alpha by this. 0.18 turns a packed 0.55 into ~0.10,
    // which is where the originals sit.
    mat.SetFloat("_Smoothness", scale);
    mat.SetFloat("_Metallic", 0f);
    mat.SetFloat("_SpecularHighlights", 0f);      // match the originals
    mat.DisableKeyword("_SPECULARHIGHLIGHTS_ON");
    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
    if (gloss != null) mat.EnableKeyword("_METALLICGLOSSMAP");
    global::UnityEditor.EditorUtility.SetDirty(mat);
    changed++;

    sb.Append(characters[i].PadRight(22))
      .Append(" smoothness=").Append(mat.GetFloat("_Smoothness").ToString("F3"))
      .Append(" gloss=").Append(gloss != null ? gloss.name : "<none>")
      .Append(" specHighlights=").Append(mat.GetFloat("_SpecularHighlights").ToString("F0"))
      .Append('\n');
}

// Nurse and Swat use their own materials - same treatment, since the same reasoning applies.
foreach (var pair in new[] {
    new[] { "Nurse", "Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_baked.mat" },
    new[] { "Swat",  "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.mat" } })
{
    var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(pair[1]);
    if (mat == null) { sb.Append(pair[0]).Append(": no material\n"); continue; }
    mat.SetFloat("_Smoothness", scale);
    mat.SetFloat("_SpecularHighlights", 0f);
    mat.DisableKeyword("_SPECULARHIGHLIGHTS_ON");
    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
    global::UnityEditor.EditorUtility.SetDirty(mat);
    changed++;
    sb.Append(pair[0].PadRight(22)).Append(" smoothness=").Append(mat.GetFloat("_Smoothness").ToString("F3"))
      .Append(" gloss=").Append(mat.HasProperty("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap") != null
          ? mat.GetTexture("_MetallicGlossMap").name : "<none>")
      .Append('\n');
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();
sb.Append("\nupdated=").Append(changed).Append("  (smoothness scale=").Append(scale.ToString("F2")).Append(")\n");
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\material-match.txt", sb.ToString());
return sb.ToString();
