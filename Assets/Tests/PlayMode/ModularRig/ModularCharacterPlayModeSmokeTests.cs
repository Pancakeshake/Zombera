using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Zombera.AI;
using Zombera.Characters.Modular;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Tests.ModularRig.PlayMode
{
    /// <summary>
    ///     Live PlayMode verification covering MainMenu scene loading, CharacterAppearanceCatalog,
    ///     ModularCharacterRig gender swap & profile round-trip, live 4-submesh Severed_Head physics
    ///     spawning, and pooled ModularZombieAppearance gore reset.
    /// </summary>
    [TestFixture]
    public sealed class ModularCharacterPlayModeSmokeTests
    {
        private readonly List<GameObject> _spawned = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null) Object.Destroy(_spawned[i]);
            }

            _spawned.Clear();

            foreach (var limb in Object.FindObjectsByType<SeveredLimbBehaviour>())
                if (limb != null) Object.Destroy(limb.gameObject);
        }

        [UnityTest]
        public IEnumerator MainMenuScene_AndCatalogs_LoadCleanlyWithoutUma()
        {
            var op = SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            Assert.That(op, Is.Not.Null, "MainMenu scene must be in Build Settings.");
            while (!op.isDone) yield return null;

            yield return null;
            yield return null;

            var modularCatalog = ModularCharacterCatalog.LoadDefault();
            Assert.That(modularCatalog, Is.Not.Null);
            Assert.That(modularCatalog.Garments.Count, Is.GreaterThanOrEqualTo(46));

            var appearanceCatalog = Resources.Load<CharacterAppearanceCatalog>("CharacterAppearanceCatalog");
            Assert.That(appearanceCatalog, Is.Not.Null);
            Assert.That(appearanceCatalog.wardrobeOptions.Count, Is.GreaterThanOrEqualTo(13));
        }

        [UnityTest]
        public IEnumerator LivePlayerRig_AppliesProfile_EyesBeardHair_AndSwapsGender()
        {
            var catalog = ModularCharacterCatalog.LoadDefault();
            Assert.That(catalog, Is.Not.Null);
            Assert.That(catalog.MaleBasePrefab, Is.Not.Null);
            Assert.That(catalog.FemaleBasePrefab, Is.Not.Null);

            var host = new GameObject("PlayModePlayerHost");
            _spawned.Add(host);

            var rig = ModularCharacterRig.EnsureRigForGender(host, ModularGender.Male);
            Assert.That(rig, Is.Not.Null);
            Assert.That(rig.BoneMap.Count, Is.EqualTo(154));
            Assert.That(rig.Animator.avatar.isHuman, Is.True);

            var headSmr = FindSmr(rig.transform, "Body_Head");
            Assert.That(headSmr, Is.Not.Null);
            Assert.That(headSmr.sharedMesh.subMeshCount, Is.EqualTo(3), "Body_Head must have 3 submeshes (Face, Eyes, Mouth).");

            var profile = CharacterAppearanceProfile.CreateDefault();
            profile.raceName = "HumanMale";
            profile.eyeColor = new Color(0.15f, 0.55f, 0.90f, 1f);
            profile.hairColor = new Color(0.24f, 0.16f, 0.10f, 1f);
            profile.wardrobeSelection.SetRecipe("Hair", "Hair_BuzzCut");
            profile.wardrobeSelection.SetRecipe("Beard", "Beard_Full");
            profile.wardrobeSelection.SetRecipe("Chest", "Denim_Jacket");

            rig.ApplyProfile(profile, catalog, clearExistingWardrobe: true);
            yield return null;

            var captured = rig.CaptureProfile();
            Assert.That(captured.eyeColor.b, Is.EqualTo(0.90f).Within(0.02f));
            Assert.That(captured.wardrobeSelection.GetRecipe("Hair"), Is.EqualTo("Hair_BuzzCut"));
            Assert.That(captured.wardrobeSelection.GetRecipe("Beard"), Is.EqualTo("Beard_Full"));
            Assert.That(captured.wardrobeSelection.GetRecipe("Chest"), Is.EqualTo("Denim_Jacket"));

            var femaleRig = ModularCharacterRig.EnsureRigForGender(host, ModularGender.Female);
            yield return null;
            Assert.That(femaleRig, Is.Not.Null);
            Assert.That(femaleRig.Gender, Is.EqualTo(ModularGender.Female));
            var femaleHead = FindSmr(femaleRig.transform, "Body_Head");
            Assert.That(femaleHead.sharedMesh.subMeshCount, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator LiveModularZombie_AutoOutfits_DismembersWithPhysicsHead_AndResetsOnPoolReuse()
        {
            var bodyCatalog = Resources.Load<UmaZombieBodyCatalog>(UmaZombieBodyCatalog.ResourcesName);
            Assert.That(bodyCatalog, Is.Not.Null);
            Assert.That(bodyCatalog.Entries.Count, Is.EqualTo(36));

            GameObject maleZombiePrefab = null;
            for (var i = 0; i < bodyCatalog.Entries.Count; i++)
            {
                var e = bodyCatalog.Entries[i];
                Assert.That(e.zombiePrefab, Is.Not.Null);
                Assert.That(e.zombiePrefab.GetComponent<ModularCharacterRig>(), Is.Not.Null,
                    $"Catalog entry '{e.bodyId}' must point to a ModularCharacterRig zombie prefab.");
                if (maleZombiePrefab == null && e.race == "HumanMale")
                    maleZombiePrefab = e.zombiePrefab;
            }

            Assert.That(maleZombiePrefab, Is.Not.Null);

            var zombie = Object.Instantiate(maleZombiePrefab, new Vector3(0f, 5f, 0f), Quaternion.identity);
            _spawned.Add(zombie);
            yield return null;

            var rig = zombie.GetComponent<ModularCharacterRig>();
            Assert.That(rig, Is.Not.Null);
            Assert.That(rig.InfectedProgress, Is.GreaterThanOrEqualTo(0.7f));
            Assert.That(rig.BloodAmount, Is.GreaterThanOrEqualTo(0.2f));

            var severed = rig.TrySever(DismemberZone.Head, Vector3.up * 3f + Vector3.forward * 2f, bypassGoreSetting: true);
            Assert.That(severed, Is.True);
            Assert.That(rig.IsDecapitated, Is.True);

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var spawnedLimbs = Object.FindObjectsByType<SeveredLimbBehaviour>();
            Assert.That(spawnedLimbs.Length, Is.GreaterThanOrEqualTo(1), "PlayMode decapitation must spawn a rigid Severed_Head.");
            var headMf = spawnedLimbs[0].GetComponent<MeshFilter>();
            Assert.That(headMf, Is.Not.Null);
            Assert.That(headMf.sharedMesh.subMeshCount, Is.EqualTo(4), "Severed_Head must preserve 4 submeshes (Face, Eyes, Mouth, GoreFlesh).");

            // Simulate pool return & reuse -> must restore decapitated head cleanly
            zombie.SetActive(false);
            yield return null;
            zombie.SetActive(true);
            yield return null;

            Assert.That(rig.IsDecapitated, Is.False, "Pooled modular zombie must reset severed limbs on OnEnable.");
        }

        private static SkinnedMeshRenderer FindSmr(Transform root, string exactName)
        {
            var all = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (var i = 0; i < all.Length; i++)
                if (all[i].name == exactName) return all[i];
            return null;
        }
    }
}
