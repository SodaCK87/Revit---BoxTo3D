# -*- coding: utf-8 -*-
"""離線跑 P03：用假的 Revit 型別頂替 clr／RevitAPI／Extensible Storage，抓 Python 執行期錯誤並做陽性對照。

用法：python -X utf8 probes/offline/P03-offline-check.py     （全部 OK 才 rc=0）
假型別只模擬 P03 用到的成員；樓層高程取自範例模型，圖紙排版照外掛的 SheetLayout（框寬 100 mm、預設高 80 mm、標題在框下 8 mm）。
取代模式：照外掛應有的結果造出「舊的第 2 組被新組取代、下面第 3 組跟著移」的圖紙，再逐項弄壞。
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
    def __init__(self, bx, by, bz, origin=(0, 0, 0)):
        self.BasisX, self.BasisY, self.BasisZ = XYZ(*bx), XYZ(*by), XYZ(*bz)
        self.Origin = XYZ(*origin)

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


HIDDEN = ['OST_Levels', 'OST_Grids', 'OST_VolumeOfInterest', 'OST_CLines', 'OST_SectionBox']
CAT_IDS = dict((n, EId()) for n in HIDDEN)
INVALID = EId(-1)


ISO_T = Transform((1 / math.sqrt(2), 1 / math.sqrt(2), 0), (-1 / math.sqrt(6), 1 / math.sqrt(6), 2 / math.sqrt(6)),
                  (-1 / math.sqrt(3), 1 / math.sqrt(3), -1 / math.sqrt(3)), origin=(3.0, -2.0, 1.0))


def fit_crop(bb, margin_mm):
    # 外掛 SectionCrop.Fit 的對照實作：剖面框八個角投影到等角裁剪框座標再留邊（單位英尺）
    t, o = ISO_T, ISO_T.Origin
    xs, ys = [], []
    for x in (bb.Min.X, bb.Max.X):
        for y in (bb.Min.Y, bb.Max.Y):
            for z in (bb.Min.Z, bb.Max.Z):
                p = bb.Transform.OfPoint(XYZ(x, y, z))
                d = (p.X - o.X, p.Y - o.Y, p.Z - o.Z)
                xs.append(d[0] * t.BasisX.X + d[1] * t.BasisX.Y + d[2] * t.BasisX.Z)
                ys.append(d[0] * t.BasisY.X + d[1] * t.BasisY.Y + d[2] * t.BasisY.Z)
    m = margin_mm / FT
    return BB((min(xs) - m, min(ys) - m, -10), (max(xs) + m, max(ys) + m, 10), ISO_T)


class View3D(Elem):
    IsTemplate = False
    IsSectionBoxActive = True

    def __init__(self, name, bb):
        super().__init__()
        self.Name, self._bb = name, bb
        self.ViewTemplateId = INVALID
        self.Scale = 100
        self.hidden = set(HIDDEN)
        self.CropBoxActive = True
        self.CropBoxVisible = False
        self.CropBox = fit_crop(bb, 300.0)

    def GetSectionBox(self): return self._bb

    def GetCategoryHidden(self, cid):
        return any(CAT_IDS[n].Equals(cid) for n in self.hidden)


class ViewSheet(Elem):
    IsPlaceholder = False

    def __init__(self, number):
        super().__init__()
        self.SheetNumber, self.Name, self.vps = number, '', []

    def GetAllViewports(self): return [vp.Id for vp in self.vps]


class Viewport(Elem):
    def __init__(self, view_id, box, label):
        super().__init__()
        self.ViewId, self.box, self.label = view_id, box, label

    def GetBoxOutline(self): return Outline(self.box)

    def GetLabelOutline(self): return Outline(self.label)


class TextNote(Elem):
    def __init__(self, owner, text, top_mm=0.0):
        super().__init__()
        self.OwnerViewId, self.Text = owner, text
        self.Coord = XYZ(0, top_mm / FT, 0)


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
    db.ElementId = types.SimpleNamespace(InvalidElementId=INVALID)
    db.BuiltInCategory = types.SimpleNamespace(**dict((n, n) for n in HIDDEN))
    db.Category = types.SimpleNamespace(GetCategory=lambda d, bic: types.SimpleNamespace(Id=CAT_IDS[bic]))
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


def layout(groups):
    """照外掛 SheetLayout 由上往下疊：回傳每組 (標題頂, 列頂, 最低緣)；組可帶第 4 個值＝框高。"""
    top, out = 0.0, []
    for g in groups:
        h = g[3] if len(g) > 3 else 80
        row_top = top - 6 - 5
        bottom = row_top - h - 8
        out.append((top, row_top, bottom))
        top = bottom - 20
    return out


def build(*, user='ben', angle=0.0, vt=1, flip_view=False, picked=((-30000, 12000), (-27000, 9000)),
          groups=(('g-1', 1, ['L2', 'L3']), ('g-2', 2, ['L3', 'L4', 'R2'])), offset_mm=500.0, mutate=None, lr_patch=None,
          current=None, replaced=None, sheet_seq=1):
    """照外掛應有的行為造出幾組（current 這組是這次執行，預設最後一組），再交給 mutate 故意弄壞。
    replaced＝取代前的組清單（含被取代那組），給了就是取代模式：current 取代了它裡面同組序號的那組。"""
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

    number = 'BXT-' + ''.join('_' if c in chr(92) + ':{}[]|;<>?`~' else c for c in user.strip())
    sheet = ViewSheet(number if sheet_seq == 1 else '%s-%d' % (number, sheet_seq))
    sheet.Name = '框選對照 - %s' % user if sheet_seq == 1 else '框選對照 - %s - %d' % (user, sheet_seq)
    sheet.mark = dict(group_id='', group_index='', created='2026-12-20 14:05:00', creator=user, level='', offset_mm='', role='sheet')
    els = levels + [plan, sheet]
    world = {'views': {}, 'notes': {}, 'sheet': sheet, 'plan': plan, 'vps': {}}
    current = current or groups[-1][0]
    lr_levels_by_gid = {}
    for g, (top, row_top, bottom) in zip(groups, layout(groups)):
        gid, gidx, names = g[:3]
        h = g[3] if len(g) > 3 else 80
        note = TextNote(sheet.Id, '第 %d 組' % gidx, top)
        note.mark = dict(group_id=gid, group_index=str(gidx), created='2026-12-20 14:05:00', creator=user,
                         level='', offset_mm=repr(offset_mm), role='title')
        els.append(note)
        world['notes'][gid] = note
        x = 0.0
        lr_levels = lr_levels_by_gid.setdefault(gid, [])
        for n in names:
            (z0, z1), top_name, fb = expected_z(n, offset_mm)
            v = View3D('框選3D - %s - %d - %s' % (user, gidx, n),
                       BB((us[0] / FT, vs[0] / FT, z0 / FT), (us[1] / FT, vs[1] / FT, z1 / FT), t))
            v.mark = dict(group_id=gid, group_index=str(gidx), created='2026-12-20 14:05:00', creator=user,
                          level=n, offset_mm=repr(offset_mm), role='view')
            els.append(v)
            world['views'][(gid, n)] = v
            box = [x, row_top - h, x + 100, row_top]
            vp = Viewport(v.Id, box, [x, row_top - h - 8, x + 60, row_top - h])
            sheet.vps.append(vp)
            world['vps'][(gid, n)] = vp
            x += 110
            lr_levels.append({'level': n, 'view': v.Name, 'z_min_mm': z0, 'z_max_mm': z1, 'top_level': top_name, 'fallback': fb})
    gid, gidx = next((g[0], g[1]) for g in groups if g[0] == current)
    lr = {'time': 'x', 'result': 'ok', 'mode': 'compare_sheet', 'plan': 'L3', 'plan_type': 'FloorPlan' if vt == 1 else 'CeilingPlan',
          'picked_min_mm': '(%s, %s, 5740.4)' % picked[0], 'picked_max_mm': '(%s, %s, 5740.4)' % picked[1],
          'offset_mm': offset_mm, 'group_id': gid, 'group_index': gidx, 'sheet_number': sheet.SheetNumber, 'sheet_name': sheet.Name,
          'group_action': 'append', 'levels': lr_levels_by_gid[gid]}
    if replaced:
        old = next(g for g in replaced if g[1] == gidx)
        bands = dict((g[0], b) for g, b in zip(replaced, layout(replaced)))
        old_top, _, old_bottom = bands[old[0]]
        lr.update(group_action='replace', replaced_group_id=old[0], replaced_group_index=gidx,
                  replaced_top_mm=old_top, replaced_bottom_mm=old_bottom,
                  below_groups=[{'group_id': g[0], 'top_before_mm': bands[g[0]][0], 'bottom_before_mm': bands[g[0]][2]}
                                for g in replaced if bands[g[0]][0] <= old_bottom])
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



def sheet_name_wrong(w):
    w['sheet'].Name = '使用者改的名稱'

# ---- 取代模式：原本 g-1（高 80）、g-2（高 80）、g-3（高 80）；g-2 被 g-new 取代 ----
OLD3 = (('g-1', 1, ['L2', 'L3'], 80), ('g-2', 2, ['L3', 'L4', 'R2'], 80), ('g-3', 3, ['R2'], 80))


def replaced_kw(new_h, **kw):
    groups = (OLD3[0], ('g-new', 2, ['L2', 'L4'], new_h), OLD3[2])
    return dict(groups=groups, current='g-new', replaced=OLD3, **kw)


def old_view_left(w):
    # 舊組的一張 3D 沒刪
    v = View3D('框選3D - ben - 2 - L3', w['views'][('g-new', 'L2')]._bb)
    v.mark = dict(group_id='g-2', group_index='2', created='x', creator='ben', level='L3', offset_mm='500.0', role='view')
    w['doc'].els.append(v)


def old_title_left(w):
    n = TextNote(w['sheet'].Id, '第 2 組（舊）', -500)
    n.mark = dict(group_id='g-2', group_index='2', created='x', creator='ben', level='', offset_mm='500.0', role='title')
    w['doc'].els.append(n)


def below_not_moved(w):
    # 新組比舊組高 40，第 3 組卻留在原位
    dy = 40.0
    vp = w['vps'][('g-3', 'R2')]
    vp.box = [vp.box[0], vp.box[1] + dy, vp.box[2], vp.box[3] + dy]
    vp.label = [vp.label[0], vp.label[1] + dy, vp.label[2], vp.label[3] + dy]
    n = w['notes']['g-3']
    n.Coord = XYZ(0, n.Coord.Y + dy / FT, 0)


def new_not_at_top(w):
    n = w['notes']['g-new']
    n.Coord = XYZ(0, n.Coord.Y - 30 / FT, 0)


def level_not_hidden(w):
    w['views'][('g-new', 'L4')].hidden.discard('OST_Levels')


def template_kept(w):
    w['views'][('g-2', 'L4')].ViewTemplateId = EId(55)


def scale_wrong(w):
    w['views'][('g-2', 'L3')].Scale = 50


def crop_inactive(w):
    w['views'][('g-2', 'L3')].CropBoxActive = False


def crop_too_big(w):
    # 沒有貼著剖面框：下緣多出 5 m（0.4.2 實測的高低不齊就是這種）
    v = w['views'][('g-2', 'L3')]
    c = v.CropBox
    v.CropBox = BB((c.Min.X, c.Min.Y - 5000 / FT, c.Min.Z), (c.Max.X, c.Max.Y, c.Max.Z), c.Transform)


def crop_misses_box(w):
    # 裁剪框是別層的：大小一樣但沒包住這一層的剖面框
    v = w['views'][('g-2', 'L3')]
    c = v.CropBox
    v.CropBox = BB((c.Min.X, c.Min.Y - 3000 / FT, c.Min.Z), (c.Max.X, c.Max.Y - 3000 / FT, c.Max.Z), c.Transform)


def sheet_unmarked(w):
    w['sheet'].mark = None


def add_other_sheet(w):
    # 另一張對照圖紙上已有第 1、2、3 組：組序號每張圖紙各自計算，不該被它影響
    other = ViewSheet('BXT-ben-9')
    other.mark = dict(w['sheet'].mark)
    w['doc'].els.append(other)
    for i in (1, 2, 3):
        gid = 'o-%d' % i
        v = View3D('框選3D - ben - %d - L2 (2)' % i, w['views'][next(iter(w['views']))]._bb)
        v.mark = dict(group_id=gid, group_index=str(i), created='x', creator='ben', level='L2', offset_mm='500.0', role='view')
        w['doc'].els.append(v)
        other.vps.append(Viewport(v.Id, [0, -200 * i - 80, 100, -200 * i], [0, -200 * i - 88, 60, -200 * i - 80]))
        n = TextNote(other.Id, '第 %d 組' % i, -200 * i + 20)
        n.mark = dict(group_id=gid, group_index=str(i), created='x', creator='ben', level='', offset_mm='500.0', role='title')
        w['doc'].els.append(n)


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
    ('正確_第2張圖紙', dict(sheet_seq=2), True),
    ('正確_圖紙改名', dict(lr_patch=lambda lr: lr.update(sheet_name='2F 到 3F 對照'),
                         mutate=lambda w: setattr(w['sheet'], 'Name', '2F 到 3F 對照')), True),
    ('正確_舊版紀錄沒有sheet_name', dict(lr_patch=lambda lr: lr.pop('sheet_name')), True),
    ('對照_圖紙名稱不符', dict(mutate=sheet_name_wrong), False),
    ('對照_3D還套著樣板', dict(mutate=template_kept), False),
    ('對照_比例不是100', dict(mutate=scale_wrong), False),
    ('對照_圖紙沒有圖紙標記', dict(mutate=sheet_unmarked), False),
    ('對照_裁剪沒開', dict(mutate=crop_inactive), False),
    ('對照_裁剪框比剖面框大', dict(mutate=crop_too_big), False),
    ('對照_裁剪框沒包住剖面框', dict(mutate=crop_misses_box), False),
    ('正確_取代_新組較高下面往下', replaced_kw(120), True),
    ('正確_取代_新組較矮下面往上', replaced_kw(40), True),
    ('正確_取代_一樣高', replaced_kw(80), True),
    ('對照_取代_舊組3D沒刪', replaced_kw(120, mutate=old_view_left), False),
    ('對照_取代_舊組標題沒刪', replaced_kw(120, mutate=old_title_left), False),
    ('對照_取代_下面的組沒移而重疊', replaced_kw(120, mutate=below_not_moved), False),
    ('對照_取代_新組不在原列頂端', replaced_kw(120, mutate=new_not_at_top), False),
    ('對照_取代_樓層類別沒隱藏', replaced_kw(120, mutate=level_not_hidden), False),
    # 組序號：每張圖紙各自取最小空號（v0.4.2）
    ('正確_遞補中間號', dict(groups=(('g-1', 1, ['L2']), ('g-3', 3, ['L3']), ('g-2', 2, ['L4']))), True),
    ('正確_第1組刪掉後新增得第1組', dict(groups=(('g-2', 2, ['L2']), ('g-1b', 1, ['L3']))), True),
    ('正確_跨圖紙互不影響_新圖紙第1組', dict(groups=(('g-n', 1, ['L2']),), sheet_seq=2, mutate=add_other_sheet), True),
    ('對照_沒遞補_取最大加1', dict(groups=(('g-1', 1, ['L2']), ('g-3', 3, ['L3']), ('g-4', 4, ['L4']))), False),
    ('對照_號碼跨圖紙沿用', dict(groups=(('g-4', 4, ['L2']),), sheet_seq=2, mutate=add_other_sheet), False),
    ('對照_取代沒沿用舊號', replaced_kw(80, lr_patch=lambda lr: lr.update(group_index=4)), False),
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
    ('對照_3D還套著樣板', dict(mutate=template_kept), 'no_view_template'),
    ('對照_比例不是100', dict(mutate=scale_wrong), 'scale_100'),
    ('對照_圖紙沒有圖紙標記', dict(mutate=sheet_unmarked), 'sheet_marked'),
    ('對照_圖紙名稱不符', dict(mutate=sheet_name_wrong), 'sheet_name_matches'),
    ('對照_取代_舊組3D沒刪', replaced_kw(120, mutate=old_view_left), 'old_group_gone'),
    ('對照_取代_舊組標題沒刪', replaced_kw(120, mutate=old_title_left), 'old_group_gone'),
    ('對照_取代_下面的組沒移而重疊_組距', replaced_kw(120, mutate=below_not_moved), 'below_gaps_kept'),
    ('對照_取代_下面的組沒移而重疊_重疊', replaced_kw(120, mutate=below_not_moved), 'no_overlap'),
    ('對照_取代_新組不在原列頂端', replaced_kw(120, mutate=new_not_at_top), 'at_original_top'),
    ('對照_取代_樓層類別沒隱藏', replaced_kw(120, mutate=level_not_hidden), 'categories_hidden'),
    ('對照_沒遞補_取最大加1', dict(groups=(('g-1', 1, ['L2']), ('g-3', 3, ['L3']), ('g-4', 4, ['L4']))),
     'group_index_smallest_free'),
    ('對照_號碼跨圖紙沿用', dict(groups=(('g-4', 4, ['L2']),), sheet_seq=2, mutate=add_other_sheet), 'group_index_smallest_free'),
    ('對照_取代沒沿用舊號', replaced_kw(80, lr_patch=lambda lr: lr.update(group_index=4)), 'group_index_kept'),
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

# 分段計時原樣帶進 runs
e = run(build(lr_patch=lambda lr: lr.update(timing_ms={'dialog': 12.5, 'regenerate': 3400.0}, since_previous_end_ms=8000)))
ok = 'error' not in e and e['last_run'].get('timing_ms') == {'dialog': 12.5, 'regenerate': 3400.0} \
    and e['last_run'].get('since_previous_end_ms') == 8000 and e['checks'].get('all_pass') is True
bad += not ok
print('OK ' if ok else 'BAD', 'timing_ms 帶進 runs', e.get('last_run', {}).get('timing_ms'), e.get('error') or '')

runs = json.load(open(os.path.join(WORK, 'P03-comparesheet.json'), encoding='utf-8'))['runs']
ok = len(runs) == min(30, len(CASES) + len(SPECIFIC) + 4)
bad += not ok
print('OK ' if ok else 'BAD', 'runs 累積筆數', len(runs))
sys.exit(1 if bad else 0)
