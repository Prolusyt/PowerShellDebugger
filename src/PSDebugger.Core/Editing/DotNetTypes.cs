using System.Reflection;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Editing;

/// <summary>A static method or property of a .NET type, as offered after "[Math]::".</summary>
public sealed record StaticMember(string Name, bool IsMethod, IReadOnlyList<string> Signatures, string? Help, bool Ps7Only)
{
    /// <summary>Text for the info line of the suggestion list: explanation, overloads, PowerShell-7 note.</summary>
    public string Description(string typeName)
    {
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrEmpty(Help)) sb.AppendLine(Help);
        foreach (var s in Signatures.Take(4)) sb.AppendLine("[" + typeName + "]::" + s);
        if (Signatures.Count > 4) sb.AppendLine("… +" + (Signatures.Count - 4));
        if (Ps7Only) sb.AppendLine(Loc.Pick("(nur PowerShell 7)", "(PowerShell 7 only)"));
        return sb.ToString().TrimEnd();
    }
}

/// <summary>A type name offered after "[".</summary>
public sealed record TypeSuggestion(string Name, string De, string En)
{
    public string Description => Loc.Pick(De, En);
}

/// <summary>
/// The .NET types a PowerShell script typically uses ([Math], [string], [datetime], [IO.Path] …):
/// type names for the suggestion list, their static members ([Math]::Round) and the type a static
/// call returns (for $x = [Math]::Round(…) and arithmetic). Everything is read offline by reflection.
/// </summary>
public static class DotNetTypes
{
    private static readonly Dictionary<string, Type> Accelerators = new(StringComparer.OrdinalIgnoreCase)
    {
        ["math"] = typeof(Math), ["string"] = typeof(string), ["int"] = typeof(int), ["int32"] = typeof(int), ["long"] = typeof(long),
        ["int64"] = typeof(long), ["double"] = typeof(double), ["float"] = typeof(float), ["single"] = typeof(float), ["decimal"] = typeof(decimal),
        ["bool"] = typeof(bool), ["boolean"] = typeof(bool), ["char"] = typeof(char), ["byte"] = typeof(byte), ["datetime"] = typeof(DateTime),
        ["timespan"] = typeof(TimeSpan), ["guid"] = typeof(Guid), ["regex"] = typeof(System.Text.RegularExpressions.Regex),
        ["environment"] = typeof(Environment), ["convert"] = typeof(Convert), ["array"] = typeof(Array), ["version"] = typeof(Version),
        ["io.path"] = typeof(Path), ["io.file"] = typeof(File), ["io.directory"] = typeof(Directory), ["console"] = typeof(Console),
        ["text.encoding"] = typeof(System.Text.Encoding), ["bitconverter"] = typeof(BitConverter), ["uri"] = typeof(Uri),
        ["random"] = typeof(Random), ["text.stringbuilder"] = typeof(System.Text.StringBuilder), ["cultureinfo"] = typeof(System.Globalization.CultureInfo), ["midpointrounding"] = typeof(MidpointRounding), ["dayofweek"] = typeof(DayOfWeek),
        ["char[]"] = typeof(char[]), ["object"] = typeof(object), ["enum"] = typeof(Enum), ["datetimeoffset"] = typeof(DateTimeOffset),
        ["stringcomparison"] = typeof(StringComparison), ["io.fileinfo"] = typeof(FileInfo), ["io.directoryinfo"] = typeof(DirectoryInfo),
    };

    /// <summary>Type names for the list after "[" – the usual ones of a PowerShell script.</summary>
    public static readonly IReadOnlyList<TypeSuggestion> Common = new List<TypeSuggestion>
    {
        new("Math", "Rechnen: [Math]::Round(), ::Sqrt(), ::Pow(), ::PI …", "Calculations: [Math]::Round(), ::Sqrt(), ::Pow(), ::PI …"),
        new("int", "Ganze Zahl (32 Bit): [int]'42' wandelt Text in eine Zahl", "Whole number (32-bit): [int]'42' converts text to a number"),
        new("long", "Große ganze Zahl (64 Bit)", "Large whole number (64-bit)"),
        new("double", "Kommazahl: [double]'6.66'", "Floating-point number: [double]'6.66'"),
        new("decimal", "Genaue Kommazahl (z. B. für Geldbeträge)", "Exact decimal number (e.g. for money)"),
        new("string", "Text; statisch z. B. [string]::IsNullOrEmpty($x), [string]::Join(', ', $liste)", "Text; static e.g. [string]::IsNullOrEmpty($x), [string]::Join(', ', $list)"),
        new("bool", "Wahr/Falsch ($true/$false)", "True/false ($true/$false)"),
        new("char", "Ein einzelnes Zeichen", "A single character"),
        new("byte", "Zahl von 0 bis 255", "Number from 0 to 255"),
        new("datetime", "Datum und Uhrzeit: [datetime]::Now, [datetime]::Today", "Date and time: [datetime]::Now, [datetime]::Today"),
        new("timespan", "Zeitspanne: [timespan]::FromMinutes(5)", "Time span: [timespan]::FromMinutes(5)"),
        new("array", "Array (Liste fester Größe)", "Array (fixed-size list)"),
        new("hashtable", "Hashtable (Schlüssel = Wert)", "Hashtable (key = value)"),
        new("ordered", "Hashtable mit fester Reihenfolge: [ordered]@{ … }", "Hashtable that keeps its order: [ordered]@{ … }"),
        new("pscustomobject", "Eigenes Objekt: [pscustomobject]@{ Name = 'x'; Wert = 1 }", "Custom object: [pscustomobject]@{ Name = 'x'; Value = 1 }"),
        new("regex", "Reguläre Ausdrücke: [regex]::Matches($text, '\\d+')", "Regular expressions: [regex]::Matches($text, '\\d+')"),
        new("guid", "Eindeutige ID: [guid]::NewGuid()", "Unique ID: [guid]::NewGuid()"),
        new("IO.Path", "Pfade zerlegen und zusammensetzen: [IO.Path]::Combine(), ::GetExtension()", "Split and join paths: [IO.Path]::Combine(), ::GetExtension()"),
        new("IO.File", "Dateien direkt lesen/schreiben: [IO.File]::ReadAllText()", "Read/write files directly: [IO.File]::ReadAllText()"),
        new("IO.Directory", "Ordner: [IO.Directory]::Exists()", "Folders: [IO.Directory]::Exists()"),
        new("Environment", "Computer und Sitzung: [Environment]::MachineName, ::UserName", "Computer and session: [Environment]::MachineName, ::UserName"),
        new("Convert", "Umwandeln: [Convert]::ToInt32('ff', 16), ::ToBase64String()", "Convert: [Convert]::ToInt32('ff', 16), ::ToBase64String()"),
        new("version", "Versionsnummer: [version]'1.2.3'", "Version number: [version]'1.2.3'"),
        new("xml", "XML-Dokument: [xml](Get-Content datei.xml -Raw)", "XML document: [xml](Get-Content file.xml -Raw)"),
        new("scriptblock", "Skriptblock { … }", "Script block { … }"),
        new("switch", "Schalter-Parameter in param()", "Switch parameter in param()"),
        new("Parameter", "Attribut in param(): [Parameter(Mandatory)]", "Attribute in param(): [Parameter(Mandatory)]"),
        new("CmdletBinding", "Attribut über param(): macht die Funktion zum erweiterten Befehl", "Attribute above param(): makes the function an advanced command"),
        new("ValidateSet", "Erlaubte Werte festlegen: [ValidateSet('A','B')]", "Allowed values: [ValidateSet('A','B')]"),
        new("ValidateRange", "Zahlenbereich festlegen: [ValidateRange(1,10)]", "Number range: [ValidateRange(1,10)]"),
        new("ValidateNotNullOrEmpty", "Parameter darf nicht leer sein", "Parameter must not be empty"),
        new("Alias", "Kurzname für einen Parameter: [Alias('cn')]", "Short name for a parameter: [Alias('cn')]"),
        new("MidpointRounding", "Rundungsart: [Math]::Round(2.5, [MidpointRounding]::AwayFromZero)", "Rounding mode: [Math]::Round(2.5, [MidpointRounding]::AwayFromZero)"),
        new("Random", "Zufallszahlen: [Random]::new().Next(1, 11) → 1 bis 10 (obere Grenze nicht enthalten). Meist reicht Get-Random.", "Random numbers: [Random]::new().Next(1, 11) → 1 to 10 (upper limit not included). Get-Random is usually enough."),
        new("Console", "Konsole: [Console]::Beep(), ::ReadKey()", "Console: [Console]::Beep(), ::ReadKey()"),
        new("Text.Encoding", "Zeichenkodierung: [Text.Encoding]::UTF8", "Text encoding: [Text.Encoding]::UTF8"),
    };

    /// <summary>The type behind a name as written in a script ("Math", "System.Math", "IO.Path", "int").</summary>
    public static Type? Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim();
        if (n.StartsWith("System.", StringComparison.OrdinalIgnoreCase) && Accelerators.TryGetValue(n[7..], out var s)) return s;
        if (Accelerators.TryGetValue(n, out var t)) return t;
        try
        {
            return Type.GetType(n, false, true) ?? Type.GetType("System." + n, false, true)
                ?? typeof(Path).Assembly.GetType("System." + n, false, true);
        }
        catch { return null; }
    }

    private static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase) { "Equals", "ReferenceEquals" };

    /// <summary>Members missing in Windows PowerShell 5.1 (.NET Framework) – marked "PowerShell 7 only".</summary>
    private static readonly HashSet<string> Ps7Math = new(StringComparer.OrdinalIgnoreCase)
    {
        "Clamp", "Tau", "BitDecrement", "BitIncrement", "CopySign", "FusedMultiplyAdd", "ILogB", "ScaleB", "Log2", "Cbrt",
        "Acosh", "Asinh", "Atanh", "MaxMagnitude", "MinMagnitude", "ReciprocalEstimate", "ReciprocalSqrtEstimate", "SinCos",
    };

    /// <summary>The static methods and properties of a type, one entry per name (overloads in the signatures).</summary>
    public static List<StaticMember> StaticMembers(string typeName)
    {
        var type = Resolve(typeName);
        var list = new List<StaticMember>();
        if (type == null) return list;
        string shortName = ShortName(typeName);
        foreach (var g in type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                     .Where(m => !m.IsSpecialName && !m.IsGenericMethodDefinition && !Hidden.Contains(m.Name)
                                 && !m.GetParameters().Any(p => p.ParameterType.IsPointer || p.ParameterType.IsByRefLike || IsSpan(p.ParameterType)))
                     .GroupBy(m => m.Name))
        {
            var sigs = g.OrderBy(m => m.GetParameters().Length).ThenBy(m => Rank(m)).Select(Signature).Distinct().ToList();
            list.Add(new StaticMember(g.Key, true, sigs, Help(type, g.Key), IsPs7Only(type, g.Key)));
        }
        // [Random]::new(), [datetime]::new(2026, 12, 24): PowerShell's way to call a constructor
        var ctors = type.IsAbstract || type == typeof(string) ? Array.Empty<ConstructorInfo>()
            : type.GetConstructors().Where(c => !c.GetParameters().Any(p => p.ParameterType.IsPointer || p.ParameterType.IsByRefLike || IsSpan(p.ParameterType))).ToArray();
        if (ctors.Length > 0)
            list.Add(new StaticMember("new", true,
                ctors.OrderBy(c => c.GetParameters().Length).Select(c => "new(" + string.Join(", ", c.GetParameters().Select(p => Friendly(p.ParameterType) + " " + p.Name)) + ")  → " + Friendly(type)).Distinct().ToList(),
                Help(type, "new") ?? Loc.Pick("Erstellt ein neues Objekt dieses Typs.", "Creates a new object of this type."), false));
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Static))
            list.Add(new StaticMember(p.Name, false, new[] { p.Name + "  → " + Friendly(p.PropertyType) }, Help(type, p.Name), IsPs7Only(type, p.Name)));
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            list.Add(new StaticMember(f.Name, false, new[] { f.Name + "  → " + Friendly(f.FieldType) }, Help(type, f.Name), IsPs7Only(type, f.Name)));
        return list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The .NET type name (System.Double …) a static call or property returns, e.g. [Math]::Round(6.66) → System.Double.
    /// With overloads the one matching the argument types wins; otherwise the double variant (PowerShell's usual choice).
    /// </summary>
    public static string? StaticResultType(string typeName, string member, bool isMethod, IReadOnlyList<string?>? argumentTypes = null)
    {
        var type = Resolve(typeName);
        if (type == null) return null;
        if (isMethod && member.Equals("new", StringComparison.OrdinalIgnoreCase)) return type.FullName;
        if (!isMethod)
        {
            var p = type.GetProperty(member, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase);
            if (p != null) return p.PropertyType.FullName;
            var f = type.GetField(member, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase);
            return f?.FieldType.FullName;
        }
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name.Equals(member, StringComparison.OrdinalIgnoreCase) && !m.IsGenericMethodDefinition && m.ReturnType != typeof(void)).ToList();
        if (methods.Count == 0) return null;
        var returns = methods.Select(m => m.ReturnType).Distinct().ToList();
        if (returns.Count == 1) return returns[0].FullName;
        if (argumentTypes != null)
        {
            var match = methods.FirstOrDefault(m =>
            {
                var ps = m.GetParameters();
                if (ps.Length != argumentTypes.Count) return false;
                for (int i = 0; i < ps.Length; i++)
                    if (argumentTypes[i] != null && ps[i].ParameterType.FullName != argumentTypes[i]) return false;
                return argumentTypes.Any(a => a != null);
            });
            if (match != null) return match.ReturnType.FullName;
        }
        return returns.Contains(typeof(double)) ? typeof(double).FullName : returns[0].FullName;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> EnumCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The names of an enum parameter type ("System.ConsoleColor" → Black, DarkBlue …), also for arrays and
    /// Nullable&lt;T&gt;. Empty when the type is not an enum or not available offline.
    /// </summary>
    public static IReadOnlyList<string> EnumValues(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return Array.Empty<string>();
        return EnumCache.GetOrAdd(typeName, n =>
        {
            var name = n.Trim();
            if (name.EndsWith("[]", StringComparison.Ordinal)) name = name[..^2];
            var nullable = System.Text.RegularExpressions.Regex.Match(name, @"^System\.Nullable`1\[(.+)\]$");
            if (nullable.Success) name = nullable.Groups[1].Value;
            Type? t = null;
            try
            {
                t = Type.GetType(name, false, true);
                if (t == null)
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (a.IsDynamic) continue;
                        t = a.GetType(name, false, true);
                        if (t != null) break;
                    }
            }
            catch { t = null; }
            return t is { IsEnum: true } ? Enum.GetNames(t) : Array.Empty<string>();
        });
    }

    /// <summary>Instance properties and methods of simple value types (double, long, bool …) for "$x.▮".</summary>
    public static (List<string> Properties, List<string> Methods)? InstanceMembers(string fullName)
    {
        Type? type;
        try { type = Type.GetType(fullName, false, true); } catch { type = null; }
        if (type == null || !(type.IsPrimitive || type == typeof(decimal) || type == typeof(Guid) || type == typeof(Version) || type == typeof(Uri)
                              || type == typeof(Random) || type == typeof(System.Text.StringBuilder))) return null;
        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Distinct().ToList();
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => !m.IsSpecialName && !m.IsGenericMethodDefinition && !m.GetParameters().Any(p => IsSpan(p.ParameterType) || p.ParameterType.IsPointer))
            .Select(m => m.Name).Distinct().ToList();
        return (props, methods);
    }

    /// <summary>The usual overloads first: double, then int, then the rest.</summary>
    private static int Rank(MethodInfo m)
    {
        var ps = m.GetParameters();
        if (ps.Length == 0) return 0;
        var t = ps[0].ParameterType;
        return t == typeof(double) ? 0 : t == typeof(int) ? 1 : t == typeof(string) ? 1 : t == typeof(long) || t == typeof(decimal) ? 2 : 3;
    }

    private static bool IsPs7Only(Type type, string name) => type == typeof(Math) && Ps7Math.Contains(name);

    private static bool IsSpan(Type t) => t.IsGenericType && t.Name.StartsWith("ReadOnlySpan", StringComparison.Ordinal) || t.Name.StartsWith("Span`", StringComparison.Ordinal);

    private static string ShortName(string typeName) => typeName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ? typeName[7..] : typeName;

    private static string Signature(MethodInfo m) =>
        m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => (p.IsOut ? "[ref] " : "") + Friendly(p.ParameterType) + " " + p.Name)) + ")  → " + Friendly(m.ReturnType);

    /// <summary>Type names as PowerShell writes them: double, int, string, datetime …</summary>
    public static string Friendly(Type t)
    {
        if (t.IsByRef) t = t.GetElementType()!;
        if (t.IsArray) return Friendly(t.GetElementType()!) + "[]";
        if (t == typeof(void)) return "void";
        if (t == typeof(double)) return "double";
        if (t == typeof(float)) return "float";
        if (t == typeof(decimal)) return "decimal";
        if (t == typeof(int)) return "int";
        if (t == typeof(long)) return "long";
        if (t == typeof(short)) return "short";
        if (t == typeof(byte)) return "byte";
        if (t == typeof(sbyte)) return "sbyte";
        if (t == typeof(uint)) return "uint";
        if (t == typeof(ulong)) return "ulong";
        if (t == typeof(ushort)) return "ushort";
        if (t == typeof(bool)) return "bool";
        if (t == typeof(string)) return "string";
        if (t == typeof(char)) return "char";
        if (t == typeof(object)) return "object";
        if (t == typeof(DateTime)) return "datetime";
        if (t == typeof(TimeSpan)) return "timespan";
        if (t.IsGenericType) return t.Name[..t.Name.IndexOf('`')] + "[" + string.Join(", ", t.GetGenericArguments().Select(Friendly)) + "]";
        return t.Name;
    }

    // ---------------------------------------------------------------- explanations (German / English)

    /// <summary>Explanation of a member ("System.Random", "Next"), static or instance; null when there is none.</summary>
    public static string? MemberHelp(string? typeName, string member)
    {
        var t = Resolve(typeName) ?? (typeName == null ? null : Type.GetType(typeName, false, true));
        return t == null ? null : Help(t, member);
    }

    private static string? Help(Type type, string member)
    {
        var key = type.Name + "." + member;
        return HelpTexts.TryGetValue(key, out var h) ? Loc.Pick(h.De, h.En) : null;
    }

    private static readonly Dictionary<string, (string De, string En)> HelpTexts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Math.Round"] = ("Runden. Mit zweitem Wert die Nachkommastellen: [Math]::Round(3.14159, 2) → 3,14. Achtung: Bei ,5 wird zur geraden Zahl gerundet (2.5 → 2, 3.5 → 4); kaufmännisch: [Math]::Round(2.5, [MidpointRounding]::AwayFromZero) → 3.",
                          "Rounds. A second value sets the decimals: [Math]::Round(3.14159, 2) → 3.14. Note: .5 rounds to the even number (2.5 → 2, 3.5 → 4); for 'away from zero': [Math]::Round(2.5, [MidpointRounding]::AwayFromZero) → 3."),
        ["Math.Floor"] = ("Abrunden auf die nächste ganze Zahl: [Math]::Floor(6.9) → 6, [Math]::Floor(-6.1) → -7", "Rounds down: [Math]::Floor(6.9) → 6, [Math]::Floor(-6.1) → -7"),
        ["Math.Ceiling"] = ("Aufrunden auf die nächste ganze Zahl: [Math]::Ceiling(6.1) → 7", "Rounds up: [Math]::Ceiling(6.1) → 7"),
        ["Math.Truncate"] = ("Schneidet die Nachkommastellen ab (ohne Runden): [Math]::Truncate(6.99) → 6", "Cuts off the decimals (no rounding): [Math]::Truncate(6.99) → 6"),
        ["Math.Abs"] = ("Betrag, also die Zahl ohne Minus: [Math]::Abs(-5) → 5", "Absolute value: [Math]::Abs(-5) → 5"),
        ["Math.Sqrt"] = ("Quadratwurzel: [Math]::Sqrt(16) → 4", "Square root: [Math]::Sqrt(16) → 4"),
        ["Math.Cbrt"] = ("Kubikwurzel: [Math]::Cbrt(27) → 3", "Cube root: [Math]::Cbrt(27) → 3"),
        ["Math.Pow"] = ("Potenz: [Math]::Pow(2, 10) → 1024. PowerShell hat keinen ^-Operator – dafür ist Pow da.", "Power: [Math]::Pow(2, 10) → 1024. PowerShell has no ^ operator – use Pow."),
        ["Math.Max"] = ("Die größere von zwei Zahlen: [Math]::Max(3, 7) → 7", "The larger of two numbers: [Math]::Max(3, 7) → 7"),
        ["Math.Min"] = ("Die kleinere von zwei Zahlen: [Math]::Min(3, 7) → 3", "The smaller of two numbers: [Math]::Min(3, 7) → 3"),
        ["Math.Clamp"] = ("Begrenzt eine Zahl auf einen Bereich: [Math]::Clamp(15, 0, 10) → 10", "Limits a number to a range: [Math]::Clamp(15, 0, 10) → 10"),
        ["Math.Sign"] = ("Vorzeichen: -1, 0 oder 1", "Sign: -1, 0 or 1"),
        ["Math.PI"] = ("Die Kreiszahl π = 3,14159… (Kreisumfang = 2 * [Math]::PI * $radius)", "The number π = 3.14159… (circumference = 2 * [Math]::PI * $radius)"),
        ["Math.E"] = ("Die Eulersche Zahl e = 2,71828…", "Euler's number e = 2.71828…"),
        ["Math.Tau"] = ("τ = 2π = 6,28318…", "τ = 2π = 6.28318…"),
        ["Math.Log"] = ("Logarithmus: ohne zweiten Wert natürlich (Basis e), sonst zur angegebenen Basis: [Math]::Log(8, 2) → 3", "Logarithm: natural (base e) without a second value, else to that base: [Math]::Log(8, 2) → 3"),
        ["Math.Log10"] = ("Zehnerlogarithmus: [Math]::Log10(1000) → 3", "Base-10 logarithm: [Math]::Log10(1000) → 3"),
        ["Math.Log2"] = ("Zweierlogarithmus: [Math]::Log2(8) → 3", "Base-2 logarithm: [Math]::Log2(8) → 3"),
        ["Math.Exp"] = ("e hoch x: [Math]::Exp(1) → 2,718…", "e to the power of x: [Math]::Exp(1) → 2.718…"),
        ["Math.Sin"] = ("Sinus; der Winkel ist im Bogenmaß (Grad * [Math]::PI / 180)", "Sine; the angle is in radians (degrees * [Math]::PI / 180)"),
        ["Math.Cos"] = ("Kosinus; der Winkel ist im Bogenmaß (Grad * [Math]::PI / 180)", "Cosine; the angle is in radians (degrees * [Math]::PI / 180)"),
        ["Math.Tan"] = ("Tangens; der Winkel ist im Bogenmaß (Grad * [Math]::PI / 180)", "Tangent; the angle is in radians (degrees * [Math]::PI / 180)"),
        ["Math.Asin"] = ("Arkussinus, Ergebnis im Bogenmaß", "Arc sine, result in radians"),
        ["Math.Acos"] = ("Arkuskosinus, Ergebnis im Bogenmaß", "Arc cosine, result in radians"),
        ["Math.Atan"] = ("Arkustangens, Ergebnis im Bogenmaß", "Arc tangent, result in radians"),
        ["Math.Atan2"] = ("Winkel des Punkts (x, y): [Math]::Atan2(y, x), im Bogenmaß", "Angle of the point (x, y): [Math]::Atan2(y, x), in radians"),
        ["Math.DivRem"] = ("Ganzzahlige Division mit Rest. Einfacher in PowerShell: [Math]::Floor(17 / 5) und 17 % 5", "Integer division with remainder. Simpler in PowerShell: [Math]::Floor(17 / 5) and 17 % 5"),
        ["Math.IEEERemainder"] = ("Rest nach IEEE (anders als %): meist ist 17 % 5 gemeint", "IEEE remainder (differs from %): usually 17 % 5 is what you want"),
        ["Math.BigMul"] = ("Multipliziert zwei Zahlen ohne Überlauf", "Multiplies two numbers without overflow"),
        ["String.IsNullOrEmpty"] = ("$true, wenn der Text $null oder leer ist", "$true if the text is $null or empty"),
        ["String.IsNullOrWhiteSpace"] = ("$true, wenn der Text $null, leer oder nur Leerzeichen ist", "$true if the text is $null, empty or only spaces"),
        ["String.Join"] = ("Verbindet eine Liste zu einem Text: [string]::Join(', ', $liste) – wie $liste -join ', '", "Joins a list into one text: [string]::Join(', ', $list) – like $list -join ', '"),
        ["String.Format"] = ("Text mit Platzhaltern: [string]::Format('{0} von {1}', 3, 10) – wie '{0} von {1}' -f 3, 10", "Text with placeholders: [string]::Format('{0} of {1}', 3, 10) – like '{0} of {1}' -f 3, 10"),
        ["String.Empty"] = ("Leerer Text ''", "Empty text ''"),
        ["String.Concat"] = ("Hängt Texte aneinander", "Concatenates texts"),
        ["DateTime.Now"] = ("Jetzt: aktuelles Datum mit Uhrzeit (wie Get-Date)", "Now: current date and time (like Get-Date)"),
        ["DateTime.Today"] = ("Heute, 00:00 Uhr", "Today, 00:00"),
        ["DateTime.UtcNow"] = ("Jetzt in UTC", "Now in UTC"),
        ["DateTime.Parse"] = ("Text in ein Datum umwandeln (nach den Ländereinstellungen)", "Converts text to a date (using the regional settings)"),
        ["DateTime.ParseExact"] = ("Text mit genau diesem Format in ein Datum umwandeln: [datetime]::ParseExact('24.12.2026', 'dd.MM.yyyy', $null)", "Converts text in exactly this format: [datetime]::ParseExact('2026-12-24', 'yyyy-MM-dd', $null)"),
        ["DateTime.DaysInMonth"] = ("Tage im Monat: [datetime]::DaysInMonth(2026, 2) → 28", "Days in a month: [datetime]::DaysInMonth(2026, 2) → 28"),
        ["DateTime.IsLeapYear"] = ("Schaltjahr? [datetime]::IsLeapYear(2028) → True", "Leap year? [datetime]::IsLeapYear(2028) → True"),
        ["Int32.MaxValue"] = ("Größte int-Zahl: 2147483647", "Largest int: 2147483647"),
        ["Int32.MinValue"] = ("Kleinste int-Zahl: -2147483648", "Smallest int: -2147483648"),
        ["Int32.Parse"] = ("Text in eine Zahl umwandeln (Fehler, wenn es keine Zahl ist). Einfacher: [int]'42'", "Converts text to a number (error if it is not one). Simpler: [int]'42'"),
        ["Int32.TryParse"] = ("Prüft, ob ein Text eine Zahl ist: $n = 0; [int]::TryParse('42', [ref]$n)", "Checks whether a text is a number: $n = 0; [int]::TryParse('42', [ref]$n)"),
        ["Double.Parse"] = ("Text in eine Kommazahl umwandeln (nach den Ländereinstellungen: '6,66' auf Deutsch)", "Converts text to a floating-point number (regional settings decide '6.66' vs '6,66')"),
        ["Double.TryParse"] = ("Prüft, ob ein Text eine Kommazahl ist: $d = 0.0; [double]::TryParse('6.66', [ref]$d)", "Checks whether a text is a number: $d = 0.0; [double]::TryParse('6.66', [ref]$d)"),
        ["Double.NaN"] = ("'Keine Zahl' (z. B. 0.0 / 0)", "'Not a number' (e.g. 0.0 / 0)"),
        ["Path.Combine"] = ("Pfadteile verbinden: [IO.Path]::Combine('C:\\Temp', 'a.txt') – wie Join-Path", "Joins path parts: [IO.Path]::Combine('C:\\Temp', 'a.txt') – like Join-Path"),
        ["Path.GetFileName"] = ("Dateiname mit Endung aus einem Pfad", "File name with extension from a path"),
        ["Path.GetFileNameWithoutExtension"] = ("Dateiname ohne Endung", "File name without extension"),
        ["Path.GetExtension"] = ("Endung eines Pfads, z. B. '.txt'", "Extension of a path, e.g. '.txt'"),
        ["Path.GetDirectoryName"] = ("Ordner eines Pfads – wie Split-Path", "Folder of a path – like Split-Path"),
        ["Path.ChangeExtension"] = ("Endung austauschen (nur der Text, die Datei bleibt unverändert)", "Replaces the extension (text only, the file is not changed)"),
        ["Path.GetTempPath"] = ("Ordner für temporäre Dateien", "Folder for temporary files"),
        ["Environment.MachineName"] = ("Name dieses Computers", "Name of this computer"),
        ["Environment.UserName"] = ("Angemeldeter Benutzer", "Signed-in user"),
        ["Environment.NewLine"] = ("Zeilenumbruch dieses Systems", "Line break of this system"),
        ["Environment.ProcessorCount"] = ("Anzahl der Prozessorkerne", "Number of processor cores"),
        ["Environment.GetFolderPath"] = ("Pfad eines Sonderordners: [Environment]::GetFolderPath('Desktop')", "Path of a special folder: [Environment]::GetFolderPath('Desktop')"),
        ["Environment.Is64BitOperatingSystem"] = ("$true auf 64-Bit-Windows", "$true on 64-bit Windows"),
        ["Convert.ToInt32"] = ("In eine ganze Zahl umwandeln; mit Basis: [Convert]::ToInt32('ff', 16) → 255", "Converts to a whole number; with a base: [Convert]::ToInt32('ff', 16) → 255"),
        ["Convert.ToString"] = ("In Text umwandeln; mit Basis: [Convert]::ToString(255, 2) → '11111111'", "Converts to text; with a base: [Convert]::ToString(255, 2) → '11111111'"),
        ["Convert.ToBase64String"] = ("Bytes als Base64-Text", "Bytes as Base64 text"),
        ["Convert.FromBase64String"] = ("Base64-Text zurück in Bytes", "Base64 text back to bytes"),
        ["Guid.NewGuid"] = ("Neue eindeutige ID", "New unique ID"),
        ["Regex.Matches"] = ("Alle Treffer eines Musters: [regex]::Matches('a1b22', '\\d+')", "All matches of a pattern: [regex]::Matches('a1b22', '\\d+')"),
        ["Regex.Match"] = ("Erster Treffer eines Musters", "First match of a pattern"),
        ["Regex.IsMatch"] = ("Passt das Muster? Wie -match", "Does the pattern match? Like -match"),
        ["Regex.Replace"] = ("Ersetzen per Muster – wie -replace", "Replace by pattern – like -replace"),
        ["Regex.Escape"] = ("Sonderzeichen für ein Muster entschärfen", "Escapes special characters for a pattern"),
        ["Regex.Split"] = ("Text an einem Muster aufteilen – wie -split", "Splits text at a pattern – like -split"),
        ["Random.new"] = ("Neuer Zufallsgenerator: $zufall = [Random]::new(); danach $zufall.Next(1, 11). Mit Zahl in den Klammern (Startwert) kommt jedes Mal dieselbe Folge – gut zum Testen.",
                          "New random generator: $rnd = [Random]::new(); then $rnd.Next(1, 11). With a number in the brackets (seed) you get the same sequence every time – handy for testing."),
        ["Random.Next"] = ("Zufällige ganze Zahl. Next(1, 11) → 1 bis 10: die obere Grenze ist NICHT enthalten (wie bei Get-Random -Maximum). Next(6) → 0 bis 5.",
                           "Random whole number. Next(1, 11) → 1 to 10: the upper limit is NOT included (like Get-Random -Maximum). Next(6) → 0 to 5."),
        ["Random.NextDouble"] = ("Zufällige Kommazahl von 0 bis unter 1", "Random floating-point number from 0 to below 1"),
        ["Random.Shared"] = ("Ein fertiger Zufallsgenerator: [Random]::Shared.Next(1, 7)", "A ready-made random generator: [Random]::Shared.Next(1, 7)"),
        ["Random.Shuffle"] = ("Mischt ein Array an Ort und Stelle. In PowerShell einfacher: $liste | Get-Random -Count $liste.Count", "Shuffles an array in place. Simpler in PowerShell: $list | Get-Random -Count $list.Count"),
        ["Random.GetItems"] = ("Zieht zufällige Elemente (mit Zurücklegen). In PowerShell einfacher: $liste | Get-Random", "Picks random items (with repetition). Simpler in PowerShell: $list | Get-Random"),
        ["DateTime.new"] = ("Datum aus Zahlen: [datetime]::new(2026, 12, 24) – Jahr, Monat, Tag", "Date from numbers: [datetime]::new(2026, 12, 24) – year, month, day"),
        ["StringBuilder.Append"] = ("Text anhängen (schnell bei vielen Teilen)", "Appends text (fast for many parts)"),
        ["TimeSpan.FromSeconds"] = ("Zeitspanne aus Sekunden", "Time span from seconds"),
        ["TimeSpan.FromMinutes"] = ("Zeitspanne aus Minuten", "Time span from minutes"),
        ["TimeSpan.FromHours"] = ("Zeitspanne aus Stunden", "Time span from hours"),
        ["TimeSpan.FromDays"] = ("Zeitspanne aus Tagen", "Time span from days"),
    };
}
