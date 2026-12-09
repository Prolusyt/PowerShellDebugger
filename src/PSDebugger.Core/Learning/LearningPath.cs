using System.Text.Json;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Learning;

/// <summary>One lesson of the learning path: topics to read, examples to look at, exercises to solve.</summary>
public sealed class LearningLesson
{
    public string Id { get; set; } = "";
    public LocText Title { get; set; } = LocText.Empty;
    public LocText Goal { get; set; } = LocText.Empty;
    /// <summary>Knowledge base topic ids.</summary>
    public List<string> Topics { get; set; } = new();
    /// <summary>Example ids (folders) to look at.</summary>
    public List<string> Examples { get; set; } = new();
    /// <summary>"exampleId/File_Fehler1.ps1" – broken example files that are checked like exercises.</summary>
    public List<string> Exercises { get; set; } = new();
}

/// <summary>How far one lesson is.</summary>
public sealed record LessonStatus(LearningLesson Lesson, int TopicsRead, int ExercisesSolved)
{
    public int TopicsTotal => Lesson.Topics.Count;
    public int ExercisesTotal => Lesson.Exercises.Count;
    public int Steps => TopicsTotal + ExercisesTotal;
    public int StepsDone => TopicsRead + ExercisesSolved;
    public bool Done => StepsDone >= Steps;
    public int Percent => Steps == 0 ? 100 : StepsDone * 100 / Steps;
}

/// <summary>
/// The learning path (data/Learning/path.json): lessons in a sensible order that point to topics of
/// the offline reference and to exercises from the bundled examples. Progress is kept only on this PC
/// (read topics and solved exercises in the settings file).
/// </summary>
public sealed class LearningPath
{
    public int SchemaVersion { get; set; }
    public LocText Title { get; set; } = LocText.Empty;
    public List<LearningLesson> Lessons { get; set; } = new();

    public static string DefaultFile => Path.Combine(DataPaths.LearningDirectory, "path.json");

    private static LearningPath? _default;
    public static LearningPath Default => _default ??= Load();

    public static LearningPath Load(string? file = null)
    {
        file ??= DefaultFile;
        if (!File.Exists(file)) return new LearningPath();
        return JsonSerializer.Deserialize<LearningPath>(File.ReadAllText(file), KnowledgeBase.JsonOptions) ?? new LearningPath();
    }

    public LessonStatus Status(LearningLesson lesson, ICollection<string> readTopics, ICollection<string> solvedExercises) =>
        new(lesson,
            lesson.Topics.Count(t => readTopics.Contains(t, StringComparer.OrdinalIgnoreCase)),
            lesson.Exercises.Count(x => solvedExercises.Contains(x, StringComparer.OrdinalIgnoreCase)));

    /// <summary>The first lesson that is not done yet (null = everything done).</summary>
    public LearningLesson? NextLesson(ICollection<string> readTopics, ICollection<string> solvedExercises) =>
        Lessons.FirstOrDefault(l => !Status(l, readTopics, solvedExercises).Done);

    /// <summary>Finds an exercise "exampleId/File.ps1" in the catalog.</summary>
    public static ExampleFileEntry? FindExercise(ExampleCatalog catalog, string key)
    {
        var slash = key.IndexOf('/');
        if (slash <= 0) return null;
        var id = key[..slash]; var file = key[(slash + 1)..];
        return catalog.Files.FirstOrDefault(f => string.Equals(f.Example.Id, id, StringComparison.OrdinalIgnoreCase)
                                              && string.Equals(f.File, file, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Problems in the path file (unknown topics, missing exercises, duplicates). Empty = fine.</summary>
    public List<string> Validate(KnowledgeBase kb, ExampleCatalog catalog)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Lessons.Count == 0) problems.Add("no lessons");
        foreach (var l in Lessons)
        {
            if (string.IsNullOrWhiteSpace(l.Id) || !ids.Add(l.Id)) problems.Add($"lesson id '{l.Id}' empty or duplicate");
            if (string.IsNullOrWhiteSpace(l.Title.De) || string.IsNullOrWhiteSpace(l.Title.En)) problems.Add($"{l.Id}: title needs de and en");
            if (l.Topics.Count == 0) problems.Add($"{l.Id}: no topics");
            foreach (var t in l.Topics)
                if (kb.GetTopic(t) == null) problems.Add($"{l.Id}: unknown topic '{t}'");
            foreach (var e in l.Examples)
                if (!catalog.Examples.Any(x => string.Equals(x.Id, e, StringComparison.OrdinalIgnoreCase))) problems.Add($"{l.Id}: unknown example '{e}'");
            foreach (var x in l.Exercises)
            {
                var f = FindExercise(catalog, x);
                if (f == null) problems.Add($"{l.Id}: exercise '{x}' not found");
                else if (!ExerciseChecker.IsExercise(f)) problems.Add($"{l.Id}: '{x}' is not an exercise (no expected mistakes)");
            }
        }
        return problems;
    }
}
