using System.Globalization;
using IfcDelta.Ifc;
using Xbim.Ifc4.Interfaces;
using Xbim.IO.Memory;

namespace IfcDelta.SampleMaker;

/// <summary>Prints the elements of a model, to choose which ones a recipe edits.</summary>
internal static class Lister
{
    public static void Print(string path)
    {
        using var model = MemoryModel.OpenRead(path);
        var snapshots = IfcModelReader.Read(model).ToDictionary(s => s.GlobalId);
        foreach (var e in model.Instances.OfType<IIfcElement>().Where(e => e is not IIfcFeatureElementSubtraction))
        {
            var s = snapshots[e.GlobalId];
            var placement = e.ObjectPlacement as IIfcLocalPlacement;
            var relTo = (placement?.PlacementRelTo as IIfcLocalPlacement)?.PlacesObject.FirstOrDefault()?.ExpressType.ExpressName ?? "-";
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{s.IfcClass,-28} {s.GlobalId} {s.Storey,-14} relTo={relTo,-22} loc={s.Location} '{s.Name}'"));
        }
    }
}
