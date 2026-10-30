using System;
using System.Collections.Generic;
using Zombera.Characters.Work;
using Zombera.Jobs;

namespace Zombera.Core
{
    [Serializable]
    public sealed class JobSystemSaveData
    {
        public bool hasData;
        public bool manualPrioritiesEnabled = true;
        public List<WorkAssignmentProfile> memberProfiles = new();

        // 0/absent = legacy 1-9 rows plus memberProfiles; 1 = the board capture below.
        public int version;

        public JobBoardSaveData board;
    }
}
