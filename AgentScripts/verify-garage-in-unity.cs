// Assemble the garage bay in the active scene from the imported prefabs, and render it.
//
// Runs as a JOB, not inline: prefab instantiation plus the material upgrader exceeds
// the pipeline's 5000 ms main-thread budget - measured repeatedly on the arch kit.
//
// The bay is the interesting composition: the two arch halves laid on one tile with
// the fill panel seated in the opening between them. Each kit keeps its own slot pair
// so the steel panel reads as a separate piece from the masonry arch around it.
//
// EditorJobQueue IS FULLY QUALIFIED, and a using directive cannot be used instead. A
// snippet is compiled by the pipeline as a METHOD BODY, not as a compilation unit, so a
// namespace directive at the top is rejected outright: "Identifier expected" followed by
// "'Zombera.Editor' is a namespace but is used like a type". Qualifying the call sites
// is what works.

var asm = System.AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "Zombera.Editor");
if (asm == null) return "MISSING assembly Zombera.Editor";

var t = asm.GetType("Zombera.Editor.GarageKitImporter");
if (t == null) return "MISSING type GarageKitImporter - run `unity recompile` first";

if (!Zombera.Editor.EditorJobQueue.TryBegin("verify garage kit in scene", () =>
    {
        var log = new System.Text.StringBuilder();
        const string Root = "GARAGE_VERIFY";

        var existing = GameObject.Find(Root);
        if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

        var parent = new GameObject(Root);
        parent.transform.position = Vector3.zero;
        parent.transform.rotation = Quaternion.identity;

        // (prefab, worldX, worldY). Both arch halves span the full 3.00 m tile in X, so
        // they are OVERLAID on the same tile rather than chained end to end - and once
        // re-anchored their pivots are on their LEFT edge, so a half placed at x = 0
        // occupies 0.00..3.00.
        //
        // The fill is 2.50 wide and CENTRED on its pivot, so it belongs at the tile's
        // centre, 1.50. That is the whole relationship under test: the fill's centre
        // lands on the arch's opening centre, not on the tile's left edge.
        var place = new (string Name, float X, float Y)[]
        {
            ("Arch_Kit_Left", 0f, 0f),
            ("Arch_Kit_Right", 0f, 0f),
            ("Arch_Kit_Garage_Fill", 1.5f, 0f),
        };

        const string Dir =
            "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/";

        foreach (var p in place)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Dir + p.Name + ".prefab");
            if (prefab == null) { log.AppendLine("MISSING " + p.Name); continue; }

            var go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(parent.transform, false);
            go.transform.position = new Vector3(p.X, p.Y, 0f);

            var rends = go.GetComponentsInChildren<UnityEngine.Renderer>(true);
            if (rends.Length == 0) { log.AppendLine(p.Name + ": no renderers"); continue; }
            var b = rends[0].bounds;
            for (var i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);

            log.AppendLine(string.Format(
                "{0,-24} world x=[{1:F4}..{2:F4}] y=[{3:F4}..{4:F4}] z=[{5:F4}..{6:F4}]",
                p.Name, b.min.x, b.max.x, b.min.y, b.max.y, b.min.z, b.max.z));
        }

        // Camera framing the bay. Standoff from the bounds and the REAL field of view:
        // Unity's Camera.fieldOfView is the vertical angle, so halfV * aspect gives the
        // horizontal half-angle and the larger of the two requirements sets the distance.
        var camGo = new GameObject("GarageVerifyCam");
        camGo.transform.SetParent(parent.transform, false);
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 32f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 500f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.10f, 0.10f, 0.12f);

        const float aspect = 1600f / 960f;
        var halfV = Mathf.Tan(Mathf.Deg2Rad * cam.fieldOfView * 0.5f);
        var need = Mathf.Max(3.0f / aspect, 3.0f) * 0.5f * 1.30f;
        var dist = need / halfV;
        cam.transform.position = new Vector3(1.5f, 1.7f, -dist);
        cam.transform.rotation = Quaternion.Euler(3f, 0f, 0f);
        log.AppendLine(string.Format("camera standoff={0:F2} pos z={1:F2}", dist,
            cam.transform.position.z));

        var lightGo = new GameObject("GarageVerifyLight");
        lightGo.transform.SetParent(parent.transform, false);
        lightGo.transform.rotation = Quaternion.Euler(46f, 34f, 0f);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;

        var dir = System.IO.Path.Combine(
            System.IO.Directory.GetParent(UnityEngine.Application.dataPath).FullName,
            "artifacts", "blender", "arch-garage");
        System.IO.Directory.CreateDirectory(dir);
        var outPath = System.IO.Path.Combine(dir, "unity-garage-bay.png");

        var rt = new RenderTexture(1600, 960, 24, RenderTextureFormat.ARGB32);
        var prevActive = RenderTexture.active;
        var prevTarget = cam.targetTexture;
        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1600, 960, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 960), 0, 0);
            tex.Apply();
            System.IO.File.WriteAllBytes(outPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }
        finally
        {
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }

        log.AppendLine("wrote " + outPath + " (" + new System.IO.FileInfo(outPath).Length + " bytes)");
        return Zombera.Editor.EditorJobResult.Success(log.ToString());
    }, out var error))
    return "REFUSED: " + error;

return "QUEUED -> " + Zombera.Editor.EditorJobQueue.StatusPath;
