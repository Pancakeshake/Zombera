// GodotCoopLobbyOverlay.cs — Crimson Containment (Style 05) Co-op Lobby modal overlay.
// Displays Steamworks SDR / ENet backend badge, connection telemetry, Host/Join/Leave controls,
// loopback self-test & squad ping triggers, live connected peer list, and event/chat feed.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.Networking;
using ZomberaOrchHub.WorldSim;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCoopLobbyOverlay : Control
    {
        private static readonly Color SlateBg = new(0.043f, 0.051f, 0.063f, 0.96f);       // #0B0D10
        private static readonly Color SlateCard = new(0.067f, 0.078f, 0.098f, 0.96f);
        private static readonly Color CrimsonAccent = new(0.784f, 0.196f, 0.196f, 1.0f);  // #C83232

        private readonly List<string> _localEvents = new(24);
        private CanvasLayer _layer;
        private GodotCoopSessionManager _coop;
        private Func<GameSimFrame> _frameProvider;

        private Label _backendBadge, _telemetryLabel, _statusToast, _peersLabel, _feedLabel;
        private LineEdit _lobbyNameEdit, _hostPortEdit, _joinAddrEdit, _joinPortEdit;
        private float _refreshAccum;

        public bool IsOpen => _layer != null && _layer.Visible;

        public void Initialize(Node parent, GodotCoopSessionManager coop, Func<GameSimFrame> frameProvider)
        {
            _coop = coop;
            _frameProvider = frameProvider;

            _layer = new CanvasLayer { Name = "CoopLobbyOverlayLayer", Layer = 15, Visible = false };
            parent.AddChild(_layer);

            Name = "CoopLobbyOverlay";
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Stop;
            _layer.AddChild(this);

            BuildLayout();
            PushEvent("Co-op Lobby ready. Press Host Lobby or Run Loopback Self-Test.");
        }

        public void SetCoopSession(GodotCoopSessionManager coop, Func<GameSimFrame> frameProvider)
        {
            _coop = coop;
            _frameProvider = frameProvider;
            if (IsOpen) RefreshNow();
        }

        public void Open() { if (_layer == null) return; _layer.Visible = true; Visible = true; RefreshNow(); }
        public void Close() { if (_layer == null) return; _layer.Visible = false; Visible = false; }
        public void Toggle() { if (IsOpen) Close(); else Open(); }
        public void Tick(float dt) { if (!IsOpen) return; _refreshAccum += dt; if (_refreshAccum >= 0.25f) { _refreshAccum = 0f; RefreshNow(); } }

        public void RefreshNow()
        {
            if (_coop == null || _telemetryLabel == null) return;
            var s = _coop.GetStatus();
            var steamLive = s.SteamPresent && string.Equals(s.Backend, "GodotSteam", StringComparison.OrdinalIgnoreCase);

            _backendBadge.Text = steamLive ? "STEAMWORKS SDR" : "LAN / ENET FALLBACK";
            _backendBadge.AddThemeColorOverride("font_color", steamLive ? CT.HpGood : CT.AmberWarn);

            var stateTxt = s.IsHost ? "HOSTING" : s.IsConnected ? "CONNECTED" : "OFFLINE";
            var ep = string.IsNullOrEmpty(s.Endpoint) ? "—" : s.Endpoint;
            _telemetryLabel.Text =
                $"STATE: {stateTxt}   |   PEER ID: {s.LocalPeerId}   |   ENDPOINT: {ep}   |   " +
                $"RTT: {s.RttMs:F1} ms   |   SYNCED: {s.SyncedEntities}";

            RefreshPeers(s);
            RefreshFeed();
        }

        private void BuildLayout()
        {
            var scrim = new ColorRect { Color = new Color(0.043f, 0.051f, 0.063f, 0.80f) };
            scrim.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(scrim);

            var modal = new PanelContainer
            {
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -440f, OffsetRight = 440f, OffsetTop = -280f, OffsetBottom = 280f
            };
            modal.AddThemeStyleboxOverride("panel", CT.MakeBox(SlateBg, CrimsonAccent, 1, 3, 20, 16, 4));
            AddChild(modal);

            var root = new VBoxContainer();
            root.AddThemeConstantOverride("separation", 10);
            modal.AddChild(root);

            BuildHeader(root);
            root.AddChild(new ColorRect { Color = CrimsonAccent, CustomMinimumSize = new Vector2(0, 2) });
            _telemetryLabel = CT.MakeLabel("STATE: OFFLINE   |   PEER ID: 0   |   RTT: 0.0 ms", 12, CT.Bone);
            root.AddChild(_telemetryLabel);
            BuildHostJoinRows(root);
            BuildActionRow(root);
            BuildBodyColumns(root);

            _statusToast = CT.MakeLabel("", 12, CT.Muted);
            root.AddChild(_statusToast);
        }

        private void BuildHeader(VBoxContainer root)
        {
            var hdr = new HBoxContainer();
            hdr.AddThemeConstantOverride("separation", 10);
            root.AddChild(hdr);

            var title = CT.MakeLabel("CO-OP LOBBY // MULTIPLAYER", 22, CT.Bone);
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            hdr.AddChild(title);

            var badgeBox = new PanelContainer();
            badgeBox.AddThemeStyleboxOverride("panel", CT.MakeBox(SlateCard, CT.Hairline, 1, 2, 10, 4));
            _backendBadge = CT.MakeLabel("LAN / ENET FALLBACK", 11, CT.AmberWarn);
            badgeBox.AddChild(_backendBadge);
            hdr.AddChild(badgeBox);

            var closeBtn = CT.MakeCompactButton("[ESC] CLOSE", false, 11, 30);
            closeBtn.Pressed += Close;
            hdr.AddChild(closeBtn);
        }

        private void BuildHostJoinRows(VBoxContainer root)
        {
            var hostRow = new HBoxContainer();
            hostRow.AddThemeConstantOverride("separation", 8);
            root.AddChild(hostRow);
            var hostLbl = CT.MakeLabel("HOST:", 12, CT.Muted); hostLbl.CustomMinimumSize = new Vector2(48, 0);
            hostRow.AddChild(hostLbl);
            _lobbyNameEdit = MakeInput("Zombera Co-op", "Lobby Name", 240);
            _hostPortEdit = MakeInput("24777", "Port", 90);
            hostRow.AddChild(_lobbyNameEdit);
            hostRow.AddChild(_hostPortEdit);
            var hostBtn = CT.MakeCompactButton("HOST LOBBY", true, 12, 32);
            hostBtn.Pressed += OnHostPressed;
            hostRow.AddChild(hostBtn);

            var joinRow = new HBoxContainer();
            joinRow.AddThemeConstantOverride("separation", 8);
            root.AddChild(joinRow);
            var joinLbl = CT.MakeLabel("JOIN:", 12, CT.Muted); joinLbl.CustomMinimumSize = new Vector2(48, 0);
            joinRow.AddChild(joinLbl);
            _joinAddrEdit = MakeInput("127.0.0.1", "Host IP or Steam Lobby ID", 240);
            _joinPortEdit = MakeInput("24777", "Port", 90);
            joinRow.AddChild(_joinAddrEdit);
            joinRow.AddChild(_joinPortEdit);
            var joinBtn = CT.MakeCompactButton("JOIN LOBBY", false, 12, 32);
            joinBtn.Pressed += OnJoinPressed;
            joinRow.AddChild(joinBtn);
        }

        private void BuildActionRow(VBoxContainer root)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            root.AddChild(row);

            var leaveBtn = CT.MakeCompactButton("LEAVE SESSION", false, 12, 30);
            leaveBtn.Pressed += OnLeavePressed;
            row.AddChild(leaveBtn);

            var selfBtn = CT.MakeCompactButton("RUN LOOPBACK SELF-TEST", false, 12, 30);
            selfBtn.Pressed += OnSelfTestPressed;
            row.AddChild(selfBtn);

            var pingBtn = CT.MakeCompactButton("SEND SQUAD PING", false, 12, 30);
            pingBtn.Pressed += OnPingPressed;
            row.AddChild(pingBtn);
        }

        private void BuildBodyColumns(VBoxContainer root)
        {
            var cols = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            cols.AddThemeConstantOverride("separation", 10);
            root.AddChild(cols);

            var peersCard = MakeSubCard("CONNECTED PEERS", 260, out _peersLabel);
            cols.AddChild(peersCard);

            var feedCard = MakeSubCard("CO-OP EVENT & CHAT FEED", 0, out _feedLabel);
            feedCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cols.AddChild(feedCard);
        }

        private static PanelContainer MakeSubCard(string heading, float minW, out Label bodyLabel)
        {
            var card = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            if (minW > 0f) card.CustomMinimumSize = new Vector2(minW, 0);
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(SlateCard, CT.HairlineSoft, 1, 2, 10, 8));

            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 6);
            card.AddChild(box);
            box.AddChild(CT.MakeLabel(heading, 11, CrimsonAccent));
            box.AddChild(CT.MakeHairline());

            var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            box.AddChild(scroll);
            bodyLabel = CT.MakeLabel("—", 12, CT.Bone);
            bodyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            bodyLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(bodyLabel);
            return card;
        }

        private static LineEdit MakeInput(string initial, string placeholder, float minW)
        {
            var ed = new LineEdit { Text = initial, PlaceholderText = placeholder, CustomMinimumSize = new Vector2(minW, 32) };
            ed.AddThemeStyleboxOverride("normal", CT.MakeBox(SlateCard, CT.Hairline, 1, 2, 8, 4));
            ed.AddThemeStyleboxOverride("focus", CT.MakeBox(SlateCard, CrimsonAccent, 1, 2, 8, 4));
            ed.AddThemeColorOverride("font_color", CT.Bone);
            ed.AddThemeFontSizeOverride("font_size", 12);
            return ed;
        }

        private void OnHostPressed()
        {
            if (_coop == null) return;
            var port = int.TryParse(_hostPortEdit.Text, out var p) ? p : 24777;
            var res = _coop.HostAsync(new CoopHostOptions { Port = port, LobbyName = _lobbyNameEdit.Text, MaxPlayers = 4 }).GetAwaiter().GetResult();
            SetToast(res.Ok ? $"Hosting via {res.Backend} at {res.Endpoint}" : $"Host failed: {res.Error}", !res.Ok);
            PushEvent(res.Ok ? $"[HOST] Started {res.Backend} lobby on {res.Endpoint}" : $"[ERR] {res.Error}");
            RefreshNow();
        }

        private void OnJoinPressed()
        {
            if (_coop == null) return;
            var raw = (_joinAddrEdit.Text ?? "").Trim();
            var port = int.TryParse(_joinPortEdit.Text, out var p) ? p : 24777;
            var isSteamId = ulong.TryParse(raw, out var lobbyId) && lobbyId > 100000UL;
            var opts = isSteamId ? new CoopJoinOptions { SteamLobbyId = lobbyId } : new CoopJoinOptions { Address = raw, Port = port };
            var res = _coop.JoinAsync(opts).GetAwaiter().GetResult();
            SetToast(res.Ok ? $"Joining via {res.Backend}: {res.Endpoint}" : $"Join failed: {res.Error}", !res.Ok);
            PushEvent(res.Ok ? $"[JOIN] Connecting to {res.Endpoint} ({res.Backend})" : $"[ERR] {res.Error}");
            RefreshNow();
        }

        private void OnLeavePressed()
        {
            _coop?.Leave();
            SetToast("Left co-op session.", false);
            PushEvent("[SESSION] Disconnected.");
            RefreshNow();
        }

        private void OnSelfTestPressed()
        {
            if (_coop == null) return;
            var res = _coop.RunLoopbackSelfTest(_frameProvider?.Invoke());
            var msg = res.Ok
                ? $"Self-Test PASS ({res.Backend}) RTT={res.RttMs:F1}ms Synced={res.SyncedEntities}"
                : $"Self-Test FAIL: {res.Error}";
            SetToast(msg, !res.Ok);
            PushEvent("[SELF-TEST] " + msg);
            RefreshNow();
        }

        private void OnPingPressed()
        {
            if (_coop == null) return;
            var sent = _coop.SendChatOrPing("Squad Rally Point", Vector3.Zero);
            SetToast(sent ? "Squad ping sent." : "Connect or host a session before pinging.", !sent);
            if (sent) PushEvent("[PING] Sent Squad Rally Point");
            RefreshNow();
        }

        private void SetToast(string msg, bool error)
        {
            if (_statusToast == null) return;
            _statusToast.Text = msg;
            _statusToast.AddThemeColorOverride("font_color", error ? CT.CrimsonBright : CT.HpGood);
        }

        private void PushEvent(string line) { if (_localEvents.Count >= 24) _localEvents.RemoveAt(0); _localEvents.Add(line); }

        private void RefreshPeers(CoopStatusSnapshot s)
        {
            var lines = new List<string>(8);
            if (s.IsHost || s.IsConnected) lines.Add($"• Peer {s.LocalPeerId} (Local{(s.IsHost ? " / Host" : "")})");
            for (var i = 0; i < s.ConnectedPeers.Length; i++) lines.Add($"• Peer {s.ConnectedPeers[i]} (Remote)");
            _peersLabel.Text = lines.Count > 0 ? string.Join("\n", lines) : "No peers connected.";
        }

        private void RefreshFeed()
        {
            var lines = new List<string>(_localEvents);
            var status = _coop?.GetStatus();
            if (!string.IsNullOrWhiteSpace(status?.LastActionSummary))
                lines.Add($"[SYNC] {status.LastActionSummary}");
            var chat = _coop?.ChatHistory;
            if (chat != null)
                for (var i = 0; i < chat.Count; i++)
                    lines.Add($"[{chat[i].Kind.ToUpperInvariant()} #{chat[i].SenderPeerId}] {chat[i].Text}");
            _feedLabel.Text = lines.Count > 0 ? string.Join("\n", lines) : "No events yet.";
        }
    }
}
