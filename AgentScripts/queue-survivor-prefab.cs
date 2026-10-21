// Queues the SurvivorController prefab build (Zombera.Editor.SurvivorPrefabBuilder).
// A job rather than an eval: it instantiates a rig, adds and wires eight components through
// SerializedObject, and saves a prefab - well past eval's 5 s main-thread default.
return Zombera.Editor.SurvivorPrefabBuilder.Queue();
