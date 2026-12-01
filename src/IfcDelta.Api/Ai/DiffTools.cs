using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using IfcDelta.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace IfcDelta.Api.Ai;

/// <summary>What a tool call produced: compact JSON for the model, a one-line summary for the UI, and the GlobalIds it showed.</summary>
public sealed record ToolOutcome(string Json, string Summary, IReadOnlyCollection<string> GlobalIds);

/// <summary>Bad arguments from the model. Reported back to it as a tool result, never as a server error.</summary>
public sealed class ToolArgumentException(string message) : Exception(message);

/// <summary>
/// The read-only tools the model may call. Every query is a fixed, parameterised EF Core query scoped to
/// <paramref name="run"/>; the model never supplies the diff id, SQL or table names (ADR 0004).
/// </summary>
public sealed class DiffTools(AppDbContext db, DiffRun run)
{
    /// <summary>~1,500 tokens: keeps each result inside the free tier's tokens-per-minute budget.</summary>
    public const int MaxResultChars = 6000;

    public const int MaxListLimit = 25;

    private const int MaxGroups = 30;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private const string Filters = """
        "changeType": { "type": "string", "enum": ["Added", "Removed", "Modified"] },
        "ifcClass": { "type": "string", "description": "IFC class or class prefix, e.g. IfcDoor; IfcWall also matches IfcWallStandardCase. Case-insensitive." },
        "storey": { "type": "string", "description": "Storey name as listed by get_diff_summary, or '(none)'." },
        "text": { "type": "string", "description": "Part of an element name or GlobalId." },
        "changedField": { "type": "string", "description": "Part of a changed field's name, e.g. FireRating, ThermalTransmittance, Name, Location. Only Modified elements have changed fields." },
        "property": { "type": "string", "description": "Part of a property name the element has in either version (e.g. FireRating), changed or not." },
        "value": { "type": "string", "description": "Part of that property's value, e.g. EI60. Needs 'property'." }
        """;

    public static IReadOnlyList<AITool> Declarations { get; } =
    [
        Declare("get_diff_summary",
            "Overview of this diff: the two versions, counts per change type, per IFC class and per storey, and storey names.",
            """{ "type": "object", "properties": {} }"""),
        Declare("find_changes",
            "List changed elements matching all given filters (each optional), in report order. Returns the total and a page of items with their changed field names; with changedField, also those fields' before/after values.",
            $$"""{ "type": "object", "properties": { {{Filters}}, "limit": { "type": "integer", "description": "Page size, 1-25 (default 10; larger values are capped)." }, "offset": { "type": "integer", "description": "Items to skip, for the next page." } } }"""),
        Declare("count_changes",
            "Count changed elements matching the filters, grouped by changeType, ifcClass, storey or changedField (largest groups first).",
            $$"""{ "type": "object", "properties": { "groupBy": { "type": "string", "enum": ["changeType", "ifcClass", "storey", "changedField"] }, {{Filters}} }, "required": ["groupBy"] }"""),
        Declare("get_element_changes",
            "One changed element in detail: every changed field with its value before and after, and its location (metres) in both versions. For an added or removed element, also all its properties (as in the version where it exists).",
            """{ "type": "object", "properties": { "globalId": { "type": "string", "description": "Exact GlobalId (22 characters)." } }, "required": ["globalId"] }"""),
    ];

    private static AIFunctionDeclaration Declare(string name, string description, string schema) =>
        AIFunctionFactory.CreateDeclaration(name, description, JsonDocument.Parse(schema).RootElement.Clone());

    public async Task<ToolOutcome> InvokeAsync(string name, IDictionary<string, object?>? arguments, CancellationToken ct)
    {
        var args = new ToolArgs(arguments);
        try
        {
            return name switch
            {
                "get_diff_summary" => await SummaryAsync(ct),
                "find_changes" => await FindAsync(args, ct),
                "count_changes" => await CountAsync(args, ct),
                "get_element_changes" => await ElementAsync(args, ct),
                _ => Error($"Unknown tool '{name}'. Use get_diff_summary, find_changes, count_changes or get_element_changes."),
            };
        }
        catch (ToolArgumentException ex)
        {
            return Error(ex.Message);
        }
    }

    // ---------- tools ----------

    private async Task<ToolOutcome> SummaryAsync(CancellationToken ct)
    {
        var versions = await db.Versions.AsNoTracking()
            .Where(v => v.Id == run.FromVersionId || v.Id == run.ToVersionId)
            .Select(v => new { v.Id, v.Label, v.FileName, v.ElementCount })
            .ToListAsync(ct);
        var rows = await db.DiffItems.AsNoTracking().Where(i => i.DiffRunId == run.Id)
            .Select(i => new { i.ChangeType, i.IfcClass, i.Storey }).ToListAsync(ct);

        object Version(Guid id) => versions.Where(v => v.Id == id)
            .Select(v => new { label = v.Label, file = v.FileName, elements = v.ElementCount }).FirstOrDefault()!;

        object Counts<TKey>(IEnumerable<IGrouping<TKey, ChangeType>> groups, string keyName) => groups
            .Select(g => new Dictionary<string, object?>
            {
                [keyName] = g.Key,
                ["added"] = g.Count(t => t == ChangeType.Added),
                ["removed"] = g.Count(t => t == ChangeType.Removed),
                ["modified"] = g.Count(t => t == ChangeType.Modified),
            })
            .OrderByDescending(d => (int)d["added"]! + (int)d["removed"]! + (int)d["modified"]!)
            .Take(MaxGroups)
            .ToList();

        var result = new
        {
            from = Version(run.FromVersionId),
            to = Version(run.ToVersionId),
            counts = new { added = run.Added, removed = run.Removed, modified = run.Modified, unchanged = run.Unchanged },
            byClass = Counts(rows.GroupBy(r => r.IfcClass, r => r.ChangeType), "ifcClass"),
            byStorey = Counts(rows.GroupBy(r => r.Storey ?? ApiEndpoints.NoStorey, r => r.ChangeType), "storey"),
            warnings = run.Warnings.Count == 0 ? null : run.Warnings.Take(5).ToList(),
        };
        return new ToolOutcome(Serialize(result), $"{run.Added} added, {run.Removed} removed, {run.Modified} modified", []);
    }

    private async Task<ToolOutcome> FindAsync(ToolArgs args, CancellationToken ct)
    {
        var filter = ChangeFilter.From(args);
        var items = await QueryAsync(filter, ct);
        var limit = args.Int("limit", 1, MaxListLimit, 10);
        var offset = args.Int("offset", 0, int.MaxValue, 0);
        var page = items.Skip(offset).Take(limit).ToList();

        // Shrink the page until it fits the size budget (long names / many fields).
        string json;
        var truncated = false;
        while (true)
        {
            json = Serialize(new
            {
                total = items.Count,
                offset,
                items = page.Select(i => Brief(i, filter.ChangedField)),
                truncated = truncated || offset + page.Count < items.Count ? true : (bool?)null,
                hint = items.Count == 0 ? NoMatchHint(filter) : null,
            });
            if (json.Length <= MaxResultChars || page.Count <= 1)
            {
                break;
            }

            page = page.Take(page.Count / 2).ToList();
            truncated = true;
        }

        return new ToolOutcome(json, $"{items.Count} match(es), showing {page.Count}", page.ConvertAll(i => i.GlobalId));
    }

    /// <summary>
    /// Nudges the model to widen a search that found nothing instead of answering "no changes" (seen in the evals:
    /// a search for the text "floor slab" missed the element named "floor").
    /// </summary>
    internal static string? NoMatchHint(ChangeFilter f)
    {
        var tips = new List<string>();
        if (f.Text is not null)
        {
            tips.Add("text matches the element name or GlobalId only: try one shorter word, or drop text and filter by ifcClass");
        }

        if (f.Property is not null || f.Value is not null || f.ChangedField is not null)
        {
            tips.Add("try a shorter property name or value");
        }

        if (f.Storey is not null)
        {
            tips.Add("storey must match a name from get_diff_summary exactly");
        }

        return tips.Count == 0 ? null : "No matches. Before saying nothing changed: " + string.Join("; ", tips) + ".";
    }

    private async Task<ToolOutcome> CountAsync(ToolArgs args, CancellationToken ct)
    {
        var groupBy = args.Choice("groupBy", ["changeType", "ifcClass", "storey", "changedField"], required: true)!;
        var items = await QueryAsync(ChangeFilter.From(args), ct);

        IEnumerable<string> Keys(DiffItem i) => groupBy switch
        {
            "changeType" => [i.ChangeType.ToString()],
            "ifcClass" => [i.IfcClass],
            "storey" => [i.Storey ?? ApiEndpoints.NoStorey],
            _ => i.Changes.Select(c => c.Key).Distinct(StringComparer.Ordinal),
        };

        var groups = items.SelectMany(Keys)
            .GroupBy(k => k, StringComparer.Ordinal)
            .Select(g => new { key = g.Key, count = g.Count() })
            .OrderByDescending(g => g.count).ThenBy(g => g.key, StringComparer.Ordinal)
            .ToList();

        var json = Serialize(new
        {
            total = items.Count,
            groupBy,
            groups = groups.Take(MaxGroups),
            truncated = groups.Count > MaxGroups ? true : (bool?)null,
        });
        return new ToolOutcome(json, $"{items.Count} element(s) in {groups.Count} group(s) by {groupBy}", []);
    }

    private async Task<ToolOutcome> ElementAsync(ToolArgs args, CancellationToken ct)
    {
        var globalId = args.Str("globalId", 64) ?? throw new ToolArgumentException("globalId is required.");
        var item = await db.DiffItems.AsNoTracking().FirstOrDefaultAsync(i => i.DiffRunId == run.Id && i.GlobalId == globalId, ct);

        var elements = await db.Elements.AsNoTracking()
            .Where(e => (e.VersionId == run.FromVersionId || e.VersionId == run.ToVersionId) && e.GlobalId == globalId)
            .OrderBy(e => e.Id)
            .Select(e => new { e.VersionId, e.IfcClass, e.Name, e.X, e.Y, e.Z, e.Properties })
            .ToListAsync(ct);

        if (item is null)
        {
            return elements.Count > 0
                ? new ToolOutcome(Serialize(new { globalId, changed = false, note = "This element exists in the model but did not change in this diff." }), $"{globalId}: unchanged", [])
                : Error($"No element with GlobalId '{globalId}' in either version. GlobalIds are case-sensitive; copy them from find_changes.");
        }

        object? Location(Guid versionId) => elements.Where(e => e.VersionId == versionId && e.X != null)
            .Select(e => new[] { Math.Round(e.X!.Value, 3), Math.Round(e.Y!.Value, 3), Math.Round(e.Z!.Value, 3) })
            .FirstOrDefault();

        var changes = item.Changes.Select(c => new
        {
            kind = c.Kind.ToString(),
            field = c.Key,
            before = Clip(c.Before, 100),
            after = Clip(c.After, 100),
        }).ToList();

        // Added and removed elements have no field changes: show what they are, so "what fire rating does the new wall have?" works.
        var stateVersion = item.ChangeType switch
        {
            ChangeType.Added => run.ToVersionId,
            ChangeType.Removed => run.FromVersionId,
            _ => (Guid?)null,
        };
        var properties = (elements.FirstOrDefault(e => e.VersionId == stateVersion)?.Properties ?? [])
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new { field = p.Key, value = Clip(p.Value, 60) })
            .ToList();

        string json;
        var shown = changes.Count;
        var shownProperties = properties.Count;
        while (true)
        {
            json = Serialize(new
            {
                globalId = item.GlobalId,
                changeType = item.ChangeType.ToString(),
                ifcClass = item.IfcClass,
                name = Clip(item.Name, 120),
                storey = item.Storey,
                movedByM = Round(item.MovedBy),
                locationBeforeM = Location(run.FromVersionId),
                locationAfterM = Location(run.ToVersionId),
                changes = changes.Take(shown),
                properties = stateVersion is null ? null : properties.Take(shownProperties),
                truncated = shown < changes.Count || shownProperties < properties.Count ? true : (bool?)null,
            });
            if (json.Length <= MaxResultChars || (shown <= 1 && shownProperties <= 1))
            {
                break;
            }

            if (shownProperties > 1)
            {
                shownProperties /= 2;
            }
            else
            {
                shown /= 2;
            }
        }

        var summary = stateVersion is null
            ? $"{item.GlobalId}: {item.ChangeType}, {changes.Count} field change(s)"
            : $"{item.GlobalId}: {item.ChangeType}, {properties.Count} propert{(properties.Count == 1 ? "y" : "ies")}";
        return new ToolOutcome(json, summary, [item.GlobalId]);
    }

    // ---------- shared query ----------

    internal sealed record ChangeFilter(
        ChangeType? Type, string? IfcClass, string? Storey, string? Text, string? ChangedField, string? Property, string? Value)
    {
        public static ChangeFilter From(ToolArgs a)
        {
            var type = a.Choice("changeType", ["Added", "Removed", "Modified"]);
            var filter = new ChangeFilter(
                type is null ? null : Enum.Parse<ChangeType>(type, ignoreCase: true),
                a.Str("ifcClass"), a.Str("storey"), a.Str("text"), a.Str("changedField"), a.Str("property"), a.Str("value"));
            return filter.Value is not null && filter.Property is null
                ? throw new ToolArgumentException("'value' needs 'property' (e.g. property = FireRating, value = EI60).")
                : filter;
        }
    }

    private async Task<List<DiffItem>> QueryAsync(ChangeFilter f, CancellationToken ct)
    {
        var q = db.DiffItems.AsNoTracking().Where(i => i.DiffRunId == run.Id);
        if (f.Type is { } type)
        {
            q = q.Where(i => i.ChangeType == type);
        }

        if (f.IfcClass is { } cls)
        {
            var prefix = Like(cls.StartsWith("Ifc", StringComparison.OrdinalIgnoreCase) ? cls : "Ifc" + cls) + "%";
            q = q.Where(i => EF.Functions.ILike(i.IfcClass, prefix, @"\"));
        }

        if (f.Storey == ApiEndpoints.NoStorey)
        {
            q = q.Where(i => i.Storey == null);
        }
        else if (f.Storey is { } storey)
        {
            var exact = Like(storey);
            q = q.Where(i => i.Storey != null && EF.Functions.ILike(i.Storey, exact, @"\"));
        }

        if (f.Text is { } text)
        {
            var pattern = "%" + Like(text) + "%";
            q = q.Where(i => EF.Functions.ILike(i.GlobalId, pattern, @"\") || (i.Name != null && EF.Functions.ILike(i.Name, pattern, @"\")));
        }

        var items = await q.OrderBy(i => i.Id).ToListAsync(ct);

        // Field-level filters run in memory: changes and properties are jsonb converted values.
        if (f.ChangedField is { } field)
        {
            items = items.FindAll(i => i.Changes.Any(c => c.Key.Contains(field, StringComparison.OrdinalIgnoreCase)));
        }

        if (f.Property is { } property)
        {
            var ids = await PropertyMatchesAsync(property, f.Value, ct);
            items = items.FindAll(i => ids.Contains(i.GlobalId));
        }

        return items;
    }

    /// <summary>GlobalIds of elements (either version) with a property whose name contains <paramref name="property"/> and, if given, whose value contains <paramref name="value"/>.</summary>
    private async Task<HashSet<string>> PropertyMatchesAsync(string property, string? value, CancellationToken ct)
    {
        var keyPattern = "%" + Like(property) + "%";
        var valuePattern = value is null ? null : "%" + Like(value) + "%";
        var ids = await db.Database.SqlQuery<string>($"""
            SELECT DISTINCT e.global_id AS "Value"
            FROM elements e
            WHERE e.version_id IN ({run.FromVersionId}, {run.ToVersionId})
              AND EXISTS (
                SELECT 1 FROM jsonb_each_text(e.properties) p
                WHERE p.key ILIKE {keyPattern} AND ({valuePattern}::text IS NULL OR p.value ILIKE {valuePattern}::text))
            """).ToListAsync(ct);
        return ids.ToHashSet(StringComparer.Ordinal);
    }

    // ---------- helpers ----------

    /// <summary>One list entry. With a changedField filter, the matching changes come with their values, saving a round trip.</summary>
    private static object Brief(DiffItem i, string? changedField) => new
    {
        globalId = i.GlobalId,
        changeType = i.ChangeType.ToString(),
        ifcClass = i.IfcClass,
        name = Clip(i.Name, 80),
        storey = i.Storey,
        movedByM = Round(i.MovedBy),
        changedFields = i.Changes.Count == 0 ? null : i.Changes.Select(c => c.Key).Distinct(StringComparer.Ordinal).Take(8).ToList(),
        matching = changedField is null
            ? null
            : i.Changes.Where(c => c.Key.Contains(changedField, StringComparison.OrdinalIgnoreCase)).Take(3)
                .Select(c => new { field = c.Key, before = Clip(c.Before, 60), after = Clip(c.After, 60) }).ToList(),
    };

    private static ToolOutcome Error(string message) => new(Serialize(new { error = message }), "error: " + message, []);

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    private static double? Round(double? v) => v is { } d ? Math.Round(d, 3) : null;

    private static string? Clip(string? s, int max) => s is null || s.Length <= max ? s : s[..max] + "…";

    private static string Like(string s) => ApiEndpoints.EscapeLike(s);
}

/// <summary>Reads and checks the model's arguments (JSON values or plain .NET values).</summary>
internal sealed class ToolArgs(IDictionary<string, object?>? values)
{
    public string? Str(string key, int maxLength = 100)
    {
        if (values is null || !values.TryGetValue(key, out var raw) || raw is null)
        {
            return null;
        }

        var s = raw switch
        {
            JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
            JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
            JsonElement e => e.GetRawText(),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => raw.ToString(),
        };
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
        {
            return null;
        }

        return s.Length > maxLength ? throw new ToolArgumentException($"'{key}' is longer than {maxLength} characters.") : s;
    }

    public int Int(string key, int min, int max, int fallback)
    {
        var s = Str(key, 12);
        if (s is null)
        {
            return fallback;
        }

        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? (int)Math.Clamp(Math.Round(d), min, max)
            : throw new ToolArgumentException($"'{key}' must be a whole number.");
    }

    public string? Choice(string key, string[] allowed, bool required = false)
    {
        var s = Str(key, 40);
        if (s is null)
        {
            return required ? throw new ToolArgumentException($"'{key}' is required: one of {string.Join(", ", allowed)}.") : null;
        }

        return allowed.FirstOrDefault(a => a.Equals(s, StringComparison.OrdinalIgnoreCase))
               ?? throw new ToolArgumentException($"'{key}' must be one of {string.Join(", ", allowed)}, not '{s}'.");
    }
}
