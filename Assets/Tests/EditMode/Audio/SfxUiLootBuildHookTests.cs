using System;
using System.IO;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    /// <summary>
    ///     v3o hook contract: each loot subscription exists exactly once, the world pickup publishes its own event
    ///     at the transfer point, UI.Confirm stays the single 2D command hook, and UI.Click is one detector ticked
    ///     from the bridge that can play only during gameplay (so MainMenu/CharacterCreator never double).
    ///     Removing a subscription fails the matching assertion (the negative control in runs/v3o).
    /// </summary>
    public sealed class SfxUiLootBuildHookTests
    {
        [Test]
        public void Loot_HasExactlyOneHookPerPublisher()
        {
            var audio = AudioRoot();
            var bridge = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.cs"));
            Assert.That(bridge, Does.Contain("SubscribeUiLootBuild(_bus);"),
                "the main bridge must call the UiLootBuild subscription block");
            Assert.That(bridge, Does.Contain("UnsubscribeUiLootBuild(_bus);"),
                "the main bridge must call the UiLootBuild unsubscribe block");

            var partial = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.UiLootBuild.cs"));
            Assert.That(partial, Does.Contain("bus.Subscribe<ItemPickedUpEvent>(OnItemPickedUp);"));
            Assert.That(partial, Does.Contain("bus.Unsubscribe<ItemPickedUpEvent>(OnItemPickedUp);"));
            Assert.That(partial, Does.Contain("bus.Subscribe<ContainerLootedEvent>(OnLootTaken);"));
            Assert.That(partial, Does.Contain("bus.Unsubscribe<ContainerLootedEvent>(OnLootTaken);"));
            Assert.That(partial, Does.Contain("InventoryWorld.SearchCompleted += OnContainerSearchCompleted;"));
            Assert.That(partial, Does.Contain("InventoryWorld.SearchCompleted -= OnContainerSearchCompleted;"));

            Assert.That(CountInAudio(audio, "Subscribe<ItemPickedUpEvent>"), Is.EqualTo(1),
                "ItemPickedUpEvent must have exactly one bridge subscription");
            Assert.That(CountInAudio(audio, "Subscribe<ContainerLootedEvent>"), Is.EqualTo(1),
                "ContainerLootedEvent must have exactly one bridge subscription");
            Assert.That(CountInAudio(audio, "SearchCompleted +="), Is.EqualTo(1),
                "InventoryWorld.SearchCompleted must have exactly one bridge subscription");
        }

        [Test]
        public void WorldPickup_PublishesOnePickupEventAtTheChokePoint()
        {
            var path = Path.Combine(StageRoot(), "Assets", "01_Game", "06_Inventory", "Items", "ItemPickup.cs");
            Assert.That(File.Exists(path), Is.True, "staged ItemPickup.cs not found at " + path);
            var text = File.ReadAllText(path);

            var transferGuard = "if (!added) return false;";
            var publishCall = "PublishPickup(inventory);";
            Assert.That(CountOccurrences(text, transferGuard), Is.EqualTo(2),
                "both generated and loose transfers must reject failed inventory adds");
            var loose = text.IndexOf("public bool TryPickup(", StringComparison.Ordinal);
            var generated = text.IndexOf("private bool TryPickupGeneratedClutter(", StringComparison.Ordinal);
            Assert.That(loose, Is.GreaterThanOrEqualTo(0));
            Assert.That(generated, Is.GreaterThan(loose));
            var loosePublish = text.IndexOf(publishCall, loose, StringComparison.Ordinal);
            var generatedPublish = text.IndexOf(publishCall, generated, StringComparison.Ordinal);
            Assert.That(loosePublish, Is.GreaterThan(text.IndexOf(transferGuard, loose, StringComparison.Ordinal)));
            Assert.That(generatedPublish, Is.GreaterThan(text.IndexOf(transferGuard, generated, StringComparison.Ordinal)));
            Assert.That(text.IndexOf("if (destroyOnPickup)", loose, StringComparison.Ordinal), Is.GreaterThan(loosePublish));
            Assert.That(CountOccurrences(text, "PublishGlobal(new ItemPickedUpEvent"), Is.EqualTo(1),
                "one world pickup must publish exactly one ItemPickedUpEvent");
            Assert.That(CountOccurrences(text, "PublishGlobal(new ContainerLootedEvent"), Is.EqualTo(0),
                "a picked-up item must not be published as a looted container");
            Assert.That(text, Does.Contain("ItemId = itemDefinition.itemId"));
            Assert.That(text, Does.Contain("Quantity = Mathf.Max(1, quantity)"));
            Assert.That(text, Does.Contain("Position = transform.position"));
            Assert.That(text, Does.Contain("LooterObject = inventory.gameObject"));

            var eventPath = Path.Combine(StageRoot(), "Assets", "01_Game", "06_Inventory", "Items",
                "ItemPickedUpEvent.cs");
            Assert.That(File.Exists(eventPath), Is.True, "ItemPickedUpEvent must live beside ItemPickup");
            var eventText = File.ReadAllText(eventPath);
            Assert.That(eventText, Does.Contain("public struct ItemPickedUpEvent : IGameEvent"));
            Assert.That(eventText, Does.Contain("public string ItemId { get; set; }"));
            Assert.That(eventText, Does.Contain("public int Quantity { get; set; }"));
            Assert.That(eventText, Does.Contain("public Vector3 Position { get; set; }"));
            Assert.That(eventText, Does.Contain("public GameObject LooterObject { get; set; }"));
        }

        [Test]
        public void LootEvents_PlayAtTheirPositions()
        {
            var partial = File.ReadAllText(Path.Combine(AudioRoot(), "Bridges", "SfxGameplayBridge.UiLootBuild.cs"));
            Assert.That(partial, Does.Contain("private const string TagLootPickup = \"loot.pickup\";"));
            Assert.That(partial, Does.Contain("Play(SfxCueKind.LootPickup, gameEvent.Position, TagLootPickup);"),
                "pickups and legacy containers must play at the event position");
            Assert.That(partial, Does.Contain("if (!InventoryWorld.Registry.TryGet(outcome.ContainerId, out var record)) return;"),
                "the house search must resolve the registered container record");
            Assert.That(partial, Does.Contain("new Vector3(point.X, point.Y, point.Z)"),
                "the house search must play at the registered position");
            Assert.That(partial, Does.Contain("Play(SfxCueKind.LootPickup, new Vector3(point.X, point.Y, point.Z), TagLootPickup);"));
        }

        [Test]
        public void UiConfirm_IsTheOnlyCommandHookAndBuildStaysUnhooked()
        {
            var audio = AudioRoot();
            Assert.That(CountInAudio(audio, "Subscribe<SquadCommandIssuedEvent>"), Is.EqualTo(1),
                "UI.Confirm must stay on the one existing SquadCommandIssuedEvent subscription");
            var bridge = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.cs"));
            Assert.That(bridge, Does.Contain("service.Play2D(cue, TagCommand);"),
                "a squad order confirm is 2D, not a world-position cue");
            Assert.That(CountInAudio(audio, "Resolve(SfxCueKind.UiClick)"), Is.EqualTo(1),
                "UI.Click must resolve its cue exactly once");
            Assert.That(CountInAudio(audio, "BuildingCompletedEvent"), Is.EqualTo(0),
                "Build.Place is left unhooked: BuildingCompletedEvent has no live producer");
            Assert.That(CountInAudio(audio, "Resolve(SfxCueKind.BuildPlace)"), Is.EqualTo(0),
                "Build.Place is left unhooked until a live placement-confirmed event exists");
        }

        [Test]
        public void UiClick_IsOneGameplayGatedDetectorAndMenusStillPlayOnce()
        {
            var audio = AudioRoot();
            var bridge = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.cs"));
            Assert.That(bridge, Does.Contain("TickUiClick();"),
                "the existing bridge Update must tick the detector");

            var partial = File.ReadAllText(Path.Combine(audio, "Bridges", "SfxGameplayBridge.UiClick.cs"));
            Assert.That(partial, Does.Contain("private const string TagUiClick = \"ui.click\";"));
            Assert.That(partial, Does.Contain("if (!_uiClick.Tick(GameplayActive())) return;"),
                "a click outside gameplay must not play (MainMenu/CharacterCreator own their clips)");
            Assert.That(partial, Does.Contain("service.Play2D(cue, TagUiClick);"),
                "UI.Click is 2D and played once per detected click");

            var detectorPath = Path.Combine(audio, "Bridges", "SfxUiClickDetector.cs");
            Assert.That(File.Exists(detectorPath), Is.True, "SfxUiClickDetector.cs not found");
            var detector = File.ReadAllText(detectorPath);
            Assert.That(detector, Does.Contain("using UnityEngine.InputSystem;"));
            Assert.That(detector, Does.Contain("Mouse.current"));
            Assert.That(detector, Does.Contain("mouse.leftButton.wasPressedThisFrame"));
            Assert.That(detector, Does.Contain("mouse.leftButton.wasReleasedThisFrame"));
            Assert.That(detector, Does.Contain("if (!pressed && !released) return false;"),
                "idle frames must return before any raycast");
            Assert.That(detector, Does.Contain("private readonly List<RaycastResult> _raycastResults = new(16);"),
                "the raycast list must be reused");
            Assert.That(detector, Does.Contain("_raycastResults.Clear();"));
            Assert.That(detector, Does.Contain("system.RaycastAll(_pointer, _raycastResults);"));
            Assert.That(detector, Does.Contain("top.GetComponentInParent<Button>()"),
                "a click on a Button's label must resolve the Button from the top hit");
            Assert.That(detector, Does.Contain("button.IsInteractable()"));
            Assert.That(detector, Does.Contain("button.isActiveAndEnabled"));
            Assert.That(detector, Does.Contain("SfxUiClickRules.ShouldPlayOnRelease("));

            var mainMenu = File.ReadAllText(Path.Combine(StageRoot(), "Assets", "01_Game", "08_UI", "Scripts",
                "Menus", "MainMenuController.Wiring.cs"));
            var creator = File.ReadAllText(Path.Combine(StageRoot(), "Assets", "01_Game", "08_UI", "Scripts",
                "Menus", "CharacterCreatorController.SelectionFlow.cs"));
            var mainBind = MethodBody(mainMenu, "private void BindButton(Button button, UnityAction callback)");
            var creatorBind = MethodBody(creator, "private void BindButton(Button button, UnityAction callback)");
            Assert.That(CountOccurrences(mainBind, "PlayMenuClickSfx();"), Is.EqualTo(1),
                "a MainMenu button click must play the menu clip exactly once");
            Assert.That(CountOccurrences(creatorBind, "PlayMenuClickSfx();"), Is.EqualTo(1),
                "a CharacterCreator button click must play the menu clip exactly once");
        }

        private static int CountInAudio(string audio, string needle)
        {
            var count = 0;
            foreach (var file in Directory.GetFiles(audio, "*.cs", SearchOption.AllDirectories))
                count += CountOccurrences(File.ReadAllText(file), needle);
            return count;
        }

        private static int CountOccurrences(string text, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }

        private static string MethodBody(string text, string signature)
        {
            var start = text.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            var open = text.IndexOf('{', start);
            if (open < 0) return string.Empty;
            var depth = 0;
            for (var i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
            }

            return string.Empty;
        }

        private static string AudioRoot()
        {
            return Path.Combine(StageRoot(), "Assets", "01_Game", "00_Framework", "Audio");
        }

        private static string StageRoot()
        {
            // Offline harness: ZOMBERA_SFX_MAPPING points at the stage's mapping.md. In the Unity Editor that
            // variable does not exist, so fall back to the project root exactly like SfxExplosionHookTests.
            var mapping = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MAPPING");
            if (!string.IsNullOrEmpty(mapping) && File.Exists(mapping))
            {
                var mapped = Path.GetDirectoryName(mapping);
                if (!string.IsNullOrEmpty(mapped) && Directory.Exists(Path.Combine(mapped, "Assets")))
                    return mapped;
            }

            var root = RepoRoot();
            Assert.That(Directory.Exists(Path.Combine(root, "Assets")), Is.True,
                "project root has no Assets folder: " + root);
            return root;
        }

        private static string RepoRoot()
        {
            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_ROOT");
            if (!string.IsNullOrEmpty(configured) && File.Exists(Path.Combine(configured, "AGENTS.md")))
                return configured;
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
            {
                if (string.IsNullOrEmpty(start)) continue;
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
                    directory = directory.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate the Zombera project root (AGENTS.md).");
        }
    }
}
