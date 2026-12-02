// GodotCrowdTalkOverlay.cs — Milestone G53 + Lane L6: 1-draw MultiMesh 3D presence for 24
// procedural survivors + screen-projected CrowdTalk & Orch contextual ambient banter tags
// (zero per-frame stylebox allocations, <=4 simultaneous tags, rate-limited cooldowns,
// non-repetitive validated lines, distance/TTL fade, vertical anti-overlap de-stacking).

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.NpcSocial
{
    public sealed class GodotCrowdTalkOverlay
    {
        public const int MaxVisibleTags = 4;
        public const float MaxTagDistanceM = 68f;
        public const float FadeStartDistanceM = 40f;
        private const int MaxSurvivorParts = 128;
        private const float AmbientMaxDistM = 56f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private sealed class TagSlot
        {
            public PanelContainer Panel;
            public Label Header;
            public Label Quote;
        }

        private readonly struct ProjectedCandidate
        {
            public readonly CrowdTalkBubble Bubble;
            public readonly Vector2 ScreenPos;
            public readonly float DistM;
            public readonly float Alpha;

            public ProjectedCandidate(CrowdTalkBubble bubble, Vector2 screenPos, float distM, float alpha)
            {
                Bubble = bubble; ScreenPos = screenPos; DistM = distM; Alpha = alpha;
            }
        }

        private ZomberaMain _host;
        private GodotNpcSocialAndRecruitSystem _system;
        private CanvasLayer _layer;
        private StyleBoxFlat _tagBox;
        private readonly TagSlot[] _slots = new TagSlot[MaxVisibleTags];
        private readonly CrowdTalkBubble[] _ambientBubbles = new CrowdTalkBubble[MaxVisibleTags];
        private readonly string[] _recentSpeakerIds = new string[6];
        private readonly List<CrowdTalkBubble> _activeBuf = new(16);
        private readonly List<ProjectedCandidate> _projBuf = new(16);
        private readonly List<Rect2> _placedRects = new(MaxVisibleTags);

        private MultiMesh _survivorMm;
        private MultiMeshInstance3D _survivorNode;
        private float _animClock, _ambientEmitCooldown = 1.2f;
        private uint _banterSalt;
        private int _recentSpeakerCursor;

        public int VisibleTagCount { get; private set; }
        public int RenderedSurvivorParts => _survivorMm?.VisibleInstanceCount ?? 0;

        public void Initialize(ZomberaMain host, GodotNpcSocialAndRecruitSystem system)
        {
            if (host == null || system == null || _layer != null) return;
            _host = host;
            _system = system;
            GodotOrchDialogueLibrary.EnsureLoaded();

            _layer = new CanvasLayer { Name = "CrimsonCrowdTalkLayer", Layer = 5 };
            _layer.TreeExiting += ClearUiRefs;
            host.AddChild(_layer);

            _tagBox = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 10, 6, leftSlashW: 3);
            for (var i = 0; i < MaxVisibleTags; i++)
            {
                _slots[i] = BuildTagSlot(_layer, i, _tagBox);
                _ambientBubbles[i] = new CrowdTalkBubble { Id = 9000 + i, MaxTtlSec = 4.6f };
            }

            BuildSurvivorMultiMesh(host);
            SyncSurvivorMultiMesh();
        }

        public void Dispose()
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
            if (_survivorNode != null && GodotObject.IsInstanceValid(_survivorNode)) _survivorNode.QueueFree();
            _survivorNode = null;
            _survivorMm = null;
            ClearUiRefs();
        }

        public void Update(float dt, bool isPlaying, bool hideHud)
        {
            var safeDt = MathF.Max(0f, dt);
            _animClock += safeDt;
            SyncSurvivorMultiMesh();

            if (_layer == null || !GodotObject.IsInstanceValid(_layer) || _system == null) return;
            if (!isPlaying || hideHud || IsBlockedByFullBleedUi()) { HideAllSlots(); return; }

            var cam = _host?.CameraController?.Camera;
            var viewport = _host?.GetViewport();
            if (cam == null || viewport == null || !GodotObject.IsInstanceValid(cam)) { HideAllSlots(); return; }

            var vpSize = viewport.GetVisibleRect().Size;
            if (vpSize.X < 64f || vpSize.Y < 64f) { HideAllSlots(); return; }

            TickAmbientOrchBanter(safeDt, cam.GlobalPosition);
            _system.CopyActiveBubbles(_activeBuf);
            AppendActiveAmbientBubbles();
            if (_activeBuf.Count == 0) { HideAllSlots(); return; }

            CollectProjectedCandidates(cam, vpSize);
            RenderTopCandidates(vpSize);
        }

        public static float ComputeTagAlpha(float distM, float remainingSec, float maxTtlSec)
        {
            if (distM >= MaxTagDistanceM || remainingSec <= 0f) return 0f;
            var distAlpha = distM <= FadeStartDistanceM
                ? 1f
                : Math.Clamp((MaxTagDistanceM - distM) / (MaxTagDistanceM - FadeStartDistanceM), 0f, 1f);
            var elapsed = MathF.Max(0f, maxTtlSec - remainingSec);
            var fadeIn = Math.Clamp(elapsed / 0.28f, 0f, 1f);
            var fadeOut = Math.Clamp(remainingSec / 0.85f, 0f, 1f);
            return distAlpha * MathF.Min(fadeIn, fadeOut);
        }

        private void CollectProjectedCandidates(Camera3D cam, Vector2 vpSize)
        {
            _projBuf.Clear();
            var camPos = cam.GlobalPosition;
            for (var i = 0; i < _activeBuf.Count; i++)
            {
                var b = _activeBuf[i];
                var worldAnchor = b.SpeakerPos + new Vector3(0f, 2.35f, 0f);
                if (cam.IsPositionBehind(worldAnchor)) continue;
                var dist = camPos.DistanceTo(worldAnchor);
                var alpha = ComputeTagAlpha(dist, b.RemainingSec, b.MaxTtlSec);
                if (alpha <= 0.04f) continue;

                var sp = cam.UnprojectPosition(worldAnchor);
                if (sp.X < -40f || sp.X > vpSize.X + 40f || sp.Y < 32f || sp.Y > vpSize.Y - 40f) continue;
                _projBuf.Add(new ProjectedCandidate(b, sp, dist, alpha));
            }
            _projBuf.Sort((a, b) => a.DistM.CompareTo(b.DistM));
        }

        private void RenderTopCandidates(Vector2 vpSize)
        {
            _placedRects.Clear();
            var shown = 0;
            for (var i = 0; i < _projBuf.Count && shown < MaxVisibleTags; i++)
            {
                var c = _projBuf[i];
                var slot = _slots[shown];
                var accent = TopicAccentColor(c.Bubble.Topic);
                slot.Header.Text = $"{c.Bubble.SpeakerName.ToUpperInvariant()}  ·  {FormatTopicTag(c.Bubble)}";
                slot.Header.AddThemeColorOverride("font_color", accent);
                slot.Quote.Text = $"\"{c.Bubble.Text}\"";

                const float tagW = 248f;
                const float tagH = 54f;
                var x = Math.Clamp(c.ScreenPos.X - tagW * 0.5f, 12f, MathF.Max(12f, vpSize.X - tagW - 12f));
                var y = Math.Clamp(c.ScreenPos.Y - tagH, 54f, MathF.Max(54f, vpSize.Y - tagH - 86f));
                var rect = ResolveNonOverlappingRect(new Rect2(x, y, tagW, tagH));
                _placedRects.Add(rect);

                slot.Panel.Position = rect.Position;
                slot.Panel.Size = new Vector2(tagW, 0f);
                slot.Panel.Modulate = new Color(1f, 1f, 1f, c.Alpha);
                slot.Panel.Visible = true;
                shown++;
            }

            for (var i = shown; i < MaxVisibleTags; i++)
                if (_slots[i]?.Panel != null) _slots[i].Panel.Visible = false;
            VisibleTagCount = shown;
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.Visible = shown > 0;
        }

        private bool IsBlockedByFullBleedUi()
        {
            if (_host == null) return false;
            if (_host.Subsystems?.GameplaySystem is GodotPlaytestController pt && pt.IsAnyUiOverlayOpen) return true;
            if (_host.NpcDialogueOverlay?.IsOpen == true) return true;
            return _host.NpcSocialOverlay?.IsOpen == true;
        }

        private void TickAmbientOrchBanter(float dt, Vector3 camPos)
        {
            var activeCount = 0;
            for (var i = 0; i < _ambientBubbles.Length; i++)
            {
                var b = _ambientBubbles[i];
                if (b == null || !b.Active) continue;
                b.RemainingSec -= dt;
                if (b.RemainingSec <= 0f) { b.Active = false; continue; }
                activeCount++;
            }

            _ambientEmitCooldown -= dt;
            if (_ambientEmitCooldown > 0f || activeCount >= 2) return;

            if (TryEmitAmbientOrchBanter(camPos))
                _ambientEmitCooldown = 3.2f + (_banterSalt % 3) * 0.6f;
            else
                _ambientEmitCooldown = 1.6f;
        }

        private void AppendActiveAmbientBubbles()
        {
            for (var i = 0; i < _ambientBubbles.Length; i++)
            {
                var b = _ambientBubbles[i];
                if (b != null && b.Active) _activeBuf.Add(b);
            }
        }

        private bool TryEmitAmbientOrchBanter(Vector3 camPos)
        {
            var slot = FindFreeAmbientSlot();
            if (slot == null) return false;
            var frame = _host?.LastFrame;
            var simHours = frame?.SimHours ?? 12f;
            var outbreak = frame?.Outbreak ?? 0f;
            var wanted = _host?.FactionsWanted?.WantedState?.WantedLevel ?? 0;
            var place = string.IsNullOrWhiteSpace(frame?.SettlementName) ? "Downtown" : frame.SettlementName;

            if (TryEmitPatrolBanter(slot, camPos, simHours, outbreak, wanted, place)) return true;
            return TryEmitPedestrianBanter(slot, camPos, frame, simHours, outbreak, wanted, place);
        }

        private bool TryEmitPatrolBanter(CrowdTalkBubble slot, Vector3 camPos, float simHours, float outbreak, int wanted, string place)
        {
            var patrols = _host?.FactionsWanted?.Patrols;
            if (patrols == null || patrols.Count == 0) return false;
            var terrain = _host?.WorldScene?.Terrain;
            var maxDistSq = AmbientMaxDistM * AmbientMaxDistM;

            for (var i = 0; i < patrols.Count; i++)
            {
                var p = patrols[i];
                if (WasRecentSpeaker(p.PatrolId)) continue;
                var y = terrain != null ? terrain.Sample(p.PositionXZ.X, p.PositionXZ.Y) : camPos.Y;
                var pos = new Vector3(p.PositionXZ.X, y, p.PositionXZ.Y);
                if (pos.DistanceSquaredTo(camPos) > maxDistSq) continue;

                var lib = GodotOrchDialogueLibrary.EnsureLoaded();
                var text = lib.PickForWorldContext(simHours, outbreak, wanted, p.FactionId, fleeing: false, ++_banterSalt, place, p.FactionId);
                slot.NpcId = $"patrol:{p.FactionId}";
                slot.SpeakerName = $"{p.FactionId} Patrol";
                slot.SpeakerPos = pos;
                slot.Text = text;
                slot.Topic = wanted > 0 && p.FactionId == FactionRoster.Government ? CrowdTalkTopic.WantedBounty
                    : (outbreak >= 0.45f ? CrowdTalkTopic.OutbreakSurge : CrowdTalkTopic.Ambient);
                slot.MaxTtlSec = 4.6f;
                slot.RemainingSec = 4.6f;
                slot.Active = true;
                RecordRecentSpeaker(p.PatrolId);
                return true;
            }
            return false;
        }

        private bool TryEmitPedestrianBanter(CrowdTalkBubble slot, Vector3 camPos, GameSimFrame frame, float simHours, float outbreak, int wanted, string place)
        {
            var peds = frame?.Pedestrians;
            if (peds == null || peds.Count == 0) return false;
            var maxDistSq = AmbientMaxDistM * AmbientMaxDistM;
            var start = (int)(++_banterSalt % (uint)peds.Count);

            for (var step = 0; step < Math.Min(peds.Count, 12); step++)
            {
                var ped = peds[(start + step) % peds.Count];
                var spkId = $"ped:{ped.Id}";
                if (WasRecentSpeaker(spkId)) continue;
                var pos = new Vector3(ped.X, ped.Y, ped.Z);
                if (pos.DistanceSquaredTo(camPos) > maxDistSq) continue;

                var name = string.IsNullOrWhiteSpace(ped.Name) ? $"Resident #{ped.Id % 99}" : ped.Name;
                var lib = GodotOrchDialogueLibrary.EnsureLoaded();
                var text = lib.PickForWorldContext(simHours, outbreak, wanted, factionId: "", ped.Fleeing, ++_banterSalt, place, name);
                var isNight = simHours < 6.0f || simHours >= 21.0f;
                slot.NpcId = isNight ? "ped:curfew" : "ped:street";
                slot.SpeakerName = name;
                slot.SpeakerPos = pos;
                slot.Text = text;
                slot.Topic = (ped.Fleeing || outbreak >= 0.45f) ? CrowdTalkTopic.OutbreakSurge
                    : (wanted >= 2 ? CrowdTalkTopic.WantedBounty : CrowdTalkTopic.Ambient);
                slot.MaxTtlSec = 4.6f;
                slot.RemainingSec = 4.6f;
                slot.Active = true;
                RecordRecentSpeaker(spkId);
                return true;
            }
            return false;
        }

        private CrowdTalkBubble FindFreeAmbientSlot()
        {
            for (var i = 0; i < _ambientBubbles.Length; i++)
                if (_ambientBubbles[i] != null && !_ambientBubbles[i].Active) return _ambientBubbles[i];
            return null;
        }

        private bool WasRecentSpeaker(string speakerId)
        {
            for (var i = 0; i < _recentSpeakerIds.Length; i++)
                if (string.Equals(_recentSpeakerIds[i], speakerId, StringComparison.Ordinal)) return true;
            return false;
        }

        private void RecordRecentSpeaker(string speakerId)
        {
            _recentSpeakerIds[_recentSpeakerCursor] = speakerId;
            _recentSpeakerCursor = (_recentSpeakerCursor + 1) % _recentSpeakerIds.Length;
        }

        private Rect2 ResolveNonOverlappingRect(Rect2 candidate)
        {
            for (var tries = 0; tries < 4; tries++)
            {
                var collided = false;
                for (var j = 0; j < _placedRects.Count; j++)
                {
                    if (!_placedRects[j].Intersects(candidate)) continue;
                    candidate.Position = new Vector2(candidate.Position.X, MathF.Max(50f, _placedRects[j].Position.Y - candidate.Size.Y - 6f));
                    collided = true;
                }
                if (!collided) break;
            }
            return candidate;
        }

        private void HideAllSlots()
        {
            for (var i = 0; i < MaxVisibleTags; i++)
                if (_slots[i]?.Panel != null && GodotObject.IsInstanceValid(_slots[i].Panel))
                    _slots[i].Panel.Visible = false;
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.Visible = false;
            VisibleTagCount = 0;
        }

        private static TagSlot BuildTagSlot(CanvasLayer parent, int index, StyleBoxFlat tagBox)
        {
            var panel = new PanelContainer
            {
                Name = $"CrowdTalkTag_{index}",
                Visible = false,
                CustomMinimumSize = new Vector2(210, 0),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            if (tagBox != null) panel.AddThemeStyleboxOverride("panel", tagBox);
            var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            vbox.AddThemeConstantOverride("separation", 2);
            panel.AddChild(vbox);

            var hdr = GodotCrimsonTheme.MakeLabel("SURVIVOR", 10, GodotCrimsonTheme.HpGood);
            hdr.MouseFilter = Control.MouseFilterEnum.Ignore;
            var quote = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.Bone);
            quote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            quote.CustomMinimumSize = new Vector2(226, 0);
            quote.MouseFilter = Control.MouseFilterEnum.Ignore;

            vbox.AddChild(hdr);
            vbox.AddChild(quote);
            parent.AddChild(panel);
            return new TagSlot { Panel = panel, Header = hdr, Quote = quote };
        }

        private void BuildSurvivorMultiMesh(Node3D parent)
        {
            _survivorMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxSurvivorParts,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_survivorMm.GetRid(), WorldBoundsAabb);
            _survivorNode = new MultiMeshInstance3D
            {
                Name = "ZomberaProceduralSurvivors",
                Multimesh = _survivorMm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.82f, Metallic = 0.08f }
            };
            parent.AddChild(_survivorNode);
        }

        private void SyncSurvivorMultiMesh()
        {
            if (_survivorMm == null || _system == null) return;
            var roster = _system.Roster;
            var idx = 0;
            var skin = new Color(0.83f, 0.71f, 0.60f);
            var packCol = new Color(0.24f, 0.21f, 0.17f);

            for (var i = 0; i < roster.Count && idx + 4 <= MaxSurvivorParts; i++)
            {
                var r = roster[i];
                var yaw = (i * 1.13f) + MathF.Sin(_animClock * 0.75f + i) * 0.22f;
                var bob = MathF.Sin(_animClock * 1.8f + i * 0.9f) * 0.03f;
                var rot = new Basis(Vector3.Up, yaw);
                var coat = r.Recruited ? GodotCrimsonTheme.HpGood.Darkened(0.18f)
                    : r.Hostile ? GodotCrimsonTheme.Crimson.Darkened(0.20f)
                    : FactionRoster.GetBannerColor(r.FactionId).Darkened(0.28f);

                // Legs + coat torso + head + survival backpack (4 parts per survivor)
                PushSurvivorPart(ref idx, rot, r.WorldPos + new Vector3(0f, 0.42f, 0f), new Vector3(0.36f, 0.80f, 0.24f), new Color(0.18f, 0.19f, 0.22f));
                PushSurvivorPart(ref idx, rot, r.WorldPos + new Vector3(0f, 1.12f + bob, 0f), new Vector3(0.46f, 0.64f, 0.28f), coat);
                PushSurvivorPart(ref idx, rot, r.WorldPos + new Vector3(0f, 1.62f + bob, 0f), new Vector3(0.28f, 0.28f, 0.28f), skin);
                var badgeCol = r.Recruited ? GodotCrimsonTheme.HpGood : packCol;
                PushSurvivorPart(ref idx, rot, r.WorldPos + rot * new Vector3(0f, 1.15f + bob, -0.20f), new Vector3(0.32f, 0.44f, 0.16f), badgeCol);
            }
            _survivorMm.VisibleInstanceCount = idx;
        }

        private void PushSurvivorPart(ref int idx, Basis rot, Vector3 pos, Vector3 size, Color col)
        {
            if (idx >= MaxSurvivorParts) return;
            _survivorMm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(size), pos));
            _survivorMm.SetInstanceColor(idx, col.SrgbToLinear());
            idx++;
        }

        private static Color TopicAccentColor(CrowdTalkTopic topic) => topic switch
        {
            CrowdTalkTopic.StormWeather => GodotCrimsonTheme.StaminaCol,
            CrowdTalkTopic.OutbreakSurge => GodotCrimsonTheme.CrimsonBright,
            CrowdTalkTopic.WantedBounty => GodotCrimsonTheme.AmberWarn,
            CrowdTalkTopic.PowerShutoff => GodotCrimsonTheme.HungerCol,
            _ => GodotCrimsonTheme.HpGood
        };

        private static string FormatTopicTag(CrowdTalkBubble b)
        {
            if (b.Topic != CrowdTalkTopic.Ambient)
            {
                return b.Topic switch
                {
                    CrowdTalkTopic.StormWeather => "WEATHER",
                    CrowdTalkTopic.OutbreakSurge => "OUTBREAK",
                    CrowdTalkTopic.WantedBounty => "WANTED",
                    CrowdTalkTopic.PowerShutoff => "POWER GRID",
                    _ => "LOCAL CHAT"
                };
            }
            if (b.NpcId.StartsWith("patrol:", StringComparison.Ordinal)) return "PATROL";
            if (b.NpcId == "ped:curfew") return "CURFEW";
            if (b.NpcId == "ped:street") return "STREET";
            return "LOCAL CHAT";
        }

        private void ClearUiRefs()
        {
            _layer = null;
            for (var i = 0; i < MaxVisibleTags; i++) _slots[i] = null;
            VisibleTagCount = 0;
        }
    }
}
