#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Zombera.Vfx.Runtime.Dev
{
    public sealed partial class VfxStressDriver
    {
        private void Finish()
        {
            try
            {
                VfxDirector.TryGetDiagnostics(out var diagnostics);
                _rejects = diagnostics.BudgetRejects;
                _evictions = diagnostics.BudgetEvictions;
                for (var i = 0; i < HandleCount; i++)
                {
                    if (_handles[i].IsValid) VfxService.Release(_handles[i], 0f);
                }

                WriteReport();
            }
            catch
            {
                _exceptions++;
            }
            finally
            {
                Destroy(gameObject);
            }
        }

        private void WriteReport()
        {
            var caps = VfxSettings.Load().BuildCaps();
            var report = new VfxStressReport
            {
                ok = true,
                done = true,
                exceptions = _exceptions,
                controlMeanGc = Mean(_controlAlloc),
                controlMaxGc = Max(_controlAlloc),
                stressMeanGc = Mean(_stressAlloc),
                stressMaxGc = Max(_stressAlloc),
                callAllocBytes = _callAlloc,
                tickAllocBytes = _tickAllocBytes,
                poolGrowths = _poolGrowths,
                allocateInCalls = false,
                rejects = _rejects,
                evictions = _evictions,
                maxLights = _maxLights,
                completedUtc = DateTime.UtcNow.ToString("o")
            };

            report.categories = new VfxStressCategoryReport[VfxCategoryCaps.CategoryCount];
            for (var i = 0; i < report.categories.Length; i++)
            {
                report.categories[i] = new VfxStressCategoryReport
                {
                    category = ((VfxCategory)i).ToString(),
                    max = _categoryMax[i],
                    cap = caps.MaxActive((VfxCategory)i)
                };
            }

            report.handles = new VfxStressHandleReport[HandleCount];
            for (var i = 0; i < HandleCount; i++)
            {
                report.handles[i] = new VfxStressHandleReport
                {
                    slot = _handles[i].Slot,
                    sequence = SequenceForSlot(_handles[i].Slot)
                };
            }

            var directory = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(ReportPath, JsonUtility.ToJson(report));
        }

        private string[] SequenceForSlot(int slot)
        {
            var grants = new List<string>();
            for (var i = 0; i < _grantCount; i++)
            {
                if (_grantLog[i].Slot == slot) grants.Add(_grantLog[i].Grant.ToString());
            }

            return grants.ToArray();
        }

        private static long Mean(long[] values)
        {
            if (values == null || values.Length == 0) return 0L;
            long total = 0;
            for (var i = 0; i < values.Length; i++) total += values[i];
            return total / values.Length;
        }

        private static long Max(long[] values)
        {
            if (values == null || values.Length == 0) return 0L;
            var max = values[0];
            for (var i = 1; i < values.Length; i++)
            {
                if (values[i] > max) max = values[i];
            }

            return max;
        }
    }
}
#endif
