// HUD-facing view of one pending witness report (bell icon and countdown).
namespace Zombera.Wanted
{
    public struct ReportView
    {
        public long ObserverKey;
        public ReportPath Path;
        public float Remaining;
        public CrimeKind Crime;
    }
}
