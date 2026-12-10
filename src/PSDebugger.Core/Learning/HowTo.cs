using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Learning;

public enum HowToSource { Recipe, Reference, CheatSheet }

/// <summary>A code snippet answering a "how do I …?" question.</summary>
public sealed class HowToRecipe
{
    public string Id { get; set; } = "";
    public LocText Title { get; set; } = LocText.Empty;
    public List<string> Keywords { get; set; } = new();
    public string Code { get; set; } = "";
    public LocText Explanation { get; set; } = LocText.Empty;
    /// <summary>Knowledge base topic with more details (optional).</summary>
    public string? Topic { get; set; }
    [JsonIgnore] public HowToSource Source { get; set; } = HowToSource.Recipe;
    [JsonIgnore] internal HashSet<string> TitleTerms { get; set; } = new();
    [JsonIgnore] internal HashSet<string> KeywordTerms { get; set; } = new();
    [JsonIgnore] internal HashSet<string> TextTerms { get; set; } = new();
}

public sealed record HowToHit(HowToRecipe Recipe, double Score);

/// <summary>
/// Offline "Wie mache ich …?" search: finds code snippets for a task written in plain German or
/// English ("Dateien größer als 1 MB", "csv einlesen") in the curated recipes (data/Learning/howto.json),
/// the examples of the reference and the cheat sheet. Umlauts, plural forms and common synonyms
/// are normalized, so "Datei", "Dateien" and "files" find the same snippets.
/// </summary>
public sealed class HowToIndex
{
    public List<HowToRecipe> Recipes { get; } = new();
    public List<string> LoadErrors { get; } = new();

    private static HowToIndex? _default;
    private static readonly object Sync = new();

    public static HowToIndex Default
    {
        get { lock (Sync) return _default ??= Load(); }
    }

    public static string RecipeFile(string? learningDirectory = null) => Path.Combine(learningDirectory ?? DataPaths.LearningDirectory, "howto.json");

    public static HowToIndex Load(string? learningDirectory = null, KnowledgeBase? kb = null, bool includeReference = true)
    {
        var index = new HowToIndex();
        var file = RecipeFile(learningDirectory);
        try
        {
            if (File.Exists(file))
            {
                var doc = JsonSerializer.Deserialize<RecipeFileModel>(File.ReadAllText(file, Encoding.UTF8), KnowledgeBase.JsonOptions);
                foreach (var r in doc?.Recipes ?? new()) { r.Source = HowToSource.Recipe; index.Recipes.Add(r); }
            }
            else index.LoadErrors.Add("missing: " + file);
        }
        catch (Exception ex) { index.LoadErrors.Add(file + ": " + ex.Message); }

        if (includeReference)
        {
            kb ??= KnowledgeBase.Default;
            foreach (var t in kb.Topics.Values)
            {
                var examples = new List<KbExample>();
                if (t.Example != null) examples.Add(t.Example);
                examples.AddRange(t.MoreExamples);
                int n = 0;
                foreach (var e in examples)
                {
                    if (string.IsNullOrWhiteSpace(e.Code)) continue;
                    index.Recipes.Add(new HowToRecipe
                    {
                        Id = "kb:" + t.Id + ":" + n++,
                        Title = string.IsNullOrWhiteSpace(e.Explanation.De) ? t.Title : new LocText(FirstSentence(e.Explanation.De), FirstSentence(e.Explanation.En)),
                        Keywords = t.Keywords.Concat(new[] { t.Title.De, t.Title.En }).ToList(),
                        Code = e.Code,
                        Explanation = new LocText(t.Title.De + ": " + e.Explanation.De, t.Title.En + ": " + e.Explanation.En),
                        Topic = t.Id,
                        Source = HowToSource.Reference,
                    });
                }
            }
            int c = 0;
            foreach (var (code, de, en) in Export.CheatSheet.Entries)
            {
                index.Recipes.Add(new HowToRecipe
                {
                    Id = "cheat:" + c++,
                    Title = new LocText(FirstSentence(de), FirstSentence(en)),
                    Code = code,
                    Explanation = new LocText(de, en),
                    Source = HowToSource.CheatSheet,
                });
            }
        }
        foreach (var r in index.Recipes) Prepare(r);
        return index;
    }

    private static string FirstSentence(string s)
    {
        s = (s ?? "").Trim();
        int i = s.IndexOf(". ", StringComparison.Ordinal);
        if (i > 0 && i < 120) return s[..(i + 1)];
        return s.Length > 120 ? s[..117] + "…" : s;
    }

    private static void Prepare(HowToRecipe r)
    {
        r.TitleTerms = Terms(r.Title.De + " " + r.Title.En);
        r.KeywordTerms = Terms(string.Join(" ", r.Keywords));
        r.TextTerms = Terms(r.Explanation.De + " " + r.Explanation.En + " " + r.Code);
    }

    /// <summary>Searches the snippets. The best matches come first; curated recipes rank before reference examples.</summary>
    public List<HowToHit> Search(string query, int max = 30)
    {
        var terms = Terms(query);
        if (terms.Count == 0)
            return Recipes.Where(r => r.Source == HowToSource.Recipe).Take(max).Select(r => new HowToHit(r, 0)).ToList();
        var hits = new List<HowToHit>();
        foreach (var r in Recipes)
        {
            double score = 0;
            int matched = 0;
            foreach (var t in terms)
            {
                double s = 0;
                if (r.TitleTerms.Contains(t)) s = 10;
                else if (r.KeywordTerms.Contains(t)) s = 8;
                else if (r.TextTerms.Contains(t)) s = 3;
                else if (t.Length >= 4 && (HasPrefix(r.TitleTerms, t) || HasPrefix(r.KeywordTerms, t))) s = 4;
                else if (t.Length >= 4 && HasPrefix(r.TextTerms, t)) s = 1.5;
                if (s > 0) matched++;
                score += s;
            }
            if (matched == 0) continue;
            double coverage = (double)matched / terms.Count;
            if (terms.Count >= 2 && coverage < 0.5) continue;
            score *= coverage * coverage;
            score *= r.Source switch { HowToSource.Recipe => 1.6, HowToSource.Reference => 1.0, _ => 0.8 };
            hits.Add(new HowToHit(r, score));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Recipe.Source).ThenBy(h => h.Recipe.Code.Length).Take(max).ToList();
    }

    private static bool HasPrefix(HashSet<string> set, string prefix)
    {
        foreach (var s in set) if (s.Length > prefix.Length && s.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    // ---- normalization ----

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "wie", "mache", "mach", "machen", "ich", "man", "kann", "koennen", "will", "moechte", "soll", "eine", "einen", "einem", "einer", "ein", "der",
        "die", "das", "den", "dem", "des", "mit", "von", "vom", "fuer", "und", "oder", "als", "auf", "aus", "zu", "zum", "zur", "im", "in", "an", "am",
        "ist", "sind", "alles", "es", "sie", "er", "mir", "mich", "mein", "meine", "alle", "allen", "jede", "jeden", "jedes", "was", "wo", "welche", "welcher",
        "dann", "noch", "nur", "auch", "bitte", "einfach", "per", "how", "do", "does", "can", "to", "the", "a", "an", "of", "for", "with", "and",
        "or", "in", "on", "my", "all", "each", "every", "i", "is", "are", "that", "which", "what", "from", "by", "into", "it", "be", "than", "then",
    };

    /// <summary>Groups of words with the same meaning; every word is replaced by the first one of its group.</summary>
    private static readonly string[][] Synonyms =
    {
        new[] { "datei", "file", "dokument", "document" },
        new[] { "ordner", "verzeichnis", "folder", "directory", "dir", "unterordner", "subfolder" },
        new[] { "groesser", "gross", "bigger", "larger", "greater", "big", "large", "mehr", "more", "ueber", "over", "gt", "huge" },
        new[] { "kleiner", "klein", "smaller", "small", "less", "weniger", "unter", "under", "lt" },
        new[] { "size", "length", "laenge", "mb", "kb", "gb", "byte", "bytes" },
        new[] { "alt", "aelter", "older", "old" },
        new[] { "neu", "neuer", "newer", "new", "neuest", "latest", "juengst" },
        new[] { "loesch", "entfern", "delete", "remove", "del", "rm" },
        new[] { "kopier", "copy", "dupliz" },
        new[] { "verschieb", "move", "mv" },
        new[] { "umbenenn", "rename", "nenn" },
        new[] { "erstell", "anleg", "create", "make", "erzeug", "generat", "generate" },
        new[] { "such", "find", "search", "finden", "durchsuch" },
        new[] { "filter", "where", "nur", "bestimmt" },
        new[] { "sortier", "sort", "reihenfolg" },
        new[] { "zaehl", "count", "anzahl", "number", "wieviel", "many" },
        new[] { "summ", "sum", "total", "gesamt", "addier" },
        new[] { "durchschnitt", "average", "mittelwert", "avg", "mean" },
        new[] { "les", "einles", "read", "import", "lad", "load", "oeffn", "open" },
        new[] { "schreib", "write", "speicher", "save", "export", "ausgeb", "output" },
        new[] { "anhaeng", "append", "hinzufueg", "add", "ergaenz" },
        new[] { "zeig", "show", "anzeig", "display", "auflist", "print", "ausgab" },
        new[] { "inhalt", "content", "text", "zeil", "line" },
        new[] { "csv", "tabell", "table", "excel" },
        new[] { "json" },
        new[] { "xml" },
        new[] { "dienst", "service" },
        new[] { "prozess", "process", "programm", "task", "anwendung", "app" },
        new[] { "benutzer", "user", "nutzer", "konto", "account" },
        new[] { "rechner", "computer", "pc", "host", "maschin" },
        new[] { "datum", "date", "tag", "day", "zeit", "time", "heut", "today", "gestern" },
        new[] { "endung", "erweiter", "extension", "typ", "type", "art" },
        new[] { "nam", "name", "dateinam" },
        new[] { "eingab", "input", "frag", "ask", "abfrag", "prompt" },
        new[] { "zahl", "nummer", "number", "integer", "int", "ziffer" },
        new[] { "wiederhol", "schleif", "loop", "repeat", "durchlauf", "iterat" },
        new[] { "fehler", "error", "exception", "abfang", "catch" },
        new[] { "pruef", "test", "check", "kontroll", "existier", "exist", "vorhand" },
        new[] { "pfad", "path" },
        new[] { "leer", "empty" },
        new[] { "doppelt", "duplikat", "duplicate", "gleich", "identisch", "same" },
        new[] { "rekursiv", "recursive", "recurse", "unterordn" },
        new[] { "versteckt", "hidden" },
        new[] { "log", "protokoll", "logdatei", "logfil" },
        new[] { "funktion", "function" },
        new[] { "parameter", "param", "argument" },
        new[] { "variabl", "variable" },
        new[] { "array", "liste", "list", "feld", "sammlung" },
        new[] { "hashtabl", "hashtable", "dictionary", "woerterbuch" },
        new[] { "ersetz", "replac", "austausch" },
        new[] { "teil", "split", "trenn", "aufteil" },
        new[] { "verbind", "join", "zusammenfueg", "merg", "kombinier" },
        new[] { "gross", "upper", "grossbuchstab" },
        new[] { "registry", "registrierung", "regedit" },
        new[] { "netzwerk", "network", "ping", "erreichbar", "ip" },
        new[] { "speicherplatz", "festplatt", "disk", "laufwerk", "drive", "platt" },
        new[] { "hash", "pruefsumm", "checksum" },
        new[] { "zip", "komprimier", "compress", "archiv", "archive", "entpack", "extract" },
        new[] { "warten", "wart", "wait", "pause", "sleep" },
        new[] { "zufall", "random", "zufaellig" },
        new[] { "html", "bericht", "report" },
        new[] { "monat", "month", "jahr", "year" },
        new[] { "erste", "first", "top", "oberst" },
        new[] { "letzt", "last", "end", "ende", "tail" },
    };

    private static readonly Dictionary<string, string> SynonymMap = BuildSynonyms();

    private static Dictionary<string, string> BuildSynonyms()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in Synonyms)
        {
            var canon = Stem(group[0]);
            foreach (var w in group) map.TryAdd(Stem(Fold(w)), canon);
        }
        return map;
    }

    /// <summary>Lowercase, umlauts folded (ä → ae, ß → ss), accents removed.</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var ch in (s ?? "").ToLowerInvariant())
        {
            switch (ch)
            {
                case 'ä': sb.Append("ae"); break;
                case 'ö': sb.Append("oe"); break;
                case 'ü': sb.Append("ue"); break;
                case 'ß': sb.Append("ss"); break;
                default: sb.Append(ch); break;
            }
        }
        var decomposed = sb.ToString().Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }

    /// <summary>Very light stemming for German and English (plural and common endings).</summary>
    public static string Stem(string w)
    {
        if (w.Length <= 3 || w.Any(char.IsDigit)) return w;
        foreach (var suffix in new[] { "ungen", "ung", "ern", "en", "er", "es", "e", "n", "s", "ing", "ed" })
        {
            if (w.Length - suffix.Length >= 3 && w.EndsWith(suffix, StringComparison.Ordinal))
                return w[..^suffix.Length];
        }
        return w;
    }

    /// <summary>Normalized search terms of a text (stop words removed, synonyms unified).</summary>
    public static HashSet<string> Terms(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var folded = Fold(text ?? "");
        var sb = new StringBuilder();
        void Flush()
        {
            if (sb.Length == 0) return;
            var w = sb.ToString();
            sb.Clear();
            if (StopWords.Contains(w)) return;
            // "1mb" → "1", "mb"
            int split = 0;
            while (split < w.Length && char.IsDigit(w[split])) split++;
            if (split > 0 && split < w.Length) { Add(w[..split]); Add(w[split..]); }
            else Add(w);
        }
        void Add(string w)
        {
            if (w.Length == 0 || StopWords.Contains(w)) return;
            var stem = Stem(w);
            set.Add(SynonymMap.TryGetValue(stem, out var canon) ? canon : SynonymMap.TryGetValue(w, out canon) ? canon : stem);
        }
        foreach (var ch in folded)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else Flush();
        }
        Flush();
        return set;
    }

    private sealed class RecipeFileModel
    {
        public int SchemaVersion { get; set; }
        public List<HowToRecipe> Recipes { get; set; } = new();
    }
}
