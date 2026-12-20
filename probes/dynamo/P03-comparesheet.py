# P03：驗「框選3D 對照圖紙」最近一次執行的結果。讀 last-run.json（mode＝compare_sheet），其餘全部自己從模型讀、自己算：
# 每層預期 Z 依樓層名稱讀 ProjectElevation（該層−外擴 到 上一層＋外擴，最高層用最高樓層＋10 m 不加外擴），不讀外掛算好的 z；
# 預期 u/v 由拖框兩點投影到平面方向；同一組的 3D 視圖用 Extensible Storage 的組別標記找（Schema.Lookup），不靠視圖名稱。
# 只取自 last-run 的：拖框兩點、選的樓層名稱、外擴、group_id（這些是使用者的輸入或這次執行的識別）。
# 每跑一次在輸出檔的 runs 尾端追加一筆。
import clr
import json
import os
import sys
import traceback
from datetime import datetime

clr.AddReference('RevitAPI')
clr.AddReference('RevitServices')
import System
from Autodesk.Revit.DB import *
from Autodesk.Revit.DB.ExtensibleStorage import Schema
from RevitServices.Persistence import DocumentManager

OUT_PATH = os.path.join('__OUT_DIR__', 'P03-comparesheet.json')
LAST_RUN = os.path.join(os.environ.get('LOCALAPPDATA', ''), 'BoxTo3D', 'last-run.json')
SCHEMA_GUID = '686f4516-6ef8-4676-81ab-cfcfe00afd37'
FIELDS = ['group_id', 'group_index', 'created', 'creator', 'level', 'offset_mm', 'role']
FORBIDDEN = chr(92) + ':{}[]|;<>?`~'
TOL_MM = 1.0
SHEET_TOL_MM = 0.5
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


def near(a, b, tol=TOL_MM):
    return a is not None and b is not None and abs(a - b) <= tol


def clean(s):
    return ''.join('_' if c in FORBIDDEN else c for c in (s or '').strip())


def type_name(v):
    # CPython3 把 .NET enum 轉成 int，只能跟成員比
    if v.ViewType == ViewType.FloorPlan:
        return 'FloorPlan'
    if v.ViewType == ViewType.CeilingPlan:
        return 'CeilingPlan'
    return str(v.ViewType)


def es_get(ent, name):
    try:
        return ent.Get[System.String](name)
    except Exception:
        return ent.Get[System.String](ent.Schema.GetField(name))


def read_mark(el, schema):
    if schema is None:
        return None
    ent = el.GetEntity(schema)
    if ent is None or not ent.IsValid():
        return None
    return dict((f, es_get(ent, f)) for f in FIELDS)


def outline_mm(vp):
    # 視埠框與視埠標題的聯集（紙面 mm）；讀不到標題外框就只算框
    o = vp.GetBoxOutline()
    xs = [o.MinimumPoint.X, o.MaximumPoint.X]
    ys = [o.MinimumPoint.Y, o.MaximumPoint.Y]
    try:
        lo = vp.GetLabelOutline()
        if lo is not None and not lo.IsEmpty:
            xs += [lo.MinimumPoint.X, lo.MaximumPoint.X]
            ys += [lo.MinimumPoint.Y, lo.MaximumPoint.Y]
    except Exception:
        pass
    return [mm(min(xs)), mm(min(ys)), mm(max(xs)), mm(max(ys))]


def box_mm(vp):
    o = vp.GetBoxOutline()
    return [mm(o.MinimumPoint.X), mm(o.MinimumPoint.Y), mm(o.MaximumPoint.X), mm(o.MaximumPoint.Y)]


def overlaps(a, b):
    t = SHEET_TOL_MM
    return a[0] < b[2] - t and b[0] < a[2] - t and a[1] < b[3] - t and b[1] < a[3] - t


entry = {'probe_time': datetime.now().strftime('%Y-%m-%d %H:%M:%S'), 'python': sys.version.split()[0]}
try:
    doc = DocumentManager.Instance.CurrentDBDocument
    entry['document'] = doc.Title
    with open(LAST_RUN, encoding='utf-8') as f:
        lr = json.load(f)
    entry['last_run'] = dict((k, lr.get(k)) for k in (
        'time', 'result', 'mode', 'plan', 'plan_type', 'picked_min_mm', 'picked_max_mm', 'frame_flipped',
        'offset_mm', 'group_id', 'group_index', 'sheet_number', 'sheet_created', 'levels', 'error'))

    checks = {}
    if lr.get('result') != 'ok' or lr.get('mode') != 'compare_sheet':
        checks['last_run_ok'] = False
    else:
        checks['last_run_ok'] = True
        group_id = lr['group_id']
        off = float(lr['offset_mm'])
        lr_levels = lr.get('levels') or []
        lr_names = [x['level'] for x in lr_levels]

        # 1. 預期 u/v：拖框兩點投影到平面方向（天花板平面這類 Right×Up 朝下的，X 反向讓 Z 朝上）
        plans = [v for v in FilteredElementCollector(doc).OfClass(ViewPlan)
                 if not v.IsTemplate and v.Name == lr['plan'] and type_name(v) == lr['plan_type']]
        entry['plan_matches_found'] = len(plans)
        plan = plans[0]
        right, up = vec(plan.RightDirection), vec(plan.UpDirection)
        fx = right
        if cross(right, up)[2] < 0:
            fx = [-right[0], -right[1], -right[2]]
        a, b = parse_point(lr['picked_min_mm']), parse_point(lr['picked_max_mm'])
        exp_u = sorted([dot(a, fx), dot(b, fx)])
        exp_v = sorted([dot(a, up), dot(b, up)])

        # 2. 預期 Z：依名稱讀樓層高程，上一層＝高程嚴格高於該層的最低一層
        levels = list(FilteredElementCollector(doc).OfClass(Level))
        by_name = dict((l.Name, mm(l.ProjectElevation)) for l in levels)
        highest = max(by_name.values())
        expected = {}
        for n in lr_names:
            el = by_name.get(n)
            if el is None:
                continue
            above = sorted((e, nm) for nm, e in by_name.items() if e > el + 0.5)
            expected[n] = {'elevation_mm': el,
                           'z_mm': [round(el - off, 1), round(above[0][0] + off, 1) if above else round(highest + UNLIMITED_MARGIN_MM, 1)],
                           'top_level': above[0][1] if above else None, 'fallback': not above}
        checks['levels_found'] = len(lr_names) > 0 and len(expected) == len(lr_names)
        entry['expected'] = {'u_mm': [round(x, 1) for x in exp_u], 'v_mm': [round(x, 1) for x in exp_v], 'levels': expected}
        checks['top_level_matches'] = all(
            n in expected and expected[n]['top_level'] == x.get('top_level') and expected[n]['fallback'] == bool(x.get('fallback'))
            for n, x in zip(lr_names, lr_levels))

        # 3. 同一組的 3D 視圖：帶同 group_id 的組別標記
        schema = Schema.Lookup(System.Guid(SCHEMA_GUID))
        checks['schema_found'] = schema is not None
        group_views = []
        for v in FilteredElementCollector(doc).OfClass(View3D):
            if v.IsTemplate:
                continue
            m = read_mark(v, schema)
            if m is not None and m['group_id'] == group_id:
                group_views.append((v, m))
        checks['view_count_matches'] = len(group_views) == len(lr_names)
        checks['views_match_levels'] = sorted(m['level'] for _, m in group_views) == sorted(lr_names)
        checks['marks_consistent'] = len(group_views) > 0 and all(
            m['role'] == 'view' and m['group_index'] == str(lr.get('group_index')) and near(float(m['offset_mm']), off)
            for _, m in group_views)

        actual = []
        for v, m in group_views:
            bb = v.GetSectionBox()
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
            exp = expected.get(m['level'])
            actual.append({
                'view': v.Name, 'level': m['level'], 'section_box_active': v.IsSectionBoxActive,
                'u_mm': [round(x, 1) for x in act_u], 'v_mm': [round(x, 1) for x in act_v], 'z_mm': [round(x, 1) for x in act_z],
                'uv_ok': all(near(e, r) for e, r in zip(exp_u + exp_v, act_u + act_v)),
                'z_ok': exp is not None and all(near(e, r) for e, r in zip(exp['z_mm'], act_z)),
                'basis_z_up': t.BasisZ.Z > 0.999999,
                'aligned': abs(dot(vec(t.BasisX), fx)) > 0.999999,
            })
        entry['actual'] = actual
        checks['uv_matches'] = len(actual) > 0 and all(x['uv_ok'] for x in actual)
        checks['uv_identical'] = len(actual) > 0 and all(
            all(near(p, q) for p, q in zip(x['u_mm'] + x['v_mm'], actual[0]['u_mm'] + actual[0]['v_mm'])) for x in actual)
        checks['z_matches'] = len(actual) > 0 and all(x['z_ok'] for x in actual)
        checks['basis_z_up'] = len(actual) > 0 and all(x['basis_z_up'] for x in actual)
        checks['box_aligned_with_plan'] = len(actual) > 0 and all(x['aligned'] for x in actual)
        checks['section_box_active'] = len(actual) > 0 and all(x['section_box_active'] for x in actual)

        # 4. 圖紙：BXT-使用者，每張都有視埠、同組同一列且依高程由左到右、所有視埠互不重疊、組標題在
        exp_number = 'BXT-' + clean(doc.Application.Username) if clean(doc.Application.Username) else 'BXT'
        sheets = [s for s in FilteredElementCollector(doc).OfClass(ViewSheet) if not s.IsPlaceholder and s.SheetNumber == exp_number]
        checks['sheet_found'] = len(sheets) == 1 and lr.get('sheet_number') == exp_number
        entry['sheet'] = {'expected_number': exp_number, 'found': len(sheets)}
        if sheets:
            sheet = sheets[0]
            vps = [doc.GetElement(i) for i in sheet.GetAllViewports()]
            all_rects = [outline_mm(vp) for vp in vps]
            entry['sheet']['viewports'] = len(vps)
            mine = []
            for v, m in group_views:
                hit = [vp for vp in vps if vp.ViewId.Equals(v.Id)]
                if hit:
                    mine.append((m['level'], box_mm(hit[0])))
            checks['all_on_sheet'] = len(group_views) > 0 and len(mine) == len(group_views)
            # 同一列：所有框在垂直方向有共同區段；由左到右：照高程排序後框中心 X 嚴格遞增
            checks['same_row'] = len(mine) > 0 and max(r[1] for _, r in mine) < min(r[3] for _, r in mine)
            ordered = sorted(mine, key=lambda x: by_name.get(x[0], 0))
            cx = [(r[0] + r[2]) / 2 for _, r in ordered]
            checks['left_to_right_by_elevation'] = len(cx) > 0 and all(cx[i] < cx[i + 1] for i in range(len(cx) - 1))
            pairs = [(i, j) for i in range(len(all_rects)) for j in range(i + 1, len(all_rects)) if overlaps(all_rects[i], all_rects[j])]
            checks['no_overlap'] = not pairs
            entry['sheet']['group_viewports_mm'] = [{'level': n, 'box': r} for n, r in ordered]
            entry['sheet']['overlapping_pairs'] = pairs
            titles = []
            for n in FilteredElementCollector(doc, sheet.Id).OfClass(TextNote):
                m = read_mark(n, schema)
                if m is not None and m['group_id'] == group_id and m['role'] == 'title':
                    titles.append(n.Text)
            checks['title_found'] = len(titles) == 1
            entry['sheet']['titles'] = titles
        else:
            for k in ('all_on_sheet', 'same_row', 'left_to_right_by_elevation', 'no_overlap', 'title_found'):
                checks[k] = False

        keys = ['levels_found', 'top_level_matches', 'schema_found', 'view_count_matches', 'views_match_levels',
                'marks_consistent', 'uv_matches', 'uv_identical', 'z_matches', 'basis_z_up', 'box_aligned_with_plan',
                'section_box_active', 'sheet_found', 'all_on_sheet', 'same_row', 'left_to_right_by_elevation',
                'no_overlap', 'title_found']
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
    json.dump({'probe': 'P03-comparesheet', 'runs': runs}, f, ensure_ascii=False, indent=2)
OUT = entry.get('checks', entry.get('error'))
