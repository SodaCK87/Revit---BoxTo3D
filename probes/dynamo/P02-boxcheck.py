# P02：拿外掛最近一次執行的拖框點，自己從 Revit 讀平面的方向與視圖範圍，推算「框選3D」剖面框應該長怎樣，再跟模型裡實際的框比對。
# 預期值不經外掛的程式碼：方向、視圖範圍、樓層高程都是這支自己讀、自己算，只有拖框的兩個點取自外掛的 last-run.json（那是唯一的來源）。
# 樓層區間模式（last-run 的 mode＝level_range）：Z 由這支依樓層名稱自己讀 ProjectElevation 算（起始−外擴、結束的上一層＋外擴），
# 不讀外掛算好的 z_min_mm／z_max_mm；起訖樓層名稱與外擴是使用者在對話框的輸入，只能取自 last-run。
# 每跑一次在輸出檔的 runs 尾端追加一筆，連續驗好幾種情況後一次讀。
import clr
import json
import os
import sys
import traceback
from datetime import datetime

clr.AddReference('RevitAPI')
clr.AddReference('RevitServices')
from Autodesk.Revit.DB import *
from RevitServices.Persistence import DocumentManager

OUT_PATH = os.path.join('__OUT_DIR__', 'P02-boxcheck.json')
LAST_RUN = os.path.join(os.environ.get('LOCALAPPDATA', ''), 'BoxTo3D', 'last-run.json')
TOL_MM = 1.0
UNLIMITED_MARGIN_MM = 10000.0
KEEP_RUNS = 30


def mm(ft):
    return round(UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Millimeters), 1)


def vec(p):
    return [p.X, p.Y, p.Z]


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def parse_point(s):
    return [float(x) for x in s.strip().strip('()').split(',')]


def type_name(v):
    # CPython3 把 .NET enum 轉成 int，只能跟成員比
    if v.ViewType == ViewType.FloorPlan:
        return 'FloorPlan'
    if v.ViewType == ViewType.CeilingPlan:
        return 'CeilingPlan'
    return str(v.ViewType)


def plane(doc, vr, which, gen_elev, elevs):
    lid = vr.GetLevelId(which)
    off = mm(vr.GetOffset(which))
    info = {'offset_mm': off}
    if lid.Equals(PlanViewRange.Unlimited) or lid.Equals(ElementId.InvalidElementId):
        info['kind'] = 'Unlimited'
        info['elevation_mm'] = None
    elif lid.Equals(PlanViewRange.LevelAbove):
        above = [e for e in elevs if e > gen_elev + 0.5]
        info['kind'] = 'LevelAbove'
        info['elevation_mm'] = min(above) + off if above else None
    elif lid.Equals(PlanViewRange.LevelBelow):
        below = [e for e in elevs if e < gen_elev - 0.5]
        info['kind'] = 'LevelBelow'
        info['elevation_mm'] = max(below) + off if below else None
    elif lid.Equals(PlanViewRange.Current):
        info['kind'] = 'Current'
        info['elevation_mm'] = gen_elev + off
    else:
        lvl = doc.GetElement(lid)
        info['kind'] = 'Specific'
        info['level'] = lvl.Name if isinstance(lvl, Level) else None
        info['elevation_mm'] = mm(lvl.ProjectElevation) + off if isinstance(lvl, Level) else None
    return info


def near(a, b):
    return a is not None and b is not None and abs(a - b) <= TOL_MM


entry = {'probe_time': datetime.now().strftime('%Y-%m-%d %H:%M:%S'), 'python': sys.version.split()[0]}
try:
    doc = DocumentManager.Instance.CurrentDBDocument
    entry['document'] = doc.Title
    with open(LAST_RUN, encoding='utf-8') as f:
        lr = json.load(f)
    entry['last_run'] = dict((k, lr.get(k)) for k in (
        'time', 'result', 'plan', 'plan_type', 'picked_min_mm', 'picked_max_mm', 'z_min_mm', 'z_max_mm',
        'frame_flipped', 'unlimited_fallback', 'view3d', 'view3d_created', 'view3d_was_open', 'switched', 'zoomed', 'error',
        'mode', 'start_level', 'end_level', 'top_level', 'offset_mm'))

    checks = {}
    if lr.get('result') != 'ok':
        checks['last_run_ok'] = False
    else:
        plans = [v for v in FilteredElementCollector(doc).OfClass(ViewPlan)
                 if not v.IsTemplate and v.Name == lr['plan'] and type_name(v) == lr['plan_type']]
        entry['plan_matches_found'] = len(plans)
        plan = plans[0]
        right, up = vec(plan.RightDirection), vec(plan.UpDirection)
        entry['plan_right'] = [round(x, 6) for x in right]
        entry['plan_up'] = [round(x, 6) for x in up]
        entry['plan_rotated'] = abs(right[0] - 1.0) > 1e-6
        fx = right
        if cross(right, up)[2] < 0:
            fx = [-right[0], -right[1], -right[2]]
        entry['expected_flip'] = fx is not right

        # 拖框點投影到平面方向上排序，得到預期的 u、v 範圍
        a, b = parse_point(lr['picked_min_mm']), parse_point(lr['picked_max_mm'])
        exp_u = sorted([dot(a, fx), dot(b, fx)])
        exp_v = sorted([dot(a, up), dot(b, up)])

        # 外掛與本探針都假設 PickBox 回世界座標；若其實是視圖本地座標，兩邊會一起錯而互相印證。
        # 拿平面的裁剪框（轉成世界座標）當獨立參照：拖框點要落在裁剪框內
        cb = plan.CropBox
        ct = cb.Transform
        crop = []
        for x in (cb.Min.X, cb.Max.X):
            for y in (cb.Min.Y, cb.Max.Y):
                p = ct.OfPoint(XYZ(x, y, cb.Min.Z))
                crop.append([mm(p.X), mm(p.Y), mm(p.Z)])
        crop_u = [min(dot(p, fx) for p in crop), max(dot(p, fx) for p in crop)]
        crop_v = [min(dot(p, up) for p in crop), max(dot(p, up) for p in crop)]
        entry['crop'] = {'u_mm': [round(x, 1) for x in crop_u], 'v_mm': [round(x, 1) for x in crop_v],
                         'active': plan.CropBoxActive}
        checks['picked_inside_crop'] = (crop_u[0] - TOL_MM <= exp_u[0] and exp_u[1] <= crop_u[1] + TOL_MM and
                                        crop_v[0] - TOL_MM <= exp_v[0] and exp_v[1] <= crop_v[1] + TOL_MM)

        levels = list(FilteredElementCollector(doc).OfClass(Level))
        elevs = [mm(l.ProjectElevation) for l in levels]
        gen_elev = mm(plan.GenLevel.ProjectElevation)
        vr = plan.GetViewRange()
        planes = {
            'top': plane(doc, vr, PlanViewPlane.TopClipPlane, gen_elev, elevs),
            'cut': plane(doc, vr, PlanViewPlane.CutPlane, gen_elev, elevs),
            'bottom': plane(doc, vr, PlanViewPlane.BottomClipPlane, gen_elev, elevs),
            'view_depth': plane(doc, vr, PlanViewPlane.ViewDepthPlane, gen_elev, elevs),
        }
        entry['view_range'] = planes
        hi, lo = max(elevs) + UNLIMITED_MARGIN_MM, min(elevs) - UNLIMITED_MARGIN_MM

        def up_or(p):
            return p['elevation_mm'] if p['elevation_mm'] is not None else hi

        def down_or(p):
            return p['elevation_mm'] if p['elevation_mm'] is not None else lo

        level_mode = lr.get('mode') == 'level_range'
        if level_mode:
            # 依名稱找樓層；上一層＝高程嚴格高於結束樓層的最低一層，沒有就用最高樓層＋替代值（不加外擴）
            by_name = dict((l.Name, mm(l.ProjectElevation)) for l in levels)
            off = float(lr['offset_mm'])
            s_el, e_el = by_name.get(lr['start_level']), by_name.get(lr['end_level'])
            checks['levels_found'] = s_el is not None and e_el is not None
            above = sorted((el, n) for n, el in by_name.items() if e_el is not None and el > e_el + 0.5)
            exp_top = above[0][1] if above else None
            top_z = above[0][0] + off if above else hi
            exp_z = [s_el - off if s_el is not None else None, top_z]
            entry['level_range'] = {'start_mm': s_el, 'end_mm': e_el, 'top_level': exp_top, 'offset_mm': off,
                                    'fallback': not above}
            checks['top_level_matches'] = exp_top == lr.get('top_level')
        elif lr['plan_type'] == 'CeilingPlan':
            exp_z = [down_or(planes['cut']), max(up_or(planes['top']), up_or(planes['view_depth']))]
        else:
            exp_z = [down_or(planes['view_depth']), up_or(planes['top'])]
        entry['expected'] = {'u_mm': [round(x, 1) for x in exp_u], 'v_mm': [round(x, 1) for x in exp_v],
                             'z_mm': [None if x is None else round(x, 1) for x in exp_z]}

        # 實際的框：八個角轉到世界座標，再投影到同一組平面方向
        v3 = [v for v in FilteredElementCollector(doc).OfClass(View3D) if not v.IsTemplate and v.Name == lr['view3d']][0]
        bb = v3.GetSectionBox()
        t = bb.Transform
        pts = []
        for x in (bb.Min.X, bb.Max.X):
            for y in (bb.Min.Y, bb.Max.Y):
                for z in (bb.Min.Z, bb.Max.Z):
                    p = t.OfPoint(XYZ(x, y, z))
                    pts.append([mm(p.X), mm(p.Y), mm(p.Z)])
        act_u = [min(dot(p, fx) for p in pts), max(dot(p, fx) for p in pts)]
        act_v = [min(dot(p, up) for p in pts), max(dot(p, up) for p in pts)]
        act_z = [min(p[2] for p in pts), max(p[2] for p in pts)]
        entry['actual'] = {'u_mm': [round(x, 1) for x in act_u], 'v_mm': [round(x, 1) for x in act_v],
                           'z_mm': [round(x, 1) for x in act_z], 'section_box_active': v3.IsSectionBoxActive,
                           'basis_x': [round(t.BasisX.X, 6), round(t.BasisX.Y, 6), round(t.BasisX.Z, 6)],
                           'basis_z': [round(t.BasisZ.X, 6), round(t.BasisZ.Y, 6), round(t.BasisZ.Z, 6)]}

        checks['last_run_ok'] = True
        checks['uv_matches'] = all(near(e, r) for e, r in zip(exp_u + exp_v, act_u + act_v))
        checks['z_matches'] = all(near(e, r) for e, r in zip(exp_z, act_z))
        checks['basis_z_up'] = t.BasisZ.Z > 0.999999
        checks['box_aligned_with_plan'] = abs(dot(vec(t.BasisX), fx)) > 0.999999
        keys = ['uv_matches', 'z_matches', 'basis_z_up', 'box_aligned_with_plan', 'picked_inside_crop']
        if level_mode:
            keys += ['levels_found', 'top_level_matches']
        checks['all_pass'] = all(checks[k] for k in keys)
    entry['checks'] = checks
except Exception:
    entry['error'] = traceback.format_exc()

runs = []
if os.path.exists(OUT_PATH):
    try:
        with open(OUT_PATH, encoding='utf-8') as f:
            runs = json.load(f).get('runs', [])
    except Exception:
        runs = []
runs = (runs + [entry])[-KEEP_RUNS:]
os.makedirs(os.path.dirname(OUT_PATH), exist_ok=True)
with open(OUT_PATH, 'w', encoding='utf-8') as f:
    json.dump({'probe': 'P02-boxcheck', 'runs': runs}, f, ensure_ascii=False, indent=2)
OUT = entry.get('checks', entry.get('error'))
