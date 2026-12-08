using System.Text;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Core.Knowledge;

/// <summary>Plain-text rendering of reference entries (console, tooltips, export).</summary>
public static class ReferenceRenderer
{
    private static bool De => Loc.Language == AppLanguage.German;

    private static string ShortType(string t)
    {
        if (string.IsNullOrEmpty(t)) return "Object";
        int dot = t.LastIndexOf('.', t.EndsWith("]") ? t.Length - 3 : t.Length - 1);
        return dot >= 0 ? t[(dot + 1)..] : t;
    }

    public static string Topic(KbTopic t)
    {
        var lang = Loc.Language;
        var sb = new StringBuilder();
        sb.AppendLine(t.Title.Get(lang));
        if (t.Section != null) sb.AppendLine((De ? "Abschnitt " : "Section ") + t.Section.Id + ": " + t.Section.Title.Get(lang));
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(t.Definition.Get(lang))) sb.AppendLine(t.Definition.Get(lang)).AppendLine();
        if (!string.IsNullOrWhiteSpace(t.Syntax)) sb.AppendLine(De ? "Syntax:" : "Syntax:").AppendLine("    " + t.Syntax.Replace("\n", "\n    ")).AppendLine();
        if (t.Example != null) AppendExample(sb, De ? "Beispiel:" : "Example:", t.Example);
        foreach (var e in t.MoreExamples) AppendExample(sb, De ? "Weiteres Beispiel:" : "More:", e);
        if (t.Parameters.Count > 0)
        {
            sb.AppendLine(De ? "Wichtige Parameter:" : "Important parameters:");
            foreach (var p in t.Parameters) sb.AppendLine($"    {p.Name,-18} {p.Description.Get(lang)}");
            sb.AppendLine();
        }
        if (t.CommonMistakes.Count > 0)
        {
            sb.AppendLine(De ? "Häufige Fehler:" : "Common mistakes:");
            foreach (var m in t.CommonMistakes)
            {
                sb.AppendLine((De ? "    falsch:  " : "    wrong:   ") + m.Wrong);
                sb.AppendLine((De ? "    richtig: " : "    right:   ") + m.Right);
                sb.AppendLine("    " + m.Explanation.Get(lang));
            }
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(t.ExpectedBehavior.Get(lang))) sb.AppendLine((De ? "Erwartetes Verhalten: " : "Expected behaviour: ") + t.ExpectedBehavior.Get(lang)).AppendLine();
        if (t.SchoolNote != null && !string.IsNullOrWhiteSpace(t.SchoolNote.Get(lang))) sb.AppendLine((De ? "Schulhinweis: " : "School note: ") + t.SchoolNote.Get(lang)).AppendLine();
        for (int i = 0; i < t.Exercises.Count; i++)
        {
            sb.AppendLine((De ? "Übung " : "Exercise ") + (i + 1) + ": " + t.Exercises[i].Task.Get(lang));
        }
        if (t.Related.Count > 0) sb.AppendLine((De ? "Siehe auch: " : "See also: ") + string.Join(", ", t.Related));
        return sb.ToString().TrimEnd();
    }

    private static void AppendExample(StringBuilder sb, string label, KbExample e)
    {
        sb.AppendLine(label);
        foreach (var l in e.Code.Split('\n')) sb.AppendLine("    " + l.TrimEnd('\r'));
        var ex = e.Explanation.Get(Loc.Language);
        if (!string.IsNullOrWhiteSpace(ex)) sb.AppendLine("  → " + ex);
        sb.AppendLine();
    }

    /// <summary>Command help from the knowledge base plus syntax/parameters from the command metadata.</summary>
    public static string Command(string name)
    {
        var lang = Loc.Language;
        var kb = KnowledgeBase.Default.GetCommand(name);
        var meta = CommandDatabase.Default.Get(name) ?? CommandDatabase.Default.Get(name, CommandDatabase.V7);
        if (kb == null && meta == null) return "";
        var sb = new StringBuilder();
        var real = kb?.Name ?? meta!.Name;
        sb.AppendLine(real + (meta?.Module is { Length: > 0 } m ? $"  ({m})" : ""));
        if (!real.Equals(name, StringComparison.OrdinalIgnoreCase)) sb.AppendLine((De ? "„" + name + "“ ist ein Alias für " : "\"" + name + "\" is an alias of ") + real);
        if (kb != null && kb.Aliases.Count > 0) sb.AppendLine((De ? "Aliase: " : "Aliases: ") + string.Join(", ", kb.Aliases));
        sb.AppendLine();
        var summary = kb?.Summary.Get(lang);
        if (!string.IsNullOrWhiteSpace(summary)) sb.AppendLine(summary).AppendLine();
        else if (!string.IsNullOrWhiteSpace(meta?.Synopsis)) sb.AppendLine(meta!.Synopsis).AppendLine();
        if (kb != null && !string.IsNullOrWhiteSpace(kb.Output.Get(lang))) sb.AppendLine((De ? "Ausgabe: " : "Output: ") + kb.Output.Get(lang)).AppendLine();
        if (meta?.Syntax.Count > 0)
        {
            sb.AppendLine("Syntax:");
            foreach (var s in meta.Syntax.Take(4)) sb.AppendLine("    " + s);
            sb.AppendLine();
        }
        var pars = meta?.Parameters ?? new List<ParameterMeta>();
        if (pars.Count > 0 || kb?.Parameters.Count > 0)
        {
            sb.AppendLine(De ? "Parameter:" : "Parameters:");
            var names = pars.Select(p => p.Name).Concat(kb?.Parameters.Keys ?? Enumerable.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                var p = pars.FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
                string desc = kb != null && kb.Parameters.TryGetValue(n, out var d) ? d.Get(lang) : p?.Description ?? "";
                var flags = new List<string>();
                if (p != null)
                {
                    flags.Add(p.Switch || p.Type.EndsWith("SwitchParameter", StringComparison.Ordinal) ? "Switch" : ShortType(p.Type));
                    if (p.Mandatory) flags.Add(De ? "Pflicht" : "mandatory");
                    if (p.Positions.Count > 0 && p.Positions[0] >= 0) flags.Add((De ? "Position " : "position ") + p.Positions[0]);
                    if (p.Pipeline) flags.Add("Pipeline");
                    if (p.Values.Count > 0) flags.Add((De ? "Werte: " : "values: ") + string.Join("|", p.Values.Take(8)));
                }
                sb.AppendLine($"    -{n,-22} {(flags.Count > 0 ? "[" + string.Join(", ", flags) + "] " : "")}{desc}");
            }
            sb.AppendLine();
        }
        if (kb != null)
        {
            if (kb.SideEffects != "none") sb.AppendLine((De ? "Wirkung auf das System: " : "System effect: ") + kb.SideEffects);
            if (kb.RequiresAdmin != "no") sb.AppendLine((De ? "Administratorrechte: " : "Administrator rights: ") + kb.RequiresAdmin);
            if (kb.SupportsWhatIf) sb.AppendLine(De ? "Unterstützt -WhatIf (zeigt nur an, was passieren würde)." : "Supports -WhatIf (shows what would happen).");
            if (kb.Availability != "both") sb.AppendLine((De ? "Verfügbar in: " : "Available in: ") + kb.Availability);
            if (kb.KbTopic != null && KnowledgeBase.Default.GetTopic(kb.KbTopic) is { } t) sb.AppendLine((De ? "Thema im Nachschlagewerk: " : "Reference topic: ") + t.Title.Get(lang) + " (" + t.Id + ")");
        }
        if (meta == null) sb.AppendLine(De ? "(Keine Parameterdaten für diesen Befehl vorhanden.)" : "(No parameter data for this command.)");
        return sb.ToString().TrimEnd();
    }
}
