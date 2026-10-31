// Lab orchestration: run every scenario at every level, tally invariants and apply --control swaps.
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private readonly bool _control;

        public LabRunner(bool control)
        {
            _control = control;
        }

        public LabData RunAll()
        {
            var data = new LabData { Control = _control };
            data.Scenarios.Add(HeadingSlopeScenario());
            data.Scenarios.Add(TreeGridScenario());
            data.Scenarios.Add(GroundPickScenario());
            foreach (var level in LabConfig.Levels)
            {
                data.Scenarios.Add(Gaits(level));
                data.Scenarios.Add(Stamina(level));
                data.Scenarios.Add(Slope(level));
                data.Scenarios.Add(River(level));
                data.Scenarios.Add(Crash(level));
                data.Scenarios.Add(Xp(level));
                data.Scenarios.Add(Aim(level));
                data.Scenarios.Add(Lance(level));
            }

            data.Scenarios.Add(LanceTunnelling(15));
            data.Scenarios.Add(LanceTunnelling(30));
            data.Scenarios.Add(LanceTunnelling(60));
            data.Scenarios.Add(LanceFriendly());
            data.Scenarios.Add(LanceRecouch());
            data.Scenarios.Add(LanceGallopRecouch());
            data.Scenarios.Add(Trample());
            data.Scenarios.Add(Strays());

            Tally(data);
            return data;
        }

        private static ScenarioResult New(string name, int level)
        {
            return new ScenarioResult { Name = name, Level = level };
        }

        private static void Add(ScenarioResult result, string name, bool passed, string detail)
        {
            result.Invariants.Add(new InvariantResult { Name = name, Passed = passed, Detail = detail });
        }

        private static void Tally(LabData data)
        {
            foreach (var scenario in data.Scenarios)
            {
                foreach (var invariant in scenario.Invariants)
                {
                    if (invariant.Passed)
                    {
                        data.Passed++;
                    }
                    else
                    {
                        data.Failed++;
                    }
                }
            }
        }

        /// <summary>Control mode reads the mounted speed as zero, breaking the gallop accuracy values.</summary>
        private float AccuracyRatio(float speed, float gallopTopSpeed)
        {
            return _control ? 0f : MountedAccuracy.SpeedRatio(speed, gallopTopSpeed);
        }

        /// <summary>Control mode ignores the charge speed, so canter and gallop deal identical damage.</summary>
        private float LanceDamage(
            float baseDamage,
            float speed,
            HorseTuning tuning,
            in RidingSkillEffects effects)
        {
            var effectiveSpeed = _control ? tuning.LanceReferenceSpeed : speed;
            return LanceModel.Damage(baseDamage, effectiveSpeed, tuning, 1f, in effects);
        }
    }
}
