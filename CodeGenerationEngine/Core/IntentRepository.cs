using System.Text.Json;
using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Core;

public static class IntentRepository
{
    private static readonly object LockObject = new();

    private static readonly string FilePath =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "intents.json");

    private static List<IntentRule>? _cache;

    /// <remarks>
    /// The file is shared by every copy of the CLI started from the same folder, and this rewrites
    /// it on each start - so a second copy started while the first held it died on an unhandled
    /// IOException before it printed a prompt. The rules are in memory either way; failing to read
    /// or rewrite the file now costs only that write.
    /// </remarks>
    public static void Initialize()
    {
        lock (LockObject)
        {
            try
            {
                _cache = ReadFile(FilePath, out var rebuilt);
                if (rebuilt)
                {
                    _rebuildNotice =
                        $"intents.json was written by an older version and was rebuilt; the old file is {FilePath}.bak.";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another copy has the file. The defaults are what it would hold anyway.
                _cache = GetDefaultRules();
            }

            try
            {
                SaveInternal();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Rewritten by whichever copy holds it; nothing here depends on this write.
            }
        }
    }

    private static string? _rebuildNotice;

    /// <summary>
    /// The one-time message that <see cref="Initialize"/> replaced an untrusted intents.json, or
    /// null. Cleared by the read, so the user is told once.
    /// </summary>
    public static string? TakeRebuildNotice()
    {
        lock (LockObject)
        {
            var notice = _rebuildNotice;
            _rebuildNotice = null;
            return notice;
        }
    }

    /// <summary>
    /// Reads the rules in <paramref name="filePath"/> and merges the built-in rules into them. A
    /// row whose intent is a name the enum no longer declares is skipped. A file that holds an
    /// intent as a number - or that is not readable JSON - cannot be trusted, because the enum
    /// order that number belonged to is unknown: it is copied to <c>.bak</c> and the built-in rules
    /// are returned alone, with <paramref name="rebuilt"/> set. A missing file gives the built-in
    /// rules. Nothing is written except that backup.
    /// </summary>
    public static List<IntentRule> ReadFile(string filePath, out bool rebuilt)
    {
        rebuilt = false;

        if (!File.Exists(filePath))
            return GetDefaultRules();

        var json = File.ReadAllText(filePath);
        var stored = ParseNamedRules(json);

        if (stored == null)
        {
            File.Copy(filePath, filePath + ".bak", overwrite: true);
            rebuilt = true;
            return GetDefaultRules();
        }

        foreach (var rule in GetDefaultRules())
            Merge(stored, rule);

        return stored;
    }

    /// <summary>Writes <paramref name="rules"/> to <paramref name="filePath"/>, intents by name.</summary>
    public static void WriteFile(string filePath, IEnumerable<IntentRule> rules)
        => File.WriteAllText(filePath, JsonSerializer.Serialize(rules.ToList(), IntentJson.Options));

    /// <summary>The rows with a declared intent name, or null when the file cannot be trusted.</summary>
    private static List<IntentRule>? ParseNamedRules(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return null;

            var rules = new List<IntentRule>();
            foreach (var row in document.RootElement.EnumerateArray())
            {
                switch (IntentJson.Classify(row))
                {
                    case IntentJson.Stored.Number:
                        return null;
                    case IntentJson.Stored.Name:
                        try
                        {
                            if (row.Deserialize<IntentRule>(IntentJson.Options) is { } rule)
                                rules.Add(rule);
                        }
                        catch (JsonException)
                        {
                            // A malformed row costs that row only.
                        }

                        break;
                }
            }

            return rules;
        }
    }

    public static IReadOnlyList<IntentRule> GetAll()
    {
        lock (LockObject)
        {
            if (_cache == null)
            {
                LoadCache();
            }

            return _cache!;
        }
    }

    public static IntentRule? Find(IntentType intent)
    {
        return GetAll().FirstOrDefault(x => x.Intent == intent);
    }

    public static bool Exists(IntentType intent)
    {
        return Find(intent) != null;
    }

    public static void AddOrUpdate(IntentRule rule)
    {
        lock (LockObject)
        {
            _cache ??= [];
            Merge(_cache, rule);
        }
    }

    private static void Merge(List<IntentRule> rules, IntentRule rule)
    {
        var existing = rules.FirstOrDefault(x => x.Intent == rule.Intent);

        if (existing == null)
        {
            rules.Add(rule);
            return;
        }

        existing.Priority = rule.Priority;

        existing.Actions = existing.Actions
            .Union(rule.Actions, StringComparer.OrdinalIgnoreCase)
            .ToList();

        existing.Targets = existing.Targets
            .Union(rule.Targets, StringComparer.OrdinalIgnoreCase)
            .ToList();

        existing.Keywords = existing.Keywords
            .Union(rule.Keywords, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool Remove(IntentType intent)
    {
        lock (LockObject)
        {
            if (_cache == null)
            {
                LoadCache();
            }

            var removed =
                _cache!.RemoveAll(x => x.Intent == intent);

            if (removed > 0)
            {
                SaveInternal();
            }

            return removed > 0;
        }
    }

    public static void Reload()
    {
        lock (LockObject)
        {
            _cache = null;
            LoadCache();
        }
    }

    public static void Save(IEnumerable<IntentRule> rules)
    {
        lock (LockObject)
        {
            _cache = rules.ToList();
            SaveInternal();
        }
    }

    /// <summary>Reads the file the way <see cref="Initialize"/> does, without rewriting it.</summary>
    private static void LoadCache()
    {
        _cache = ReadFile(FilePath, out _);
    }

    private static void SaveInternal() => WriteFile(FilePath, _cache ?? []);

    private static List<IntentRule> GetDefaultRules()
    {
        return
        [
            // =====================================================
            // HELP
            // =====================================================

            new()
        {
            Intent = IntentType.Help,
            Priority = 100,
            Actions = ["help"],
            Targets = ["help"]
        },

        // =====================================================
        // PROJECTS
        // =====================================================

        new()
        {
            Intent = IntentType.ListProjects,
            Priority = 90,
            Actions = ["list", "show", "display", "view"],
            Targets = ["project", "projects"]
        },

        new()
        {
            Intent = IntentType.UseProject,
            Priority = 100,
            Actions = ["use", "select", "switch", "open", "activate"],
            Targets = ["project"]
        },

        new()
        {
            Intent = IntentType.CurrentProject,
            Priority = 100,
            Actions = ["current", "active", "selected"],
            Targets = ["project"]
        },

        new()
        {
            Intent = IntentType.CreateProject,
            Priority = 100,
            Actions = ["create", "new", "generate"],
            Targets =
            [
                "project",
                "console project",
                "webapi project",
                "class library",
                "worker service",
                "blazor project",
                "wpf project"
            ]
        },

        // =====================================================
        // CLASSES
        // =====================================================

        new()
        {
            Intent = IntentType.CreateClass,
            Priority = 100,
            Actions = ["create", "add", "generate"],
            Targets = ["class"]
        },

        new()
        {
            Intent = IntentType.ClassInherit,
            Priority = 90,
            Actions = ["inherit", "extend", "derive"],
            Targets = ["class"]
        },

        new()
        {
            Intent = IntentType.ShowClass,
            Priority = 90,
            Actions = ["show", "view", "display", "open"],
            Targets = ["class"]
        },

        new()
        {
            Intent = IntentType.ListClasses,
            Priority = 90,
            Actions = ["list", "show", "display"],
            Targets = ["classes"]
        },

        new()
        {
            Intent = IntentType.ListClassesInProject,
            Priority = 95,
            Actions = ["list", "show", "display"],
            Targets = ["classes in"]
        },

        new()
        {
            Intent = IntentType.DeleteClass,
            Priority = 100,
            Actions = ["delete", "remove"],
            Targets = ["class"]
        },

        new()
        {
            Intent = IntentType.RestoreClass,
            Priority = 100,
            Actions = ["restore", "recover"],
            Targets = ["class"]
        },

        new()
        {
            Intent = IntentType.RestoreLastClass,
            Priority = 100,
            Actions = ["restore"],
            Targets = ["last class"]
        },

        new()
        {
            Intent = IntentType.ListDeletedClasses,
            Priority = 90,
            Actions = ["list", "show"],
            Targets = ["deleted classes"]
        },

        new()
        {
            Intent = IntentType.RenameClass,
            Priority = 100,
            Actions = ["rename"],
            Targets = ["class"]
        },

        // =====================================================
        // PROPERTIES
        // =====================================================

        new()
        {
            Intent = IntentType.CreateProperty,
            Priority = 100,
            Actions = ["add", "create"],
            Targets = ["property"]
        },

        new()
        {
            Intent = IntentType.ListProperties,
            Priority = 90,
            Actions = ["list", "show"],
            Targets = ["properties"]
        },

        new()
        {
            Intent = IntentType.DeleteProperty,
            Priority = 100,
            Actions = ["delete", "remove"],
            Targets = ["property"]
        },

        new()
        {
            Intent = IntentType.RenameProperty,
            Priority = 100,
            Actions = ["rename"],
            Targets = ["property"]
        },

        // =====================================================
        // METHODS
        // =====================================================

        new()
        {
            Intent = IntentType.CreateMethod,
            Priority = 90,
            Actions = ["add", "create", "generate"],
            Targets = ["method"]
        },

        new()
        {
            Intent = IntentType.ListMethods,
            Priority = 90,
            Actions = ["list", "show"],
            Targets = ["methods"]
        },

        // =====================================================
        // ARCHITECTURE
        // =====================================================

        new()
        {
            Intent = IntentType.CreateService,
            Priority = 100,
            Actions = ["create", "generate"],
            Targets = ["service"]
        },

        new()
        {
            Intent = IntentType.CreateRepository,
            Priority = 100,
            Actions = ["create", "generate"],
            Targets = ["repository"]
        },

        new()
        {
            Intent = IntentType.CreateInterface,
            Priority = 100,
            Actions = ["create", "generate"],
            Targets = ["interface"]
        },

        new()
        {
            Intent = IntentType.CreateController,
            Priority = 100,
            Actions = ["create", "generate"],
            Targets = ["controller"]
        },

        new()
        {
            Intent = IntentType.CreateApi,
            Priority = 100,
            Actions = ["create", "generate"],
            Targets = ["api", "endpoint"]
        },

        // =====================================================
        // ANALYSIS
        // =====================================================

        new()
        {
            Intent = IntentType.AnalyzeProject,
            Priority = 90,
            Actions = ["analyze"],
            Targets = ["project"]
        },

        new()
        {
            Intent = IntentType.AnalyzeClass,
            Priority = 90,
            Actions = ["analyze"],
            Targets = ["class"]
        },

        // =====================================================
        // VALIDATION
        // =====================================================

        new()
        {
            Intent = IntentType.ValidateProject,
            Priority = 90,
            Actions = ["validate"],
            Targets = ["project"]
        },

        // =====================================================
        // DOCUMENTATION
        // =====================================================

        new()
        {
            Intent = IntentType.GenerateDocumentation,
            Priority = 90,
            Actions = ["generate"],
            Targets =
            [
                "documentation",
                "design document",
                "project report"
            ]
        },

        new()
        {
            Intent = IntentType.GenerateDesignDocument,
            Priority = 90,
            Actions = ["generate"],
            Targets =
            [
                "design document",
                "architecture document",
                "technical document"            ]
        }

        ];
    }
}
