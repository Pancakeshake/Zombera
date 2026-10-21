// Small, fast, read-only probe: does BodySlotFragmentsToHide still hide the head for Helmet?
//
// This is deliberately tiny. It answers two questions in one round trip: that the editor is responsive
// again after the domain reload that killed the previous eval, and that the edit to
// UmaContentPipelineRegistry actually compiled rather than being masked by a stale assembly.

var helmet = Zombera.Editor.UmaContentPipelineRegistry.BodySlotFragmentsToHide("Helmet");
var legs = Zombera.Editor.UmaContentPipelineRegistry.BodySlotFragmentsToHide("Legs");
var feet = Zombera.Editor.UmaContentPipelineRegistry.BodySlotFragmentsToHide("Feet");

return "helmet=[" + string.Join(",", helmet) + "] count=" + helmet.Count
     + "  legs=[" + string.Join(",", legs) + "]"
     + "  feet=[" + string.Join(",", feet) + "]";
