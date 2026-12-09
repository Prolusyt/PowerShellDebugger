// Static check of WPF XAML that the XAML compiler does not validate: style/trigger setters,
// setter values (enums, booleans, numbers), TemplateBinding names and TargetName references.
// These only fail at run time ("Set property System.Windows.Setter.Property threw an exception").
// Run with build/check-xaml.ps1.
using System.Reflection;
using System.Xml.Linq;

// args: guiDir assembliesDirs...
var gui = args[0];
var paths = new List<string>();
foreach (var d in args.Skip(1)) paths.AddRange(Directory.GetFiles(d, "*.dll"));
var mlc = new MetadataLoadContext(new PathAssemblyResolver(paths));
var all = new List<Type>();
foreach (var p in paths)
{
    try { var a = mlc.LoadFromAssemblyPath(p); all.AddRange(a.GetTypes().Where(t => t.IsPublic || t.IsNestedPublic)); } catch { }
}
string[] WpfNamespaces = new[]
{
    "System.Windows", "System.Windows.Controls", "System.Windows.Controls.Primitives", "System.Windows.Documents",
    "System.Windows.Shapes", "System.Windows.Media", "System.Windows.Media.Animation", "System.Windows.Media.Effects",
    "System.Windows.Data", "System.Windows.Input", "System.Windows.Navigation", "System.Windows.Shell",
};
Type Find(string name)
{
    name = name.Trim();
    if (name.StartsWith("{x:Type")) name = name.Substring(7).TrimEnd('}').Trim();
    if (name.Contains(':')) name = name.Split(':')[1];
    // the CLR namespaces behind the WPF XAML namespace, in the order WPF resolves them; nested types
    // and Windows Forms (e.g. VisualStyleElement+Window) are never XAML element types
    var c = all.Where(t => t.Name == name && !t.IsNested).ToList();
    foreach (var ns in WpfNamespaces)
        if (c.FirstOrDefault(t => t.Namespace == ns) is { } hit) return hit;
    return c.FirstOrDefault(t => t.Namespace != null && !t.Namespace.StartsWith("System.Windows.Forms")) ?? c.FirstOrDefault();
}
bool HasDp(Type t, string prop)
{
    for (var x = t; x != null; x = x.BaseType)
        if (x.GetField(prop + "Property", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly) != null) return true;
    return false;
}
int problems = 0;
void Check(string file, XElement setter, Type target, string ctx)
{
    var prop = (string)setter.Attribute("Property");
    if (prop == null) return;
    if (prop.StartsWith("{")) return;
    Type owner = target; string name = prop;
    if (prop.Contains('.'))
    {
        var parts = prop.Split('.');
        if (parts[0].StartsWith("(")) { parts[0] = parts[0].TrimStart('('); parts[1] = parts[1].TrimEnd(')'); }
        owner = Find(parts[0]); name = parts[1];
    }
    var line = ((System.Xml.IXmlLineInfo)setter).LineNumber;
    if (owner == null) { Console.WriteLine($"{file}:{line}: cannot resolve type for '{prop}' ({ctx})"); problems++; return; }
    if (!HasDp(owner, name)) { Console.WriteLine($"{file}:{line}: {owner.FullName} has no dependency property '{name}' ({ctx})"); problems++; return; }
    var val = (string)setter.Attribute("Value");
    if (val == null || val.StartsWith("{")) return;
    Type pt = null;
    for (var x = owner; x != null && pt == null; x = x.BaseType)
    {
        pt = x.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)?.PropertyType;
        pt ??= x.GetMethod("Get" + name, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)?.ReturnType;
    }
    if (pt == null) return;
    if (pt.IsGenericType && pt.GetGenericTypeDefinition().Name.StartsWith("Nullable")) pt = pt.GetGenericArguments()[0];
    bool ok = true;
    if (pt.IsEnum) ok = val.Split(',').All(v => pt.GetField(v.Trim(), BindingFlags.Public | BindingFlags.Static) != null);
    else if (pt.FullName == "System.Boolean") ok = val is "True" or "False" or "true" or "false";
    else if (pt.FullName == "System.Double") ok = double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) || val == "Auto" || val == "NaN";
    else if (pt.FullName == "System.Int32") ok = int.TryParse(val, out _);
    if (!ok) { Console.WriteLine($"{file}:{line}: value '{val}' invalid for {name} ({pt.FullName})"); problems++; }
}
foreach (var f in Directory.GetFiles(gui, "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains("/obj/") && !f.Contains("/bin/")))
{
    var doc = XDocument.Load(f, LoadOptions.SetLineInfo);
    var rel = Path.GetRelativePath(gui, f);
    foreach (var setter in doc.Descendants().Where(e => e.Name.LocalName is "Setter" or "Trigger" or "Condition" or "MultiTrigger" && e.Attribute("Property") != null))
    {
        // nearest Style / ControlTemplate / DataTemplate ancestor
        var owner = setter.Ancestors().FirstOrDefault(a => a.Name.LocalName is "Style" or "ControlTemplate" or "DataTemplate");
        if (owner == null) { Console.WriteLine($"{rel}: setter outside style"); continue; }
        var tn = (string)setter.Attribute("TargetName");
        if (tn != null)
        {
            var el = owner.Descendants().FirstOrDefault(e => (string)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name") == tn);
            if (el == null) { Console.WriteLine($"{rel}:{((System.Xml.IXmlLineInfo)setter).LineNumber}: TargetName '{tn}' not found"); problems++; continue; }
            var t = Find(el.Name.LocalName);
            if (t == null) { Console.WriteLine($"{rel}: unknown element {el.Name.LocalName}"); continue; }
            Check(rel, setter, t, "TargetName " + tn);
            continue;
        }
        if (owner.Name.LocalName == "DataTemplate" && setter.Name.LocalName != "Setter") continue;
        if (owner.Name.LocalName == "DataTemplate" && setter.Name.LocalName == "Setter") { Console.WriteLine($"{rel}:{((System.Xml.IXmlLineInfo)setter).LineNumber}: DataTemplate trigger setter without TargetName"); problems++; continue; }
        var tt = (string)owner.Attribute("TargetType");
        if (tt == null)
        {
            var prop = (string)setter.Attribute("Property");
            if (prop != null && !prop.Contains('.')) { Console.WriteLine($"{rel}:{((System.Xml.IXmlLineInfo)setter).LineNumber}: {owner.Name.LocalName} without TargetType, unqualified Property '{prop}'"); problems++; }
            else if (prop != null) Check(rel, setter, null, "no TargetType");
            continue;
        }
        var target = Find(tt);
        if (target == null) { Console.WriteLine($"{rel}: cannot resolve TargetType {tt}"); problems++; continue; }
        Check(rel, setter, target, owner.Name.LocalName + " " + tt);
    }
}
foreach (var f in Directory.GetFiles(gui, "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains("/obj/") && !f.Contains("/bin/")))
{
    var doc = XDocument.Load(f, LoadOptions.SetLineInfo);
    foreach (var tpl in doc.Descendants().Where(e => e.Name.LocalName == "ControlTemplate"))
    {
        var tt = (string)tpl.Attribute("TargetType");
        if (tt == null) continue;
        var t = Find(tt);
        foreach (var a in tpl.Descendants().SelectMany(e => e.Attributes()))
        {
            var m = System.Text.RegularExpressions.Regex.Match(a.Value, @"\{TemplateBinding\s+(?:Property=)?([\w.]+)");
            if (!m.Success) continue;
            var pn = m.Groups[1].Value; var ow = t;
            if (pn.Contains('.')) { ow = Find(pn.Split('.')[0]); pn = pn.Split('.')[1]; }
            if (ow == null || !HasDp(ow, pn)) { Console.WriteLine($"{Path.GetRelativePath(gui, f)}:{((System.Xml.IXmlLineInfo)a.Parent).LineNumber}: TemplateBinding {m.Groups[1].Value} not on {tt}"); problems++; }
        }
    }
}
Console.WriteLine($"XAML check: {problems} problem(s) ({all.Count} types loaded)");
return problems == 0 ? 0 : 1;
