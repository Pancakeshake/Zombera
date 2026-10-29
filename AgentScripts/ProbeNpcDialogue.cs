// Scope: bounded play-mode probe for NPC dialogue. Run with:
//   unity command run_script --file AgentScripts/ProbeNpcDialogue.cs --entry ProbeNpcDialogue.Run
// Writes artifacts/npc-dialogue/probe/probe-<utc>.json and .png, then removes the test NPC.
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Social;
using Zombera.Systems;

public static class ProbeNpcDialogue
{
    private const ulong FixedSeed = 0x5EED5EEDUL;

    public static string Run()
    {
        var service = NpcDialogueService.EnsureInstalled();
        if (service == null) return "probe: no world session (EnsureInstalled returned null)";

        service.ReseedForProbe(FixedSeed);
        var player = FindPlayerUnit();
        if (player == null) return "probe: no player Unit in the scene";

        var npcObject = SpawnNpc(player.transform.position + player.transform.forward * 3f);
        if (npcObject == null) return "probe: could not spawn a test NPC";

        var authored = ScriptableObject.CreateInstance<NpcAuthoredProfile>();
        var authoredProfile = SampleProfile();
        authored.PopulateFrom(authoredProfile);

        var talkable = npcObject.GetComponent<NpcTalkable>();
        if (talkable == null) talkable = npcObject.AddComponent<NpcTalkable>();
        talkable.Configure("a", authoredProfile.Key.Value, "survivor", authored);

        var opened = service.TryOpen(player, talkable);
        var json = BuildJson(service, talkable, opened);

        if (opened)
        {
            var conversation = service.Active;
            var followIndex = IndexOfOption(conversation, SocialOptionId.Follow);
            if (followIndex >= 0) conversation.Choose(followIndex);
            json = AppendResolution(json, service, conversation);
            service.Close();
        }

        WriteArtifacts(json);
        UnityEngine.Object.Destroy(npcObject);
        UnityEngine.Object.Destroy(authored);
        return json;
    }

    private static Unit FindPlayerUnit()
    {
        var units = UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
        for (var i = 0; i < units.Length; i++)
        {
            if (units[i] != null && units[i].Role == UnitRole.Player) return units[i];
        }

        return units.Length > 0 ? units[0] : null;
    }

    private static GameObject SpawnNpc(Vector3 position)
    {
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Survivor.prefab");
        if (prefab != null) return UnityEngine.Object.Instantiate(prefab, position, Quaternion.identity);

        var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        capsule.transform.position = position;
        capsule.AddComponent<Unit>().SetRole(UnitRole.Survivor);
        return capsule;
    }

    private static NpcProfile SampleProfile()
    {
        var profile = NpcProfileJson.Read(
            "{\"schemaVersion\":1,\"npcKey\":\"a:probe_marisol\",\"seedSource\":\"authored\",\"firstName\":\"Marisol\"," +
            "\"lastName\":\"Vance\",\"nickname\":\"Mari\",\"age\":34,\"sex\":\"female\",\"occupation\":\"paramedic\"," +
            "\"traits\":[\"calm\",\"loyal\",\"kind\"],\"likes\":[\"steady hands\"],\"dislikes\":[\"panic\"]," +
            "\"wealth\":38,\"cash\":85,\"baseStats\":{\"trust\":20,\"fear\":22,\"mood\":8,\"hunger\":30,\"attraction\":20}," +
            "\"romanceOpen\":true,\"faction\":\"survivors\",\"homePlace\":\"Rowan Row, Blackspring\"," +
            "\"voice\":{\"register\":\"plain\",\"verbosity\":\"normal\"}}");
        profile.EnsureCollections();
        return profile;
    }

    private static int IndexOfOption(NpcConversation conversation, SocialOptionId option)
    {
        for (var i = 0; i < conversation.OptionCount; i++)
        {
            if (conversation.OptionAt(i).Definition.Id == option) return i;
        }

        return -1;
    }

    private static string BuildJson(NpcDialogueService service, NpcTalkable talkable, bool opened)
    {
        var builder = new StringBuilder(1024);
        builder.Append("{\n  \"npcKey\": \"").Append(talkable.Key.Format()).Append("\",\n");
        builder.Append("  \"opened\": ").Append(opened ? "true" : "false").Append(",\n");
        builder.Append("  \"options\": [");

        var conversation = service.Active;
        if (conversation != null)
        {
            for (var i = 0; i < conversation.OptionCount; i++)
            {
                var view = conversation.OptionAt(i);
                if (i > 0) builder.Append(',');
                builder.Append("\n    { \"id\": \"").Append(SocialEnumText.Option(view.Definition.Id))
                    .Append("\", \"chance\": ").Append(view.Chance.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"locked\": ").Append(view.Lock != SocialLockReason.None ? "true" : "false")
                    .Append(", \"hidden\": ").Append(view.Lock == SocialLockReason.Hidden ? "true" : "false")
                    .Append(", \"reason\": \"").Append(SocialEnumText.LockReason(view.Lock)).Append("\" }");
            }
        }

        builder.Append("\n  ]");
        return builder.ToString();
    }

    private static string AppendResolution(string json, NpcDialogueService service, NpcConversation conversation)
    {
        var builder = new StringBuilder(json.Length + 512);
        builder.Append(json).Append(",\n  \"resolution\": { \"outcome\": \"")
            .Append(SocialEnumText.Outcome(conversation.LastOutcome))
            .Append("\", \"lineId\": \"").Append(conversation.LastLineId)
            .Append("\", \"line\": \"").Append(Escape(conversation.NpcLine))
            .Append("\", \"effect\": \"").Append(conversation.LastEffect)
            .Append("\", \"begAmount\": ").Append(conversation.LastBegAmount.ToString(CultureInfo.InvariantCulture))
            .Append(", \"trust\": ").Append(conversation.State.Trust.ToString(CultureInfo.InvariantCulture))
            .Append(", \"fear\": ").Append(conversation.State.Fear.ToString(CultureInfo.InvariantCulture))
            .Append(", \"mood\": ").Append(conversation.State.Mood.ToString(CultureInfo.InvariantCulture))
            .Append(", \"stage\": \"").Append(SocialEnumText.Stage(conversation.State.Stage))
            .Append("\", \"timesTalked\": ").Append(conversation.State.TimesTalked.ToString(CultureInfo.InvariantCulture))
            .Append(" }\n}");
        return builder.ToString();
    }

    private static void WriteArtifacts(string json)
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "npc-dialogue", "probe"));
        Directory.CreateDirectory(root);
        var stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        File.WriteAllText(Path.Combine(root, "probe-" + stamp + ".json"), json);
        ScreenCapture.CaptureScreenshot(Path.Combine(root, "probe-" + stamp + ".png"));
    }

    private static string Escape(string text)
    {
        return string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
