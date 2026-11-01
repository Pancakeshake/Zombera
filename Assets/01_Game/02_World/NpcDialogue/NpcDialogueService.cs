// Scope: the scene-visible owner of NPC dialogue - data load, profile registry, RNG, the one open conversation.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interaction;
using Zombera.UI.Menus.CharacterCreation;
using Zombera.World;

namespace Zombera.Social
{
    /// <summary>
    ///     One instance per world session. Installed only while the game state allows world work
    ///     (LoadingWorld / Playing / Paused), never in the main menu.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NpcDialogueService : MonoBehaviour
    {
        public const string OptionsResourcePath = "Zombera/Dialogue/options";
        public const string PoliceOptionsResourcePath = "Zombera/Dialogue/options.police";
        public const string LinesResourcePath = "Zombera/Dialogue/lines";

        private const string RootName = "[NpcDialogueService]";
        private static NpcDialogueService _instance;
        private static bool _loggedInstall;
        private static int _sessionCounter;

        private readonly List<INpcProfileSource> _sources = new List<INpcProfileSource>(4);
        private readonly NpcInteractionProvider _interaction = new NpcInteractionProvider();
        private SocialOptionCatalog _catalog;
        private DialogueLineSelector _selector;
        private NpcProfileRegistry _profiles;
        private NpcSocialStateStore _states;
        private NpcConversation _conversation;
        private NamePoolSet _namePools;
        private ISocialCashService _cashService = new NullSocialCashService();

        public static NpcDialogueService Instance => _instance;
        public static bool HasInstance => _instance != null;

        public NpcProfileRegistry Profiles => _profiles;
        public NpcSocialStateStore States => _states;
        public DialogueLineSelector Selector => _selector;
        public SocialOptionCatalog Catalog => _catalog;
        public ISocialRandom Random { get; private set; }

        /// <summary>Probe/test seam: replaces the session RNG with a fixed-seed one for a reproducible roll.</summary>
        public void ReseedForProbe(ulong seed)
        {
            Random = new XorShiftSocialRandom(seed);
        }

        public ISocialCashService CashService => _cashService;
        public NpcConversation Active => _conversation;
        public bool IsOpen => _conversation != null && _conversation.IsOpen;

        /// <summary>money-trade (or a test) installs the real cash implementation through here.</summary>
        public void SetCashService(ISocialCashService service)
        {
            _cashService = service != null ? service : new NullSocialCashService();
            if (_profiles != null) _profiles.CashService = _cashService;
        }

        /// <summary>Idempotent. Returns null in the main menu (world systems must not start there).</summary>
        public static NpcDialogueService EnsureInstalled()
        {
            if (_instance != null) return _instance;

            if (!IsWorldStateAllowed()) return null;

            var existing = FindFirstObjectByType<NpcDialogueService>(FindObjectsInactive.Include);
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var root = new GameObject(RootName);
            Object.DontDestroyOnLoad(root);
            _instance = root.AddComponent<NpcDialogueService>();
            return _instance;
        }

        private static bool IsWorldStateAllowed()
        {
            var manager = GameManager.Instance;
            if (manager == null) return false;

            return manager.CurrentState is GameState.LoadingWorld or GameState.Playing or GameState.Paused;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            gameObject.name = RootName;
            _sessionCounter++;
            BuildRng();
            LoadData();
            BuildRegistry();
            gameObject.AddComponent<NpcDialogueInputGuard>();

            if (_loggedInstall) return;
            _loggedInstall = true;
            Debug.Log("[NpcDialogue] Service installed (options=" + (_catalog?.Count ?? 0) + ", lines=" +
                      (_selector?.Library?.Count ?? 0) + "). Logged once per session.", this);
        }

        private void OnEnable()
        {
            if (_instance != this) return;
            InteractionTargetRegistry.Register(_interaction);
        }

        private void OnDisable()
        {
            InteractionTargetRegistry.Unregister(_interaction);
            InteractionResolver.CancelPending();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            _conversation = null;
        }

        private void Update()
        {
            if (!IsWorldStateAllowed())
            {
                if (IsOpen) Close();
                return;
            }

            NpcInteractionProvider.TickHoverCursor();
            _conversation?.Tick(Time.deltaTime);
        }

        private void BuildRng()
        {
            var worldSeed = ProceduralWorldSession.IsActive ? ProceduralWorldSession.WorldSeed : 0;
            var seed = SocialHash.SplitMix64(unchecked((ulong)worldSeed * 0x9E3779B97F4A7C15UL + (ulong)_sessionCounter));
            Random = new XorShiftSocialRandom(seed);
        }

        private void LoadData()
        {
            var options = Resources.Load<TextAsset>(OptionsResourcePath);
            if (options == null)
            {
                Debug.LogWarning("[NpcDialogue] Missing Resources/" + OptionsResourcePath + ".json; dialogue disabled.");
                _catalog = null;
                return;
            }

            var police = Resources.Load<TextAsset>(PoliceOptionsResourcePath);
            try
            {
                _catalog = police != null
                    ? SocialOptionCatalog.Merge(options.text, police.text)
                    : SocialOptionCatalog.Parse(options.text);
            }
            catch (System.Exception exception)
            {
                Debug.LogError("[NpcDialogue] options.json is invalid: " + exception.Message, this);
                _catalog = null;
                return;
            }

            var lines = Resources.Load<TextAsset>(LinesResourcePath);
            if (lines == null)
            {
                Debug.LogWarning("[NpcDialogue] Missing Resources/" + LinesResourcePath + ".json; lines will be blank.");
                return;
            }

            try
            {
                _selector = new DialogueLineSelector(DialogueLineLibrary.Parse(lines.text));
            }
            catch (System.Exception exception)
            {
                Debug.LogError("[NpcDialogue] lines.json is invalid: " + exception.Message, this);
            }
        }

        private void BuildRegistry()
        {
            _namePools = new NamePoolSet(
                CharacterCreatorRandomNamePools.Male,
                CharacterCreatorRandomNamePools.Female,
                SurnamePool.All,
                NicknamePool.All);

            // The crowd/population adapter is installed with the service and consulted only when a new key is
            // opened (the registry caches); it must survive a PopulationService that is absent or slow to boot.
            RegisterSource(new CrowdNpcProfileSource(
                _namePools,
                () => ProceduralWorldSession.IsActive ? ProceduralWorldSession.WorldSeed : 0,
                new PopulationCrowdPersonLookup()));

            // Read live on every generation: the service outlives scenes, so the seed must not be captured at Awake.
            _profiles = new NpcProfileRegistry(
                _namePools,
                () => ProceduralWorldSession.IsActive ? ProceduralWorldSession.WorldSeed : 0,
                _sources);
            _profiles.CashService = _cashService;
            _states = new NpcSocialStateStore();
        }

        /// <summary>P3 population/crowd adapters plug in here; P2 ships survivor + authored only.</summary>
        public void RegisterSource(INpcProfileSource source)
        {
            if (source == null || _sources.Contains(source)) return;
            _sources.Add(source);
        }

        public bool OpenFromNpc(NpcTalkable npc, Unit talker)
        {
            return TryOpen(talker, npc);
        }

        public bool TryOpen(Unit talker, NpcTalkable npc)
        {
            if (npc == null || talker == null) return false;
            if (IsOpen) Close();
            if (_catalog == null)
            {
                Debug.LogWarning("[NpcDialogue] Cannot open a conversation: options data never loaded.", this);
                return false;
            }

            var key = npc.Key;
            if (!key.IsValid) return false;

            var profile = _profiles.Get(key, npc.AuthoredProfile);
            if (profile == null) return false;

            var state = _states.GetOrCreate(key, profile);
            _conversation = new NpcConversation(this, talker, npc, profile, state);
            _conversation.Open();
            return true;
        }

        public void Close()
        {
            _conversation?.Close();
            _conversation = null;
        }

        /// <summary>
        ///     Drops the last session's NPCs when a new game starts. The service is DontDestroyOnLoad and outlives
        ///     the scenes that host it, so without this a new game inherits every NPC's trust, fear, mood,
        ///     cooldowns and saved recruit identity. <see cref="NpcProfileRegistry.Clear" /> also forgets which
        ///     wallets were seeded, so the new game's NPCs get fresh wallets.
        /// </summary>
        public static void ResetForNewGame()
        {
            var installed = _instance != null;
            var states = installed && _instance._states != null ? _instance._states.Count : 0;
            var profiles = installed && _instance._profiles != null ? _instance._profiles.Count : 0;
            Debug.Log("[NpcDialogue] New game reset (service=" + (installed ? "true" : "false") + ", states=" + states +
                      ", profiles=" + profiles + ")");

            if (!installed) return;

            _instance.Close();
            if (_instance._states != null) _instance._states.Clear();
            if (_instance._profiles != null) _instance._profiles.Clear();
        }
    }
}
