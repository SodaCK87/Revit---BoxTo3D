# -*- coding: utf-8 -*-
"""離線跑 P03：用假的 Revit 型別頂替 clr／RevitAPI／Extensible Storage，抓 Python 執行期錯誤並做陽性對照。

用法：python -X utf8 probes/offline/P03-offline-check.py     （全部 OK 才 rc=0）
假型別只模擬 P03 用到的成員；樓層高程取自 Snowdon Towers Sample HVAC.rvt，圖紙排版照外掛的 SheetLayout（框 100×80 mm、標題在框下 8 mm）。
"""
import copy
import json
import math
import os
import sys
import tempfile
import types
from pathlib import Path

SRC = str(Path(__file__).resolve().parent.parent / 'dynamo' / 'P03-comparesheet.py')
WORK = tempfile.mkdtemp(prefix='bx3-p03-')
FT = 304.8
GUID = '686f4516-6ef8-4676-81ab-cfcfe00afd37'
ELEV = {'P': -5156.2, 'L2': 2463.8, 'L3': 5740.4, 'L4': 9804.4, 'R2': 17932.4}

_next_id = [100]


class EId:
    def __init__(self, v=None):
        if v is None:
            _next_id[0] += 1
            v = _next_id[0]
        self.v = v

    def Equals(self, o): return isinstance(o, EId) and o.v == self.v


class XYZ:
    def __init__(self, x, y, z): self.X, self.Y, self.Z = x, y, z


class Transform:
    def __init__(self, bx, by, bz):
        self.BasisX, self.BasisY, self.BasisZ = XYZ(*bx), XYZ(*by), XYZ(*bz)

    def OfPoint(self, p):
        b = (self.BasisX, self.BasisY, self.BasisZ)
        return XYZ(*[p.X * b[0].__dict__[c] + p.Y * b[1].__dict__[c] + p.Z * b[2].__dict__[c] for c in 'XYZ'])


class BB:
    def __init__(self, mn, mx, t): self.Min, self.Max, self.Transform = XYZ(*mn), XYZ(*mx), t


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
                    # 模擬 Get<string>(string)；名稱錯了就擲例外（真 API 也會）
                    key = k.n if isinstance(k, Field) else k
                    if key not in data:
                        raise KeyError(key)
                    return data[key]
                return f
        return _G()


class Elem:
    def __init__(self):
        self.Id = EId()
        self.mark = None

    def GetEntity(self, schema): return Entity(self.mark if schema is not None else None)


class Level(Elem):
    def __init__(self, name, mm_):
        super().__init__()
        self.Name, self.ProjectElevation = name, mm_ / FT


class ViewPlan(Elem):
    IsTemplate = False

    def __init__(self, name, vt, right, up):
        super().__init__()
        self.Name, self.ViewType = name, vt
        self.RightDirection, self.UpDirection = XYZ(*right), XYZ(*up)


class View3D(Elem):
    IsTemplate = False
    IsSectionBoxActive = True

    def __init__(self, name, bb):
        super().__init__()
        self.Name, self._bb = name, bb

    def GetSectionBox(self): return self._bb


class ViewSheet(Elem):
    IsPlaceholder = False

    def __init__(self, number):
        super().__init__()
        self.SheetNumber, self.vps = number, []

    def GetAllViewports(self): return [vp.Id for vp in self.vps]


class Viewport(Elem):
    def __init__(self, view_id, box, label):
        super().__init__()
        self.ViewId, self.box, self.label = view_id, box, label

    def GetBoxOutline(self): return Outline(self.box)

    def GetLabelOutline(self): return Outline(self.label)


class TextNote(Elem):
    def __init__(self, owner, text):
        super().__init__()
        self.OwnerViewId, self.Text = owner, text


class Doc:
    Title = 'fake'

    def __init__(self, els, user):
        self.els = els
        self.Application = types.SimpleNamespace(Username=user)

    def GetElement(self, eid):
        for e in self.els:
            if e.Id.Equals(eid):
                return e
        for s in self.els:
            if isinstance(s, ViewSheet):
                for vp in s.vps:
                    if vp.Id.Equals(eid):
                        return vp
        return None


class FEC:
    def __init__(self, doc, owner=None): self.doc, self.owner = doc, owner

    def OfClass(self, cls):
        return [e for e in self.doc.els if isinstance(e, cls) and
                (self.owner is None or getattr(e, 'OwnerViewId', None) is not None and e.OwnerViewId.Equals(self.owner))]


def install(doc, schema_exists=True):
    db = types.ModuleType('Autodesk.Revit.DB')
    db.XYZ, db.Level, db.ViewPlan, db.View3D, db.ViewSheet, db.TextNote = XYZ, Level, ViewPlan, View3D, ViewSheet, TextNote
    db.FilteredElementCollector = FEC
    db.ViewType = types.SimpleNamespace(FloorPlan=1, CeilingPlan=2)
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


def expected_z(name, off):
    el = ELEV[name]
    above = sorted((e, n) for n, e in ELEV.items() if e > el + 0.5)
    if above:
        return (el - off, above[0][0] + off), above[0][1], False
    return (el - off, max(ELEV.values()) + 10000), None, True


def build(*, user='ben', angle=0.0, vt=1, flip_view=False, picked=((-30000, 12000), (-27000, 9000)),
          groups=(('g-1', 1, ['L2', 'L3']), ('g-2', 2, ['L3', 'L4', 'R2'])), offset_mm=500.0, mutate=None, lr_patch=None):
    """照外掛應有的行為造出兩組（最後一組是這次執行），再交給 mutate 故意弄壞。"""
    levels = [Level(n, e) for n, e in ELEV.items()]
    a = math.radians(angle)
    right = (math.cos(a), math.sin(a), 0.0)
    up = (-math.sin(a), math.cos(a), 0.0)
    if flip_view:
        right = (-right[0], -right[1], 0.0)
    plan = ViewPlan('L3', vt, right, up)
    fx = right if not flip_view else (-right[0], -right[1], 0.0)
    us = sorted(p[0] * fx[0] + p[1] * fx[1] for p in picked)
    vs = sorted(p[0] * up[0] + p[1] * up[1] for p in picked)
    t = Transform(fx, up, (0, 0, 1))

    sheet = ViewSheet('BXT-' + ''.join('_' if c in chr(92) + ':{}[]|;<>?`~' else c for c in user.strip()))
    els = levels + [plan, sheet]
    world = {'views': {}, 'notes': {}, 'sheet': sheet, 'plan': plan}
    top = 0.0
    lr_levels = []
    for gid, gidx, names in groups:
        note = TextNote(sheet.Id, '第 %d 組' % gidx)
        note.mark = dict(group_id=gid, group_index=str(gidx), created='2026-12-20 14:05:00', creator=user,
                         level='', offset_mm=repr(offset_mm), role='title')
        els.append(note)
        world['notes'][gid] = note
        row_top = top - 6 - 5
        x = 0.0
        lr_levels = []
        for n in names:
            (z0, z1), top_name, fb = expected_z(n, offset_mm)
            v = View3D('框選3D - %s - %d - %s' % (user, gidx, n),
                       BB((us[0] / FT, vs[0] / FT, z0 / FT), (us[1] / FT, vs[1] / FT, z1 / FT), t))
            v.mark = dict(group_id=gid, group_index=str(gidx), created='2026-12-20 14:05:00', creator=user,
                          level=n, offset_mm=repr(offset_mm), role='view')
            els.append(v)
            world['views'][(gid, n)] = v
            box = [x, row_top - 80, x + 100, row_top]
            vp = Viewport(v.Id, box, [x, row_top - 88, x + 60, row_top - 80])
            sheet.vps.append(vp)
            x += 110
            lr_levels.append({'level': n, 'view': v.Name, 'z_min_mm': z0, 'z_max_mm': z1, 'top_level': top_name, 'fallback': fb})
        top = row_top - 88 - 20
    gid, gidx, _ = groups[-1]
    lr = {'time': 'x', 'result': 'ok', 'mode': 'compare_sheet', 'plan': 'L3', 'plan_type': 'FloorPlan' if vt == 1 else 'CeilingPlan',
          'picked_min_mm': '(%s, %s, 5740.4)' % picked[0], 'picked_max_mm': '(%s, %s, 5740.4)' % picked[1],
          'offset_mm': offset_mm, 'group_id': gid, 'group_index': gidx, 'sheet_number': sheet.SheetNumber, 'levels': lr_levels}
    if lr_patch:
        lr_patch(lr)
    doc = Doc(els, user)
    world['doc'] = doc
    if mutate:
        mutate(world)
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
def z_wrong(w):
    v = w['views'][('g-2', 'L4')]
    bb = v._bb
    v._bb = BB((bb.Min.X, bb.Min.Y, bb.Min.Z + 500 / FT), (bb.Max.X, bb.Max.Y, bb.Max.Z), bb.Transform)


def top_used_own_level(w):
    # 最高層 R2 沒走替代值，而是用了 R2 本身＋外擴
    v = w['views'][('g-2', 'R2')]
    bb = v._bb
    v._bb = BB((bb.Min.X, bb.Min.Y, bb.Min.Z), (bb.Max.X, bb.Max.Y, (17932.4 + 500) / FT), bb.Transform)


def uv_differs(w):
    v = w['views'][('g-2', 'L3')]
    bb = v._bb
    v._bb = BB((bb.Min.X + 300 / FT, bb.Min.Y, bb.Min.Z), (bb.Max.X, bb.Max.Y, bb.Max.Z), bb.Transform)


def missing_viewport(w):
    s = w['sheet']
    vid = w['views'][('g-2', 'L4')].Id
    s.vps = [vp for vp in s.vps if not vp.ViewId.Equals(vid)]


def _vp_of(w, key):
    vid = w['views'][key].Id
    return next(vp for vp in w['sheet'].vps if vp.ViewId.Equals(vid))


def overlap_prev_group(w):
    # 新一組沒往下排，壓到上一組
    for n in ('L3', 'L4', 'R2'):
        vp = _vp_of(w, ('g-2', n))
        vp.box = [vp.box[0], vp.box[1] + 100, vp.box[2], vp.box[3] + 100]
        vp.label = [vp.label[0], vp.label[1] + 100, vp.label[2], vp.label[3] + 100]


def order_wrong(w):
    a, b = _vp_of(w, ('g-2', 'L3')), _vp_of(w, ('g-2', 'R2'))
    a.box, b.box = b.box, a.box
    a.label, b.label = b.label, a.label


def not_same_row(w):
    vp = _vp_of(w, ('g-2', 'R2'))
    vp.box = [vp.box[0], vp.box[1] - 200, vp.box[2], vp.box[3] - 200]
    vp.label = [vp.label[0], vp.label[1] - 200, vp.label[2], vp.label[3] - 200]


def mark_group_wrong(w):
    w['views'][('g-2', 'L4')].mark['group_id'] = 'g-other'


def title_missing(w):
    w['notes']['g-2'].mark = None


def title_other_group(w):
    w['notes']['g-2'].mark['group_id'] = 'g-1'


def sheet_number_wrong(w):
    w['sheet'].SheetNumber = 'BXT-someone'


def lr_z_garbage(lr):
    for x in lr['levels']:
        x['z_min_mm'], x['z_max_mm'] = 0.0, 1.0


def lr_top_wrong(lr):
    lr['levels'][0]['top_level'] = 'R2'


CASES = [
    ('正確_三層兩組累加含最高層替代值', dict(), True),
    ('正確_旋轉30度', dict(angle=30), True),
    ('正確_天花板平面鏡射', dict(vt=2, flip_view=True), True),
    ('正確_單層一組', dict(groups=(('g-9', 1, ['R2']),)), True),
    ('正確_使用者名稱含禁用字元', dict(user='a:b'), True),
    ('正確_紀錄的z寫錯也不影響', dict(lr_patch=lr_z_garbage), True),
    ('對照_某張Z錯', dict(mutate=z_wrong), False),
    ('對照_最高層沒走替代值', dict(mutate=top_used_own_level), False),
    ('對照_某張XY不同', dict(mutate=uv_differs), False),
    ('對照_少一張視埠', dict(mutate=missing_viewport), False),
    ('對照_視埠壓到上一組', dict(mutate=overlap_prev_group), False),
    ('對照_同組順序錯', dict(mutate=order_wrong), False),
    ('對照_同組不在同一列', dict(mutate=not_same_row), False),
    ('對照_標記group_id不符', dict(mutate=mark_group_wrong), False),
    ('對照_組標題沒標記', dict(mutate=title_missing), False),
    ('對照_組標題標成別組', dict(mutate=title_other_group), False),
    ('對照_圖紙編號不對', dict(mutate=sheet_number_wrong), False),
    ('對照_紀錄的上一層名稱錯', dict(lr_patch=lr_top_wrong), False),
]

bad = 0
for name, kw, want in CASES:
    e = run(build(**kw))
    if 'error' in e:
        print('錯誤', name, e['error'])
        bad += 1
        continue
    got = e['checks'].get('all_pass')
    ok = got == want
    bad += not ok
    print('OK ' if ok else 'BAD', name, 'all_pass=%s' % got, sorted(k for k, v in e['checks'].items() if v is False))

# 指名的檢查要真的是紅的那一條，不是別條順帶紅
SPECIFIC = [
    ('對照_某張Z錯', dict(mutate=z_wrong), 'z_matches'),
    ('對照_少一張視埠', dict(mutate=missing_viewport), 'all_on_sheet'),
    ('對照_視埠壓到上一組', dict(mutate=overlap_prev_group), 'no_overlap'),
    ('對照_同組順序錯', dict(mutate=order_wrong), 'left_to_right_by_elevation'),
    ('對照_標記group_id不符', dict(mutate=mark_group_wrong), 'view_count_matches'),
]
for name, kw, key in SPECIFIC:
    e = run(build(**kw))
    ok = 'error' not in e and e['checks'].get(key) is False
    bad += not ok
    print('OK ' if ok else 'BAD', name, '指名紅燈', key, e.get('checks', {}).get(key), e.get('error'))

# 數值：最高層 R2 走替代值 27932.4、L3 到 L4（−500／＋500）
e = run(build())
exp = e['expected']['levels']
ok = exp['R2']['z_mm'] == [17432.4, 27932.4] and exp['R2']['fallback'] and exp['L3']['z_mm'] == [5240.4, 10304.4] \
    and exp['L3']['top_level'] == 'L4'
bad += not ok
print('OK ' if ok else 'BAD', '預期值數字', exp)

# 不是對照圖紙模式的紀錄：只記 last_run_ok=False，不擲例外
e = run(build(lr_patch=lambda lr: lr.update(mode='level_range')))
ok = e.get('checks') == {'last_run_ok': False}
bad += not ok
print('OK ' if ok else 'BAD', '別的模式的紀錄', e.get('checks'), e.get('error'))

# schema 從沒建過：記成 schema_found=False 且整體不過，不擲例外
e = run(build(), schema_exists=False)
ok = 'error' not in e and e['checks'].get('schema_found') is False and e['checks'].get('all_pass') is False
bad += not ok
print('OK ' if ok else 'BAD', 'schema 不存在', e.get('error') or '')

runs = json.load(open(os.path.join(WORK, 'P03-comparesheet.json'), encoding='utf-8'))['runs']
ok = len(runs) == min(30, len(CASES) + len(SPECIFIC) + 3)
bad += not ok
print('OK ' if ok else 'BAD', 'runs 累積筆數', len(runs))
sys.exit(1 if bad else 0)
