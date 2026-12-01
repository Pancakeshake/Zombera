// GodotCrowdTalkOverlay.cs — Milestone G53 (Lane A9): Lightweight 1-draw MultiMesh 3D presence
// for all 24 procedural survivors + clean screen-projected ambient CrowdTalk floating chat tags
// (zero clutter <=4 simultaneous tags, smooth distance/TTL fade, vertical anti-overlap de-stacking).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike.NpcSocial
{
    public sealed class GodotCrowdTalkOverlay
    {
        public const int MaxVisibleTags = 4;
        public const float MaxTagDistanceM = 68f;
        public const float FadeStartDistanceM = 40f;
        private const int MaxSurvivorParts = 128;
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
                Bubble = bubble;
                ScreenPos = screenPos;
                DistM = distM;
                Alpha = alpha;
            }
        }

        private ZomberaMain _host;
        private GodotNpcSocialAndRecruitSystem _system;
        private CanvasLayer _layer;
        private readonly TagSlot[] _slots = new TagSlot[MaxVisibleTags];
        private readonly List<CrowdTalkBubble> _activeBuf = new(12);
        private readonly List<ProjectedCandidate> _projBuf = new(12);
        private readonly List<Rect2> _placedRects = new(MaxVisibleTags);

        private MultiMesh _survivorMm;
        private MultiMeshInstance3D _survivorNode;
        private float _animClock;

        public int VisibleTagCount { get; private set; }
        public int RenderedSurvivorParts => _survivorMm?.VisibleInstanceCount ?? 0;

        public void Initialize(ZomberaMain host, GodotNpcSocialAndRecruitSystem system)
        {
            if (host == null || system == null || _layer != null) return;
            _host = host;
            _system = system;

            _layer = new CanvasLayer { Name = "CrimsonCrowdTalkLayer", Layer = 5 };
            _layer.TreeExiting += ClearUiRefs;
            host.AddChild(_layer);

            for (var i = 0; i < MaxVisibleTags; i++)
                _slots[i] = BuildTagSlot(_layer, i);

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
            _animClock += MathF.Max(0f, dt);
            SyncSurvivorMultiMesh();

            if (_layer == null || !GodotObject.IsInstanceValid(_layer) || _system == null) return;
            if (!isPlaying || hideHud)
            {
                HideAllSlots();
                return;
            }

            var cam = _host?.CameraController?.Camera;
            var viewport = _host?.GetViewport();
            if (cam == null || viewport == null || !GodotObject.IsInstanceValid(cam))
            {
                HideAllSlots();
                return;
            }

            var vpSize = viewport.GetVisibleRect().Size;
            if (vpSize.X < 64f || vpSize.Y < 64f) { HideAllSlots(); return; }

            _system.CopyActiveBubbles(_activeBuf);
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
                slot.Panel.AddThemeStyleboxOverride("panel",
                    GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 10, 6, leftSlashW: 3));
                slot.Header.Text = $"{c.Bubble.SpeakerName.ToUpperInvariant()}  ·  {FormatTopicTag(c.Bubble.Topic)}";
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
            VisibleTagCount = 0;
        }

        private static TagSlot BuildTagSlot(CanvasLayer parent, int index)
        {
            var panel = new PanelContainer
            {
                Name = $"CrowdTalkTag_{index}",
                Visible = false,
                CustomMinimumSize = new Vector2(210, 0),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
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

        private static string FormatTopicTag(CrowdTalkTopic topic) => topic switch
        {
            CrowdTalkTopic.StormWeather => "WEATHER",
            CrowdTalkTopic.OutbreakSurge => "OUTBREAK",
            CrowdTalkTopic.WantedBounty => "WANTED",
            CrowdTalkTopic.PowerShutoff => "POWER GRID",
            _ => "LOCAL CHAT"
        };

        private void ClearUiRefs()
        {
            _layer = null;
            for (var i = 0; i < MaxVisibleTags; i++) _slots[i] = null;
            VisibleTagCount = 0;
        }
    }
}
