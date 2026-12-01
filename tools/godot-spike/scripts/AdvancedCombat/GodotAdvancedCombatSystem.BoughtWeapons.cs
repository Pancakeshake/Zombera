// GodotAdvancedCombatSystem.BoughtWeapons.cs — Binds all 14 bought 3D weapon .glb models
// (crossbow, RPG, firearms, melee) via GodotBoughtWeaponVisuals into G49 weapon renderers/lookups.

using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAdvancedCombatSystem
    {
        private readonly Dictionary<string, ArrayMesh> _boundWeaponMeshes = new(16);
        private Node3D _equippedWeaponRoot;
        private MeshInstance3D _equippedWeaponMesh;
        private string _equippedWeaponId = "";

        public int BoundWeaponGlbCount => _boundWeaponMeshes.Count;
        public string EquippedWeaponId => _equippedWeaponId;

        private void InitializeBoughtWeapons(ZomberaMain host)
        {
            _boundWeaponMeshes.Clear();
            var paths = host?.AssetPaths;
            var specs = GodotBoughtWeaponVisuals.AllSpecs;
            for (var i = 0; i < specs.Count; i++)
            {
                var id = specs[i].Id;
                if (GodotBoughtWeaponVisuals.TryGetWeaponMesh(paths, id, out var mesh) && mesh != null)
                    _boundWeaponMeshes[id] = mesh;
            }

            _hasBoughtCrossbowGlb = _boundWeaponMeshes.ContainsKey("crossbow");
            _hasBoughtRpgGlb = _boundWeaponMeshes.ContainsKey("rocket_propelled_rifl");

            if (_root == null || _equippedWeaponRoot != null) return;
            _equippedWeaponRoot = new Node3D { Name = "G49EquippedWeaponGlb", Visible = false };
            _equippedWeaponMesh = new MeshInstance3D
            {
                Name = "WeaponMesh",
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _equippedWeaponRoot.AddChild(_equippedWeaponMesh);
            _root.AddChild(_equippedWeaponRoot);
        }

        public bool TryGetEquippedWeaponMesh(string weaponId, out ArrayMesh mesh)
        {
            var resolved = GodotBoughtWeaponVisuals.ResolveWeaponId(weaponId);
            if (_boundWeaponMeshes.TryGetValue(resolved, out mesh) && mesh != null) return true;
            if (GodotBoughtWeaponVisuals.TryGetWeaponMesh(_host?.AssetPaths, resolved, out mesh) && mesh != null)
            {
                _boundWeaponMeshes[resolved] = mesh;
                return true;
            }
            return false;
        }

        public bool TryAttachEquippedWeapon(Node3D handAnchor, string weaponId, out Node3D weaponNode)
        {
            return GodotBoughtWeaponVisuals.TryAttachWeaponNode(_host?.AssetPaths, handAnchor, weaponId, out weaponNode, castShadow: false);
        }

        public bool ShowActiveWeaponAt(string weaponId, Vector3 worldPos, Vector3 forward)
        {
            if (_equippedWeaponRoot == null || _equippedWeaponMesh == null) return false;
            if (!TryGetEquippedWeaponMesh(weaponId, out var mesh)) return false;

            _equippedWeaponMesh.Mesh = mesh;
            _equippedWeaponId = GodotBoughtWeaponVisuals.ResolveWeaponId(weaponId);
            var dir = forward.LengthSquared() > 1e-4f ? forward.Normalized() : Vector3.Forward;
            var yaw = Mathf.Atan2(dir.X, dir.Z);
            _equippedWeaponRoot.Position = worldPos;
            _equippedWeaponRoot.Rotation = new Vector3(0f, yaw, 0f);
            _equippedWeaponRoot.Visible = true;
            return true;
        }

        private void DisposeBoughtWeapons()
        {
            _boundWeaponMeshes.Clear();
            _equippedWeaponRoot = null;
            _equippedWeaponMesh = null;
            _equippedWeaponId = "";
        }
    }
}
