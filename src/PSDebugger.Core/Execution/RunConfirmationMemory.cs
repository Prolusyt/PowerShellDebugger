namespace PSDebugger.Core.Execution;

/// <summary>
/// Remembers the answer of the run confirmation for one script, so it is asked only the first time.
/// It is asked again when the user holds Ctrl while starting, when a different mode is selected
/// (e.g. practice → real), or when the warning scanner finds a security warning that was not shown
/// when the user confirmed. Kept in memory only: after a restart of the program it asks once more.
/// </summary>
public sealed class RunConfirmationMemory<TChoice> where TChoice : class
{
    private TChoice? _choice;
    private string? _mode;
    private HashSet<string> _confirmedWarnings = new(StringComparer.Ordinal);

    public bool HasChoice => _choice != null;

    public void Remember(TChoice choice, string mode, IEnumerable<string> securityWarnings)
    {
        _choice = choice;
        _mode = mode;
        _confirmedWarnings = new HashSet<string>(securityWarnings, StringComparer.Ordinal);
    }

    /// <summary>The remembered answer, or null when the dialog has to be shown.</summary>
    public TChoice? Reuse(string mode, IEnumerable<string> securityWarnings, bool forceAsk)
    {
        if (forceAsk || _choice == null || _mode != mode) return null;
        return securityWarnings.All(_confirmedWarnings.Contains) ? _choice : null;
    }

    public void Forget() { _choice = null; _mode = null; _confirmedWarnings.Clear(); }
}
