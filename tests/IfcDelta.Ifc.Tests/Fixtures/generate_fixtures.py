"""Generates two tiny hand-made IFC4 fixtures (v1/v2) for IfcDelta parser tests."""
import sys
from pathlib import Path

out = Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)


def gid(tag: str) -> str:
    g = ("0" + tag).ljust(22, "x")
    assert len(g) == 22
    return g


def build(version: int) -> str:
    L = []
    n = [0]

    def e(text: str) -> str:
        n[0] += 1
        L.append(f"#{n[0]}={text};")
        return f"#{n[0]}"

    def pt(x, y, z):
        return e(f"IFCCARTESIANPOINT(({x:.1f},{y:.1f},{z:.1f}))")

    zdir = e("IFCDIRECTION((0.,0.,1.))")
    xdir = e("IFCDIRECTION((1.,0.,0.))")
    ydir = e("IFCDIRECTION((0.,1.,0.))")
    origin = pt(0, 0, 0)
    world = e(f"IFCAXIS2PLACEMENT3D({origin},{zdir},{xdir})")
    length = e("IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.)")
    units = e(f"IFCUNITASSIGNMENT(({length}))")
    ctx = e(f"IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,{world},$)")
    project = e(f"IFCPROJECT('{gid('Prj')}',$,'IfcDelta fixture',$,$,$,$,({ctx}),{units})")

    site_pl = e(f"IFCLOCALPLACEMENT($,{world})")
    site = e(f"IFCSITE('{gid('Site')}',$,'Site',$,$,{site_pl},$,$,.ELEMENT.,$,$,$,$,$)")
    bld_pl = e(f"IFCLOCALPLACEMENT({site_pl},{world})")
    bld = e(f"IFCBUILDING('{gid('Bld')}',$,'Building',$,$,{bld_pl},$,$,.ELEMENT.,$,$,$)")

    l1_pl = e(f"IFCLOCALPLACEMENT({bld_pl},{world})")
    l1 = e(f"IFCBUILDINGSTOREY('{gid('L1')}',$,'Level 1',$,$,{l1_pl},$,$,.ELEMENT.,0.)")
    # Level 2: 3000 mm up and rotated 90 deg about Z (local X -> world Y)
    l2_ax = e(f"IFCAXIS2PLACEMENT3D({pt(0, 0, 3000)},{zdir},{ydir})")
    l2_pl = e(f"IFCLOCALPLACEMENT({bld_pl},{l2_ax})")
    l2 = e(f"IFCBUILDINGSTOREY('{gid('L2')}',$,'Level 2',$,$,{l2_pl},$,$,.ELEMENT.,3000.)")

    e(f"IFCRELAGGREGATES('{gid('Ag1')}',$,$,$,{project},({site}))")
    e(f"IFCRELAGGREGATES('{gid('Ag2')}',$,$,$,{site},({bld}))")
    e(f"IFCRELAGGREGATES('{gid('Ag3')}',$,$,$,{bld},({l1},{l2}))")

    def placed(parent_pl, x, y, z):
        ax = e(f"IFCAXIS2PLACEMENT3D({pt(x, y, z)},$,$)")
        return e(f"IFCLOCALPLACEMENT({parent_pl},{ax})")

    def pset(tag, name, owner, props):
        refs = []
        for pname, val in props:
            refs.append(e(f"IFCPROPERTYSINGLEVALUE('{pname}',$,{val},$)"))
        ps = e(f"IFCPROPERTYSET('{gid('PS' + tag)}',$,'{name}',$,({','.join(refs)}))")
        e(f"IFCRELDEFINESBYPROPERTIES('{gid('RP' + tag)}',$,$,$,({owner}),{ps})")

    def qto(tag, owner, length_mm):
        q = e(f"IFCQUANTITYLENGTH('Length',$,$,{length_mm:.1f},$)")
        eq = e(f"IFCELEMENTQUANTITY('{gid('QS' + tag)}',$,'Qto_WallBaseQuantities',$,$,({q}))")
        e(f"IFCRELDEFINESBYPROPERTIES('{gid('RQ' + tag)}',$,$,$,({owner}),{eq})")

    level1, level2 = [], []

    # W1: fire rating EI60 -> EI90 in v2
    w1 = e(f"IFCWALL('{gid('W1')}',$,'Wall W1',$,$,{placed(l1_pl, 0, 0, 0)},$,'W1',.STANDARD.)")
    pset("W1", "Pset_WallCommon", w1, [("FireRating", f"IFCLABEL('{'EI90' if version == 2 else 'EI60'}')"),
                                        ("IsExternal", "IFCBOOLEAN(.T.)")])
    qto("W1", w1, 5000)
    level1.append(w1)

    # W2: moved 2000 mm along Y in v2
    w2 = e(f"IFCWALL('{gid('W2')}',$,'Wall W2',$,$,{placed(l1_pl, 5000, 2000 if version == 2 else 0, 0)},$,'W2',.STANDARD.)")
    pset("W2", "Pset_WallCommon", w2, [("FireRating", "IFCLABEL('EI60')")])
    level1.append(w2)

    # D1: unchanged door
    d1 = e(f"IFCDOOR('{gid('D1')}',$,'Door D1',$,$,{placed(l1_pl, 1000, 0, 0)},$,'D1',2100.,900.,.DOOR.,.SINGLE_SWING_LEFT.,$)")
    pset("D1", "Pset_DoorCommon", d1, [("FireRating", "IFCLABEL('EI30')")])
    level1.append(d1)

    # S1: renamed in v2 (on rotated Level 2)
    s1_name = "Slab S1 renamed" if version == 2 else "Slab S1"
    s1 = e(f"IFCSLAB('{gid('S1')}',$,'{s1_name}',$,$,{placed(l2_pl, 0, 0, 0)},$,'S1',.FLOOR.)")
    level2.append(s1)

    # W3: removed in v2
    if version == 1:
        w3 = e(f"IFCWALL('{gid('W3')}',$,'Wall W3',$,$,{placed(l2_pl, 0, 0, 0)},$,'W3',.STANDARD.)")
        level2.append(w3)

    # W4: added in v2, local X 1000 on rotated Level 2 -> world (0, 1, 3) m
    if version == 2:
        w4 = e(f"IFCWALL('{gid('W4')}',$,'Wall W4',$,$,{placed(l2_pl, 1000, 0, 0)},$,'W4',.STANDARD.)")
        level2.append(w4)

    e(f"IFCRELCONTAINEDINSPATIALSTRUCTURE('{gid('C1')}',$,$,$,({','.join(level1)}),{l1})")
    e(f"IFCRELCONTAINEDINSPATIALSTRUCTURE('{gid('C2')}',$,$,$,({','.join(level2)}),{l2})")

    header = [
        "ISO-10303-21;",
        "HEADER;",
        "FILE_DESCRIPTION(('ViewDefinition [ReferenceView]'),'2;1');",
        f"FILE_NAME('minimal-v{version}.ifc','2026-11-30T00:00:00',('IfcDelta'),('IfcDelta'),'','IfcDelta fixture generator','');",
        "FILE_SCHEMA(('IFC4'));",
        "ENDSEC;",
        "DATA;",
    ]
    footer = ["ENDSEC;", "END-ISO-10303-21;", ""]
    return "\n".join(header + L + footer)


def build_schema(schema: str, wall: str) -> str:
    """One wall on one storey, in another IFC schema: proves the reader is schema-independent."""
    data = [
        "#1=IFCDIRECTION((0.,0.,1.));",
        "#2=IFCDIRECTION((1.,0.,0.));",
        "#3=IFCCARTESIANPOINT((0.,0.,0.));",
        "#4=IFCAXIS2PLACEMENT3D(#3,#1,#2);",
        "#5=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);",
        "#6=IFCUNITASSIGNMENT((#5));",
        "#7=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#4,$);",
        f"#8=IFCPROJECT('{gid('Prj')}',$,'IfcDelta schema fixture',$,$,$,$,(#7),#6);",
        "#9=IFCLOCALPLACEMENT($,#4);",
        f"#10=IFCBUILDINGSTOREY('{gid('L1')}',$,'Level 1',$,$,#9,$,$,.ELEMENT.,0.);",
        f"#11=IFCRELAGGREGATES('{gid('Ag1')}',$,$,$,#8,(#10));",
        "#12=IFCCARTESIANPOINT((2000.,0.,0.));",
        "#13=IFCAXIS2PLACEMENT3D(#12,$,$);",
        "#14=IFCLOCALPLACEMENT(#9,#13);",
        f"#15={wall};",
        "#16=IFCPROPERTYSINGLEVALUE('FireRating',$,IFCLABEL('EI60'),$);",
        f"#17=IFCPROPERTYSET('{gid('PSW1')}',$,'Pset_WallCommon',$,(#16));",
        f"#18=IFCRELDEFINESBYPROPERTIES('{gid('RPW1')}',$,$,$,(#15),#17);",
        f"#19=IFCRELCONTAINEDINSPATIALSTRUCTURE('{gid('C1')}',$,$,$,(#15),#10);",
    ]
    header = [
        "ISO-10303-21;",
        "HEADER;",
        "FILE_DESCRIPTION(('ViewDefinition [ReferenceView]'),'2;1');",
        f"FILE_NAME('schema-{schema.lower()}.ifc','2026-11-30T00:00:00',('IfcDelta'),('IfcDelta'),'','IfcDelta fixture generator','');",
        f"FILE_SCHEMA(('{schema}'));",
        "ENDSEC;",
        "DATA;",
    ]
    return "\n".join(header + data + ["ENDSEC;", "END-ISO-10303-21;", ""])


files = {f"minimal-v{v}.ifc": build(v) for v in (1, 2)}
# IFC2x3 has no IfcWall.PredefinedType; exporters write IfcWallStandardCase
files["schema-ifc2x3.ifc"] = build_schema("IFC2X3", f"IFCWALLSTANDARDCASE('{gid('W1')}',$,'Wall W1',$,$,#14,$,'W1')")
files["schema-ifc4x3.ifc"] = build_schema("IFC4X3_ADD2", f"IFCWALL('{gid('W1')}',$,'Wall W1',$,$,#14,$,'W1',.STANDARD.)")

for name, text in files.items():
    (out / name).write_text(text, encoding="ascii", newline="\n")
    print("wrote", out / name)
