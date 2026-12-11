using PSDebugger.Core.Metadata;

namespace PSDebugger.Core.Editing;

/// <summary>One parameter in the suggestion list; <see cref="Alias"/> is set for an alias entry (-s → -Recurse).</summary>
public sealed record ParameterSuggestion(ParameterMeta Parameter, bool Common, string? Alias, bool Rare);

/// <summary>
/// Which parameters of a command still make sense at this point: only parameters of that command, none that
/// is already used, none that cannot be combined with the ones already written (other parameter set, e.g.
/// -LiteralPath after -Path), and while typing none that only exist in another provider (-CodeSigningCert of
/// the certificate drive in Get-ChildItem) or that are hardly ever written by hand (-OutBuffer, -PipelineVariable …)
/// unless their name is being typed. Ctrl+Space (<c>automatic: false</c>) still shows those.
/// </summary>
public static class ParameterSuggestions
{
    /// <summary>Common parameters that beginners practically never type; shown once two letters of the name are typed.</summary>
    public static readonly HashSet<string> RareCommon = new(StringComparer.OrdinalIgnoreCase)
    {
        "Debug", "WarningAction", "InformationAction", "ProgressAction", "WarningVariable", "InformationVariable",
        "OutVariable", "OutBuffer", "PipelineVariable",
    };

    public static List<ParameterSuggestion> For(CommandMeta meta, IEnumerable<string> used, string typed, bool automatic)
    {
        var name = typed.TrimStart('-');
        var usedSet = new HashSet<string>(used.Select(u => u.TrimStart('-')), StringComparer.OrdinalIgnoreCase);
        var own = meta.Parameters ?? new List<ParameterMeta>();

        bool IsUsed(ParameterMeta p) => usedSet.Contains(p.Name) || p.Aliases.Any(usedSet.Contains)
                                        || usedSet.Any(u => u.Length > 0 && p.Name.StartsWith(u, StringComparison.OrdinalIgnoreCase) && Unique(own, u));

        // parameter sets of the parameters already written: what is left must fit into one of them
        HashSet<string>? allowedSets = null;
        foreach (var p in own.Where(IsUsed))
        {
            var sets = SpecificSets(p);
            if (sets.Count == 0) continue;
            if (allowedSets == null) allowedSets = new HashSet<string>(sets, StringComparer.OrdinalIgnoreCase);
            else
            {
                var both = allowedSets.Intersect(sets, StringComparer.OrdinalIgnoreCase).ToList();
                if (both.Count == 0) { allowedSets = null; break; }    // already an invalid combination: do not guess
                allowedSets = new HashSet<string>(both, StringComparer.OrdinalIgnoreCase);
            }
        }

        var result = new List<ParameterSuggestion>();
        foreach (var p in own)
        {
            if (IsUsed(p)) continue;
            if (allowedSets != null && SpecificSets(p) is { Count: > 0 } ps && !ps.Any(allowedSets.Contains)) continue;
            if (automatic && p.ProviderOnly != null && !p.ProviderOnly.Equals("FileSystem", StringComparison.OrdinalIgnoreCase)
                && !(name.Length >= 2 && p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new ParameterSuggestion(p, false, null, false));
            if (name.Length > 0)
                foreach (var a in p.Aliases.Where(a => !a.Equals(p.Name, StringComparison.OrdinalIgnoreCase) && a.StartsWith(name, StringComparison.OrdinalIgnoreCase)))
                    result.Add(new ParameterSuggestion(p, false, a, false));
        }

        if (meta.CmdletBinding)
        {
            var common = CommandDatabase.CommonParameters.AsEnumerable();
            if (meta.SupportsShouldProcess) common = common.Concat(CommandDatabase.ShouldProcessParameters);
            foreach (var p in common)
            {
                if (IsUsed(p) || own.Any(o => o.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) continue;
                bool rare = RareCommon.Contains(p.Name);
                if (rare && automatic && !(name.Length >= 2 && p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))) continue;
                result.Add(new ParameterSuggestion(p, true, null, rare));
                if (name.Length > 0)
                    foreach (var a in p.Aliases.Where(a => a.StartsWith(name, StringComparison.OrdinalIgnoreCase)))
                        result.Add(new ParameterSuggestion(p, true, a, rare));
            }
        }
        return result;
    }

    private static List<string> SpecificSets(ParameterMeta p) =>
        p.Sets.Count == 0 || p.Sets.Any(s => s.Equals("(All)", StringComparison.OrdinalIgnoreCase) || s.Equals("__AllParameterSets", StringComparison.OrdinalIgnoreCase))
            ? new List<string>() : p.Sets;

    private static bool Unique(List<ParameterMeta> own, string prefix) =>
        own.Count(p => p.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) == 1;
}
