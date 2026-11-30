# Sample models: sources, licences and changes

Each folder holds an original public model (`*-v1.ifc`, unchanged) and a `*-v2.ifc` made from it by
[`tools/IfcDelta.SampleMaker`](../tools/IfcDelta.SampleMaker/Recipes.cs) with scripted, documented edits.
Re-create the v2 files with:

```
dotnet run --project tools/IfcDelta.SampleMaker -- make samples
dotnet run --project tools/IfcDelta.SampleMaker -- diff samples/large-building/LargeBuilding-v1.ifc samples/large-building/LargeBuilding-v2.ifc
```

`SampleModelTests` (in `tests/IfcDelta.Ifc.Tests`) checks that IfcDelta finds exactly these changes.

## large-building/ (main demo)

| | |
|---|---|
| Original | `LargeBuilding/IFC/LargeBuilding.ifc` from [andrewisen/bim-whale-ifc-samples](https://github.com/andrewisen/bim-whale-ifc-samples), commit `595fa90` |
| Author | André Wisén |
| Licence | [MIT](https://github.com/andrewisen/bim-whale-ifc-samples/blob/main/LICENSE), Copyright (c) 2020 André "MG" Wisén. The repository README says the files contain dummy data. |
| Format | IFC2x3, Autodesk Revit export, millimetres, 2 storeys, 115 elements |
| SHA-256 (v1) | `102f8123f85eae5e237d7f6a9dcbc364bd5f1c0cfb94b40a7eeb2d7eac9bb725` |

Changes in v2 (+1 added, −4 removed, ~9 modified):

| Change | Elements |
|---|---|
| Removed | inside door `…COIZ` (with its opening), desks `…CPYa` and `…CPZn`, tree `…CPq8` |
| Moved | Level 2 windows `…CO8w` and `…CO8x` 600 mm along their wall; desk `…COPC` 1.2 m |
| Property | doors `…COgC`, `…COgH`, `…COhu`: `FireRating` placeholder → `EI30`; windows `…CO8m`, `…CO8t`: `ThermalTransmittance` 3.6886 → 1.1 |
| Attribute | wall `…COzR` renamed "… (fire compartment)" |
| Added | partition wall `1IfcDeltaAddedWall0001` on Level 1 (100 mm × 7.55 m × 3 m, `Pset_WallCommon.FireRating = EI60`) |

## bsi-simple-scene/

| | |
|---|---|
| Original | `IFC 4.0.2.1 (IFC 4 ADD2 TC1)/Simple-Scene/Building-Architecture.ifc` from [buildingSMART/Certification-datasets](https://github.com/buildingSMART/Certification-datasets), commit `5030f65` |
| Author | © buildingSMART International Ltd. |
| Licence | [Creative Commons Attribution 4.0 International (CC BY 4.0)](https://creativecommons.org/licenses/by/4.0/). The v2 file is a modified version of the original (changes listed below). |
| Format | IFC4, SketchUp export, millimetres, 13 elements |
| SHA-256 (v1) | `8790a1e193e82b8e7e7f337ec2633cd40f2120590317a1443503a25b079e2e80` |

Changes in v2 (−1 removed, ~3 modified): kitchen furniture removed; plumbing wall moved 300 mm;
floor slab `FireRating` REI30 → REI60 and `AcousticRating` 29dB Rw → 35dB Rw; left roof slab renamed "… (insulated)".
