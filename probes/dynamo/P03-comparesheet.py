# P03：驗「框選3D 對照圖紙」最近一次執行的結果。讀 last-run.json（mode＝compare_sheet），其餘全部自己從模型讀、自己算：
# 每層預期 Z 依樓層名稱讀 ProjectElevation（該層−外擴 到 上一層＋外擴，最高層用最高樓層＋10 m 不加外擴），不讀外掛算好的 z；
# 預期 u/v 由拖框兩點投影到平面方向；同一組的 3D 視圖用 Extensible Storage 的組別標記找（Schema.Lookup），不靠視圖名稱。
# 只取自 last-run 的：拖框兩點、選的樓層名稱、外擴、group_id、圖紙編號（這些是使用者的輸入或這次執行的識別）；
# 取代模式另取被取代那組的 group_id 與它和下面各組「取代前」的上下緣（取代後模型裡已經量不到）。
# 每張新 3D 另驗：沒有視圖樣板、比例 1:100、基準與範圍類別已隱藏；圖紙另驗帶 role＝sheet 的圖紙標記。
# 組序號（v0.4.2）：新增一組＝這張圖紙上「其他組」用掉的號碼裡最小空號（只看這張圖紙的 view／title 標記），取代＝被取代那組的號碼。
# last-run 的分段計時（timing_ms 與前後兩次的時間差）原樣帶進 runs，不檢查。
# 每跑一次在輸出檔的 runs 尾端追加一筆。
import clr
import json
import os
import re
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
VIEW_SCALE = 100
CROP_MARGIN_MM = 300.0
# 對照 3D 要隱藏的類別（模型裡沒有這個類別的略過）
HIDDEN_BICS = ['OST_Levels', 'OST_Grids', 'OST_VolumeOfInterest', 'OST_CLines', 'OST_SectionBox']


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


def hidden_check(doc, v):
    # 回傳沒隱藏的類別名稱
    missing = []
    for name in HIDDEN_BICS:
        cat = Category.GetCategory(doc, getattr(BuiltInCategory, name))
        if cat is None:
            continue
        if not v.GetCategoryHidden(cat.Id):
            missing.append(name)
    return missing


def crop_check(v, pts):
    # 裁剪框要開、要包住剖面框八個角的投影，而且不比投影大超過兩邊的留白（BXT-005）
    crop = v.CropBox
    ct = crop.Transform
    o = [mm(ct.Origin.X), mm(ct.Origin.Y), mm(ct.Origin.Z)]
    rx, ry = vec(ct.BasisX), vec(ct.BasisY)
    xs = [dot([p[0] - o[0], p[1] - o[1], p[2] - o[2]], rx) for p in pts]
    ys = [dot([p[0] - o[0], p[1] - o[1], p[2] - o[2]], ry) for p in pts]
    c = [mm(crop.Min.X), mm(crop.Min.Y), mm(crop.Max.X), mm(crop.Max.Y)]
    contains = min(xs) >= c[0] - TOL_MM and max(xs) <= c[2] + TOL_MM and min(ys) >= c[1] - TOL_MM and max(ys) <= c[3] + TOL_MM
    tight = (c[2] - c[0]) <= (max(xs) - min(xs)) + 2 * CROP_MARGIN_MM + TOL_MM and \
        (c[3] - c[1]) <= (max(ys) - min(ys)) + 2 * CROP_MARGIN_MM + TOL_MM
    return {'crop_active': bool(v.CropBoxActive), 'crop_visible': bool(v.CropBoxVisible),
            'crop_mm': [round(x, 1) for x in c], 'crop_contains': contains, 'crop_tight': tight}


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
        'time', 'revit', 'addin_version', 'result', 'mode', 'plan', 'plan_type', 'picked_min_mm', 'picked_max_mm', 'frame_flipped',
        'offset_mm', 'group_id', 'group_index', 'sheet_number', 'sheet_name', 'sheet_renamed', 'sheet_created', 'sheet_choice', 'sheet_mark_added',
        'group_action', 'replaced_group_id', 'replaced_group_index', 'replaced_top_mm', 'replaced_bottom_mm',
        'below_groups', 'shift_mm', 'levels', 'error',
        'execute_started_at', 'execute_ended_at', 'previous_end_at', 'previous_command', 'previous_result',
        'since_previous_end_ms', 'timing_ms'))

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
            not_hidden = hidden_check(doc, v)
            cc = crop_check(v, pts)
            actual.append({
                'crop': cc,
                'crop_ok': cc['crop_active'] and cc['crop_contains'] and cc['crop_tight'],
                'template_invalid': v.ViewTemplateId.Equals(ElementId.InvalidElementId),
                'scale': v.Scale,
                'not_hidden': not_hidden,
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
        checks['no_view_template'] = len(actual) > 0 and all(x['template_invalid'] for x in actual)
        checks['scale_100'] = len(actual) > 0 and all(x['scale'] == VIEW_SCALE for x in actual)
        checks['categories_hidden'] = len(actual) > 0 and all(not x['not_hidden'] for x in actual)
        checks['crop_fits_section_box'] = len(actual) > 0 and all(x['crop_ok'] for x in actual)

        # 4. 圖紙：BXT-使用者（第 2 張起 -2、-3…）且帶圖紙標記，每張都有視埠、同組同一列且依高程由左到右、
        #    所有視埠互不重疊、組標題在
        user = clean(doc.Application.Username)
        exp_pattern = '^' + re.escape('BXT-' + user if user else 'BXT') + '(-[0-9]+)?$'
        number = lr.get('sheet_number') or ''
        sheets = [s for s in FilteredElementCollector(doc).OfClass(ViewSheet) if not s.IsPlaceholder and s.SheetNumber == number]
        checks['sheet_found'] = len(sheets) == 1 and re.match(exp_pattern, number) is not None
        entry['sheet'] = {'number': number, 'expected_pattern': exp_pattern, 'found': len(sheets)}
        sheet_mark = read_mark(sheets[0], schema) if sheets else None
        checks['sheet_marked'] = sheet_mark is not None and sheet_mark['role'] == 'sheet' and sheet_mark['group_id'] == ''
        entry['sheet']['sheet_mark'] = sheet_mark
        # 圖紙名稱：對話框可改名，實際 Name 要等於紀錄的名稱（舊版紀錄沒有 sheet_name 就不檢查）
        has_name = 'sheet_name' in lr
        if has_name:
            entry['sheet']['name'] = sheets[0].Name if sheets else None
            checks['sheet_name_matches'] = bool(sheets) and sheets[0].Name == lr.get('sheet_name')
        replace = lr.get('group_action') == 'replace'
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
            title_tops = {}
            for n in FilteredElementCollector(doc, sheet.Id).OfClass(TextNote):
                m = read_mark(n, schema)
                if m is None or m['role'] != 'title':
                    continue
                title_tops.setdefault(m['group_id'], []).append(mm(n.Coord.Y))
                if m['group_id'] == group_id:
                    titles.append(n.Text)
            checks['title_found'] = len(titles) == 1
            entry['sheet']['titles'] = titles

            # 組序號：這張圖紙上其他組（視埠的 3D 視圖標記與圖紙上的組標題標記）用掉的號碼，取最小空號
            others = set()
            for vp in vps:
                m = read_mark(doc.GetElement(vp.ViewId), schema)
                if m is not None and m['role'] == 'view' and m['group_id'] and m['group_id'] != group_id:
                    others.add(m['group_index'])
            for n in FilteredElementCollector(doc, sheet.Id).OfClass(TextNote):
                m = read_mark(n, schema)
                if m is not None and m['role'] == 'title' and m['group_id'] and m['group_id'] != group_id:
                    others.add(m['group_index'])
            used = set()
            for x in others:
                try:
                    used.add(int(x))
                except (TypeError, ValueError):
                    pass
            smallest = 1
            while smallest in used:
                smallest += 1
            entry['sheet']['other_group_indexes'] = sorted(used)
            entry['sheet']['smallest_free_index'] = smallest
            if not replace:
                checks['group_index_smallest_free'] = str(lr.get('group_index')) == str(smallest)

            if replace:
                # 5. 取代：舊組的視圖與標題都不在、組序號沿用、新組在舊組頂端、下面各組與新組的距離和自己的高度都沒變
                old_id = lr.get('replaced_group_id')
                leftovers = []
                for cls in (View3D, TextNote):
                    for e in FilteredElementCollector(doc).OfClass(cls):
                        m = read_mark(e, schema)
                        if m is not None and m['group_id'] == old_id:
                            leftovers.append(e.Name if cls is View3D else e.Text)
                checks['old_group_gone'] = bool(old_id) and old_id != group_id and not leftovers
                checks['group_index_kept'] = str(lr.get('group_index')) == str(lr.get('replaced_group_index'))
                new_top = (title_tops.get(group_id) or [None])[0]
                checks['at_original_top'] = near(new_top, lr.get('replaced_top_mm'))
                vp_by_group = {}
                for vp in vps:
                    m = read_mark(doc.GetElement(vp.ViewId), schema)
                    if m is not None and m['role'] == 'view':
                        vp_by_group.setdefault(m['group_id'], []).append(outline_mm(vp))
                new_rects = vp_by_group.get(group_id) or []
                new_bottom = min(r[1] for r in new_rects) if new_rects else None
                below = []
                for bg in lr.get('below_groups') or []:
                    rects = vp_by_group.get(bg['group_id']) or []
                    tops = title_tops.get(bg['group_id']) or []
                    top = max(tops) if tops else (max(r[3] for r in rects) if rects else None)
                    bottom = min(r[1] for r in rects) if rects else top
                    gap_before = float(lr['replaced_bottom_mm']) - float(bg['top_before_mm'])
                    height_before = float(bg['top_before_mm']) - float(bg['bottom_before_mm'])
                    ok = (top is not None and new_bottom is not None and near(new_bottom - top, gap_before)
                          and near(top - bottom, height_before))
                    below.append({'group_id': bg['group_id'], 'top_mm': top, 'bottom_mm': bottom,
                                  'gap_before_mm': round(gap_before, 1),
                                  'gap_now_mm': round(new_bottom - top, 1) if top is not None and new_bottom is not None else None,
                                  'ok': ok})
                checks['below_gaps_kept'] = all(x['ok'] for x in below)
                entry['replace'] = {'leftovers': leftovers, 'new_top_mm': new_top, 'new_bottom_mm': new_bottom, 'below': below}
        else:
            for k in ('all_on_sheet', 'same_row', 'left_to_right_by_elevation', 'no_overlap', 'title_found'):
                checks[k] = False
            if not replace:
                checks['group_index_smallest_free'] = False
            if replace:
                for k in ('old_group_gone', 'group_index_kept', 'at_original_top', 'below_gaps_kept'):
                    checks[k] = False

        keys = ['levels_found', 'top_level_matches', 'schema_found', 'view_count_matches', 'views_match_levels',
                'marks_consistent', 'uv_matches', 'uv_identical', 'z_matches', 'basis_z_up', 'box_aligned_with_plan',
                'section_box_active', 'no_view_template', 'scale_100', 'categories_hidden', 'crop_fits_section_box',
                'sheet_found', 'sheet_marked', 'all_on_sheet', 'same_row', 'left_to_right_by_elevation',
                'no_overlap', 'title_found']
        if has_name:
            keys += ['sheet_name_matches']
        if replace:
            keys += ['old_group_gone', 'group_index_kept', 'at_original_top', 'below_gaps_kept']
        else:
            keys += ['group_index_smallest_free']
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
