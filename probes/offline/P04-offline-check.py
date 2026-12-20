# -*- coding: utf-8 -*-
"""離線跑 P04：用假的 Revit 型別頂替 clr／RevitAPI／Extensible Storage，抓 Python 執行期錯誤並做陽性對照。

用法：python -X utf8 probes/offline/P04-offline-check.py     （全部 OK 才 rc=0）
正確情境照外掛應有的結果造出「清除我的全部組」之後的模型：
  圖紙 A 原有第 1、2、3 組，刪第 2 組（高 150），第 3 組往上補 170 mm；
  圖紙 B 只有我的第 1 組，刪完是空的、整張刪掉；
  圖紙 C 有我的第 1 組與一段手放的文字，刪完留著。
再逐項弄壞，每個弄壞情境要紅、而且紅在指名的那一項。
"""
import json
import os
import sys
import tempfile
import types
from pathlib import Path

SRC = str(Path(__file__).resolve().parent.parent / 'dynamo' / 'P04-managegroups.py')
WORK = tempfile.mkdtemp(prefix='bx3-p04-')
FT = 304.8
GUID = '686f4516-6ef8-4676-81ab-cfcfe00afd37'

_next_id = [100]


class EId:
    def __init__(self, v=None):
        if v is None:
            _next_id[0] += 1
            v = _next_id[0]
        self.Value = v

    def Equals(self, o): return isinstance(o, EId) and o.Value == self.Value


class XYZ:
    def __init__(self, x, y, z): self.X, self.Y, self.Z = x, y, z


class Outline:
    IsEmpty = False

    def __init__(self, r):  # r：紙面 mm [minx, miny, maxx, maxy]
        self.MinimumPoint = XYZ(r[0] / FT, r[1] / FT, 0)
        self.MaximumPoint = XYZ(r[2] / FT, r[3] / FT, 0)


class Field:
    def __init__(self, n): self.n = n


class Entity:
    def __init__(self, data): self.data = data

    def IsValid(self): return self.data is not None

    @property
    def Schema(self): return types.SimpleNamespace(GetField=lambda n: Field(n))

    @property
    def Get(self):
        data = self.data

        class _G:
            def __getitem__(self, t):
                def f(k):
                    key = k.n if isinstance(k, Field) else k
                    if key not in data:
                        raise KeyError(key)
                    return data[key]
                return f
        return _G()


class Cat:
    def __init__(self, name): self.Name = name


class Elem:
    Category = None

    def __init__(self):
        self.Id = EId()
        self.mark = None
        self.OwnerViewId = EId(-1)

    def GetEntity(self, schema): return Entity(self.mark if schema is not None else None)


class View3D(Elem):
    def __init__(self, name):
        super().__init__()
        self.Name = name


class ViewSheet(Elem):
    IsPlaceholder = False

    def __init__(self, number):
        super().__init__()
        self.SheetNumber, self.Name, self.vps = number, number, []

    def GetAllViewports(self): return [vp.Id for vp in self.vps]


class Viewport(Elem):
    Category = Cat('視埠')

    def __init__(self, sheet, view_id, box, label):
        super().__init__()
        self.OwnerViewId = sheet.Id
        self.ViewId, self.box, self.label = view_id, box, label

    def GetBoxOutline(self): return Outline(self.box)

    def GetLabelOutline(self): return Outline(self.label)


class TextNote(Elem):
    Category = Cat('文字註解')

    def __init__(self, owner, text, top_mm=0.0):
        super().__init__()
        self.OwnerViewId, self.Text = owner, text
        self.Coord = XYZ(0, top_mm / FT, 0)


class Doc:
    Title = 'fake'

    def __init__(self, els):
        self.els = els
        self.Application = types.SimpleNamespace(Username='ben')

    def all(self):
        out = list(self.els)
        for s in self.els:
            if isinstance(s, ViewSheet):
                out += s.vps
        return out

    def GetElement(self, eid):
        for e in self.all():
            if e.Id.Equals(eid):
                return e
        return None


class FEC:
    def __init__(self, doc): self.doc = doc

    def OfClass(self, cls): return [e for e in self.doc.all() if isinstance(e, cls)]

    def OwnedByView(self, vid):
        found = [e for e in self.doc.all() if e.OwnerViewId.Equals(vid)]
        return types.SimpleNamespace(WhereElementIsNotElementType=lambda: found)


def install(doc, schema_exists=True):
    db = types.ModuleType('Autodesk.Revit.DB')
    db.View3D, db.ViewSheet, db.TextNote, db.Viewport = View3D, ViewSheet, TextNote, Viewport
    db.FilteredElementCollector = FEC
    db.UnitTypeId = types.SimpleNamespace(Millimeters='mm')
    db.UnitUtils = types.SimpleNamespace(ConvertFromInternalUnits=lambda v, u: v * FT)
    db.__all__ = [k for k in vars(db) if not k.startswith('_')]
    es = types.ModuleType('Autodesk.Revit.DB.ExtensibleStorage')
    es.Schema = types.SimpleNamespace(Lookup=lambda g: (object() if schema_exists and g == GUID else None))
    sys.modules['Autodesk'] = types.ModuleType('Autodesk')
    sys.modules['Autodesk.Revit'] = types.ModuleType('Autodesk.Revit')
    sys.modules['Autodesk.Revit.DB'] = db
    sys.modules['Autodesk.Revit.DB.ExtensibleStorage'] = es
    sys.modules['clr'] = types.SimpleNamespace(AddReference=lambda n: None)
    sys.modules['System'] = types.SimpleNamespace(Guid=lambda s: s, String=str)
    rs = types.ModuleType('RevitServices.Persistence')
    rs.DocumentManager = types.SimpleNamespace(Instance=types.SimpleNamespace(CurrentDBDocument=doc))
    sys.modules['RevitServices'] = types.ModuleType('RevitServices')
    sys.modules['RevitServices.Persistence'] = rs


def mark(gid, idx, role, level=''):
    return dict(group_id=gid, group_index=str(idx), created='2026-12-20 14:05:00', creator='ben',
                level=level, offset_mm='500.0', role=role)


def add_group(w, sheet, gid, idx, top, height, levels=('L2', 'L3')):
    """照外掛排版放一組：標題在 top，視埠列頂在 top−11，框高 height−19、框下視埠標題 8 mm，整組最低緣＝top−height。"""
    els = w['els']
    note = TextNote(sheet.Id, '第 %d 組' % idx, top)
    note.mark = mark(gid, idx, 'title')
    els.append(note)
    w['notes'][gid] = note
    row_top = top - 11
    box_h = height - 11 - 8
    x = 0.0
    for n in levels:
        v = View3D('框選3D - ben - %d - %s' % (idx, n))
        v.mark = mark(gid, idx, 'view', n)
        els.append(v)
        w['views'][(gid, n)] = v
        if sheet is not None:
            vp = Viewport(sheet, v.Id, [x, row_top - box_h, x + 100, row_top], [x, row_top - box_h - 8, x + 60, row_top - box_h])
            sheet.vps.append(vp)
            w['vps'][(gid, n)] = vp
        x += 110


def build(mutate=None, lr_patch=None):
    w = {'els': [], 'notes': {}, 'views': {}, 'vps': {}, 'sheets': {}}
    sa, sb, sc = ViewSheet('BXT-ben'), ViewSheet('BXT-ben-2'), ViewSheet('BXT-ben-3')
    for s in (sa, sb, sc):
        s.mark = dict(group_id='', group_index='', created='2026-12-20 14:05:00', creator='ben', level='', offset_mm='', role='sheet')
    w['sheets'] = {'A': sa, 'B': sb, 'C': sc}
    # A：第 1 組（高 100）在 0；第 2 組（高 150）原在 −120、已刪；第 3 組（高 80）原在 −290，補位上移 170 到 −120
    add_group(w, sa, 'g1', 1, 0.0, 100)
    add_group(w, sa, 'g3', 3, -120.0, 80, levels=('L2', 'L3', 'L4'))
    # C：第 1 組已刪，剩手放的文字
    hand = TextNote(sc.Id, '手寫備註', -50.0)
    w['hand'] = hand
    # 圖紙 B 已刪，不在模型裡
    w['els'] += [sa, sc, hand]
    lr = {'time': 'x', 'result': 'ok', 'mode': 'manage_groups', 'action': 'clear_mine', 'user': 'ben',
          'deleted_group_ids': ['g2', 'g9', 'g7'], 'deleted_views': 5, 'deleted_titles': 3,
          'sheets': [
              {'sheet_number': sa.SheetNumber, 'sheet_id': sa.Id.Value, 'deleted_here': ['g2'], 'shift_mm': {'g1': 0.0, 'g3': 170.0},
               'remaining_groups': 2, 'other_elements': 0, 'other_categories': {}, 'sheet_deleted': False},
              {'sheet_number': sb.SheetNumber, 'sheet_id': sb.Id.Value, 'deleted_here': ['g9'], 'shift_mm': {},
               'remaining_groups': 0, 'other_elements': 0, 'other_categories': {}, 'sheet_deleted': True},
              {'sheet_number': sc.SheetNumber, 'sheet_id': sc.Id.Value, 'deleted_here': ['g7'], 'shift_mm': {},
               'remaining_groups': 0, 'other_elements': 1, 'other_categories': {'文字註解': 1}, 'sheet_deleted': False},
          ],
          'deleted_sheets': [{'sheet_number': sb.SheetNumber, 'sheet_id': sb.Id.Value}]}
    if mutate:
        mutate(w, lr)
    if lr_patch:
        lr_patch(lr)
    doc = Doc(w['els'])
    os.makedirs(os.path.join(WORK, 'BoxTo3D'), exist_ok=True)
    with open(os.path.join(WORK, 'BoxTo3D', 'last-run.json'), 'w', encoding='utf-8') as f:
        json.dump(lr, f, ensure_ascii=False)
    return doc


def run(doc, schema_exists=True):
    install(doc, schema_exists)
    os.environ['LOCALAPPDATA'] = WORK
    code = open(SRC, encoding='utf-8').read().replace('__OUT_DIR__', WORK.replace(chr(92), '/'))
    g = {}
    exec(compile(code, SRC, 'exec'), g)
    return g['entry']


# ---- 弄壞的方法 ----
def title_left(w, lr):
    # 第 2 組的標題沒刪，留在圖紙 A 右邊
    n = TextNote(w['sheets']['A'].Id, '第 2 組', -120.0)
    n.mark = mark('g2', 2, 'title')
    w['els'].append(n)


def view_left(w, lr):
    # 第 2 組的一張 3D 視圖沒刪（視埠已不在圖紙上）
    v = View3D('框選3D - ben - 2 - L2')
    v.mark = mark('g2', 2, 'view', 'L2')
    w['els'].append(v)


def viewport_left(w, lr):
    # 第 2 組的一張視圖與它的視埠還在圖紙 A 上
    v = View3D('框選3D - ben - 2 - L4')
    v.mark = mark('g2', 2, 'view', 'L4')
    w['els'].append(v)
    w['sheets']['A'].vps.append(Viewport(w['sheets']['A'], v.Id, [900, -100, 1000, 0], [900, -108, 960, -100]))


def below_not_moved(w, lr):
    # 第 3 組沒補位，還在原本的 −290
    for vp in [vp for (g, _), vp in w['vps'].items() if g == 'g3']:
        vp.box = [vp.box[0], vp.box[1] - 170, vp.box[2], vp.box[3] - 170]
        vp.label = [vp.label[0], vp.label[1] - 170, vp.label[2], vp.label[3] - 170]
    w['notes']['g3'].Coord = XYZ(0, -290.0 / FT, 0)


def moved_too_far(w, lr):
    # 第 3 組補過頭，壓到第 1 組
    for vp in [vp for (g, _), vp in w['vps'].items() if g == 'g3']:
        vp.box = [vp.box[0], vp.box[1] + 40, vp.box[2], vp.box[3] + 40]
        vp.label = [vp.label[0], vp.label[1] + 40, vp.label[2], vp.label[3] + 40]
    w['notes']['g3'].Coord = XYZ(0, -80.0 / FT, 0)


def empty_sheet_kept(w, lr):
    # 圖紙 B 刪光了卻沒刪（外掛判斷錯，紀錄也說沒刪）
    w['els'].append(w['sheets']['B'])
    lr['sheets'][1]['sheet_deleted'] = False
    lr['deleted_sheets'] = []


def sheet_said_deleted_but_exists(w, lr):
    w['els'].append(w['sheets']['B'])


def manual_sheet_deleted(w, lr):
    # 圖紙 C 有手放的文字卻被刪了（空圖紙判斷反了）
    w['els'].remove(w['sheets']['C'])
    w['els'].remove(w['hand'])
    lr['sheets'][2]['sheet_deleted'] = True
    lr['deleted_sheets'].append({'sheet_number': w['sheets']['C'].SheetNumber, 'sheet_id': w['sheets']['C'].Id.Value})


def kept_sheet_missing(w, lr):
    w['els'].remove(w['sheets']['C'])
    w['els'].remove(w['hand'])


def remaining_lost_viewport(w, lr):
    s = w['sheets']['A']
    s.vps.remove(w['vps'][('g3', 'L4')])


bad = 0
e = run(build())
ok = 'error' not in e and e['checks'].get('all_pass') is True
bad += not ok
print('OK ' if ok else 'BAD', '正確情境', e.get('error') or sorted(k for k, v in e['checks'].items() if v is False))
if ok:
    a = e['sheets'][0]
    ok = a['gaps'] == [{'upper': 'g1', 'lower': 'g3', 'gap_mm': 20.0, 'ok': True}] and e['sheets'][2]['other_elements'] == 1
    bad += not ok
    print('OK ' if ok else 'BAD', '正確情境數字', a['gaps'], e['sheets'][2].get('other_elements'))

# 指名的檢查要真的是紅的那一條
SPECIFIC = [
    ('組沒刪乾淨_標題', title_left, 'deleted_titles_gone'),
    ('組沒刪乾淨_視圖', view_left, 'deleted_views_gone'),
    ('組沒刪乾淨_視埠', viewport_left, 'deleted_viewports_gone'),
    ('下面沒補位', below_not_moved, 'gaps_equal_group_gap'),
    ('補過頭壓到上一組_組距', moved_too_far, 'gaps_equal_group_gap'),
    ('補過頭壓到上一組_重疊', moved_too_far, 'no_overlap'),
    ('空圖紙沒刪', empty_sheet_kept, 'empty_sheets_deleted'),
    ('紀錄說刪了圖紙卻還在', sheet_said_deleted_but_exists, 'deleted_sheets_gone'),
    ('有手放東西的圖紙被刪', manual_sheet_deleted, 'manual_sheets_kept'),
    ('沒刪的圖紙不見了', kept_sheet_missing, 'kept_sheets_present'),
    ('留下的組少一張視埠', remaining_lost_viewport, 'remaining_have_viewports'),
]
for name, fn, key in SPECIFIC:
    e = run(build(mutate=fn))
    reds = sorted(k for k, v in e.get('checks', {}).items() if v is False)
    ok = 'error' not in e and e['checks'].get(key) is False and e['checks'].get('all_pass') is False
    bad += not ok
    print('OK ' if ok else 'BAD', name, '指名紅燈', key, '紅：', reds, e.get('error') or '')

# 不是視圖管理的紀錄（例如剛跑完對照圖紙）：只記 last_run_ok=False，不擲例外
e = run(build(lr_patch=lambda lr: lr.update(mode='compare_sheet')))
ok = e.get('checks') == {'last_run_ok': False}
bad += not ok
print('OK ' if ok else 'BAD', '別的模式的紀錄', e.get('checks'), e.get('error'))

# 被作用中視圖擋下的那次（result 不是 ok）
e = run(build(lr_patch=lambda lr: lr.update(result='active_view_blocked')))
ok = e.get('checks') == {'last_run_ok': False}
bad += not ok
print('OK ' if ok else 'BAD', '被擋下的紀錄', e.get('checks'), e.get('error'))

# schema 從沒建過：記成 schema_found=False 且整體不過，不擲例外
e = run(build(), schema_exists=False)
ok = 'error' not in e and e['checks'].get('schema_found') is False and e['checks'].get('all_pass') is False
bad += not ok
print('OK ' if ok else 'BAD', 'schema 不存在', e.get('error') or '')

runs = json.load(open(os.path.join(WORK, 'P04-managegroups.json'), encoding='utf-8'))['runs']
ok = len(runs) == len(SPECIFIC) + 4
bad += not ok
print('OK ' if ok else 'BAD', 'runs 累積筆數', len(runs))
sys.exit(1 if bad else 0)
