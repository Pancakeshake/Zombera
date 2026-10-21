// Queue the UMA Item Pipeline over the five garments exported by
// scripts/blender/ExportGarmentsToInbox.py.
//
// Passed to scripts\Run-UnityJob.ps1 -EvalFile (which is how a string literal reaches the C# compiler
// intact - -Eval strips embedded quotes; see that script's header).
//
// TWO THINGS ARE DELIBERATELY NOT INVENTED HERE:
//
//  * The item -> wardrobe slot mapping comes from UmaWardrobeSlotMap.MapForEquipmentSync, the project's own
//    authority: EquipmentSlot.Head -> "Helmet", Chest -> "Chest", Back -> "Shoulders", Legs -> "Legs",
//    Feet -> "Feet". A backpack is Back equipment, and Back maps to Shoulders - not to "Cape", which does
//    not exist in the vocabulary.
//  * The run stops at ValidateRig. That runs Ingest + ValidateRig, which is exactly the question "will the
//    pipeline accept this model", and it does NOT build a SlotData, overlay, recipe or item. Building those
//    is a separate, deliberate step.
//
// Presets are created first, because none exist yet and a candidate with no preset is not runnable.

var root = "Assets/00_Inbox/Models";
// All the way to Verify: BuildSlot -> AlignBindPoses -> BuildOverlay -> BuildRecipe -> BuildItem ->
// IconCapture -> Register -> Verify. The earlier ValidateRig run proved the models are accepted; this run
// is what turns them into equippable items. The risky stages are BuildSlot and AlignBindPoses, because
// AlignBindPoses overwrites the mesh's bindposes with the RACE's - which is what smeared a garment in
// earlier work when the mesh was not in the race's space.
var targetStage = "Verify";
var dryRun = false;

// Import the FBX and PNG files the Blender export just wrote. ItemPipelineDiscovery.Scan is deliberately
// filesystem-only and does not need this, but the ingest stage resolves the model through the
// AssetDatabase, so without a refresh the new files are invisible to it. Idempotent and safe.
UnityEditor.AssetDatabase.Refresh();

var created = Zombera.Editor.UmaPipelinePresetLibrary.CreateDefaults();

// Item name -> preset asset name. Built by UmaPipelinePresetLibrary as "Clothing_" + the wardrobe slot.
var wanted = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
{
    { "Shirt_White", "Clothing_Chest" },      // EquipmentSlot.Chest
    { "Camo_Pants",  "Clothing_Legs" },       // EquipmentSlot.Legs
    { "Backpack",    "Clothing_Shoulders" },  // EquipmentSlot.Back -> "Shoulders"
    { "Boots",       "Clothing_Feet" },       // EquipmentSlot.Feet
    { "Camo_Hat",    "Clothing_Helmet" },     // EquipmentSlot.Head -> "Helmet"
};

var presets = Zombera.Editor.UmaPipelinePresetLibrary.LoadAll();
var byName = new System.Collections.Generic.Dictionary<string, Zombera.Editor.UmaPipelinePreset>(
    System.StringComparer.OrdinalIgnoreCase);
for (var i = 0; i < presets.Count; i++)
    byName[presets[i].name] = presets[i];

var candidates = Zombera.Editor.ItemPipelineDiscovery.Scan(root, out var scanReport);

var attached = 0;
var unmatched = new System.Text.StringBuilder();
for (var i = 0; i < candidates.Count; i++)
{
    var candidate = candidates[i];
    if (!wanted.TryGetValue(candidate.ItemName, out var presetName))
        continue;

    if (!byName.TryGetValue(presetName, out var preset))
    {
        unmatched.Append("\n  no preset asset named '").Append(presetName).Append("'");
        continue;
    }

    candidate.AttachPreset(preset);
    attached++;
}

var lines = new System.Text.StringBuilder();
lines.AppendLine(created);
lines.AppendLine("presets available=" + presets.Count + "  attached=" + attached);
if (unmatched.Length > 0)
    lines.AppendLine("UNMATCHED PRESETS:" + unmatched);
lines.AppendLine("--- scan ---");
lines.AppendLine(scanReport);
lines.AppendLine("--- plan ---");
for (var i = 0; i < candidates.Count; i++)
    lines.AppendLine(candidates[i].Describe());

lines.AppendLine("--- queue ---");
lines.AppendLine(Zombera.Editor.ItemPipelineBatch.QueueCandidates(root, candidates, "HumanMale", targetStage, dryRun));

return lines.ToString();
