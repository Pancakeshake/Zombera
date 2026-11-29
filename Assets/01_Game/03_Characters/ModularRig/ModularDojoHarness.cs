using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Vfx;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Interactive vertical-slice harness for <c>ModularCharacterDojo.unity</c>.
    ///     Provides an on-screen IMGUI control panel and hotkeys (1-5 sever zones, R reset, G toggle GoreLevel)
    ///     to verify synchronous garment swapping, BlendShape follow, Humanoid animation, and 5-zone gore.
    /// </summary>
    public sealed class ModularDojoHarness : MonoBehaviour
    {
        [SerializeField] private ModularCharacterRig _maleRig;
        [SerializeField] private ModularCharacterRig _femaleRig;
        [SerializeField] private ModularCharacterCatalog _catalog;

        private readonly float[] _morphValues = new float[10];
        private float _heightDna = 0.5f;
        private float _bloodAmount;
        private float _infectedProgress;
        private float _wetness;
        private bool _goreEnabled = true;
        private int _selectedTarget; // 0 = Both, 1 = Male, 2 = Female
        private bool _orbitCamera;
        private float _cameraAngle = 180f;
        private Vector2 _scroll;

        public void Configure(
            ModularCharacterRig maleRig,
            ModularCharacterRig femaleRig,
            ModularCharacterCatalog catalog)
        {
            _maleRig = maleRig;
            _femaleRig = femaleRig;
            _catalog = catalog;
        }

        private void Start()
        {
            VfxQualityState.GoreLevel = _goreEnabled ? 2 : 0;
            if (_catalog == null) _catalog = ModularCharacterCatalog.LoadDefault();
            EquipStarterOutfit(_maleRig);
            EquipStarterOutfit(_femaleRig);
        }

        private void Update()
        {
            HandleHotkeys();
            UpdateCameraOrbit();
        }

        private void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.digit1Key.wasPressedThisFrame) SeverSelected(DismemberZone.Head);
            if (kb.digit2Key.wasPressedThisFrame) SeverSelected(DismemberZone.LeftArm);
            if (kb.digit3Key.wasPressedThisFrame) SeverSelected(DismemberZone.RightArm);
            if (kb.digit4Key.wasPressedThisFrame) SeverSelected(DismemberZone.LeftLeg);
            if (kb.digit5Key.wasPressedThisFrame) SeverSelected(DismemberZone.RightLeg);
            if (kb.rKey.wasPressedThisFrame) ResetGoreSelected();
            if (kb.gKey.wasPressedThisFrame) ToggleGoreLevel();
        }

        private void UpdateCameraOrbit()
        {
            var cam = Camera.main;
            if (cam == null) return;

            if (_orbitCamera)
                _cameraAngle += Time.deltaTime * 14f;

            var rad = _cameraAngle * Mathf.Deg2Rad;
            const float radius = 3.2f;
            var lookTarget = new Vector3(0f, 1.05f, 0f);
            cam.transform.position = lookTarget + new Vector3(Mathf.Sin(rad) * radius, 0.30f, Mathf.Cos(rad) * radius);
            cam.transform.LookAt(lookTarget);
        }

        private void OnGUI()
        {
            const float width = 315f;
            GUILayout.BeginArea(new Rect(14f, 14f, width, Screen.height - 28f), "Modular Character Dojo", GUI.skin.window);
            _scroll = GUILayout.BeginScrollView(_scroll);

            DrawTargetAndCameraControls();
            DrawGarmentToggles();
            DrawGoreControls();
            DrawMorphSliders();
            DrawSurfaceSliders();

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawTargetAndCameraControls()
        {
            GUILayout.Label("Target Rig");
            _selectedTarget = GUILayout.Toolbar(_selectedTarget, new[] { "Both", "Male", "Female" });
            _orbitCamera = GUILayout.Toggle(_orbitCamera, "Orbit Camera");
            if (!_orbitCamera)
                _cameraAngle = GUILayout.HorizontalSlider(_cameraAngle, 0f, 360f);
            GUILayout.Space(6f);
        }

        private void DrawGarmentToggles()
        {
            GUILayout.Label("Synchronous Clothing (Zero UMA)");
            if (_catalog == null) return;

            var garments = _catalog.Garments;
            for (var i = 0; i < garments.Count; i++)
            {
                var def = garments[i];
                if (def == null) continue;

                var refRig = _selectedTarget == 2 ? _femaleRig : _maleRig;
                var worn = refRig != null && refRig.GetEquippedDefinition(def.Slot) == def;
                var label = worn ? $"[ON]  {def.GarmentId} ({def.Slot})" : $"[OFF] {def.GarmentId} ({def.Slot})";
                if (GUILayout.Button(label))
                    ToggleGarment(def, !worn);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Dress All")) ForEachTarget(EquipStarterOutfit);
            if (GUILayout.Button("Strip All")) ForEachTarget(r => r.ClearAllGarments());
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
        }

        private void DrawGoreControls()
        {
            GUILayout.Label($"5-Zone Dismemberment (GoreLevel={VfxQualityState.GoreLevel})");
            var newGore = GUILayout.Toggle(_goreEnabled, "Gore Enabled (Key G)");
            if (newGore != _goreEnabled) ToggleGoreLevel();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1: Head")) SeverSelected(DismemberZone.Head);
            if (GUILayout.Button("R: Reset Gore")) ResetGoreSelected();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("2: L Arm")) SeverSelected(DismemberZone.LeftArm);
            if (GUILayout.Button("3: R Arm")) SeverSelected(DismemberZone.RightArm);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("4: L Leg")) SeverSelected(DismemberZone.LeftLeg);
            if (GUILayout.Button("5: R Leg")) SeverSelected(DismemberZone.RightLeg);
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
        }

        private void DrawMorphSliders()
        {
            GUILayout.Label("Curated BlendShapes (Synced to Clothes)");
            var newHeight = DrawLabeledSlider("height", _heightDna, 0f, 1f);
            if (!Mathf.Approximately(newHeight, _heightDna))
            {
                _heightDna = newHeight;
                ForEachTarget(r => r.SetMorphFromDna01("height", _heightDna));
            }

            var names = ModularRigRules.CuratedMorphNames;
            for (var i = 0; i < names.Length; i++)
            {
                var next = DrawLabeledSlider(names[i], _morphValues[i], 0f, 100f);
                if (!Mathf.Approximately(next, _morphValues[i]))
                {
                    _morphValues[i] = next;
                    var morphName = names[i];
                    var val = next;
                    ForEachTarget(r => r.SetMorphWeight(morphName, val));
                }
            }

            if (GUILayout.Button("Reset All Morphs"))
            {
                _heightDna = 0.5f;
                for (var i = 0; i < _morphValues.Length; i++) _morphValues[i] = 0f;
                ForEachTarget(r => r.ResetAllMorphs());
            }

            GUILayout.Space(6f);
        }

        private void DrawSurfaceSliders()
        {
            GUILayout.Label("Shader State (MaterialPropertyBlock)");
            var nextBlood = DrawLabeledSlider("Blood", _bloodAmount, 0f, 1f);
            if (!Mathf.Approximately(nextBlood, _bloodAmount))
            {
                _bloodAmount = nextBlood;
                ForEachTarget(r => r.SetBloodAmount(_bloodAmount));
            }

            var nextInf = DrawLabeledSlider("Infected Rot", _infectedProgress, 0f, 1f);
            if (!Mathf.Approximately(nextInf, _infectedProgress))
            {
                _infectedProgress = nextInf;
                ForEachTarget(r => r.SetInfectedProgress(_infectedProgress));
            }

            var nextWet = DrawLabeledSlider("Wetness", _wetness, 0f, 1f);
            if (!Mathf.Approximately(nextWet, _wetness))
            {
                _wetness = nextWet;
                ForEachTarget(r => r.SetWetness(_wetness));
            }
        }

        private void ToggleGoreLevel()
        {
            _goreEnabled = !_goreEnabled;
            VfxQualityState.GoreLevel = _goreEnabled ? 2 : 0;
        }

        private void ToggleGarment(ModularGarmentDefinition def, bool equip)
        {
            ForEachTarget(r =>
            {
                if (equip) r.EquipGarment(def);
                else r.UnequipSlot(def.Slot);
            });
        }

        private void SeverSelected(DismemberZone zone)
        {
            var impulse = zone == DismemberZone.Head
                ? new Vector3(0.4f, 3.2f, 0.8f)
                : new Vector3(1.4f, 1.8f, 0.6f);
            ForEachTarget(r => r.TrySever(zone, impulse));
        }

        private void ResetGoreSelected()
        {
            ForEachTarget(r => r.ResetGore());
        }

        private void EquipStarterOutfit(ModularCharacterRig rig)
        {
            if (rig == null || _catalog == null) return;
            var garments = _catalog.Garments;
            for (var i = 0; i < garments.Count; i++)
            {
                if (garments[i] != null)
                    rig.EquipGarment(garments[i]);
            }
        }

        private void ForEachTarget(System.Action<ModularCharacterRig> action)
        {
            if ((_selectedTarget == 0 || _selectedTarget == 1) && _maleRig != null) action(_maleRig);
            if ((_selectedTarget == 0 || _selectedTarget == 2) && _femaleRig != null) action(_femaleRig);
        }

        private static float DrawLabeledSlider(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}: {value:0.00}", GUILayout.Width(135f));
            var result = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.EndHorizontal();
            return result;
        }
    }
}

