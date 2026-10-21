// Queues the survivor scene wiring (Zombera.Editor.SurvivorSceneWiring).
//
// This one EDITS A SCENE - Assets/00_Scenes/00_Game/Boot.unity. It opens it ADDITIVELY and saves only
// that scene, so whatever is open in the editor is not closed, dirtied or saved. It refuses to run at
// all if any open scene is dirty, or if Boot.unity is already open.
return Zombera.Editor.SurvivorSceneWiring.Queue();
