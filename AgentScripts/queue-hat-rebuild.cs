// Re-build ONE item: Camo_Hat, after UmaContentPipelineRegistry stopped hiding the head for the Helmet
// wardrobe slot.
//
// Only the hat is re-run. The other four garments already built and verified, and stages are idempotent but
// not free - a full batch would rebuild five slots, overlays, recipes, items and icons (~200 s) and would
// re-render every icon against the active scene. QueueClothing runs a single item and, unlike the batch
// path, writes artifacts/uma-content/last-run.txt, so the whole report is readable afterwards.
//
// The inbox path is the MODEL, not the item folder - the runner copies it into the item folder itself.

var inbox = "A:\\Zombera\\Assets\\00_Inbox\\Models\\Camo_Hat\\Camo_Hat.fbx";

UnityEditor.AssetDatabase.Refresh();

return Zombera.Editor.UmaContentPipelineRunner.QueueClothing(
    inbox, "Helmet", "Camo_Hat", "HumanMale", "Verify");
