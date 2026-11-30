using Xbim.Common;
using Xbim.Common.Step21;
using Xbim.Ifc4.Interfaces;
using Xbim.IO.Memory;
using X2 = Xbim.Ifc2x3;
using X4 = Xbim.Ifc4;

namespace IfcDelta.SampleMaker;

/// <summary>
/// Builds the "v2" demo files from the public "v1" originals with scripted, documented edits,
/// so every change in the demo can be traced and re-created. See samples/SOURCES.md.
/// </summary>
internal static class Recipes
{
    public static void MakeAll(string dir)
    {
        Make(Path.Combine(dir, "large-building", "LargeBuilding-v1.ifc"), Path.Combine(dir, "large-building", "LargeBuilding-v2.ifc"), LargeBuilding);
        Make(Path.Combine(dir, "bsi-simple-scene", "Building-Architecture-v1.ifc"), Path.Combine(dir, "bsi-simple-scene", "Building-Architecture-v2.ifc"), Architecture);
    }

    private static void Make(string from, string to, Action<Editor> recipe)
    {
        using var model = MemoryModel.OpenRead(from);
        using (var txn = model.BeginTransaction("IfcDelta sample v2"))
        {
            recipe(new Editor(model));
            txn.Commit();
        }

        model.Header.FileDescription.Description.Clear();
        model.Header.FileDescription.Description.Add("ViewDefinition [CoordinationView]");
        model.Header.FileDescription.Description.Add($"IfcDelta demo v2 of {Path.GetFileName(from)} (scripted edits, see samples/SOURCES.md)");
        using var stream = File.Create(to);
        model.SaveAsStep21(stream);
        Console.WriteLine($"wrote {to}");
    }

    /// <summary>LargeBuilding (Revit, IFC2x3, millimetres).</summary>
    private static void LargeBuilding(Editor ed)
    {
        // Removed
        ed.Delete("2cXV28XOjE6f6irgi0COIZ"); // inside door 355791 (and its opening)
        ed.Delete("2cXV28XOjE6f6irgi0CPYa"); // desk 356808
        ed.Delete("2cXV28XOjE6f6irgi0CPZn"); // desk 356765
        ed.Delete("2cXV28XOjE6f6irgi0CPq8"); // tree 357476

        // Moved: windows slide 600 mm along their wall (via the host opening), a desk moves 1.2 m
        ed.Move("2cXV28XOjE6f6irgi0CO8w", 600, 0, 0);
        ed.Move("2cXV28XOjE6f6irgi0CO8x", 600, 0, 0);
        ed.Move("2cXV28XOjE6f6irgi0COPC", 1200, 0, 0);

        // Modified properties: real fire ratings on three office doors, better glazing on two windows
        foreach (var door in new[] { "2cXV28XOjE6f6irgi0COgC", "2cXV28XOjE6f6irgi0COgH", "2cXV28XOjE6f6irgi0COhu" })
        {
            ed.SetProperty(door, "FireRating", "EI30");
        }

        ed.SetProperty("2cXV28XOjE6f6irgi0CO8m", "ThermalTransmittance", 1.1);
        ed.SetProperty("2cXV28XOjE6f6irgi0CO8t", "ThermalTransmittance", 1.1);

        // Modified attribute
        ed.Rename("2cXV28XOjE6f6irgi0COzR", "Basic Wall:Outside wall:353847 (fire compartment)");

        // Added: a 100 mm partition on Level 1, 7.55 m long, 3 m high
        ed.AddWallIfc2x3("1IfcDeltaAddedWall0001", "Basic Wall:Partition 100mm:new", "Level 1",
            x: 10000, y: -5450, lengthAlongY: 7550, thickness: 100, height: 3000, fireRating: "EI60");
    }

    /// <summary>buildingSMART Simple-Scene architecture (SketchUp, IFC4, millimetres).</summary>
    private static void Architecture(Editor ed)
    {
        ed.Delete("2e9pghUJbBqR4jTInsONQT"); // kitchen
        ed.Move("0Q5LjisRjDwhFSOc_WQjlF", 300, 0, 0); // plumbing wall
        ed.SetPropertyWhere("FireRating", "REI30", "REI60");
        ed.SetPropertyWhere("AcousticRating", "29dB Rw", "35dB Rw");
        ed.Rename("0ZTBBPo6f6bxqV2K7Oelrq", "house - roof - slab left (insulated)");
    }
}

/// <summary>Small, schema-aware edit operations. Each one refuses to touch shared data, so an edit never leaks to other elements.</summary>
internal sealed class Editor(IModel model)
{
    private bool Is2x3 => model.SchemaVersion == XbimSchemaVersion.Ifc2X3;

    private IIfcProduct Product(string globalId) =>
        model.Instances.OfType<IIfcProduct>().SingleOrDefault(p => p.GlobalId == globalId)
        ?? throw new InvalidOperationException($"No product {globalId}");

    public void Rename(string globalId, string name)
    {
        var p = Product(globalId);
        p.GetType().GetProperty("Name")!.SetValue(p, Is2x3 ? new X2.MeasureResource.IfcLabel(name) : new X4.MeasureResource.IfcLabel(name));
    }

    /// <summary>Deletes an element, the opening it fills, and relationships left empty by the deletion.</summary>
    public void Delete(string globalId)
    {
        var element = (IIfcElement)Product(globalId);
        var doomed = new List<IPersistEntity>();

        foreach (var fill in element.FillsVoids.ToList())
        {
            var opening = fill.RelatingOpeningElement;
            doomed.Add(fill);
            if (opening.VoidsElements is { } voids)
            {
                doomed.Add(voids);
            }

            doomed.AddRange(SoleRelations(opening));
            doomed.Add(opening);
        }

        doomed.AddRange(SoleRelations(element));
        doomed.Add(element);
        foreach (var entity in doomed.Distinct())
        {
            model.Delete(entity);
        }
    }

    /// <summary>Property/type relationships that point at this object only (they would be invalid once it is gone).</summary>
    private static IEnumerable<IPersistEntity> SoleRelations(IIfcObject o)
    {
        foreach (var rel in o.IsDefinedBy.Where(r => r.RelatedObjects.Count() == 1))
        {
            yield return rel;
        }
    }

    /// <summary>Shifts an element (or, for a door/window, its host opening) by dx/dy/dz in its parent's coordinates.</summary>
    public void Move(string globalId, double dx, double dy, double dz)
    {
        var element = (IIfcElement)Product(globalId);
        var opening = element.FillsVoids.Select(f => f.RelatingOpeningElement).FirstOrDefault();
        var target = (IIfcProduct?)opening ?? element;
        var lp = target.ObjectPlacement as IIfcLocalPlacement ?? throw new InvalidOperationException($"{globalId}: no local placement");
        if (lp.PlacesObject.Count() != 1)
        {
            throw new InvalidOperationException($"{globalId}: placement is shared");
        }

        var old = (IIfcAxis2Placement3D)lp.RelativePlacement;
        var (x, y, z) = (old.Location.X + dx, old.Location.Y + dy, old.Location.Z + dz);

        // A fresh point and axis placement: originals are often shared with other placements.
        IPersistEntity placement = Is2x3
            ? model.Instances.New<X2.GeometryResource.IfcAxis2Placement3D>(a =>
            {
                a.Location = model.Instances.New<X2.GeometryResource.IfcCartesianPoint>(p => p.SetXYZ(x, y, z));
                a.Axis = (X2.GeometryResource.IfcDirection?)old.Axis;
                a.RefDirection = (X2.GeometryResource.IfcDirection?)old.RefDirection;
            })
            : model.Instances.New<X4.GeometryResource.IfcAxis2Placement3D>(a =>
            {
                a.Location = model.Instances.New<X4.GeometryResource.IfcCartesianPoint>(p => p.SetXYZ(x, y, z));
                a.Axis = (X4.GeometryResource.IfcDirection?)old.Axis;
                a.RefDirection = (X4.GeometryResource.IfcDirection?)old.RefDirection;
            });
        lp.GetType().GetProperty("RelativePlacement")!.SetValue(lp, placement);

        // Children placed relative to the opening (the window) follow it; if the element is placed elsewhere, it must move too.
        if (opening is not null && (element.ObjectPlacement as IIfcLocalPlacement)?.PlacementRelTo != lp)
        {
            throw new InvalidOperationException($"{globalId}: element is not placed relative to its opening");
        }
    }

    /// <summary>Sets every single-value property with this name on one element. Fails if the property set is shared.</summary>
    public void SetProperty(string globalId, string name, object value)
    {
        var element = (IIfcObject)Product(globalId);
        var props = element.IsDefinedBy
            .Select(r => r.RelatingPropertyDefinition).OfType<IIfcPropertySet>()
            .SelectMany(ps => ps.HasProperties.OfType<IIfcPropertySingleValue>().Where(p => p.Name == name).Select(p => (ps, p)))
            .ToList();
        if (props.Count == 0)
        {
            throw new InvalidOperationException($"{globalId}: no property {name}");
        }

        foreach (var (ps, p) in props)
        {
            if (ps.DefinesOccurrence.SelectMany(r => r.RelatedObjects).Count() != 1 || p.PartOfPset.Count() != 1)
            {
                throw new InvalidOperationException($"{globalId}: {ps.Name}.{name} is shared");
            }

            SetValue(p, value);
        }
    }

    /// <summary>Changes a property value wherever it equals <paramref name="from"/> (small models only).</summary>
    public void SetPropertyWhere(string name, string from, string to)
    {
        var hits = model.Instances.OfType<IIfcPropertySingleValue>()
            .Where(p => p.Name == name && p.NominalValue?.Value?.ToString() == from).ToList();
        if (hits.Count == 0)
        {
            throw new InvalidOperationException($"No {name} = {from}");
        }

        hits.ForEach(p => SetValue(p, to));
    }

    /// <summary>Replaces the value, keeping its IFC type (IfcLabel stays IfcLabel, a measure stays that measure).</summary>
    private static void SetValue(IIfcPropertySingleValue p, object value)
    {
        // Read through the concrete schema class: the IFC4 interface maps IFC2x3 values to IFC4 types.
        var property = p.GetType().GetProperty("NominalValue")!;
        var type = property.GetValue(p)!.GetType();
        property.SetValue(p, Activator.CreateInstance(type, value));
    }

    /// <summary>Adds a straight extruded IfcWallStandardCase (IFC2x3) with a Pset_WallCommon, contained in a storey.</summary>
    public void AddWallIfc2x3(string globalId, string name, string storeyName, double x, double y, double lengthAlongY, double thickness, double height, string fireRating)
    {
        var storey = model.Instances.OfType<X2.ProductExtension.IfcBuildingStorey>().Single(s => s.Name == storeyName);
        var owner = storey.OwnerHistory;
        var body = model.Instances.OfType<X2.RepresentationResource.IfcGeometricRepresentationSubContext>()
            .First(c => c.ContextIdentifier == "Body");
        var i = model.Instances;

        X2.GeometryResource.IfcDirection Dir(double dx, double dy, double dz) => i.New<X2.GeometryResource.IfcDirection>(d => d.SetXYZ(dx, dy, dz));
        X2.GeometryResource.IfcCartesianPoint Pt(double px, double py, double pz) => i.New<X2.GeometryResource.IfcCartesianPoint>(p => p.SetXYZ(px, py, pz));

        var wall = i.New<X2.SharedBldgElements.IfcWallStandardCase>(w =>
        {
            w.GlobalId = globalId;
            w.OwnerHistory = owner;
            w.Name = name;
            w.ObjectType = "Basic Wall:Partition 100mm";
            w.ObjectPlacement = i.New<X2.GeometricConstraintResource.IfcLocalPlacement>(lp =>
            {
                lp.PlacementRelTo = storey.ObjectPlacement;
                lp.RelativePlacement = i.New<X2.GeometryResource.IfcAxis2Placement3D>(a =>
                {
                    a.Location = Pt(x, y, 0);
                    a.Axis = Dir(0, 0, 1);
                    a.RefDirection = Dir(0, 1, 0); // wall runs along +Y
                });
            });
            w.Representation = i.New<X2.RepresentationResource.IfcProductDefinitionShape>(pds =>
                pds.Representations.Add(i.New<X2.RepresentationResource.IfcShapeRepresentation>(r =>
                {
                    r.ContextOfItems = body;
                    r.RepresentationIdentifier = "Body";
                    r.RepresentationType = "SweptSolid";
                    r.Items.Add(i.New<X2.GeometricModelResource.IfcExtrudedAreaSolid>(s =>
                    {
                        s.SweptArea = i.New<X2.ProfileResource.IfcRectangleProfileDef>(rp =>
                        {
                            rp.ProfileType = X2.ProfileResource.IfcProfileTypeEnum.AREA;
                            rp.XDim = lengthAlongY;
                            rp.YDim = thickness;
                            rp.Position = i.New<X2.GeometryResource.IfcAxis2Placement2D>(a =>
                                a.Location = i.New<X2.GeometryResource.IfcCartesianPoint>(p => p.SetXY(lengthAlongY / 2, 0)));
                        });
                        s.Position = i.New<X2.GeometryResource.IfcAxis2Placement3D>(a => a.Location = Pt(0, 0, 0));
                        s.ExtrudedDirection = Dir(0, 0, 1);
                        s.Depth = height;
                    }));
                })));
        });

        var pset = i.New<X2.Kernel.IfcPropertySet>(ps =>
        {
            ps.GlobalId = "1IfcDeltaAddedWallPset";
            ps.OwnerHistory = owner;
            ps.Name = "Pset_WallCommon";
            ps.HasProperties.Add(i.New<X2.PropertyResource.IfcPropertySingleValue>(p =>
            {
                p.Name = "FireRating";
                p.NominalValue = new X2.MeasureResource.IfcLabel(fireRating);
            }));
            ps.HasProperties.Add(i.New<X2.PropertyResource.IfcPropertySingleValue>(p =>
            {
                p.Name = "IsExternal";
                p.NominalValue = new X2.MeasureResource.IfcBoolean(false);
            }));
            ps.HasProperties.Add(i.New<X2.PropertyResource.IfcPropertySingleValue>(p =>
            {
                p.Name = "LoadBearing";
                p.NominalValue = new X2.MeasureResource.IfcBoolean(false);
            }));
        });
        i.New<X2.Kernel.IfcRelDefinesByProperties>(r =>
        {
            r.GlobalId = "1IfcDeltaAddedWallRel1";
            r.OwnerHistory = owner;
            r.RelatingPropertyDefinition = pset;
            r.RelatedObjects.Add(wall);
        });

        var containment = storey.ContainsElements.FirstOrDefault()
            ?? throw new InvalidOperationException($"{storeyName} contains nothing");
        containment.RelatedElements.Add(wall);
    }
}
