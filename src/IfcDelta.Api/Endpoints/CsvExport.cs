using System.Globalization;
using System.Text;
using IfcDelta.Api.Data;

namespace IfcDelta.Api.Endpoints;

/// <summary>
/// Writes a diff as CSV: one row per field change; added/removed elements get one row with empty field columns.
/// </summary>
public static class CsvExport
{
    public static readonly string[] Header =
        ["GlobalId", "ChangeType", "IfcClass", "Name", "Storey", "MovedBy_m", "FieldKind", "Field", "Before", "After"];

    public static async Task WriteAsync(TextWriter writer, IAsyncEnumerable<DiffItem> items, CancellationToken ct)
    {
        await writer.WriteLineAsync(string.Join(',', Header));
        await foreach (var item in items.WithCancellation(ct))
        {
            foreach (var row in Rows(item))
            {
                await writer.WriteLineAsync(string.Join(',', row.Select(Escape)));
            }
        }
    }

    internal static IEnumerable<string?[]> Rows(DiffItem item)
    {
        var movedBy = item.MovedBy?.ToString("0.###", CultureInfo.InvariantCulture);
        string?[] Common() => [item.GlobalId, item.ChangeType.ToString(), item.IfcClass, item.Name, item.Storey, movedBy];

        if (item.Changes.Count == 0)
        {
            yield return [.. Common(), null, null, null, null];
            yield break;
        }

        foreach (var c in item.Changes)
        {
            yield return [.. Common(), c.Kind.ToString(), c.Key, c.Before, c.After];
        }
    }

    /// <summary>
    /// RFC 4180 quoting, plus a guard against spreadsheet formula injection: a text cell starting with
    /// = + - @ (or a tab/CR) is prefixed with an apostrophe. Plain numbers such as "-1.5" are left as they are.
    /// </summary>
    internal static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            value = "'" + value;
        }

        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 2).Append('"');
        sb.Append(value.Replace("\"", "\"\"", StringComparison.Ordinal));
        return sb.Append('"').ToString();
    }
}
