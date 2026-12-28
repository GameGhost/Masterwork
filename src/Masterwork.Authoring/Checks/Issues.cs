namespace Masterwork.Authoring.Checks;

/// <summary>The issues a check found so far, each once: a restext entry used from several places in one scope is reported once.</summary>
internal sealed class Issues
{
    private readonly HashSet<CheckIssue> _seen = [];

    public List<CheckIssue> All { get; } = [];

    public void Add(CheckIssue issue)
    {
        if (_seen.Add(issue))
        {
            All.Add(issue);
        }
    }
}
