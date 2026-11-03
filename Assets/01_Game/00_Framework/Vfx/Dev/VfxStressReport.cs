#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;

namespace Zombera.Vfx.Runtime.Dev
{
    [Serializable]
    public sealed class VfxStressCategoryReport
    {
        public string category;
        public int max;
        public int cap;
    }

    [Serializable]
    public sealed class VfxStressHandleReport
    {
        public int slot;
        public string[] sequence;
    }

    [Serializable]
    public sealed class VfxStressReport
    {
        public bool ok;
        public bool done;
        public int exceptions;
        public long controlMeanGc;
        public long controlMaxGc;
        public long stressMeanGc;
        public long stressMaxGc;
        public long callAllocBytes;
        public long tickAllocBytes;
        public int poolGrowths;
        public bool allocateInCalls;
        public int rejects;
        public int evictions;
        public int maxLights;
        public VfxStressCategoryReport[] categories;
        public VfxStressHandleReport[] handles;
        public string completedUtc;
    }
}
#endif
