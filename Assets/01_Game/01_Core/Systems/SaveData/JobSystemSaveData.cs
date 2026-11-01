using System;
using System.Collections.Generic;
using Zombera.Characters.Work;
using Zombera.Jobs;

namespace Zombera.Core
{
    [Serializable]
    public sealed class JobSystemSaveData
    {
        // 2 adds guardPosts/patrolRoutes/patrolCursors inside the board DTO. The save provider writes CurrentVersion;
        // Migrate upgrades an older copy in memory on load, and JobBoard.Restore also upgrades the board.
        public const int CurrentVersion = 2;

        public bool hasData;
        public bool manualPrioritiesEnabled = true;
        public List<WorkAssignmentProfile> memberProfiles = new();

        // 0/absent = legacy 1-9 rows plus memberProfiles; 1 = the board capture below.
        public int version;

        public JobBoardSaveData board;

        public void Migrate()
        {
            version = CurrentVersion;
            board?.EnsureCurrentVersion();
        }
    }
}
