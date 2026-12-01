// GodotCrimsonUiController.ArtPortraits.cs — Wires G54 real 2D BuildingIcons & 3D SubViewport
// Portrait Studio into Crimson Flush HUD squad cards & [B] Build Mode catalog, plus G46 live
// stealth takedown / pickpocket & active contract prompt feedback.

using System;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCrimsonUiController
    {
        private static readonly (string Preferred, string Fallback)[] BuildPieceIconKeys =
        {
            ("SM_Wood_Wall_root", "SM_Rock_Wall_root"),
            ("SM_Metal_Wall_root", "SM_Wood_Window_root"),
            ("SM_Wood_Floor_root", "SM_Metal_Floor_root"),
            ("SM_Wood_Stair_root", "SM_Wood_Foundation_root")
        };

        private ZomberaMain _liveHost;
        private GodotFieldManualOverlay _fieldManual;
        private bool _buildIconsApplied;

        public GodotFieldManualOverlay FieldManual => _fieldManual;

        private void InitFieldManualOverlay(Node parent)
        {
            _fieldManual = new GodotFieldManualOverlay();
            _fieldManual.Initialize(parent, _liveHost);
        }

        private void AddFieldManualTopBarButton(HBoxContainer row)
        {
            var btn = CT.MakeCompactButton("[F10] ?", false, 10, 28);
            btn.TooltipText = "Crimson Field Manual & Complete G1-G60 Controls [F10]";
            btn.Pressed += () => _fieldManual?.Toggle();
            row.AddChild(btn);
        }

        private void SyncFieldManualMenuState(bool hudVisible) =>
            _fieldManual?.SetMenuSuppressed(!hudVisible);

        private void BindLiveWorldHost(ZomberaMain host)
        {
            _liveHost = host;
            _panels?.BindLiveWorld(host);
            _fieldManual?.SetHost(host);
            if (_hudArtLoaded)
            {
                ApplyBuildCatalogIcons();
                RefreshPortraitCardsStatic();
            }
        }

        private void ApplyBuildCatalogIcons()
        {
            var art = _liveHost?.ArtAndPortraits;
            if (art == null || _buildIconsApplied) return;
            var any = false;
            for (var i = 0; i < _buildPieceBtns.Length && i < BuildPieceIconKeys.Length; i++)
            {
                var btn = _buildPieceBtns[i];
                if (btn == null) continue;
                var tex = art.TryResolveBuildingIcon(BuildPieceIconKeys[i].Preferred, BuildPieceIconKeys[i].Fallback);
                if (tex == null) continue;
                btn.Icon = tex;
                btn.ExpandIcon = true;
                any = true;
            }
            if (any) _buildIconsApplied = true;
        }

        private Texture2D ResolveCardPortrait(int slotIdx, GodotSurvivorDraft draft)
        {
            var art = _liveHost?.ArtAndPortraits;
            if (art != null)
            {
                var unitId = $"squad_{slotIdx}";
                var hash = ComputeDraftAppearanceHash(draft, slotIdx);
                var live3D = art.GetPortrait(_liveHost, unitId, hash);
                if (live3D != null) return live3D;
            }
            var file = !string.IsNullOrWhiteSpace(draft?.PortraitFile) ? draft.PortraitFile : $"portrait_0{Math.Clamp(slotIdx, 0, 3) + 1}.jpg";
            return CT.LoadArt(_repoRoot, $"Portraits/{file}");
        }

        private string ResolveEffectiveHudToast(string incomingToast)
        {
            if (!string.IsNullOrWhiteSpace(incomingToast)) return incomingToast;
            var missions = _liveHost?.MissionsSystem;
            if (missions == null) return "";

            var p = _liveHost.LastFrame?.Player;
            if (p != null)
            {
                var stealthPrompt = missions.GetStealthContextPrompt(new Vector3(p.X, 0f, p.Z));
                if (!string.IsNullOrEmpty(stealthPrompt)) return stealthPrompt;
            }

            var active = missions.ActiveContract;
            var stage = active?.CurrentStage;
            return stage != null ? $"[F5] {active.Title}: {stage.Title} ({stage.CurrentCount}/{stage.RequiredCount})" : "";
        }

        internal static int ComputeDraftAppearanceHash(GodotSurvivorDraft draft, int slotIdx)
        {
            unchecked
            {
                int h = 17 + slotIdx * 31;
                if (draft == null) return h;
                h = h * 31 + (draft.Name?.GetHashCode(StringComparison.Ordinal) ?? 0);
                h = h * 31 + (draft.Role?.GetHashCode(StringComparison.Ordinal) ?? 0);
                h = h * 31 + (draft.PortraitFile?.GetHashCode(StringComparison.Ordinal) ?? 0);
                return h;
            }
        }
    }
}
