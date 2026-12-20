# P04：驗「框選3D 視圖管理」最近一次刪除（刪一組或清除我的全部組）的結果。讀 last-run.json（mode＝manage_groups），其餘從模型讀：
# 刪掉的 group_id 在模型裡已沒有 3D 視圖、視埠、組標題；受影響而留下的圖紙上，其餘每組的視圖都還有視埠、
# 相鄰兩組間距等於外掛的組距 20 mm（容差 1 mm）、視埠與各組上下範圍互不重疊；
# last-run 說刪掉的圖紙已不存在、沒刪的仍在；留下的圖紙不是空的（不然該刪）；刪掉的圖紙在刪除前沒有手放的東西。
# 組別一律用 Extensible Storage 的組別標記認（Schema.Lookup），不靠名稱。每跑一次在輸出檔的 runs 尾端追加一筆。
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

OUT_PATH = os.path.join('__OUT_DIR__', 'P04-managegroups.json')
LAST_RUN = os.path.join(os.environ.get('LOCALAPPDATA', ''), 'BoxTo3D', 'last-run.json')
SCHEMA_GUID = '686f4516-6ef8-4676-81ab-cfcfe00afd37'
FIELDS = ['group_id', 'group_index', 'created', 'creator', 'level', 'offset_mm', 'role']
GROUP_GAP_MM = 20.0
TOL_MM = 1.0
SHEET_TOL_MM = 0.5
KEEP_RUNS = 30


def mm(ft):
    return round(UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Millimeters), 1)


def id_value(eid):
    # 2024 起是 Value；2022、2023 只有 IntegerValue（2026 已移除 IntegerValue）
    try:
        return int(eid.Value)
    except Exception:
        return int(eid.IntegerValue)


def es_get(ent, name):
    try:
        return ent.Get[System.String](name)
    except Exception:
        return ent.Get[System.String](ent.Schema.GetField(name))


def read_mark(el, schema):
    if schema is None or el is None:
        return None
    ent = el.GetEntity(schema)
    if ent is None or not ent.IsValid():
        return None
    return dict((f, es_get(ent, f)) for f in FIELDS)


def outline_mm(vp):
    # 視埠框與視埠標題的聯集（紙面 mm），與外掛 SheetGeometry.UnionMm 相同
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


def overlaps(a, b):
    t = SHEET_TOL_MM
    return a[0] < b[2] - t and b[0] < a[2] - t and a[1] < b[3] - t and b[1] < a[3] - t


def y_overlaps(a, b):
    # a、b：[top, bottom]
    return a[1] < b[0] - SHEET_TOL_MM and b[1] < a[0] - SHEET_TOL_MM


def sheet_state(doc, sheet, schema):
    """一張圖紙上的外掛組（依 group_id：視埠外框、標題插入點 Y）與非外掛元素數。"""
    groups = {}
    sid = id_value(sheet.Id)
    plugin_ids = set()
    for vid in sheet.GetAllViewports():
        vp = doc.GetElement(vid)
        if vp is None:
            continue
        m = read_mark(doc.GetElement(vp.ViewId), schema)
        if m is None or m['role'] != 'view' or not m['group_id']:
            continue
        plugin_ids.add(id_value(vp.Id))
        g = groups.setdefault(m['group_id'], {'rects': [], 'titles': [], 'view_ids': []})
        g['rects'].append(outline_mm(vp))
        g['view_ids'].append(id_value(vp.ViewId))
    for n in FilteredElementCollector(doc).OfClass(TextNote):
        if id_value(n.OwnerViewId) != sid:
            continue
        m = read_mark(n, schema)
        if m is None or m['role'] != 'title' or not m['group_id']:
            continue
        plugin_ids.add(id_value(n.Id))
        groups.setdefault(m['group_id'], {'rects': [], 'titles': [], 'view_ids': []})['titles'].append(mm(n.Coord.Y))
    others = []
    for e in FilteredElementCollector(doc).OwnedByView(sheet.Id).WhereElementIsNotElementType():
        if e.Category is None or id_value(e.Id) in plugin_ids:
            continue
        others.append(e.Category.Name)
    bands = {}
    for gid, g in groups.items():
        if not g['rects'] and not g['titles']:
            continue
        top = max(g['titles'] + [r[3] for r in g['rects']])
        bottom = min(r[1] for r in g['rects']) if g['rects'] else top
        bands[gid] = [top, bottom]
    return groups, bands, others


entry = {'probe_time': datetime.now().strftime('%Y-%m-%d %H:%M:%S'), 'python': sys.version.split()[0]}
try:
    doc = DocumentManager.Instance.CurrentDBDocument
    entry['document'] = doc.Title
    with open(LAST_RUN, encoding='utf-8') as f:
        lr = json.load(f)
    entry['last_run'] = dict((k, lr.get(k)) for k in (
        'time', 'revit', 'addin_version', 'result', 'mode', 'action', 'user', 'deleted_group_ids', 'deleted_groups',
        'deleted_views', 'deleted_titles', 'sheets', 'deleted_sheets', 'active_view_switched_from', 'active_view_switched_to',
        'error', 'execute_started_at', 'execute_ended_at', 'timing_ms'))

    checks = {}
    if lr.get('result') != 'ok' or lr.get('mode') != 'manage_groups':
        checks['last_run_ok'] = False
    else:
        checks['last_run_ok'] = True
        schema = Schema.Lookup(System.Guid(SCHEMA_GUID))
        checks['schema_found'] = schema is not None
        deleted = set(lr.get('deleted_group_ids') or [])
        checks['deleted_listed'] = len(deleted) > 0

        # 1. 刪掉的組：視圖、視埠、標題都不在
        left_views, left_vps, left_titles = [], [], []
        for v in FilteredElementCollector(doc).OfClass(View3D):
            m = read_mark(v, schema)
            if m is not None and m['group_id'] in deleted:
                left_views.append(v.Name)
        for vp in FilteredElementCollector(doc).OfClass(Viewport):
            m = read_mark(doc.GetElement(vp.ViewId), schema)
            if m is not None and m['group_id'] in deleted:
                left_vps.append(id_value(vp.Id))
        for n in FilteredElementCollector(doc).OfClass(TextNote):
            m = read_mark(n, schema)
            if m is not None and m['role'] == 'title' and m['group_id'] in deleted:
                left_titles.append(n.Text)
        checks['deleted_views_gone'] = not left_views
        checks['deleted_viewports_gone'] = not left_vps
        checks['deleted_titles_gone'] = not left_titles
        entry['leftovers'] = {'views': left_views, 'viewports': left_vps, 'titles': left_titles}

        # 2. 受影響的圖紙
        all_sheets = [s for s in FilteredElementCollector(doc).OfClass(ViewSheet) if not s.IsPlaceholder]
        by_id = dict((id_value(s.Id), s) for s in all_sheets)
        all_views = {}
        for v in FilteredElementCollector(doc).OfClass(View3D):
            m = read_mark(v, schema)
            if m is not None and m['role'] == 'view' and m['group_id']:
                all_views.setdefault(m['group_id'], []).append(id_value(v.Id))

        sheet_logs = lr.get('sheets') or []
        deleted_sheet_ids = set(int(x['sheet_id']) for x in (lr.get('deleted_sheets') or []))
        report = []
        kept_present, gone, viewports_ok, gaps_ok, no_overlap, not_empty, manual_kept = True, True, True, True, True, True, True
        for sl in sheet_logs:
            sid = int(sl['sheet_id'])
            r = {'sheet_number': sl.get('sheet_number'), 'sheet_deleted': bool(sl.get('sheet_deleted'))}
            if sl.get('sheet_deleted'):
                exists = sid in by_id
                r['exists'] = exists
                gone = gone and not exists and sid in deleted_sheet_ids
                # 刪掉的圖紙刪除前必須沒有手放的東西、也沒有留下的組
                ok = int(sl.get('other_elements') or 0) == 0 and int(sl.get('remaining_groups') or 0) == 0
                r['was_empty'] = ok
                manual_kept = manual_kept and ok
                report.append(r)
                continue
            sheet = by_id.get(sid)
            r['exists'] = sheet is not None
            kept_present = kept_present and sheet is not None and sid not in deleted_sheet_ids
            if sheet is None:
                report.append(r)
                continue
            groups, bands, others = sheet_state(doc, sheet, schema)
            r['groups'] = sorted(groups.keys())
            r['other_elements'] = len(others)
            r['other_categories'] = sorted(set(others))
            # 留下的圖紙要嘛還有組、要嘛有手放的東西，不然該刪
            nonempty = len(groups) > 0 or len(others) > 0
            r['not_empty'] = nonempty
            not_empty = not_empty and nonempty
            # 留下的每組（last-run 記的 shift_mm 鍵）：每張帶標記的視圖都還在這張圖紙上有視埠
            missing = []
            for gid in (sl.get('shift_mm') or {}).keys():
                on_sheet = set(groups.get(gid, {}).get('view_ids', []))
                for v in all_views.get(gid, []):
                    if v not in on_sheet:
                        missing.append(gid)
                        break
                if gid not in all_views:
                    missing.append(gid)
            r['groups_missing_viewports'] = missing
            viewports_ok = viewports_ok and not missing
            # 相鄰兩組：依頂端由上往下排，上一組底到下一組頂要等於組距（壓到上一組時是負的，一樣算錯）
            ordered = sorted(bands.items(), key=lambda kv: -kv[1][0])
            gaps = []
            for (ka, a), (kb, b) in zip(ordered, ordered[1:]):
                gap = round(a[1] - b[0], 1)
                gaps.append({'upper': ka, 'lower': kb, 'gap_mm': gap, 'ok': abs(gap - GROUP_GAP_MM) <= TOL_MM})
            r['gaps'] = gaps
            gaps_ok = gaps_ok and all(g['ok'] for g in gaps)
            rects = [rc for g in groups.values() for rc in g['rects']]
            pairs = [(i, j) for i in range(len(rects)) for j in range(i + 1, len(rects)) if overlaps(rects[i], rects[j])]
            band_list = list(bands.items())
            band_pairs = [(band_list[i][0], band_list[j][0]) for i in range(len(band_list)) for j in range(i + 1, len(band_list))
                          if y_overlaps(band_list[i][1], band_list[j][1])]
            r['overlapping_viewports'] = pairs
            r['overlapping_groups'] = band_pairs
            no_overlap = no_overlap and not pairs and not band_pairs
            r['bands_mm'] = dict(bands)
            report.append(r)
        # last-run 列的刪除圖紙都要在 sheets 裡標成刪掉、而且真的不在
        for sid in deleted_sheet_ids:
            gone = gone and sid not in by_id
        entry['sheets'] = report
        checks['deleted_sheets_gone'] = gone
        checks['kept_sheets_present'] = kept_present
        checks['remaining_have_viewports'] = viewports_ok
        checks['gaps_equal_group_gap'] = gaps_ok
        checks['no_overlap'] = no_overlap
        checks['empty_sheets_deleted'] = not_empty
        checks['manual_sheets_kept'] = manual_kept
        keys = ['schema_found', 'deleted_listed', 'deleted_views_gone', 'deleted_viewports_gone', 'deleted_titles_gone',
                'deleted_sheets_gone', 'kept_sheets_present', 'remaining_have_viewports', 'gaps_equal_group_gap',
                'no_overlap', 'empty_sheets_deleted', 'manual_sheets_kept']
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
    json.dump({'probe': 'P04-managegroups', 'runs': runs}, f, ensure_ascii=False, indent=2)
OUT = entry.get('checks', entry.get('error'))
