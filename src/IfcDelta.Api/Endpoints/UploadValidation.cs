using System.Text;

namespace IfcDelta.Api.Endpoints;

public sealed class UploadOptions
{
    public const string Section = "Uploads";

    /// <summary>Largest accepted IFC file. The project scope is models up to about 50 MB.</summary>
    public long MaxBytes { get; set; } = 50L * 1024 * 1024;
}

/// <summary>Cheap checks before an upload is stored: extension, size and the STEP header.</summary>
public static class UploadValidation
{
    /// <summary>Every IFC-SPF file starts with this STEP (ISO 10303-21) magic.</summary>
    private static readonly byte[] StepMagic = Encoding.ASCII.GetBytes("ISO-10303-21");

    /// <returns>An error message, or null when the file looks like an IFC file.</returns>
    public static string? Validate(string fileName, long length, ReadOnlySpan<byte> head, long maxBytes)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".ifc", StringComparison.OrdinalIgnoreCase))
        {
            return "Only .ifc files (IFC-SPF) are supported.";
        }

        if (length == 0)
        {
            return "The file is empty.";
        }

        if (length > maxBytes)
        {
            return $"The file is larger than the {maxBytes / (1024 * 1024)} MB limit.";
        }

        // Skip a UTF-8 byte-order mark and leading whitespace some exporters write.
        var start = head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        while (start < head.Length && head[start] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t')
        {
            start++;
        }

        return head[start..].StartsWith(StepMagic)
            ? null
            : "This is not an IFC-SPF file (missing the ISO-10303-21 header).";
    }

    /// <summary>A safe display name: no directories, at most 200 characters.</summary>
    public static string SafeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        return name.Length <= 200 ? name : name[^200..];
    }
}
