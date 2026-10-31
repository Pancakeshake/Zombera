// Runtime owner for NPC wallets, prices, trade sessions and the social/pickpocket/loot seams.
using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.Social;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Economy.Host
{
    /// <summary>
    ///     Installed once per play session by <see cref="EconomyServiceBootstrap" />. It waits for a world state
    ///     before building the item-value table, then owns the wallet ledger, the price model and the current
    ///     trade session. Nothing runs in MainMenu.
    /// </summary>
    public sealed partial class EconomyService : MonoBehaviour
    {
        /// <summary>UnitStatKey has no Charm entry yet; treat every unit as a novice haggler until it lands.</summary>
        public const int CharmFallbackLevel = 1;

        private static string _stashedRestore;
        private static Func<Unit, bool> _downedQuery;

        private NpcWalletLedger _ledger;
        private PriceModel _prices;
        private TradeTransaction _transactions;
        private Func<int> _daySource;
        private Func<Unit, IItemStore> _unitStoreResolver;
        private SocialCashService _cashService;
        private NpcDialogueService _dialogue;
        private NpcPickpocketLootSource _lootSource;
        private TradeSession _session;
        private bool _bootstrapped;
        private bool _bootstrapLogged;
        private bool _warnedNoCatalog;
        private bool _warnedNoStore;
        private int _currentDay = 1;
        private string _pendingRestore;

        public static EconomyService Instance { get; private set; }

        /// <summary>
        ///     Melee's living-downed query. Last registration wins; null clears. Never cleared by ResetSession.
        /// </summary>
        public static void RegisterDownedQuery(Func<Unit, bool> query)
        {
            if (_downedQuery != null && query != null && !Equals(_downedQuery, query))
                Debug.Log("[Economy] downed query replaced (last registration wins).");
            _downedQuery = query;
        }

        internal static bool IsDowned(Unit unit)
        {
            return unit != null && _downedQuery != null && _downedQuery(unit);
        }

        /// <summary>Called by the bootstrap after it destroyed leaked hosts, so a stale Instance cannot block install.</summary>
        public static void ClearInstanceOnInstall()
        {
            Instance = null;
        }

        public NpcWalletLedger Ledger => _ledger;
        public PriceModel Prices => _prices;
        public TradeTransaction Transactions => _transactions;
        public TradeSession CurrentSession => _session;
        public int CurrentDay => _currentDay;
        public TradeRefusal LastRefusal { get; private set; }

        public event Action<TradeSession> SessionOpened;
        public event Action<TradeSession> SessionClosed;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            _daySource = () => OutbreakGate.CurrentDay;
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnDestroy()
        {
            CloseSession();
            if (_dialogue != null) _dialogue.SetCashService(null);
            StealthActions.RegisterLootSource(null);
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!GameManager.HasInstance) return;

            var state = GameManager.Instance.CurrentState;
            if (state == GameState.MainMenu || state == GameState.Booting)
            {
                if (_bootstrapped) ResetSession();
                return;
            }

            if (state != GameState.LoadingWorld && state != GameState.Playing && state != GameState.Paused) return;

            if (!_bootstrapped) EnsureBootstrapped();
            if (state != GameState.Playing || !_bootstrapped) return;

            _currentDay = _daySource != null ? _daySource() : 1;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _ = scene;
            _ = mode;
            CloseSession();
        }

        /// <summary>Restore payload handed over before this host bootstraps; applied as soon as it does.</summary>
        public static void StashPendingRestore(string state)
        {
            if (Instance != null) Instance.RestoreState(state);
            else _stashedRestore = state;
        }

        /// <summary>Test hook only: production resolves through Inventory Storage's <c>UnitItemStores.TryGet</c>.</summary>
        public void SetUnitStoreResolver(Func<Unit, IItemStore> resolver)
        {
            _unitStoreResolver = resolver;
        }

        public bool TryResolveStore(Unit unit, out IItemStore store)
        {
            store = null;
            if (unit == null)
            {
                WarnNoStoreOnce();
                return false;
            }

            if (_unitStoreResolver != null)
            {
                store = _unitStoreResolver(unit);
            }
            else
            {
                Zombera.Inventory.Runtime.UnitItemStores.TryGet(unit, out store);
            }

            if (store != null) return true;
            WarnNoStoreOnce();
            return false;
        }

        /// <summary>
        ///     Existing identity schemes only: population person id first, then the unit's NpcTalkable key.
        ///     No key is invented for a unit with neither.
        /// </summary>
        internal bool TryResolveNpcKey(Unit target, out string npcKey)
        {
            npcKey = null;
            if (target == null) return false;

            var personId = PopulationPersonId.Of(target);
            if (personId >= 0)
            {
                npcKey = BuildPersonKey(personId);
                return true;
            }

            var talkable = target.GetComponent<NpcTalkable>();
            if (talkable != null && talkable.Key.IsValid)
            {
                npcKey = talkable.Key.Format();
                return true;
            }

            return false;
        }

        public TradeSession Open(Unit talker, string npcKey)
        {
            return Open(talker, npcKey, null);
        }

        public TradeSession Open(Unit talker, string npcKey, Unit counterparty)
        {
            LastRefusal = TradeRefusal.None;
            if (talker == null || !NpcKey.TryParse(npcKey, out _))
            {
                LastRefusal = TradeRefusal.NoNpc;
                return null;
            }

            if (!_bootstrapped) EnsureBootstrapped();
            if (!TryResolveStore(talker, out var playerStore))
            {
                LastRefusal = TradeRefusal.InvalidOffer;
                return null;
            }

            if (!TryEnsureWallet(npcKey, out var wallet))
            {
                LastRefusal = TradeRefusal.NoNpc;
                return null;
            }

            var collapse = CollapseAt(talker.transform.position);
            wallet.AdvanceDay(CurrentDay, collapse);
            var context = BuildTraderContext(wallet, collapse);
            var session = new TradeSession(
                this,
                TradeSessionMode.Trade,
                talker,
                wallet,
                context,
                BuildPlayerSkills(talker),
                collapse,
                CurrentDay,
                playerStore,
                counterparty);
            InstallSession(session);
            return session;
        }

        public bool OpenLoot(Unit looter, Unit target)
        {
            LastRefusal = TradeRefusal.None;
            if (looter == null || target == null || ReferenceEquals(looter, target))
            {
                LastRefusal = TradeRefusal.WrongMode;
                return false;
            }

            var dead = IsDead(target);
            if (!dead && !IsDowned(target))
            {
                LastRefusal = TradeRefusal.WrongMode;
                return false;
            }

            if (!_bootstrapped) EnsureBootstrapped();
            if (!TryResolveStore(looter, out var playerStore))
            {
                LastRefusal = TradeRefusal.InvalidOffer;
                return false;
            }

            var collapse = CollapseAt(target.transform.position);

            // A living downed unit with its own bag is looted from that bag; no wallet and no NPC key.
            if (!dead && UnitItemStores.TryGet(target, out var bag))
            {
                return OpenBagLoot(looter, target, bag, collapse, playerStore);
            }

            // No bag (or dead): the existing wallet route. A living downed unit still needs an existing key.
            if (!TryResolveNpcKey(target, out var npcKey))
            {
                LastRefusal = TradeRefusal.NoNpc;
                return false;
            }

            if (!TryEnsureWallet(npcKey, out var wallet))
            {
                LastRefusal = TradeRefusal.NoNpc;
                return false;
            }

            wallet.AdvanceDay(CurrentDay, collapse);
            var context = BuildTraderContext(wallet, collapse);
            var session = new TradeSession(
                this,
                TradeSessionMode.Loot,
                looter,
                wallet,
                context,
                BuildPlayerSkills(looter),
                collapse,
                CurrentDay,
                playerStore,
                target);
            session.AddAllNpcGoods();
            if (!session.HasNpcGoods)
            {
                LastRefusal = TradeRefusal.NoStock;
                return false;
            }

            InstallSession(session);
            return true;
        }

        private bool OpenBagLoot(Unit looter, Unit target, IItemStore bag, double collapse, IItemStore playerStore)
        {
            var session = new TradeSession(
                this,
                TradeSessionMode.Loot,
                looter,
                null,
                TraderContext.Civilian(collapse),
                BuildPlayerSkills(looter),
                collapse,
                CurrentDay,
                playerStore,
                target,
                bag);
            session.AddAllNpcGoods();
            if (!session.HasNpcGoods)
            {
                LastRefusal = TradeRefusal.NoStock;
                return false;
            }

            InstallSession(session);
            return true;
        }

        public int TakePocket(Unit thief, string npcKey, int thievingLevel, uint pocketSeed)
        {
            if (thief == null || !NpcKey.TryParse(npcKey, out _)) return 0;
            if (!_bootstrapped) EnsureBootstrapped();
            if (!TryResolveStore(thief, out var playerStore)) return 0;
            if (!TryEnsureWallet(npcKey, out var wallet)) return 0;

            var collapse = CollapseAt(thief.transform.position);
            wallet.AdvanceDay(CurrentDay, collapse);
            return PocketTake.TakePocket(wallet, playerStore, wallet.OwnerKey, thievingLevel, pocketSeed, Tuning);
        }

        public void CloseSession()
        {
            var closing = _session;
            if (closing == null) return;

            _session = null;
            closing.MarkClosed();
            SessionClosed?.Invoke(closing);
        }

        private void InstallSession(TradeSession session)
        {
            CloseSession();
            _session = session;
            SessionOpened?.Invoke(session);
        }

        private void EnsureBootstrapped()
        {
            if (_bootstrapped) return;

            _ledger = new NpcWalletLedger();
            _prices = new PriceModel(ValuesOrBuild(), Tuning);
            _transactions = new TradeTransaction(Tuning);
            _cashService = new SocialCashService(this);
            _lootSource = new NpcPickpocketLootSource(this);
            _currentDay = _daySource != null ? _daySource() : 1;
            _bootstrapped = true;

            _dialogue = NpcDialogueService.Instance;
            if (_dialogue == null) _dialogue = NpcDialogueService.EnsureInstalled();
            if (_dialogue != null) _dialogue.SetCashService(_cashService);
            StealthActions.RegisterLootSource(_lootSource);

            var restore = !string.IsNullOrEmpty(_pendingRestore) ? _pendingRestore : _stashedRestore;
            _pendingRestore = null;
            _stashedRestore = null;
            if (!string.IsNullOrEmpty(restore)) RestoreState(restore);

            LogBootstrapOnce();
        }

        private void ResetSession()
        {
            CloseSession();
            if (_dialogue != null) _dialogue.SetCashService(null);
            _dialogue = null;
            StealthActions.RegisterLootSource(null);
            _cashService = null;
            _lootSource = null;
            _profiles.Clear();
            _ledger = null;
            _prices = null;
            _transactions = null;
            _itemValues = null;
            _currentDay = 1;
            _bootstrapped = false;
            _bootstrapLogged = false;
            _warnedNoCatalog = false;
        }

        private void LogBootstrapOnce()
        {
            if (_bootstrapLogged) return;
            _bootstrapLogged = true;
            Debug.Log("[Economy] host bootstrapped: " + (_prices != null ? _prices.Values.Count : 0) +
                      " item values, day " + _currentDay + ".");
        }

        private void WarnNoStoreOnce()
        {
            if (_warnedNoStore) return;
            _warnedNoStore = true;
            Debug.LogWarning("[Economy] no Unit->IItemStore resolver installed; trade, cash and pocket calls refuse.");
        }

        private void WarnNoCatalogOnce()
        {
            if (_warnedNoCatalog) return;
            _warnedNoCatalog = true;
            Debug.LogWarning("[Economy] InventoryRuntime.Catalog is empty; only currency_cash is priced this session.");
        }

        private static string BuildPersonKey(int personId)
        {
            return "p:" + personId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
