// Cooldown stepping, the five-minute memory tail and re-raise on a fresh sighting.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        private void AdvanceClean(ref PerpetratorState perp, bool alerted)
        {
            if (perp.SubStarDecayAt > 0f && _now >= perp.SubStarDecayAt)
            {
                perp.Heat = 0;
                perp.SubStarDecayAt = 0f;
            }
            if (perp.MemoryStars > 0 && _now >= perp.MemoryExpiry)
            {
                perp.MemoryStars = 0;
                perp.MemoryExpiry = 0f;
            }
            if (!alerted || perp.MemoryStars <= 0) return;

            int previousStars = perp.Stars;
            int raised = CooldownModel.MemoryRaiseStars(perp.MemoryStars);
            perp.MemoryStars = 0;
            perp.MemoryExpiry = 0f;
            perp.Stars = raised;
            perp.Heat = StarThresholds.ThresholdFor(raised, _tuning);
            EmitStarsChanged(perp.Key, raised, previousStars);
            EnterPursuit(ref perp);
        }

        private void AdvanceCooldown(ref PerpetratorState perp, bool alerted, in PoliceAwareness awareness, bool hasAwareness)
        {
            UpdateKnown(ref perp, in awareness, hasAwareness);
            if (alerted)
            {
                EnterPursuit(ref perp);
                return;
            }
            if (_now < perp.CooldownAt) return;
            StepCooldown(ref perp);
        }

        private void StepCooldown(ref PerpetratorState perp)
        {
            int leaving = perp.Stars;
            float step = CooldownModel.StepSeconds(leaving, _tuning);
            int next = leaving - 1;
            if (next <= 0)
            {
                ClearToMemory(ref perp, leaving, step);
                return;
            }

            perp.Stars = next;
            perp.Heat = StarThresholds.ThresholdFor(next, _tuning);
            perp.CooldownAt = _now + CooldownModel.StepSeconds(next, _tuning);
            EmitCooldownStep(perp.Key, next, leaving, step);
            EmitStarsChanged(perp.Key, next, leaving);
        }

        private void ClearToMemory(ref PerpetratorState perp, int leaving, float step)
        {
            int memory = perp.CooldownEntryStars > 0 ? perp.CooldownEntryStars : leaving;
            perp.Stars = 0;
            perp.Heat = 0;
            perp.Phase = WantedPhase.Clean;
            perp.ArrivalAt = 0f;
            perp.SearchUntil = 0f;
            perp.CooldownAt = 0f;
            perp.PackageStars = 0;
            perp.Cars = 0;
            perp.Officers = 0;
            perp.ArmedResponse = false;
            perp.MemoryStars = memory;
            perp.MemoryExpiry = _now + _tuning.MemorySeconds;
            perp.SubStarDecayAt = 0f;
            EmitCooldownStep(perp.Key, 0, leaving, step);
            EmitStarsChanged(perp.Key, 0, leaving);
            EmitCleared(perp.Key, leaving);
        }

        private void EnterCooldown(ref PerpetratorState perp)
        {
            perp.Phase = WantedPhase.Cooldown;
            perp.ArrivalAt = 0f;
            perp.SearchUntil = 0f;
            perp.CooldownEntryStars = perp.Stars;
            perp.CooldownAt = _now + CooldownModel.StepSeconds(perp.Stars, _tuning);
            perp.SubStarDecayAt = 0f;
        }
    }
}
