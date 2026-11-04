// One finding. `File` is "(corpus)" for corpus-level rules; `Id` is the line id or the cell name.
namespace NpcDialogue.Validator
{
    public sealed class Violation
    {
        public Violation(string rule, string severity, string id, string file, string detail)
        {
            Rule = rule;
            Severity = severity;
            Id = id ?? string.Empty;
            File = file ?? string.Empty;
            Detail = detail ?? string.Empty;
        }

        public string Rule { get; private set; }

        public string Severity { get; private set; }

        public string Id { get; private set; }

        public string File { get; private set; }

        public string Detail { get; private set; }

        public bool IsError
        {
            get { return Severity == Severities.Error; }
        }
    }
}
