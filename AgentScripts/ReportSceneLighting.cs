// Every light in the open scene(s), plus the ambient/render settings the Scene View inherits.
var sb = new global::System.Text.StringBuilder();

sb.Append("=== Lights ===\n");
int lights = 0;
foreach (var l in global::UnityEngine.Object.FindObjectsByType<global::UnityEngine.Light>(global::UnityEngine.FindObjectsSortMode.None))
{
    lights++;
    sb.Append(l.gameObject.scene.name).Append(" | ").Append(l.name)
      .Append(" | type=").Append(l.type)
      .Append(" intensity=").Append(l.intensity)
      .Append(" color=").Append(l.color)
      .Append(" shadows=").Append(l.shadows)
      .Append(" mode=").Append(l.lightmapBakeType)
      .Append(" rot=").Append(l.transform.eulerAngles)
      .Append(" active=").Append(l.gameObject.activeInHierarchy)
      .Append('\n');
}
sb.Append("lights=").Append(lights).Append('\n');

sb.Append("\n=== Render/ambient settings ===\n");
sb.Append("ambientMode=").Append(global::UnityEngine.RenderSettings.ambientMode)
  .Append(" ambientIntensity=").Append(global::UnityEngine.RenderSettings.ambientIntensity)
  .Append(" ambientLight=").Append(global::UnityEngine.RenderSettings.ambientLight)
  .Append(" ambientSkyColor=").Append(global::UnityEngine.RenderSettings.ambientSkyColor)
  .Append(" ambientEquatorColor=").Append(global::UnityEngine.RenderSettings.ambientEquatorColor)
  .Append(" ambientGroundColor=").Append(global::UnityEngine.RenderSettings.ambientGroundColor)
  .Append('\n');
sb.Append("skybox=").Append(global::UnityEngine.RenderSettings.skybox != null ? global::UnityEngine.RenderSettings.skybox.name : "<none>")
  .Append(" defaultReflectionMode=").Append(global::UnityEngine.RenderSettings.defaultReflectionMode)
  .Append(" defaultReflectionResolution=").Append(global::UnityEngine.RenderSettings.defaultReflectionResolution)
  .Append(" reflectionIntensity=").Append(global::UnityEngine.RenderSettings.reflectionIntensity)
  .Append('\n');
sb.Append("fog=").Append(global::UnityEngine.RenderSettings.fog).Append('\n');

var rp = global::UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
sb.Append("renderPipeline=").Append(rp != null ? rp.name : "<built-in>").Append('\n');

sb.Append("\n=== Scene View camera ===\n");
var sv = global::UnityEditor.SceneView.lastActiveSceneView;
if (sv == null) sb.Append("no active Scene View\n");
else
{
    sb.Append("camera pos=").Append(sv.camera.transform.position)
      .Append(" rot=").Append(sv.camera.transform.eulerAngles)
      .Append('\n');
    sb.Append("sceneLighting=").Append(sv.sceneLighting)
      .Append(" drawMode=").Append(sv.cameraMode)
      .Append(" orthographic=").Append(sv.orthographic)
      .Append(" size=").Append(sv.size)
      .Append('\n');
    sb.Append("pivot=").Append(sv.pivot).Append(" size=").Append(sv.size).Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\scene-lighting.txt", sb.ToString());
return sb.ToString();
