using System.Text.Json;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Knowledge;

public enum QuizKind
{
    /// <summary>"What does the alias gci stand for?"</summary>
    AliasToCommand,
    /// <summary>"Which alias belongs to Get-ChildItem?"</summary>
    CommandToAlias,
    /// <summary>"Which command: lists the files and folders …?"</summary>
    SummaryToCommand,
}

/// <summary>One multiple-choice card. <see cref="Id"/> identifies the card for the learning progress.</summary>
public sealed record QuizQuestion(string Id, QuizKind Kind, string Prompt, IReadOnlyList<string> Options, int CorrectIndex, string Explanation)
{
    public string Correct => Options[CorrectIndex];
}

/// <summary>
/// Learning progress with the Leitner system: a card that was answered correctly moves one box up
/// (asked less often), a wrong answer puts it back into box 0.
/// </summary>
public sealed class QuizProgress
{
    public const int Boxes = 5;
    public Dictionary<string, int> Box { get; set; } = new(StringComparer.Ordinal);
    public int Answered { get; set; }
    public int Correct { get; set; }

    public int BoxOf(string id) => Box.TryGetValue(id, out var b) ? b : 0;

    public void Record(string id, bool correct)
    {
        Answered++;
        if (correct) { Correct++; Box[id] = Math.Min(Boxes - 1, BoxOf(id) + 1); }
        else Box[id] = 0;
    }

    /// <summary>Cards in the top box count as learned.</summary>
    public int Learned => Box.Values.Count(b => b >= Boxes - 1);

    public static string DefaultFile => Path.Combine(DataPaths.UserDataDirectory, "quiz-progress.json");

    public static QuizProgress Load(string? file = null)
    {
        try
        {
            file ??= DefaultFile;
            if (File.Exists(file)) return JsonSerializer.Deserialize<QuizProgress>(File.ReadAllText(file)) ?? new QuizProgress();
        }
        catch { /* a broken file only resets the progress */ }
        return new QuizProgress();
    }

    public void Save(string? file = null)
    {
        file ??= DefaultFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>Builds flash-card questions about commands and aliases from the offline knowledge base.</summary>
public sealed class QuizGenerator
{
    private readonly List<CommandHelp> _commands;
    private readonly List<CommandHelp> _withAliases;
    private readonly Random _random;

    public QuizGenerator(KnowledgeBase? kb = null, Random? random = null)
    {
        kb ??= KnowledgeBase.Default;
        _random = random ?? new Random();
        _commands = kb.Commands.Values
            .Where(c => !string.IsNullOrWhiteSpace(c.Summary.De) || !string.IsNullOrWhiteSpace(c.Summary.En))
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _withAliases = _commands.Where(c => c.Aliases.Count > 0).ToList();
    }

    public int CommandCount => _commands.Count;

    /// <summary>All card ids (for statistics).</summary>
    public IEnumerable<string> CardIds =>
        _withAliases.SelectMany(c => c.Aliases.Select(a => Id(QuizKind.AliasToCommand, a)))
            .Concat(_withAliases.Select(c => Id(QuizKind.CommandToAlias, c.Name)))
            .Concat(_commands.Select(c => Id(QuizKind.SummaryToCommand, c.Name)));

    private static string Id(QuizKind kind, string key) => kind + ":" + key.ToLowerInvariant();

    /// <summary>
    /// The next card. Cards from lower Leitner boxes are picked more often; cards in the same box are random.
    /// </summary>
    public QuizQuestion Next(QuizProgress? progress = null, QuizKind? only = null)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var kind = only ?? (QuizKind)_random.Next(3);
            var q = Build(kind, progress);
            if (q != null) return q;
        }
        return Build(QuizKind.SummaryToCommand, progress) ?? throw new InvalidOperationException("The knowledge base has no commands.");
    }

    public QuizQuestion? Build(QuizKind kind, QuizProgress? progress = null)
    {
        switch (kind)
        {
            case QuizKind.AliasToCommand:
            {
                if (_withAliases.Count < 4) return null;
                var pairs = _withAliases.SelectMany(c => c.Aliases.Select(a => (c, a))).ToList();
                var (cmd, alias) = Pick(pairs, p => Id(kind, p.a), progress);
                var options = WithDistractors(cmd.Name, _commands.Select(c => c.Name));
                return new QuizQuestion(Id(kind, alias), kind,
                    Loc.Pick($"Wofür steht der Alias  {alias} ?", $"What does the alias  {alias}  stand for?"),
                    options, options.IndexOf(cmd.Name), Explain(cmd));
            }
            case QuizKind.CommandToAlias:
            {
                if (_withAliases.Count < 4) return null;
                var cmd = Pick(_withAliases, c => Id(kind, c.Name), progress);
                var right = cmd.Aliases[_random.Next(cmd.Aliases.Count)];
                var mine = new HashSet<string>(cmd.Aliases, StringComparer.OrdinalIgnoreCase);
                var options = WithDistractors(right, _withAliases.Where(c => c != cmd).SelectMany(c => c.Aliases).Where(a => !mine.Contains(a)));
                return new QuizQuestion(Id(kind, cmd.Name), kind,
                    Loc.Pick($"Welcher Alias gehört zu  {cmd.Name} ?", $"Which alias belongs to  {cmd.Name} ?"),
                    options, options.IndexOf(right), Explain(cmd));
            }
            default:
            {
                if (_commands.Count < 4) return null;
                var cmd = Pick(_commands, c => Id(kind, c.Name), progress);
                // Distractors with the same verb or noun are harder and teach more.
                var verb = cmd.Name.Split('-')[0];
                var noun = cmd.Name.Contains('-') ? cmd.Name[(cmd.Name.IndexOf('-') + 1)..] : "";
                var similar = _commands.Where(c => c != cmd && (c.Name.StartsWith(verb + "-", StringComparison.OrdinalIgnoreCase) ||
                                                                (noun.Length > 0 && c.Name.EndsWith("-" + noun, StringComparison.OrdinalIgnoreCase))))
                                       .Select(c => c.Name).ToList();
                var pool = similar.Count >= 3 ? similar : similar.Concat(_commands.Where(c => c != cmd).Select(c => c.Name)).Distinct().ToList();
                var options = WithDistractors(cmd.Name, pool);
                return new QuizQuestion(Id(kind, cmd.Name), kind,
                    Loc.Pick("Welcher Befehl passt zur Beschreibung?\n", "Which command matches the description?\n") + cmd.Summary,
                    options, options.IndexOf(cmd.Name), Explain(cmd));
            }
        }
    }

    private static string Explain(CommandHelp c)
    {
        var aliases = c.Aliases.Count == 0 ? "" : Loc.Pick("  Aliase: ", "  Aliases: ") + string.Join(", ", c.Aliases);
        return c.Name + " – " + c.Summary + aliases;
    }

    private T Pick<T>(IReadOnlyList<T> items, Func<T, string> id, QuizProgress? progress)
    {
        if (progress == null) return items[_random.Next(items.Count)];
        // Weight 2^(Boxes-1-box): box 0 is picked 16 times as often as the top box.
        var weights = items.Select(i => 1 << (QuizProgress.Boxes - 1 - progress.BoxOf(id(i)))).ToArray();
        var total = weights.Sum();
        var r = _random.Next(total);
        for (int i = 0; i < items.Count; i++)
        {
            r -= weights[i];
            if (r < 0) return items[i];
        }
        return items[^1];
    }

    private List<string> WithDistractors(string correct, IEnumerable<string> pool)
    {
        var others = pool.Where(p => !string.Equals(p, correct, StringComparison.OrdinalIgnoreCase))
                         .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(_ => _random.Next()).Take(3).ToList();
        others.Insert(_random.Next(others.Count + 1), correct);
        return others;
    }
}
