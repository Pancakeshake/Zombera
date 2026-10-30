// Postable description of one job; the board owns its lifetime but never interprets handler-specific fields.
using System;

namespace Zombera.Jobs
{
    public struct JobSpec
    {
        public string TypeId;
        public string ColumnId;
        public JobVec2 Position;
        public JobVec2 RectSize;
        public float Radius;
        public float WorkAmount;
        public string SkillKey;
        public int MinLevel;
        public string[] RequiredItems;
        public string StationId;
        public byte OwnerKind;
        public long OwnerId;
        public int MaxWorkers;
        public NoiseClass Noise;
        public bool Outdoor;
        public bool Repeat;
        public bool HandlerAwardsXp;
        public int PriorityBias;

        public bool IsStanding => Repeat && WorkAmount <= 0f;
    }
}
