using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Text;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Observes the objects flowing between pipeline stages during ONE real execution.
    /// A pass-through recorder is inserted between the stages; stages are never re-run.
    /// </summary>
    public static class PipelineObserver
    {
        public const string RecorderTemplate =
            " | & { [System.Diagnostics.DebuggerHidden()] param() process { [PSDebugger.Worker.PipelineRecorder]::Record({0}, $_); $_ } }";

        public static string Instrument(string code)
        {
            PipelineRecorder.Reset();
            var ast = Parser.ParseInput(code ?? "", out _, out var errors);
            if (errors.Length > 0) throw new ParseException(errors);
            PipelineAst target = null;
            var statements = ast.EndBlock?.Statements;
            if (statements != null)
            {
                for (int i = statements.Count - 1; i >= 0 && target == null; i--)
                {
                    var st = statements[i];
                    if (st is PipelineAst p && p.PipelineElements.Count >= 1) target = p;
                    else if (st is AssignmentStatementAst a && a.Right is PipelineAst ap) target = ap;
                }
            }
            if (target == null) throw new InvalidOperationException("Keine Pipeline gefunden, die beobachtet werden kann.");

            var elements = target.PipelineElements;
            var stages = new List<string>();
            var sb = new StringBuilder();
            sb.Append(code.Substring(0, target.Extent.StartOffset));
            for (int i = 0; i < elements.Count; i++)
            {
                if (i > 0) sb.Append(" | ");
                sb.Append(elements[i].Extent.Text);
                sb.Append(RecorderTemplate.Replace("{0}", i.ToString(CultureInfo.InvariantCulture)));
                stages.Add(elements[i].Extent.Text);
            }
            sb.Append(code.Substring(target.Extent.EndOffset));
            PipelineRecorder.SetStages(stages);
            return sb.ToString();
        }

        public static Dictionary<string, object> Collect() => PipelineRecorder.Snapshot();
    }

    /// <summary>Called from the instrumented pipeline. Keeps counts and a small preview per stage.</summary>
    public static class PipelineRecorder
    {
        private const int PreviewLimit = 25;
        private static readonly object Lock = new object();
        private static List<string> _stages = new List<string>();
        private static Dictionary<int, StageData> _data = new Dictionary<int, StageData>();

        private sealed class StageData
        {
            public long Count;
            public readonly Dictionary<string, long> Types = new Dictionary<string, long>();
            public readonly List<object> Preview = new List<object>();
            public List<string> Columns;
        }

        public static void Reset()
        {
            lock (Lock) { _stages = new List<string>(); _data = new Dictionary<int, StageData>(); }
        }

        internal static void SetStages(List<string> stages)
        {
            lock (Lock) _stages = stages;
        }

        public static void Record(int stage, object item)
        {
            lock (Lock)
            {
                if (!_data.TryGetValue(stage, out var d)) _data[stage] = d = new StageData();
                d.Count++;
                string type = ValueInspector.TypeName(item);
                d.Types[type] = d.Types.TryGetValue(type, out var c) ? c + 1 : 1;
                if (d.Preview.Count < PreviewLimit)
                {
                    var pso = item == null ? null : PSObject.AsPSObject(item);
                    var row = new Dictionary<string, object>
                    {
                        { "type", type },
                        { "display", ValueInspector.Display(item) }
                    };
                    if (pso != null && !(pso.BaseObject is string) && !(pso.BaseObject is ValueType))
                    {
                        var props = new Dictionary<string, object>();
                        int n = 0;
                        // Prefer the default display properties (what Format-Table would show)
                        var names = DefaultDisplayProperties(pso);
                        foreach (var name in names)
                        {
                            if (n++ >= 8) break;
                            object v;
                            try { v = pso.Properties[name]?.Value; } catch { v = "<Fehler>"; }
                            props[name] = ValueInspector.Display(v);
                        }
                        row["properties"] = props;
                        if (d.Columns == null) d.Columns = names.Count > 8 ? names.GetRange(0, 8) : names;
                    }
                    d.Preview.Add(row);
                }
            }
        }

        private static List<string> DefaultDisplayProperties(PSObject pso)
        {
            var result = new List<string>();
            try
            {
                var ps = pso.Members["PSStandardMembers"]?.Value as PSMemberSet;
                var ddps = ps?.Members["DefaultDisplayPropertySet"]?.Value as PSPropertySet;
                if (ddps != null) result.AddRange(ddps.ReferencedPropertyNames);
            }
            catch { }
            if (result.Count == 0)
            {
                foreach (var p in pso.Properties)
                {
                    if (p.MemberType == PSMemberTypes.CodeProperty || p.MemberType == PSMemberTypes.ScriptProperty) { result.Add(p.Name); continue; }
                    result.Add(p.Name);
                    if (result.Count >= 12) break;
                }
            }
            // Service objects: show the properties a beginner expects
            return result;
        }

        internal static Dictionary<string, object> Snapshot()
        {
            lock (Lock)
            {
                var stages = new List<object>();
                for (int i = 0; i < _stages.Count; i++)
                {
                    _data.TryGetValue(i, out var d);
                    var types = new Dictionary<string, object>();
                    if (d != null) foreach (var kv in d.Types) types[kv.Key] = kv.Value;
                    stages.Add(new Dictionary<string, object>
                    {
                        { "index", i },
                        { "text", _stages[i] },
                        { "count", d?.Count ?? 0 },
                        { "types", types },
                        { "columns", d?.Columns ?? new List<string>() },
                        { "preview", d?.Preview ?? new List<object>() },
                        { "previewLimit", PreviewLimit }
                    });
                }
                return new Dictionary<string, object> { { "stages", stages } };
            }
        }
    }
}
