// World-side witness source over Stealth's live WitnessLedger.
//
// The ledger stores unit keys as instance ids. This adapter rewrites them to WantedKeys' save-stable unit
// keys, copies VictimKey, derives a per-act id, and derives the police variants from the victim's role. Each
// record's TimeSeconds is already GAME seconds (PerceptionService.GameTime), so it is mapped through the
// clock's offset rather than aged by wall time — a pause cannot age a pending report. The mapping loops are
// allocation-free: one preallocated record scratch and no dictionary in the hot path.
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Perception;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    public sealed class StealthWitnessSource : IWitnessSource
    {
        private const int ScratchCapacity = 64;

        private readonly UnityWantedWorld _world;
        private readonly WantedClock _clock;
        private readonly WitnessRecord[] _scratch = new WitnessRecord[ScratchCapacity];
        private WitnessLedger _ledger;
        private int _hostInstanceId;

        public StealthWitnessSource(UnityWantedWorld world, WantedClock clock)
        {
            _world = world;
            _clock = clock;
        }

        /// <summary>Id of the Stealth host that owns the ledger right now; 0 when Perception is absent.</summary>
        public int PerceptionHostInstanceId
        {
            get
            {
                PerceptionService perception = PerceptionService.Instance;
                return perception != null ? perception.gameObject.GetInstanceID() : 0;
            }
        }

        /// <summary>Cursor to use after a restarting ledger: oldest still held minus one, 0 when empty.</summary>
        public uint CursorFloor()
        {
            if (!EnsureLedger()) return 0u;
            uint oldest = _ledger.OldestSequence;
            return oldest == 0u ? 0u : oldest - 1u;
        }

        public int CopySince(uint afterSequence, WitnessView[] dest)
        {
            if (dest == null || dest.Length == 0) return 0;
            if (!EnsureLedger()) return 0;

            int copied = _ledger.CopySince(afterSequence, _scratch);
            int written = copied < dest.Length ? copied : dest.Length;
            for (int i = 0; i < written; i++)
            {
                dest[i] = Map(_scratch[i]);
            }
            return written;
        }

        private WitnessView Map(in WitnessRecord record)
        {
            int kind = (int)record.Kind;
            long targetKey = StableKey(record.TargetKey);
            long victimKey = StableKey(record.VictimKey);
            long observerKey = StableKey(record.ObserverKey);
            CrimeKind crime = WitnessMapping.Map(kind);
            crime = WitnessMapping.WithPoliceVictim(crime, IsPolice(record.VictimKey));
            crime = WitnessMapping.ForObserver(crime, IsZombieObserver(record.ObserverKey));
            float time = _clock.MapGameStamp(record.TimeSeconds);

            var view = new WitnessView
            {
                Sequence = record.Sequence,
                ObserverKey = observerKey,
                TargetKey = targetKey,
                VictimKey = victimKey,
                ActId = WitnessMapping.DeriveActId(targetKey, victimKey, kind, time),
                Crime = crime,
                TimeSeconds = time,
                X = record.X,
                Z = record.Z,
                ObserverIsPolice = IsPolice(record.ObserverKey),
                ObserverSeed = WantedKeys.IsPersonKey(observerKey)
                    ? WantedKeys.PersonIdOf(observerKey)
                    : WitnessMapping.SeedFromKey(observerKey)
            };
            return view;
        }

        /// <summary>Person, house and vehicle keys are already stable; a unit key becomes a UnitId-derived key.</summary>
        private long StableKey(long ledgerKey)
        {
            if (ledgerKey == 0L) return 0L;
            if (IsDataKey(ledgerKey)) return ledgerKey;

            int instanceId = unchecked((int)(ledgerKey & 0xFFFFFFFFL));
            return _world.TryGetUnitByInstanceId(instanceId, out Unit unit)
                ? WantedUnitRegistry.KeyOf(unit)
                : WantedKeys.UnitKeyFromInstance(instanceId);
        }

        private bool IsPolice(long ledgerKey)
        {
            if (WantedKeys.IsPersonKey(ledgerKey)) return _world.IsPolicePerson(WantedKeys.PersonIdOf(ledgerKey));
            // A police car is reported as its own witness kind (PoliceVehicleTheft), never through the victim.
            if (IsDataKey(ledgerKey) || ledgerKey == 0L) return false;

            int instanceId = unchecked((int)(ledgerKey & 0xFFFFFFFFL));
            return _world.TryGetUnitByInstanceId(instanceId, out Unit unit) && _world.IsPoliceUnit(unit);
        }

        /// <summary>True only for a live zombie unit; a data key or an unknown key is never a zombie.</summary>
        private bool IsZombieObserver(long ledgerKey)
        {
            if (ledgerKey == 0L || IsDataKey(ledgerKey)) return false;

            int instanceId = unchecked((int)(ledgerKey & 0xFFFFFFFFL));
            return _world.IsZombieInstance(instanceId);
        }

        /// <summary>Keys that name data, not a live Unit — their low 32 bits are never an instance id.</summary>
        private static bool IsDataKey(long ledgerKey)
        {
            return WantedKeys.IsPersonKey(ledgerKey) || WantedKeys.IsHouseKey(ledgerKey) || WantedKeys.IsVehicleKey(ledgerKey);
        }

        /// <summary>
        ///     Binds to the live PerceptionService's ledger, and rebinds if the service (and therefore its ring)
        ///     was replaced. Direct typed access: the host lives in Zombera.World, which references Zombera.AI.
        /// </summary>
        private bool EnsureLedger()
        {
            PerceptionService perception = PerceptionService.Instance;
            if (perception == null)
            {
                _ledger = null;
                _hostInstanceId = 0;
                return false;
            }

            int host = perception.gameObject.GetInstanceID();
            if (_ledger != null && host == _hostInstanceId) return true;

            _ledger = perception.Witnesses;
            _hostInstanceId = host;
            return _ledger != null;
        }
    }
}
