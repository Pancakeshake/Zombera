// Scope: one open NPC conversation - option gating, the roll, the line, the effect and the auto-end rules.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Systems;

namespace Zombera.Social
{
    public struct NpcOptionView
    {
        public SocialOptionDefinition Definition;
        public int Chance;
        public SocialLockReason Lock;
        public bool Visible;
    }

    public sealed partial class NpcConversation
    {
        private const float TickIntervalSeconds = 0.2f;
        private const float EndDistanceMeters = 4f;
        private const float TalkerDriftMeters = 1.5f;
        private const float HostileRadiusMeters = 12f;
        private const int MaxOptions = 8;

        private readonly List<Unit> _hostileBuffer = new List<Unit>(16);
        private readonly NpcOptionView[] _options = new NpcOptionView[MaxOptions];
        private readonly TokenFormatter _formatter = new TokenFormatter(320);

        private float _tickTimer;
        private bool _talkerDamaged;
        private bool _npcDamaged;
        private Vector3 _talkerStart;

        public NpcConversation(NpcDialogueService service, Unit talker, NpcTalkable npc, NpcProfile profile, NpcSocialState state)
        {
            Service = service;
            Talker = talker;
            Npc = npc;
            Profile = profile;
            State = state;
            Key = npc != null ? npc.Key : NpcKey.Invalid;
            KeyText = Key.Format();
        }

        public NpcDialogueService Service { get; }
        public Unit Talker { get; }
        public NpcTalkable Npc { get; }
        public NpcProfile Profile { get; }
        public NpcSocialState State { get; }
        public NpcKey Key { get; }

        /// <summary>The wire key, built once: money-trade and the save entries key on this string.</summary>
        public string KeyText { get; }
        public bool IsOpen { get; private set; }
        public bool DirectMode { get; private set; }
        public int OptionCount { get; private set; }
        public string NpcLine { get; private set; } = string.Empty;
        public string LastLineId { get; private set; } = string.Empty;
        public string LastEffect { get; private set; } = string.Empty;
        public int LastBegAmount { get; private set; }

        public SocialOutcome LastOutcome { get; internal set; }
        public SocialOptionId LastOptionId { get; internal set; }
        public SocialCheckResult? LastCheck { get; internal set; }

        public NpcOptionView OptionAt(int index)
        {
            return index >= 0 && index < OptionCount ? _options[index] : default;
        }

        public void Open()
        {
            IsOpen = true;
            _talkerStart = Talker != null ? Talker.transform.position : Vector3.zero;
            DirectMode = DirectControlRegistry.IsDirectlyControlled(Talker);

            if (Talker != null)
            {
                Talker.Health.Damaged -= OnTalkerDamaged;
                Talker.Health.Damaged += OnTalkerDamaged;
            }

            var npcUnit = Npc != null ? Npc.Unit : null;
            if (npcUnit != null && npcUnit.Health != null) npcUnit.Health.Damaged += OnNpcDamaged;

            OpenCrowdBody();
            HoldNpc();
            if (DirectMode) DirectControlRegistry.Suspend(this, Npc != null ? Npc.transform.position : _talkerStart);

            RebuildOptions();
            Say(SocialOptionId.Greet, LineOutcome.Open, 0);
        }

        public void Tick(float deltaTime)
        {
            if (!IsOpen) return;

            _tickTimer += deltaTime;
            if (_tickTimer < TickIntervalSeconds) return;
            _tickTimer = 0f;

            if (ShouldEnd(out var reason))
            {
                if (reason != null) NpcLine = reason;
                Close();
                return;
            }

            HoldNpc();
            TickCrowdBody();
        }

        /// <summary>Resolves option <paramref name="index" />: roll -> consequence -> line -> effect.</summary>
        public bool Choose(int index)
        {
            if (!IsOpen || index < 0 || index >= OptionCount) return false;

            var view = _options[index];
            if (view.Lock != SocialLockReason.None) return false;

            var context = BuildOptionContext(view.Definition);
            var result = SocialCheckModel.Resolve(context, view.Definition, Service.Random);
            var consequence = SocialConsequenceApplier.Apply(view.Definition, result, Profile, State, context, NpcCash());

            LastCheck = result;
            LastOptionId = view.Definition.Id;
            LastOutcome = result.Outcome;
            LastBegAmount = consequence.BegAmount;

            var flavour = SocialContextBuilder.ResolveFlavour(Profile, State, context);
            Say(view.Definition.Id, SocialEnumText.ForResult(result.Outcome, flavour), consequence.BegAmount);
            LastEffect = SocialEffectExecutor.Execute(consequence.Effect, this, consequence);

            if (IsOpen) RebuildOptions();
            return true;
        }

        public void Leave()
        {
            if (!IsOpen) return;

            Say(SocialOptionId.Bye, LineOutcome.Bye, 0);
            Close();
        }

        /// <summary>Idempotent: resumes direct control and releases both damage subscriptions.</summary>
        public void Close()
        {
            if (!IsOpen) return;

            IsOpen = false;
            if (Talker != null) Talker.Health.Damaged -= OnTalkerDamaged;
            if (Npc != null && Npc.Unit != null && Npc.Unit.Health != null) Npc.Unit.Health.Damaged -= OnNpcDamaged;
            ReleaseCrowdHold(CrowdTalkReleaseMode.Resume);
            if (DirectMode) DirectControlRegistry.Resume(this);
            DirectMode = false;
        }

        /// <summary>money-trade's wallet when it knows the NPC, else -1 so the profile's generated cash is used.</summary>
        private int NpcCash()
        {
            var service = NpcDialogueService.Instance;
            if (service == null) return -1;

            return service.CashService.NpcCashOf(KeyText);
        }

        public void RequestClose()
        {
            Close();
        }

        /// <summary>
        ///     P5a: the line money-trade shows - a brief open line on a successful open, or the refusal cell the
        ///     click mapped to. The conversation stays open on a refusal, so the panel refreshes with this line.
        /// </summary>
        public void SayTradeLine(LineOutcome outcome)
        {
            Say(SocialOptionId.Trade, outcome, 0);
        }

        private void OnTalkerDamaged(float amount)
        {
            _talkerDamaged = true;
        }

        private void OnNpcDamaged(float amount)
        {
            _npcDamaged = true;
        }

        private bool ShouldEnd(out string reason)
        {
            reason = null;
            var npcUnit = Npc != null ? Npc.Unit : null;
            // A crowd body has no Unit: its presence and hold rules live in NpcConversation.CrowdBody.cs.
            // Every unit-bodied talk keeps the exact rules below.
            if (npcUnit == null && IsCrowdBodied) return ShouldEndCrowdBody(out reason);

            if (Talker == null || Npc == null || npcUnit == null || !npcUnit.IsAlive || !npcUnit.gameObject.activeInHierarchy)
            {
                reason = "They are gone.";
                return true;
            }

            if (_talkerDamaged || _npcDamaged)
            {
                reason = "That is enough.";
                return true;
            }

            var offset = Talker.transform.position - Npc.transform.position;
            offset.y = 0f;
            if (offset.sqrMagnitude > EndDistanceMeters * EndDistanceMeters)
            {
                reason = "You walk away.";
                return true;
            }

            var drift = Talker.transform.position - _talkerStart;
            drift.y = 0f;
            if (drift.sqrMagnitude > TalkerDriftMeters * TalkerDriftMeters)
            {
                reason = "You step away.";
                return true;
            }

            if (HasHostileNearby(npcUnit))
            {
                reason = "Something is coming.";
                return true;
            }

            return false;
        }

        private bool HasHostileNearby(Unit npcUnit)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return false;

            _hostileBuffer.Clear();
            manager.FindNearbyEnemies(npcUnit, HostileRadiusMeters, _hostileBuffer);
            return _hostileBuffer.Count > 0;
        }

        private void HoldNpc()
        {
            var npcUnit = Npc != null ? Npc.Unit : null;
            if (npcUnit == null || npcUnit.Controller == null || Talker == null) return;

            npcUnit.Controller.Stop();
            npcUnit.Controller.FacePositionInstant(Talker.transform.position);
        }

        private void RebuildOptions()
        {
            OptionCount = 0;
            var catalog = Service != null ? Service.Catalog : null;
            if (catalog == null) return;

            var baseContext = SocialContextBuilder.Build(Talker, Profile, State);
            var definitions = catalog.Options;
            for (var i = 0; i < definitions.Length && OptionCount < MaxOptions; i++)
            {
                var definition = definitions[i];
                if (!OfferedHere(definition)) continue;

                var context = SocialContextBuilder.ForOption(baseContext, State, definition, Npc);
                var lockReason = SocialOptionAvailability.Check(context, Profile, State, definition);
                if (lockReason == SocialLockReason.Hidden) continue;

                _options[OptionCount++] = new NpcOptionView
                {
                    Definition = definition,
                    Chance = SocialCheckModel.ComputeChance(context, definition),
                    Lock = lockReason,
                    Visible = true
                };
            }
        }

        private bool OfferedHere(SocialOptionDefinition definition)
        {
            return SocialOptionOffering.IsOffered(definition, Npc != null && Npc.Unit != null);
        }

        private SocialCheckContext BuildOptionContext(SocialOptionDefinition definition)
        {
            var baseContext = SocialContextBuilder.Build(Talker, Profile, State);
            return SocialContextBuilder.ForOption(baseContext, State, definition, Npc);
        }

        private void Say(SocialOptionId option, LineOutcome outcome, int amount)
        {
            NpcLine = string.Empty;
            LastLineId = string.Empty;

            var selector = Service != null ? Service.Selector : null;
            if (selector == null) return;

            var tokens = new DialogueTokenValues
            {
                Npc = Profile != null ? Profile.FirstName : null,
                Place = Profile != null && !string.IsNullOrEmpty(Profile.HomePlace) ? Profile.HomePlace : null,
                HasAmount = amount > 0,
                Amount = amount
            };

            var line = selector.Pick(Key, option, outcome, State, Profile, tokens);
            if (line == null)
            {
                NpcLine = Fallback(option, outcome);
                return;
            }

            LastLineId = line.Id;
            NpcLine = _formatter.TryFormat(line.Text, tokens) ? _formatter.ToFormattedText() : Fallback(option, outcome);
        }

        private static string Fallback(SocialOptionId option, LineOutcome outcome)
        {
            if (option == SocialOptionId.Greet) return "...";
            if (option == SocialOptionId.Bye) return "Take care of yourself.";
            if (outcome == LineOutcome.Accept || outcome == LineOutcome.CritSuccess) return "All right.";
            if (outcome == LineOutcome.Angry || outcome == LineOutcome.CritFail) return "No. Get away from me.";
            if (outcome == LineOutcome.Scared) return "Please, just go.";
            return "Not now.";
        }

        /// <summary>Chance chip (PLAN 4): a raw "~62%" once Negotiation is 20+, else a bucket word.</summary>
        public static string DescribeChance(int chance, int negotiation)
        {
            if (negotiation >= 20) return "~" + chance + "%";
            if (chance < 15) return "Unlikely";
            if (chance < 35) return "Risky";
            if (chance < 55) return "Even";
            if (chance < 75) return "Good";
            return "Likely";
        }
    }
}
