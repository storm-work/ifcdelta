using IfcDelta.SampleMaker;

// Usage:
//   dotnet run --project tools/IfcDelta.SampleMaker -- list <file.ifc>
//   dotnet run --project tools/IfcDelta.SampleMaker -- make [samplesDir]
if (args.Length >= 2 && args[0] == "list")
{
    Lister.Print(args[1]);
    return 0;
}

if (args.Length >= 3 && args[0] == "diff")
{
    var result = IfcDelta.Core.ModelDiffer.Compare(IfcDelta.Ifc.IfcModelReader.Read(args[1]), IfcDelta.Ifc.IfcModelReader.Read(args[2]));
    var s = result.Summary;
    Console.WriteLine($"+{s.Added} -{s.Removed} ~{s.Modified} ={s.Unchanged}  warnings: {result.Warnings.Count}");
    foreach (var c in result.Changes)
    {
        Console.WriteLine($"{c.ChangeType,-9} {c.IfcClass,-22} {c.GlobalId} '{c.Name}'");
        foreach (var f in c.Changes)
        {
            Console.WriteLine($"            {f.Kind}: {f.Key}: {f.Before} -> {f.After}");
        }
    }

    return 0;
}

if (args.Length >= 1 && args[0] == "make")
{
    var dir = args.Length >= 2 ? args[1] : "samples";
    Recipes.MakeAll(dir);
    return 0;
}

Console.Error.WriteLine("usage: list <file.ifc> | make [samplesDir]");
return 1;
