using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.Modular;
using Zombera.Combat;
using Zombera.Gameplay;
using Zombera.UI.Menus.CharacterCreation;
using Zombera.Vfx;

namespace Zombera.Tests.ModularRig
{
    public sealed class ModularRigTests
    {
        private readonly List<Object> _createdObjects = new();
        private int _savedGoreLevel;

        [SetUp]
        public void SetUp()
        {
            _savedGoreLevel = VfxQualityState.GoreLevel;
            VfxQualityState.GoreLevel = 2;
        }

        [TearDown]
        public void TearDown()
        {
            VfxQualityState.GoreLevel = _savedGoreLevel;
            for (var i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                    Object.DestroyImmediate(_createdObjects[i]);
            }

            _createdObjects.Clear();
        }

        [Test]
        public void ResolveGender_HandlesLegacyUmaRaceNames()
        {
            Assert.AreEqual(ModularGender.Male, ModularRigRules.ResolveGender("HumanMale"));
            Assert.AreEqual(ModularGender.Male, ModularRigRules.ResolveGender("Human Male"));
            Assert.AreEqual(ModularGender.Male, ModularRigRules.ResolveGender("HumanMaleDCS"));
            Assert.AreEqual(ModularGender.Female, ModularRigRules.ResolveGender("HumanFemale"));
            Assert.AreEqual(ModularGender.Female, ModularRigRules.ResolveGender("HumanFemaleHighPoly"));
            Assert.AreEqual(ModularGender.Male, ModularRigRules.ResolveGender(string.Empty));
        }

        [Test]
        public void NormalizeGarmentId_StripsLegacyUmaSuffixes()
        {
            Assert.AreEqual("White_Shirt", ModularRigRules.NormalizeGarmentId("White_Shirt_M_Recipe"));
            Assert.AreEqual("White_Shirt", ModularRigRules.NormalizeGarmentId("White_Shirt_F_Recipe"));
            Assert.AreEqual("Camo_Boots", ModularRigRules.NormalizeGarmentId("Camo_Boots_Recipe"));
            Assert.AreEqual("Camo_Pants", ModularRigRules.NormalizeGarmentId("Camo_Pants_M"));
            Assert.AreEqual("Backpack", ModularRigRules.NormalizeGarmentId("Backpack_F"));
        }

        [Test]
        public void DnaAndHeightConversions_AreBoundedAndMonotonic()
        {
            Assert.AreEqual(0f, ModularRigRules.Dna01ToBlendShapeWeight(0f), 1e-4f);
            Assert.AreEqual(0f, ModularRigRules.Dna01ToBlendShapeWeight(0.5f), 1e-4f);
            Assert.AreEqual(50f, ModularRigRules.Dna01ToBlendShapeWeight(0.75f), 1e-4f);
            Assert.AreEqual(100f, ModularRigRules.Dna01ToBlendShapeWeight(1f), 1e-4f);

            Assert.AreEqual(ModularRigRules.MinHeightScale, ModularRigRules.HeightDna01ToScale(0f), 1e-4f);
            Assert.AreEqual(1f, ModularRigRules.HeightDna01ToScale(0.5f), 1e-4f);
            Assert.AreEqual(ModularRigRules.MaxHeightScale, ModularRigRules.HeightDna01ToScale(1f), 1e-4f);
        }

        [Test]
        public void BoneBinder_RebindsMatchingBoneNamesAndReportsMissingBones()
        {
            var rigRoot = CreateGo("Hips");
            var spine = CreateChild(rigRoot, "Spine1");
            var neck = CreateChild(spine, "Neck");

            var map = new Dictionary<string, Transform>();
            ModularBoneBinder.BuildBoneMap(rigRoot.transform, map);
            Assert.AreEqual(3, map.Count);

            var srcGo = CreateGo("SourceGarment");
            var srcBoneA = CreateChild(srcGo, "Spine1");
            var srcBoneB = CreateChild(srcGo, "Neck");
            var srcBoneMissing = CreateChild(srcGo, "NonExistentBone");

            var srcSmr = srcGo.AddComponent<SkinnedMeshRenderer>();
            srcSmr.sharedMesh = CreateSimpleMeshWithMorphs("GarmentMesh");
            srcSmr.bones = new[] { srcBoneA.transform, srcBoneB.transform, srcBoneMissing.transform };
            srcSmr.rootBone = srcBoneA.transform;

            var dstGo = CreateGo("BoundGarment");
            var dstSmr = dstGo.AddComponent<SkinnedMeshRenderer>();

            var ok = ModularBoneBinder.BindGarment(srcSmr, dstSmr, rigRoot.transform, map, out var missing);

            Assert.IsTrue(ok);
            Assert.AreEqual(1, missing);
            Assert.AreSame(spine.transform, dstSmr.bones[0]);
            Assert.AreSame(neck.transform, dstSmr.bones[1]);
            Assert.AreSame(rigRoot.transform, dstSmr.bones[2]);
            Assert.AreSame(spine.transform, dstSmr.rootBone);
        }

        [Test]
        public void Catalog_ResolvesCanonicalAndLegacyRecipeNames()
        {
            var catalog = ScriptableObject.CreateInstance<ModularCharacterCatalog>();
            Track(catalog);

            var shirt = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(shirt);
            shirt.Configure(
                "White_Shirt", ModularWardrobeSlot.Chest, null, null,
                BodyHideZone.FullShirt, DismemberZone.None, false, null, Color.white);

            catalog.SetGarments(new[] { shirt });

            Assert.IsTrue(catalog.TryResolveGarment("White_Shirt", out var r1));
            Assert.AreSame(shirt, r1);
            Assert.IsTrue(catalog.TryResolveGarment("White_Shirt_M_Recipe", out var r2));
            Assert.AreSame(shirt, r2);
            Assert.IsTrue(catalog.TryResolveGarment("White_Shirt_F_Recipe", out var r3));
            Assert.AreSame(shirt, r3);
            Assert.IsFalse(catalog.TryResolveGarment("Unknown_Item", out _));
        }

        [Test]
        public void Rig_EquipUnequipAndBlendShapes_SyncCleanlyAndRecomputeHideMask()
        {
            var rig = BuildSyntheticRig(out var torsoSmr, out _, out _, out _, out _, out _, out _);

            var shirtPrefab = BuildSyntheticGarmentPrefab("ShirtPrefab", "Spine1");
            var pantsPrefab = BuildSyntheticGarmentPrefab("PantsPrefab", "Hips");

            var shirtDef = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(shirtDef);
            shirtDef.Configure(
                "White_Shirt", ModularWardrobeSlot.Chest, shirtPrefab, shirtPrefab,
                BodyHideZone.FullShirt, DismemberZone.None, false, null, Color.white);

            var pantsDef = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(pantsDef);
            pantsDef.Configure(
                "Camo_Pants", ModularWardrobeSlot.Legs, pantsPrefab, pantsPrefab,
                BodyHideZone.FullPants, DismemberZone.None, false, null, Color.white);

            rig.SetMorphWeight("belly", 65f);
            Assert.AreEqual(65f, torsoSmr.GetBlendShapeWeight(0), 1e-3f);

            Assert.IsTrue(rig.EquipGarment(shirtDef));
            Assert.AreEqual(BodyHideZone.FullShirt, rig.ActiveBodyHideMask);

            Assert.IsTrue(rig.EquipGarment(pantsDef));
            Assert.AreEqual(BodyHideZone.FullShirt | BodyHideZone.FullPants, rig.ActiveBodyHideMask);
            Assert.AreEqual(2, rig.EquippedGarmentCount);

            // Morph weight already set on rig must immediately sync onto newly equipped garments
            var garmentRenderers = rig.GetComponentsInChildren<SkinnedMeshRenderer>();
            var syncedCount = 0;
            for (var i = 0; i < garmentRenderers.Length; i++)
            {
                if (garmentRenderers[i].name == "ShirtPrefab" || garmentRenderers[i].name == "PantsPrefab")
                {
                    Assert.AreEqual(65f, garmentRenderers[i].GetBlendShapeWeight(0), 1e-3f);
                    syncedCount++;
                }
            }

            Assert.AreEqual(2, syncedCount);

            Assert.IsTrue(rig.UnequipSlot(ModularWardrobeSlot.Chest));
            Assert.AreEqual(BodyHideZone.FullPants, rig.ActiveBodyHideMask);

            rig.ClearAllGarments();
            Assert.AreEqual(BodyHideZone.None, rig.ActiveBodyHideMask);
            Assert.AreEqual(0, rig.EquippedGarmentCount);
        }

        [Test]
        public void Rig_GoreRespectsGoreLevel_SeversZonesIdempotently_AndResetsCleanly()
        {
            var rig = BuildSyntheticRig(
                out _, out var headSmr, out var leftArmSmr,
                out var stumpHead, out var stumpLeftArm, out _, out _);

            var hatPrefab = BuildSyntheticGarmentPrefab("HatPrefab", "Head");
            var hatDef = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(hatDef);
            hatDef.Configure(
                "Camo_Hat", ModularWardrobeSlot.Helmet, hatPrefab, hatPrefab,
                BodyHideZone.Scalp, DismemberZone.Head, true, null, Color.white);
            rig.EquipGarment(hatDef);

            // GoreLevel == 0 suppresses dismemberment
            VfxQualityState.GoreLevel = 0;
            Assert.IsFalse(rig.TrySever(DismemberZone.Head, Vector3.up));
            Assert.IsFalse(rig.IsDecapitated);
            Assert.IsTrue(headSmr.enabled);
            Assert.IsFalse(stumpHead.enabled);

            // GoreLevel == 2 enables frame-0 severing and fires event once
            VfxQualityState.GoreLevel = 2;
            var events = new List<DismemberZone>();
            rig.ZoneSevered += z => events.Add(z);

            Assert.IsTrue(rig.TrySever(DismemberZone.Head, Vector3.up));
            Assert.IsFalse(rig.TrySever(DismemberZone.Head, Vector3.up), "Double-sever must be idempotent");
            Assert.IsTrue(rig.IsDecapitated);
            Assert.IsFalse(headSmr.enabled);
            Assert.IsTrue(stumpHead.enabled);
            Assert.AreEqual(BodyHideZone.None, rig.ActiveBodyHideMask, "Hidden hat releases its body hide mask");

            Assert.IsTrue(rig.TrySever(DismemberZone.LeftArm, Vector3.left));
            Assert.IsFalse(leftArmSmr.enabled);
            Assert.IsTrue(stumpLeftArm.enabled);
            Assert.AreEqual(new[] { DismemberZone.Head, DismemberZone.LeftArm }, events);

            // ResetGore restores intact state cleanly for object pooling
            rig.ResetGore();
            Assert.AreEqual(DismemberZone.None, rig.SeveredZones);
            Assert.IsTrue(headSmr.enabled);
            Assert.IsTrue(leftArmSmr.enabled);
            Assert.IsFalse(stumpHead.enabled);
            Assert.IsFalse(stumpLeftArm.enabled);
            Assert.AreEqual(BodyHideZone.Scalp, rig.ActiveBodyHideMask);
        }

        [Test]
        public void Rig_ApplyProfile_AppliesJsonDnaScaleSkinAndLegacyWardrobe()
        {
            var rig = BuildSyntheticRig(out var torsoSmr, out _, out _, out _, out _, out _, out _);
            var shirtPrefab = BuildSyntheticGarmentPrefab("ShirtPrefab", "Spine1");
            var shirtDef = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(shirtDef);
            shirtDef.Configure(
                "White_Shirt", ModularWardrobeSlot.Chest, shirtPrefab, shirtPrefab,
                BodyHideZone.FullShirt, DismemberZone.None, false, null, Color.white);

            var catalog = ScriptableObject.CreateInstance<ModularCharacterCatalog>();
            Track(catalog);
            catalog.SetGarments(new[] { shirtDef });

            var profile = CharacterAppearanceProfile.CreateDefault();
            profile.raceName = "HumanMale";
            profile.skinColor = new Color(0.8f, 0.6f, 0.5f, 1f);
            profile.bodyValues.Add(new CharacterDnaEntry("height", 1f));
            profile.bodyValues.Add(new CharacterDnaEntry("belly", 0.75f));
            profile.wardrobeSelection.SetRecipe("Chest", "White_Shirt_M_Recipe");

            rig.ApplyProfile(profile, catalog);

            Assert.AreEqual(ModularRigRules.MaxHeightScale, rig.HeightScale, 1e-4f);
            Assert.AreEqual(50f, torsoSmr.GetBlendShapeWeight(0), 1e-3f);
            Assert.AreEqual(0.8f, rig.SkinColor.r, 1e-4f);
            Assert.IsTrue(rig.IsSlotEquipped(ModularWardrobeSlot.Chest));
        }

        [Test]
        public void CombatGoreRules_RespectsDeadFlagGoreLevelAndReactionArea()
        {
            Assert.AreEqual(DismemberZone.None,
                ModularCombatGoreRules.EvaluateLethalSever(false, true, true, CombatReactionArea.Head, 2, 0.01f));
            Assert.AreEqual(DismemberZone.None,
                ModularCombatGoreRules.EvaluateLethalSever(true, true, true, CombatReactionArea.Head, 0, 0.01f));
            Assert.AreEqual(DismemberZone.Head,
                ModularCombatGoreRules.EvaluateLethalSever(true, true, true, CombatReactionArea.Head, 2, 0.2f));
            Assert.AreEqual(DismemberZone.LeftArm,
                ModularCombatGoreRules.EvaluateLethalSever(true, true, false, CombatReactionArea.ShoulderLeft, 2, 0.2f));
            Assert.AreEqual(DismemberZone.RightArm,
                ModularCombatGoreRules.EvaluateLethalSever(true, true, false, CombatReactionArea.ShoulderRight, 2, 0.2f));
            Assert.AreEqual(DismemberZone.LeftLeg,
                ModularCombatGoreRules.EvaluateLethalSever(true, true, true, CombatReactionArea.Legs, 2, 0.1f));
            Assert.AreEqual(DismemberZone.RightLeg,
                ModularCombatGoreRules.EvaluateLethalSever(true, true, true, CombatReactionArea.Legs, 2, 0.6f));
        }

        [Test]
        public void WeaponGripCatalog_LoadsOwnedUmaFreeGraspPosesForBothGenders()
        {
            var catalog = WeaponGripCatalog.Load();
            Assert.IsNotNull(catalog, "WeaponGripCatalog resource must exist");

            Assert.IsTrue(catalog.TryGetGraspPoses("HumanMale", out var mr, out var ml));
            Assert.IsNotNull(mr);
            Assert.IsNotNull(ml);
            Assert.GreaterOrEqual(mr.Poses.Length, 10);
            Assert.GreaterOrEqual(ml.Poses.Length, 10);

            Assert.IsTrue(catalog.TryGetGraspPoses("HumanFemale", out var fr, out var fl));
            Assert.IsNotNull(fr);
            Assert.IsNotNull(fl);
            Assert.GreaterOrEqual(fr.Poses.Length, 10);
            Assert.GreaterOrEqual(fl.Poses.Length, 10);
        }

        [Test]
        public void Catalog_DefaultResource_HasFullM3GarmentsHairAndBasePrefabs()
        {
            var catalog = ModularCharacterCatalog.LoadDefault();
            Assert.IsNotNull(catalog, "ModularCharacterCatalog resource must exist");
            Assert.GreaterOrEqual(catalog.Garments.Count, 40);
            Assert.IsNotNull(catalog.MaleBasePrefab);
            Assert.IsNotNull(catalog.FemaleBasePrefab);
            Assert.IsTrue(catalog.TryResolveGarment("Hair_Short", out var hair));
            Assert.AreEqual(ModularWardrobeSlot.Hair, hair.Slot);
            Assert.IsTrue(catalog.TryResolveGarment("White_Shirt_M_Recipe", out _));
            Assert.IsTrue(catalog.TryResolveGarment("Camo_Pants_F_Recipe", out _));
        }

        [Test]
        public void AppearanceProfileService_ApplyCaptureAndGenderSwap_RoundTripsSynchronously()
        {
            var host = CreateGo("AppearanceRoundTripHost");

            var maleProfile = CharacterAppearanceProfile.CreateDefault();
            maleProfile.raceName = "HumanMale";
            maleProfile.skinColor = new Color(0.82f, 0.64f, 0.52f, 1f);
            maleProfile.hairColor = new Color(0.18f, 0.12f, 0.08f, 1f);
            maleProfile.bodyValues.Add(new CharacterDnaEntry("height", 0.75f));
            maleProfile.bodyValues.Add(new CharacterDnaEntry("belly", 0.8f));
            maleProfile.wardrobeSelection.SetRecipe("Hair", "Hair_Short");
            maleProfile.wardrobeSelection.SetRecipe("Chest", "White_Shirt");

            var report = AppearanceProfileService.ValidateRoundTrip(host, maleProfile, out var captured);
            Assert.IsTrue(report.Success, report.ToMultilineString());
            Assert.AreEqual("HumanMale", captured.raceName);
            Assert.AreEqual("Hair_Short", captured.wardrobeSelection.GetRecipe("Hair"));
            Assert.AreEqual("White_Shirt", captured.wardrobeSelection.GetRecipe("Chest"));

            var femaleProfile = CharacterAppearanceProfile.CreateDefault();
            femaleProfile.raceName = "HumanFemale";
            femaleProfile.wardrobeSelection.SetRecipe("Hair", "Hair_Long");

            var swapReport = AppearanceProfileService.TryApplyProfile(host, femaleProfile);
            Assert.IsTrue(swapReport.Success, swapReport.ToMultilineString());

            var rig = host.GetComponentInChildren<ModularCharacterRig>(true);
            Assert.IsNotNull(rig);
            Assert.AreEqual(ModularGender.Female, rig.Gender);
            Assert.AreEqual("Hair_Long", rig.GetEquippedDefinition(ModularWardrobeSlot.Hair)?.GarmentId);
        }

        [Test]
        public void Rig_ClearClothingSlots_PreservesHairAndClearsGarments()
        {
            var rig = BuildSyntheticRig(out _, out _, out _, out _, out _, out _, out _);
            var hairPrefab = BuildSyntheticGarmentPrefab("HairPrefab", "Head");
            var shirtPrefab = BuildSyntheticGarmentPrefab("ShirtPrefab", "Spine1");

            var hairDef = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(hairDef);
            hairDef.Configure("Hair_Short", ModularWardrobeSlot.Hair, hairPrefab, hairPrefab,
                BodyHideZone.None, DismemberZone.Head, true, null, Color.black);

            var shirtDef = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
            Track(shirtDef);
            shirtDef.Configure("White_Shirt", ModularWardrobeSlot.Chest, shirtPrefab, shirtPrefab,
                BodyHideZone.FullShirt, DismemberZone.None, false, null, Color.white);

            rig.EquipGarment(hairDef);
            rig.EquipGarment(shirtDef);
            rig.ClearClothingSlots();

            Assert.IsTrue(rig.IsSlotEquipped(ModularWardrobeSlot.Hair));
            Assert.IsFalse(rig.IsSlotEquipped(ModularWardrobeSlot.Chest));
            Assert.AreEqual(BodyHideZone.None, rig.ActiveBodyHideMask);
        }

        private ModularCharacterRig BuildSyntheticRig(
            out SkinnedMeshRenderer torso,
            out SkinnedMeshRenderer head,
            out SkinnedMeshRenderer leftArm,
            out SkinnedMeshRenderer stumpHead,
            out SkinnedMeshRenderer stumpLeftArm,
            out SkinnedMeshRenderer stumpRightArm,
            out SkinnedMeshRenderer stumpLeftLeg)
        {
            var root = CreateGo("TestModularRig");
            var hips = CreateChild(root, "Hips");
            var spine = CreateChild(hips, "Spine1");
            var neck = CreateChild(spine, "Neck");
            CreateChild(neck, "Head");
            var lShoulder = CreateChild(spine, "LeftShoulder");
            CreateChild(lShoulder, "LeftArm");
            var rShoulder = CreateChild(spine, "RightShoulder");
            CreateChild(rShoulder, "RightArm");
            CreateChild(hips, "LeftUpLeg");
            CreateChild(hips, "RightUpLeg");

            torso = AddSyntheticPart(root, "Body_Torso", hips.transform);
            head = AddSyntheticPart(root, "Body_Head", hips.transform);
            leftArm = AddSyntheticPart(root, "Body_LeftArm", hips.transform);
            var rightArm = AddSyntheticPart(root, "Body_RightArm", hips.transform);
            var leftLeg = AddSyntheticPart(root, "Body_LeftLeg", hips.transform);
            var rightLeg = AddSyntheticPart(root, "Body_RightLeg", hips.transform);

            stumpHead = AddSyntheticPart(root, "Stump_Head", neck.transform);
            stumpLeftArm = AddSyntheticPart(root, "Stump_LeftArm", lShoulder.transform);
            stumpRightArm = AddSyntheticPart(root, "Stump_RightArm", rShoulder.transform);
            stumpLeftLeg = AddSyntheticPart(root, "Stump_LeftLeg", hips.transform);
            var stumpRightLeg = AddSyntheticPart(root, "Stump_RightLeg", hips.transform);

            var rig = root.AddComponent<ModularCharacterRig>();
            rig.ConfigureRigReferences(
                ModularGender.Male, null, hips.transform,
                torso, head, leftArm, rightArm, leftLeg, rightLeg,
                stumpHead, stumpLeftArm, stumpRightArm, stumpLeftLeg, stumpRightLeg);
            rig.EnsureInitialized();
            return rig;
        }

        private SkinnedMeshRenderer AddSyntheticPart(GameObject parent, string name, Transform rootBone)
        {
            var go = CreateChild(parent, name);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = CreateSimpleMeshWithMorphs(name + "_Mesh");
            smr.rootBone = rootBone;
            smr.bones = new[] { rootBone };
            return smr;
        }

        private GameObject BuildSyntheticGarmentPrefab(string name, string boneName)
        {
            var root = CreateGo(name + "_Root");
            var bone = CreateChild(root, boneName);
            var meshGo = CreateChild(root, name);
            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = CreateSimpleMeshWithMorphs(name + "_Mesh");
            smr.bones = new[] { bone.transform };
            smr.rootBone = bone.transform;
            return root;
        }

        private Mesh CreateSimpleMeshWithMorphs(string meshName)
        {
            var mesh = new Mesh { name = meshName };
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f }
            };
            mesh.bindposes = new[] { Matrix4x4.identity };
            var deltas = new[] { Vector3.forward * 0.05f, Vector3.forward * 0.05f, Vector3.forward * 0.05f };
            mesh.AddBlendShapeFrame("belly", 100f, deltas, null, null);
            Track(mesh);
            return mesh;
        }

        private GameObject CreateGo(string name)
        {
            var go = new GameObject(name);
            Track(go);
            return go;
        }

        private GameObject CreateChild(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        private void Track(Object obj)
        {
            if (obj != null) _createdObjects.Add(obj);
        }
    }
}

