using System;
using System.Collections.Generic;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     A typed stopgap for the gameplay keys that are still read directly from the keyboard, mouse or a
    ///     serialized <c>KeyCode</c> instead of the gameplay action map.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS TYPED RATHER THAN DERIVED. These reads do not exist in <see cref="GameplayInputBindings" />,
    ///     so there is nothing to project and a binding override cannot change them. The list is copied from the
    ///     code that reads each key, and every row carries the source path and token it was copied from so the test
    ///     and <c>artifacts/menus/check_fixed_keys.py</c> can prove the row still matches the code.
    ///     <para>
    ///         DELETE THIS FILE, the Controls-page rows that use it, and their test once those reads move into the
    ///         action map. It is deliberately one small file with no behaviour, so that removal is one clean cut.
    ///     </para>
    /// </remarks>
    public static class FixedKeyList
    {
        /// <summary>The fixed, read-only rows, grouped in the order the Controls page shows them.</summary>
        public static readonly IReadOnlyList<FixedKeyEntry> Entries = Array.AsReadOnly(new[]
        {
            // ---- On foot -------------------------------------------------------------------------------------
            new FixedKeyEntry(
                "Walk (direct control)",
                "W A S D",
                "Direct control only; the same keys drive vehicles and horses.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "wKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "sKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "dKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "aKey")),

            new FixedKeyEntry(
                "Jump / dodge (direct control)",
                "Space",
                "Direct control only; Space is also the vehicle handbrake and horse halt.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "spaceKey")),

            new FixedKeyEntry(
                "Pause / resume",
                "Space",
                "Ignored while a unit is directly controlled; Space is then jump / dodge.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/TopBarController.cs", "spaceKey")),

            new FixedKeyEntry(
                "Block (direct control, hold)",
                "Right Mouse",
                "Held in direct control; the RightClick map action covers the same hold.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "rightButton")),

            new FixedKeyEntry(
                "Force attack",
                "Ctrl + Right Mouse",
                "Ctrl is also the additive-selection and Select All modifier.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.ForceAttack.cs", "leftCtrlKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.ForceAttack.cs", "rightCtrlKey")),

            new FixedKeyEntry(
                "RTS modifier (fallback)",
                "Left Alt / Right Alt",
                "Used when the optional RTS modifier action is missing. Both selection and commander read it.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Integration/SelectionManager.Input.cs", "leftAltKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Integration/SelectionManager.Input.cs", "rightAltKey"),
                new FixedKeyEvidence("Assets/01_Game/01_Core/RTS/CommandManager.Input.cs", "leftAltKey")),

            new FixedKeyEntry(
                "Camera",
                "Wheel / Shift+Wheel / Middle drag",
                "Wheel zooms (Shift+wheel tilts); middle-drag orbits. Build mode reads the same wheel.",
                new FixedKeyEvidence("Assets/01_Game/03_Characters/Camera/PlayerFollowCamera.cs", "Mouse.current.scroll"),
                new FixedKeyEvidence("Assets/01_Game/03_Characters/Camera/PlayerFollowCamera.cs", "leftShiftKey"),
                new FixedKeyEvidence("Assets/01_Game/03_Characters/Camera/PlayerFollowCamera.cs", "middleButton")),

            // ---- Vehicles and horses -------------------------------------------------------------------------
            new FixedKeyEntry(
                "Drive vehicle",
                "W A S D / Space / H",
                "Space is the handbrake; H is the horn.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Vehicles/DrivableVehicle.cs", "wKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Vehicles/DrivableVehicle.cs", "sKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Vehicles/DrivableVehicle.cs", "dKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Vehicles/DrivableVehicle.cs", "aKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Vehicles/DrivableVehicle.cs", "spaceKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Vehicles/DrivableVehicle.cs", "hKey")),

            new FixedKeyEntry(
                "Ride horse",
                "W S / A D / Space",
                "W/S set the gait, A/D steer, Space is the hard halt.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Riding/RideableHorse.cs", "wKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Riding/RideableHorse.cs", "sKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Riding/RideableHorse.cs", "dKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Riding/RideableHorse.cs", "aKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Riding/RideableHorse.cs", "spaceKey")),

            // ---- HUD tabs and panels -------------------------------------------------------------------------
            new FixedKeyEntry(
                "HUD tabs",
                "F1 - F8",
                "WorldHUDController toggles the lower HUD tabs. HUDManager reads F1-F8 too and opens its own squad-management tab.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f1Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f2Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f3Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f4Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f5Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f6Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f7Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "f8Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "openSquadTabKey")),

            new FixedKeyEntry(
                "Squad overlay / quick inventory",
                "Tab / I",
                "Serialized KeyCodes on HUDManager, not map actions. Escape and F1-F8 overlap the rows above.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "toggleSquadManagementKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "KeyCode.Tab"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "quickOpenInventoryKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "KeyCode.I"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "closeSquadManagementKey")),

            new FixedKeyEntry(
                "Squad portraits",
                "0 - 9",
                "Digits 1-5 are also the squad command actions; portraits take them when the strip is visible.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit0Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit1Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit2Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit3Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit4Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit5Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit6Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit7Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit8Key"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "digit9Key")),

            new FixedKeyEntry(
                "Portrait multi-select",
                "Shift / Ctrl (hold)",
                "Held while clicking a portrait; Shift/Ctrl also add to the world selection.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.Selection.cs", "leftShiftKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.Selection.cs", "rightShiftKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.Selection.cs", "leftCtrlKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.Selection.cs", "rightCtrlKey")),

            new FixedKeyEntry(
                "Jobs schedule",
                "Shift / Ctrl / Alt",
                "Shift fills a column; Ctrl paints Free and Alt paints Any.",
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/JobsTabController.Rows.cs", "leftShiftKey"),
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/JobsTabController.Schedule.cs", "leftCtrlKey"),
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/JobsTabController.Schedule.cs", "leftAltKey")),

            new FixedKeyEntry(
                "Trade quantity",
                "Shift (hold)",
                "Held while trading to move larger stacks.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Economy/Scripts/UI/TradeWindow.Input.cs", "leftShiftKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Economy/Scripts/UI/TradeWindow.Input.cs", "rightShiftKey")),

            new FixedKeyEntry(
                "Skip intro",
                "Any key",
                "Any key or mouse click skips the new-game intro.",
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/Menus/NewGameIntro.cs", "anyKey")),

            // ---- Build ----------------------------------------------------------------------------------------
            new FixedKeyEntry(
                "Pick building piece",
                "1 - 6",
                "Digits 1-6 in build mode. The same digits drive squad commands outside build mode.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Building/Placement/PlayerPlacementHost.Input.cs", "MvpPieceKeys"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Building/Placement/PlayerPlacementHost.Input.cs", "Key.Digit1"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Building/Placement/PlayerPlacementHost.Input.cs", "Key.Digit6")),

            new FixedKeyEntry(
                "Rotate placement",
                "Mouse wheel",
                "The same wheel also zooms the camera.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Building/Placement/PlayerPlacementHost.Input.cs", "Mouse.current.scroll")),

            new FixedKeyEntry(
                "Page build items",
                "[ / ]",
                "Only while the build item bar is expanded.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "leftBracketKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.BuildHud.Commands.cs", "rightBracketKey")),

            new FixedKeyEntry(
                "Cancel placement",
                "Escape / Right Mouse",
                "Escape or right-click leaves build mode.",
                new FixedKeyEvidence("Assets/01_Game/02_World/Building/Placement/PlayerPlacementHost.Input.cs", "Key.Escape"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Building/Placement/PlayerPlacementHost.Input.cs", "rightButton")),

            // ---- Cancel / confirm -----------------------------------------------------------------------------
            new FixedKeyEntry(
                "Close / back out",
                "Escape",
                "Several systems read Escape directly: it closes dialogue, trade and menus, cancels authoring and paint strokes, and exits direct control.",
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/WorldHUDController.Lifecycle.cs", "escapeKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/UI/HUD/HUDManager.cs", "closeSquadManagementKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/NpcDialogue/NpcDialogueInputGuard.cs", "escapeKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Economy/Scripts/UI/TradeWindow.cs", "escapeKey"),
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/JobsTabController.Schedule.cs", "escapeKey"),
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/GroundClickAuthoringMode.cs", "escapeKey"),
                new FixedKeyEvidence("Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.DirectControl.cs", "escapeKey")),

            new FixedKeyEntry(
                "Confirm authoring",
                "Enter / Numpad Enter",
                "Confirms the ground-click authoring path; Escape cancels it.",
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/GroundClickAuthoringMode.cs", "enterKey"),
                new FixedKeyEvidence("Assets/01_Game/08_UI/Scripts/SquadManagement/GroundClickAuthoringMode.cs", "numpadEnterKey"))
        });
    }

    /// <summary>One row in the fixed-key stopgap list.</summary>
    public sealed class FixedKeyEntry
    {
        public FixedKeyEntry(string title, string keyText, string description, params FixedKeyEvidence[] evidence)
        {
            Title = title;
            KeyText = keyText;
            Description = description;
            Evidence = Array.AsReadOnly(evidence ?? Array.Empty<FixedKeyEvidence>());
        }

        public string Title { get; }
        public string KeyText { get; }
        public string Description { get; }
        public IReadOnlyList<FixedKeyEvidence> Evidence { get; }
    }

    /// <summary>A source path and the exact token in that file that proves one key read.</summary>
    public readonly struct FixedKeyEvidence
    {
        public FixedKeyEvidence(string sourcePath, string token)
        {
            SourcePath = sourcePath;
            Token = token;
        }

        public string SourcePath { get; }
        public string Token { get; }
    }
}
