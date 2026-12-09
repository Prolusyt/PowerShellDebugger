using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management.Automation;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Receives the objects of the shadowed Out-GridView and sends them to the program as a table
    /// ("grid" event). Only property values are read (as text); nothing else is done with them.
    /// </summary>
    public sealed class GridSink
    {
        public const int MaxRows = 10000;
        public const int MaxColumns = 30;
        public const int MaxCellLength = 500;

        private readonly PipeChannel _channel;

        internal GridSink(PipeChannel channel) { _channel = channel; }

        /// <summary>The function that replaces Out-GridView in every runspace of the worker.</summary>
        public const string ShadowFunction = @"
function Out-GridView {
    [CmdletBinding()]
    param(
        [Parameter(ValueFromPipeline = $true)] $InputObject,
        [string] $Title,
        [switch] $PassThru,
        [switch] $Wait,
        [ValidateSet('None', 'Single', 'Multiple')] [string] $OutputMode = 'None'
    )
    begin { $__items = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $__items.Add($InputObject) } }
    end {
        $__psdbgGrid.Show($Title, $__items.ToArray())
        # PassThru / OutputMode: the table in the program cannot hand a selection back, so all objects are passed on
        if ($PassThru -or $OutputMode -ne 'None') { $__items }
    }
}
";

        public void Show(string title, object[] items)
        {
            items = items ?? new object[0];
            var objects = items.Take(MaxRows).Select(i => i as PSObject ?? PSObject.AsPSObject(i)).ToList();
            var columns = Columns(objects);
            var rows = new List<object>();
            foreach (var o in objects)
            {
                var row = new List<object>();
                if (columns.Count == 1 && columns[0] == "Value" && IsScalar(o)) row.Add(Text(o.BaseObject));
                else foreach (var c in columns) row.Add(Text(Read(o, c)));
                rows.Add(row);
            }
            _channel.SendEvent("grid", new Dictionary<string, object>
            {
                { "title", string.IsNullOrWhiteSpace(title) ? "Out-GridView" : title },
                { "columns", columns.Cast<object>().ToList() },
                { "rows", rows },
                { "total", items.Length },
            });
        }

        private static bool IsScalar(PSObject o)
        {
            var b = o.BaseObject;
            return b is string || b is ValueType || b is DateTime;
        }

        private static List<string> Columns(List<PSObject> objects)
        {
            if (objects.Count == 0 || objects.All(IsScalar)) return new List<string> { "Value" };
            var names = new List<string>();
            foreach (var o in objects.Take(50))
            {
                IEnumerable<string> props;
                var display = DefaultDisplay(o);
                if (display != null) props = display;
                else props = o.Properties.Where(p => p.IsGettable).Select(p => p.Name);
                foreach (var n in props)
                    if (!names.Contains(n, StringComparer.OrdinalIgnoreCase) && names.Count < MaxColumns) names.Add(n);
            }
            return names.Count == 0 ? new List<string> { "Value" } : names;
        }

        private static IEnumerable<string> DefaultDisplay(PSObject o)
        {
            try
            {
                var std = o.Members["PSStandardMembers"]?.Value as PSMemberSet;
                var set = std?.Members["DefaultDisplayPropertySet"] as PSPropertySet;
                return set?.ReferencedPropertyNames?.ToList();
            }
            catch { return null; }
        }

        private static object Read(PSObject o, string name)
        {
            try { return o.Properties[name]?.Value; }
            catch (Exception ex) { return "(" + ex.GetType().Name + ")"; }
        }

        private static string Text(object v)
        {
            if (v == null) return "";
            if (v is PSObject p) v = p.BaseObject;
            string s;
            try
            {
                if (v is IFormattable f && !(v is string)) s = f.ToString(null, CultureInfo.CurrentCulture);
                else if (v is System.Collections.IEnumerable e && !(v is string))
                    s = "{" + string.Join(", ", e.Cast<object>().Take(20).Select(x => x?.ToString() ?? "")) + "}";
                else s = v.ToString();
            }
            catch (Exception ex) { s = "(" + ex.GetType().Name + ")"; }
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ");
            return s.Length > MaxCellLength ? s.Substring(0, MaxCellLength - 1) + "…" : s;
        }
    }
}
