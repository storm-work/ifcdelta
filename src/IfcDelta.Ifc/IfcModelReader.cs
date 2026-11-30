using System.Globalization;
using IfcDelta.Core;
using Xbim.Common;
using Xbim.Ifc4.Interfaces;
using Xbim.IO.Memory;

namespace IfcDelta.Ifc;

/// <summary>
/// Reads an IFC file (IFC2x3, IFC4, IFC4x3) into schema-independent <see cref="ElementSnapshot"/>s.
/// Uses xBIM's in-memory model only, so it runs on Linux/containers without the Windows-only geometry engine.
/// </summary>
public static class IfcModelReader
{
    /// <summary>Prefix for core attributes stored alongside property sets.</summary>
    public const string AttributesSet = "Attributes";

    /// <summary>Prefix for the element's type object (IfcWallType, IfcDoorType, …).</summary>
    public const string TypeSet = "Type";

    public static IReadOnlyList<ElementSnapshot> Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("IFC file not found.", path);
        }

        using var model = MemoryModel.OpenRead(path);
        return Read(model);
    }

    public static IReadOnlyList<ElementSnapshot> Read(IModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var toMetres = model.ModelFactors.LengthToMetresConversionFactor;

        return model.Instances
            .OfType<IIfcElement>()
            .Where(e => e is not IIfcFeatureElementSubtraction) // openings are modelling artefacts, not elements
            .Select(e => ToSnapshot(e, toMetres))
            .ToList();
    }

    private static ElementSnapshot ToSnapshot(IIfcElement e, double toMetres)
    {
        var props = new PropertyBag();

        props.AddIfPresent($"{AttributesSet}.ObjectType", e.ObjectType?.ToString());
        props.AddIfPresent($"{AttributesSet}.Tag", e.Tag?.ToString());

        // Type first, so instance values override type values with the same key (IFC semantics).
        foreach (var rel in e.IsTypedBy)
        {
            var type = rel.RelatingType;
            props.Set($"{TypeSet}.Class", type.ExpressType.ExpressName, isNumeric: false);
            props.AddIfPresent($"{TypeSet}.Name", type.Name?.ToString());
            foreach (var definition in type.HasPropertySets)
            {
                AddPropertyDefinition(props, definition);
            }
        }

        foreach (var rel in e.IsDefinedBy)
        {
            if (rel.RelatingPropertyDefinition is IIfcPropertySetDefinition definition)
            {
                AddPropertyDefinition(props, definition);
            }
        }

        var location = PlacementMath.AbsoluteOrigin(e.ObjectPlacement);
        Point3? point = location is { } p ? new Point3(p.X * toMetres, p.Y * toMetres, p.Z * toMetres) : null;

        return new ElementSnapshot(
            e.GlobalId.ToString(),
            e.ExpressType.ExpressName,
            e.Name?.ToString(),
            FindStorey(e),
            props.Values,
            point,
            props.NumericKeys);
    }

    private static void AddPropertyDefinition(PropertyBag props, IIfcPropertySetDefinition definition)
    {
        var set = definition.Name?.ToString() ?? "(unnamed)";
        switch (definition)
        {
            case IIfcPropertySet ps:
                foreach (var p in ps.HasProperties)
                {
                    var key = $"{set}.{p.Name}";
                    switch (p)
                    {
                        case IIfcPropertySingleValue sv:
                            props.Set(key, Format(sv.NominalValue), IsNumber(sv.NominalValue));
                            break;
                        case IIfcPropertyEnumeratedValue ev:
                            props.Set(key, JoinValues(ev.EnumerationValues), isNumeric: false);
                            break;
                        case IIfcPropertyListValue lv:
                            props.Set(key, JoinValues(lv.ListValues), isNumeric: false);
                            break;
                        default:
                            props.Set(key, null, isNumeric: false);
                            break;
                    }
                }

                break;

            case IIfcElementQuantity eq:
                // Every quantity value is a number.
                foreach (var q in eq.Quantities)
                {
                    var value = q switch
                    {
                        IIfcQuantityLength l => Format(l.LengthValue),
                        IIfcQuantityArea a => Format(a.AreaValue),
                        IIfcQuantityVolume v => Format(v.VolumeValue),
                        IIfcQuantityCount c => Format(c.CountValue),
                        IIfcQuantityWeight w => Format(w.WeightValue),
                        IIfcQuantityTime t => Format(t.TimeValue),
                        _ => null,
                    };
                    props.Set($"{set}.{q.Name}", value, isNumeric: value is not null);
                }

                break;
        }
    }

    /// <summary>True for IFC values that are numbers (measures, reals, integers), false for labels, text, booleans, enums.</summary>
    internal static bool IsNumber(IExpressValueType? value) =>
        value?.Value is double or float or decimal or long or int or short;

    /// <summary>Property values plus the set of keys whose current value is numeric.</summary>
    private sealed class PropertyBag
    {
        public Dictionary<string, string?> Values { get; } = new(StringComparer.Ordinal);

        public HashSet<string> NumericKeys { get; } = new(StringComparer.Ordinal);

        /// <summary>Sets (or overrides) a value; the numeric flag always follows the latest value.</summary>
        public void Set(string key, string? value, bool isNumeric)
        {
            Values[key] = value;
            if (isNumeric)
            {
                NumericKeys.Add(key);
            }
            else
            {
                NumericKeys.Remove(key);
            }
        }

        public void AddIfPresent(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                Set(key, value, isNumeric: false);
            }
        }
    }

    /// <summary>
    /// Finds the building storey for an element: direct containment, then up through
    /// spaces/aggregates, then via the host wall for doors/windows filling an opening.
    /// </summary>
    internal static string? FindStorey(IIfcObjectDefinition start)
    {
        var visited = new HashSet<int>();
        var current = start;

        while (current is not null && visited.Add(current.EntityLabel))
        {
            if (current is IIfcBuildingStorey storey)
            {
                return storey.Name?.ToString();
            }

            IIfcObjectDefinition? next = null;
            if (current is IIfcElement element)
            {
                next = element.ContainedInStructure.Select(r => r.RelatingStructure).FirstOrDefault()
                    ?? element.FillsVoids
                        .Select(f => f.RelatingOpeningElement)
                        .Select(o => o.VoidsElements)
                        .Where(v => v is not null)
                        .Select(v => (IIfcObjectDefinition)v.RelatingBuildingElement)
                        .FirstOrDefault();
            }

            // Spaces and other spatial elements (and nested elements) go up via aggregation.
            current = next ?? current.Decomposes.Select(r => r.RelatingObject).FirstOrDefault();
        }

        return null;
    }

    private static string? JoinValues(IEnumerable<IIfcValue> values) =>
        string.Join(";", values.Select(Format));

    /// <summary>Formats any IFC value with invariant culture, so diffs don't depend on the server's locale.</summary>
    internal static string? Format(IExpressValueType? value) => value?.Value switch
    {
        null => null,
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        var other => other.ToString(),
    };
}
