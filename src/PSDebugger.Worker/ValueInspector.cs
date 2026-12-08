using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Management.Automation;
using System.Text;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Converts live PowerShell objects into a readable, lazily expandable tree.
    /// Handles are only valid while the debugger is stopped (they are cleared on resume).
    /// </summary>
    public sealed class ValueInspector
    {
        private readonly Dictionary<int, object> _handles = new Dictionary<int, object>();
        private int _next = 1;
        public const int MaxChildren = 500;
        public const int MaxValueLength = 2000;

        public void Clear()
        {
            _handles.Clear();
        }

        public static object Unwrap(object o)
        {
            if (o is PSObject pso && !(pso.BaseObject is PSCustomObject)) return pso.BaseObject;
            return o;
        }

        public Dictionary<string, object> Describe(string name, object value, string scope)
        {
            var d = new Dictionary<string, object>
            {
                { "name", name },
                { "scope", scope ?? "" },
                { "type", TypeName(value) },
                { "value", Display(value) },
                { "handle", 0 },
                { "expandable", false }
            };
            if (IsExpandable(value))
            {
                int h = _next++;
                _handles[h] = value;
                d["handle"] = h;
                d["expandable"] = true;
            }
            return d;
        }

        public static string TypeName(object value)
        {
            if (value == null) return "$null";
            var raw = Unwrap(value);
            if (value is PSObject pso && pso.BaseObject is PSCustomObject) return "PSCustomObject";
            var t = raw.GetType();
            return FriendlyTypeName(t);
        }

        public static string FriendlyTypeName(Type t)
        {
            if (t == typeof(string)) return "String";
            if (t == typeof(int)) return "Int32";
            if (t == typeof(long)) return "Int64";
            if (t == typeof(double)) return "Double";
            if (t == typeof(bool)) return "Boolean";
            if (t == typeof(object[])) return "Object[] (Array)";
            if (t.IsGenericType)
            {
                var name = t.Name;
                int tick = name.IndexOf('`');
                if (tick > 0) name = name.Substring(0, tick);
                var args = new List<string>();
                foreach (var a in t.GetGenericArguments()) args.Add(FriendlyTypeName(a));
                return name + "[" + string.Join(", ", args) + "]";
            }
            return t.FullName ?? t.Name;
        }

        private static bool IsExpandable(object value)
        {
            if (value == null) return false;
            var raw = Unwrap(value);
            if (raw is string || raw is ValueType || raw is Enum) return raw is DateTime || raw is TimeSpan ? true : false;
            return true;
        }

        public static string Display(object value)
        {
            try
            {
                string s = DisplayCore(value);
                if (s != null && s.Length > MaxValueLength) s = s.Substring(0, MaxValueLength) + " …";
                return s;
            }
            catch (Exception ex)
            {
                return "<" + ex.GetType().Name + ": " + ex.Message + ">";
            }
        }

        private static string DisplayCore(object value)
        {
            if (value == null) return "$null";
            var raw = Unwrap(value);
            switch (raw)
            {
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "$true" : "$false";
                case char c: return "'" + c + "'";
                case DateTime dt: return dt.ToString(CultureInfo.CurrentCulture);
                case IFormattable f when raw.GetType().IsPrimitive || raw is decimal:
                    return f.ToString(null, CultureInfo.InvariantCulture);
                case Enum e: return e.ToString();
            }
            if (value is PSObject p && p.BaseObject is PSCustomObject)
                return PropertyPreview(p);
            if (raw is IDictionary dict)
            {
                var sb = new StringBuilder("@{");
                int n = 0;
                foreach (DictionaryEntry e in dict)
                {
                    if (n > 0) sb.Append("; ");
                    if (n++ >= 8) { sb.Append("…"); break; }
                    sb.Append(e.Key).Append('=').Append(Short(e.Value));
                }
                return sb.Append('}').ToString() + "  (Count = " + dict.Count + ")";
            }
            if (raw is ICollection coll)
            {
                var sb = new StringBuilder();
                sb.Append("Count = ").Append(coll.Count).Append(":  ");
                int n = 0;
                foreach (var item in coll)
                {
                    if (n > 0) sb.Append(", ");
                    if (n++ >= 6) { sb.Append("…"); break; }
                    sb.Append(Short(item));
                }
                return sb.ToString();
            }
            if (raw is IEnumerable && !(raw is string))
                return "(" + FriendlyTypeName(raw.GetType()) + " – Aufzählung)";

            // Objects: prefer a meaningful ToString(), otherwise a property preview
            string ts = raw.ToString();
            if (!string.IsNullOrEmpty(ts) && ts != raw.GetType().FullName) return ts;
            return PropertyPreview(PSObject.AsPSObject(value));
        }

        private static string Short(object item)
        {
            if (item == null) return "$null";
            var raw = Unwrap(item);
            if (raw is string s) return "\"" + (s.Length > 40 ? s.Substring(0, 40) + "…" : s) + "\"";
            if (item is PSObject p && p.BaseObject is PSCustomObject) return PropertyPreview(p);
            string t;
            try { t = raw.ToString(); } catch { t = raw.GetType().Name; }
            if (t == raw.GetType().FullName)
            {
                // e.g. ServiceController: show the Name property if present
                var pso = PSObject.AsPSObject(item);
                var nameProp = pso.Properties["Name"];
                if (nameProp != null)
                {
                    try { return raw.GetType().Name + "(" + nameProp.Value + ")"; } catch { }
                }
                return raw.GetType().Name;
            }
            return t.Length > 60 ? t.Substring(0, 60) + "…" : t;
        }

        private static string PropertyPreview(PSObject p)
        {
            var sb = new StringBuilder("@{");
            int n = 0;
            foreach (var prop in p.Properties)
            {
                if (n > 0) sb.Append("; ");
                if (n++ >= 6) { sb.Append("…"); break; }
                object v;
                try { v = prop.Value; } catch { v = "<Fehler>"; }
                sb.Append(prop.Name).Append('=').Append(Short(v));
            }
            return sb.Append('}').ToString();
        }

        /// <summary>Returns the children (elements, dictionary entries or properties) of a handle.</summary>
        public List<object> Expand(int handle, bool includeMethods)
        {
            var result = new List<object>();
            if (!_handles.TryGetValue(handle, out var value)) return result;
            var raw = Unwrap(value);

            if (raw is IDictionary dict)
            {
                int n = 0;
                foreach (DictionaryEntry e in dict)
                {
                    if (n++ >= MaxChildren) { result.Add(Truncated(dict.Count)); break; }
                    result.Add(Describe("[" + Convert.ToString(e.Key, CultureInfo.InvariantCulture) + "]", e.Value, "element"));
                }
                return result;
            }
            if (raw is IEnumerable en && !(raw is string) && !(value is PSObject pc && pc.BaseObject is PSCustomObject))
            {
                int i = 0;
                foreach (var item in en)
                {
                    if (i >= MaxChildren) { result.Add(Truncated(-1)); break; }
                    result.Add(Describe("[" + i + "]", item, "element"));
                    i++;
                }
                // also show Count/Length for arrays so beginners see the size
                return result;
            }

            var pso = PSObject.AsPSObject(value);
            foreach (var prop in pso.Properties)
            {
                object v;
                try { v = prop.Value; }
                catch (Exception ex)
                {
                    var err = Describe(prop.Name, null, "property");
                    err["value"] = "<" + (ex.InnerException ?? ex).Message + ">";
                    err["type"] = prop.TypeNameOfValue;
                    result.Add(err);
                    continue;
                }
                var d = Describe(prop.Name, v, "property");
                if (v == null) d["type"] = ShortTypeName(prop.TypeNameOfValue);
                result.Add(d);
                if (result.Count >= MaxChildren) break;
            }
            if (includeMethods)
            {
                foreach (var m in pso.Methods)
                {
                    if (m.Name.StartsWith("get_", StringComparison.Ordinal) || m.Name.StartsWith("set_", StringComparison.Ordinal) ||
                        m.Name.StartsWith("add_", StringComparison.Ordinal) || m.Name.StartsWith("remove_", StringComparison.Ordinal)) continue;
                    string def;
                    try { def = string.Join(" | ", m.OverloadDefinitions); } catch { def = m.Name + "()"; }
                    result.Add(new Dictionary<string, object>
                    {
                        { "name", m.Name + "()" }, { "scope", "method" }, { "type", "Methode" },
                        { "value", def }, { "handle", 0 }, { "expandable", false }
                    });
                }
            }
            return result;
        }

        private static string ShortTypeName(string full)
        {
            if (string.IsNullOrEmpty(full)) return "$null";
            return full;
        }

        private static Dictionary<string, object> Truncated(int total)
        {
            return new Dictionary<string, object>
            {
                { "name", "…" }, { "scope", "" }, { "type", "" },
                { "value", total >= 0 ? "(weitere Einträge ausgeblendet, insgesamt " + total + ")" : "(weitere Einträge ausgeblendet)" },
                { "handle", 0 }, { "expandable", false }
            };
        }
    }
}
