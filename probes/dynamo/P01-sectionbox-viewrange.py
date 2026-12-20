# P01：讀樓層、平面視圖範圍與所有 3D 視圖的剖面框，寫成 JSON。
# 兩個用途：
# 1. 驗「手寫的 .dyn 能不能被 Dynamo Player 載入」：拿內建轉向至視圖的 {3D} 剖面框比對已知數字（Z＝5739～8282）。
# 2. 第一版驗收：讀「框選3D - 使用者名稱」的剖面框，Z 下緣要等於 L3 平面的視景深度（2464），不是 5739。
# 由 tools/make_dyn.py 包成同名 .dyn；OUT_PATH 的佔位字會換成這份 repo 的 probes/out 絕對路徑。
import clr
import json
import os
import sys
import traceback

clr.AddReference('RevitAPI')
clr.AddReference('RevitServices')
from Autodesk.Revit.DB import *
from RevitServices.Persistence import DocumentManager

OUT_PATH = os.path.join('__OUT_DIR__', 'P01-sectionbox-viewrange.json')
TOL_MM = 3.0

result = {'probe': 'P01-sectionbox-viewrange', 'python': sys.version}


def mm(ft):
    return round(UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Millimeters), 1)


def id_value(eid):
    return eid.Value if hasattr(eid, 'Value') else eid.IntegerValue


def plane_info(doc, vr, plane):
    lid = vr.GetLevelId(plane)
    info = {'offset_mm': mm(vr.GetOffset(plane)), 'level_id': id_value(lid)}
    for name in ('Unlimited', 'LevelAbove', 'LevelBelow', 'Current'):
        if lid.Equals(getattr(PlanViewRange, name)):
            info['special'] = name
    lvl = doc.GetElement(lid)
    if isinstance(lvl, Level):
        info['level'] = lvl.Name
        info['elevation_mm'] = mm(lvl.ProjectElevation + vr.GetOffset(plane))
    return info


def plan_info(doc, v):
    vr = v.GetViewRange()
    planes = {}
    for key, plane in (('top', PlanViewPlane.TopClipPlane), ('cut', PlanViewPlane.CutPlane),
                       ('bottom', PlanViewPlane.BottomClipPlane), ('view_depth', PlanViewPlane.ViewDepthPlane)):
        planes[key] = plane_info(doc, vr, plane)
    return {
        'name': v.Name,
        # Dynamo 3.3 的 CPython3 把 .NET enum 轉成 Python int：str() 給數字、也沒有 ToString()，只能跟成員比
        'type': 'FloorPlan' if v.ViewType == ViewType.FloorPlan else 'CeilingPlan' if v.ViewType == ViewType.CeilingPlan else str(v.ViewType),
        'gen_level': v.GenLevel.Name if v.GenLevel else None,
        'right': [round(v.RightDirection.X, 6), round(v.RightDirection.Y, 6), round(v.RightDirection.Z, 6)],
        'up': [round(v.UpDirection.X, 6), round(v.UpDirection.Y, 6), round(v.UpDirection.Z, 6)],
        'view_range': planes,
    }


def box_info(v):
    bb = v.GetSectionBox()
    t = bb.Transform
    pts = []
    for x in (bb.Min.X, bb.Max.X):
        for y in (bb.Min.Y, bb.Max.Y):
            for z in (bb.Min.Z, bb.Max.Z):
                pts.append(t.OfPoint(XYZ(x, y, z)))
    return {
        'name': v.Name,
        'world_x_mm': [mm(min(p.X for p in pts)), mm(max(p.X for p in pts))],
        'world_y_mm': [mm(min(p.Y for p in pts)), mm(max(p.Y for p in pts))],
        'world_z_mm': [mm(min(p.Z for p in pts)), mm(max(p.Z for p in pts))],
        'basis_x': [round(t.BasisX.X, 6), round(t.BasisX.Y, 6), round(t.BasisX.Z, 6)],
        'basis_z': [round(t.BasisZ.X, 6), round(t.BasisZ.Y, 6), round(t.BasisZ.Z, 6)],
    }


def near(a, b):
    return abs(a - b) <= TOL_MM


try:
    doc = DocumentManager.Instance.CurrentDBDocument
    app = doc.Application
    result['revit'] = app.VersionNumber + ' ' + app.VersionBuild
    result['document'] = doc.Title
    result['user'] = app.Username

    levels = sorted(FilteredElementCollector(doc).OfClass(Level), key=lambda l: l.ProjectElevation)
    result['levels_mm'] = dict((l.Name, mm(l.ProjectElevation)) for l in levels)

    active = DocumentManager.Instance.CurrentUIDocument.ActiveView
    result['active_view'] = active.Name

    # 剖面框先讀先寫：驗收要的是它，後面讀平面出錯也不會一起丟掉
    boxes = [box_info(v) for v in FilteredElementCollector(doc).OfClass(View3D)
             if not v.IsTemplate and v.IsSectionBoxActive]
    result['section_boxes'] = boxes

    plans = [v for v in FilteredElementCollector(doc).OfClass(ViewPlan)
             if not v.IsTemplate and v.GenLevel is not None and v.GenLevel.Name == 'L3'
             and v.ViewType in (ViewType.FloorPlan, ViewType.CeilingPlan)]
    result['l3_plans'] = [plan_info(doc, v) for v in plans]

    checks = {}
    # 驗收的前提：L3 樓板平面的視景深度要設在 L2，否則 boxto3d 那條比的不是 2464
    floor = [p for p in result['l3_plans'] if p['type'] == 'FloorPlan']
    if floor:
        checks['l3_view_depth_is_l2'] = floor[0]['view_range']['view_depth'].get('level') == 'L2'
    o2v = [b for b in boxes if b['name'].startswith('{3D')]
    if o2v:
        z = o2v[0]['world_z_mm']
        checks['orient_to_view_z_mm'] = z
        checks['orient_to_view_matches'] = near(z[0], 5739) and near(z[1], 8282)
    mine = [b for b in boxes if b['name'].startswith(u'框選3D')]
    if mine:
        z = mine[0]['world_z_mm']
        checks['boxto3d_z_mm'] = z
        checks['boxto3d_bottom_is_view_depth'] = near(z[0], 2464)
    result['checks'] = checks
except Exception:
    result['error'] = traceback.format_exc()

os.makedirs(os.path.dirname(OUT_PATH), exist_ok=True)
with open(OUT_PATH, 'w', encoding='utf-8') as f:
    json.dump(result, f, ensure_ascii=False, indent=2)
OUT = OUT_PATH
