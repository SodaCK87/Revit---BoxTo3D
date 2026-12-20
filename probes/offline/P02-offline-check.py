# -*- coding: utf-8 -*-
"""離線跑 P02：用假的 Revit 型別頂替 clr／RevitAPI，抓 Python 執行期錯誤並做陽性對照。

用法：python -X utf8 probes/offline/P02-offline-check.py     （全部 OK 才 rc=0）
交給使用者在 Revit 跑之前先過這支：Dynamo 裡出錯要使用者重跑一輪才看得到。
假型別只模擬 P02 用到的成員，數字取自 Snowdon Towers Sample HVAC.rvt 的 L3。
"""
import json
import math
import os
import sys
import tempfile
import types
from pathlib import Path

SRC = str(Path(__file__).resolve().parent.parent / 'dynamo' / 'P02-boxcheck.py')
WORK = tempfile.mkdtemp(prefix='bx3-p02-')
FT = 304.8


class EId:
    def __init__(self, v): self.v = v
    def Equals(self, o): return isinstance(o, EId) and o.v == self.v


class XYZ:
    def __init__(self, x, y, z): self.X, self.Y, self.Z = x, y, z


class Transform:
    def __init__(self, bx, by, bz, o=(0, 0, 0)):
        self.BasisX, self.BasisY, self.BasisZ = XYZ(*bx), XYZ(*by), XYZ(*bz)
        self.Origin = XYZ(*o)
    def OfPoint(self, p):
        b = (self.BasisX, self.BasisY, self.BasisZ)
        return XYZ(*[self.Origin.__dict__[c] + p.X * b[0].__dict__[c] + p.Y * b[1].__dict__[c] + p.Z * b[2].__dict__[c] for c in 'XYZ'])


class BB:
    def __init__(self, mn, mx, t): self.Min, self.Max, self.Transform = XYZ(*mn), XYZ(*mx), t


class Level:
    def __init__(self, name, mm_): self.Name, self.ProjectElevation, self.Id = name, mm_ / FT, EId(hash(name))


class VR:
    def __init__(self, planes): self.planes = planes  # which -> (EId, offset_ft)
    def GetLevelId(self, w): return self.planes[w][0]
    def GetOffset(self, w): return self.planes[w][1]


class ViewPlan:
    IsTemplate = False
    def __init__(self, name, vt, right, up, gen, vr, crop):
        self.Name, self.ViewType, self.GenLevel, self._vr = name, vt, gen, vr
        self.RightDirection, self.UpDirection = XYZ(*right), XYZ(*up)
        self.CropBox, self.CropBoxActive = crop, True
    def GetViewRange(self): return self._vr


class View3D:
    IsTemplate = False
    IsSectionBoxActive = True
    def __init__(self, name, bb): self.Name, self._bb = name, bb
    def GetSectionBox(self): return self._bb


class Doc:
    Title = 'fake'
    def __init__(self, els): self.els = els
    def GetElement(self, eid): return next((e for e in self.els if isinstance(e, Level) and e.Id.Equals(eid)), None)


class FEC:
    def __init__(self, doc): self.doc = doc
    def OfClass(self, cls): return [e for e in self.doc.els if isinstance(e, cls)]


def install(doc):
    db = types.ModuleType('Autodesk.Revit.DB')
    db.XYZ, db.Level, db.ViewPlan, db.View3D, db.FilteredElementCollector = XYZ, Level, ViewPlan, View3D, FEC
    db.ElementId = types.SimpleNamespace(InvalidElementId=EId(-1))
    db.PlanViewRange = types.SimpleNamespace(Unlimited=EId(-2), LevelAbove=EId(-3), LevelBelow=EId(-4), Current=EId(-5))
    db.PlanViewPlane = types.SimpleNamespace(TopClipPlane='top', CutPlane='cut', BottomClipPlane='bottom', ViewDepthPlane='depth')
    db.ViewType = types.SimpleNamespace(FloorPlan=1, CeilingPlan=2)
    db.UnitTypeId = types.SimpleNamespace(Millimeters='mm')
    db.UnitUtils = types.SimpleNamespace(ConvertFromInternalUnits=lambda v, u: v * FT)
    db.__all__ = [k for k in vars(db) if not k.startswith('_')]
    sys.modules['Autodesk'] = types.ModuleType('Autodesk')
    sys.modules['Autodesk.Revit'] = types.ModuleType('Autodesk.Revit')
    sys.modules['Autodesk.Revit.DB'] = db
    sys.modules['clr'] = types.SimpleNamespace(AddReference=lambda n: None)
    rs = types.ModuleType('RevitServices.Persistence')
    rs.DocumentManager = types.SimpleNamespace(Instance=types.SimpleNamespace(CurrentDBDocument=doc))
    sys.modules['RevitServices'] = types.ModuleType('RevitServices')
    sys.modules['RevitServices.Persistence'] = rs


def scenario(name, *, angle=0.0, vt=1, flip_view=False, top=None, depth=None, last_result='ok',
             box_z_shift=0.0, box_world_aligned=False, picked=((-30000, 12000), (-27000, 9000)), level=None):
    # level：樓層區間模式，dict(start=, end=, offset_mm=)，可加 box_top_level（故意用錯的上緣樓層）、
    # lr_top_level（紀錄寫錯的上一層名稱）、lr_z（紀錄寫錯的 z_min_mm／z_max_mm，探針不該讀它）
    L = {n: Level(n, e) for n, e in [('L2', 2463.8), ('L3', 5740.4), ('L4', 9804.4), ('R2', 17932.4), ('P', -5156.2)]}
    a = math.radians(angle)
    right = (math.cos(a), math.sin(a), 0.0)
    up = (-math.sin(a), math.cos(a), 0.0)
    if flip_view:
        right = (-right[0], -right[1], 0.0)
    planes = {
        'top': top or (L['L4'].Id, -1524 / FT),
        'cut': (L['L3'].Id, 914.4 / FT),
        'bottom': (L['L3'].Id, 0.0),
        'depth': depth or (L['L2'].Id, 0.0),
    }
    # 裁剪框在視圖本地座標，取夠大讓旋轉後仍包住拖框點
    crop = BB((-60000 / FT, -60000 / FT, 0), (60000 / FT, 60000 / FT, 0), Transform(right, up, (0, 0, 1)))
    plan = ViewPlan('L3', vt, right, up, L['L3'], VR(planes), crop)

    # 用「應有的」規則造實際的框（再依情境故意弄壞）
    fx = right if not flip_view else (-right[0], -right[1], 0.0)
    pts = [(p[0], p[1], 0.0) for p in picked]
    us = sorted(p[0] * fx[0] + p[1] * fx[1] for p in pts)
    vs = sorted(p[0] * up[0] + p[1] * up[1] for p in pts)
    z = (2463.8 + box_z_shift, 8280.4)
    if top is not None and top[0].v == -2:
        z = (z[0], 17932.4 + 10000)
    top_name = None
    if level is not None:
        elev = {n: l.ProjectElevation * FT for n, l in L.items()}
        off = level['offset_mm']
        above = sorted((e, n) for n, e in elev.items() if e > elev[level['end']] + 0.5)
        top_name = above[0][1] if above else None
        if 'box_top_level' in level:
            zmax = elev[level['box_top_level']] + off
        else:
            zmax = above[0][0] + off if above else max(elev.values()) + 10000
        z = (elev[level['start']] - off + box_z_shift, zmax)
    t = Transform(fx, up, (0, 0, 1)) if not box_world_aligned else Transform((1, 0, 0), (0, 1, 0), (0, 0, 1))
    box = BB((us[0] / FT, vs[0] / FT, z[0] / FT), (us[1] / FT, vs[1] / FT, z[1] / FT), t)
    doc = Doc(list(L.values()) + [plan, View3D('框選3D - x', box)])

    os.makedirs(os.path.join(WORK, 'BoxTo3D'), exist_ok=True)
    lr = {'time': name, 'result': last_result, 'plan': 'L3', 'plan_type': 'FloorPlan' if vt == 1 else 'CeilingPlan',
          'picked_min_mm': '(%s, %s, 5740.4)' % picked[0], 'picked_max_mm': '(%s, %s, 5740.4)' % picked[1],
          'view3d': '框選3D - x'}
    if level is not None:
        lr.update({'mode': 'level_range', 'start_level': level['start'], 'end_level': level['end'],
                   'top_level': level.get('lr_top_level', top_name), 'offset_mm': level['offset_mm'],
                   'z_min_mm': level.get('lr_z', z)[0], 'z_max_mm': level.get('lr_z', z)[1]})
    with open(os.path.join(WORK, 'BoxTo3D', 'last-run.json'), 'w', encoding='utf-8') as f:
        json.dump(lr, f, ensure_ascii=False)
    return doc


def run(doc):
    install(doc)
    os.environ['LOCALAPPDATA'] = WORK
    code = open(SRC, encoding='utf-8').read().replace('__OUT_DIR__', WORK.replace('\\', '/'))
    g = {}
    exec(compile(code, SRC, 'exec'), g)
    return g['entry']


CASES = [
    ('正確_未旋轉', dict(), True),
    ('正確_旋轉30度', dict(angle=30), True),
    ('正確_鏡射視圖', dict(flip_view=True), True),
    ('對照_Z下緣錯', dict(box_z_shift=3276.6), False),
    ('對照_旋轉平面但框沒跟著轉', dict(angle=30, box_world_aligned=True), False),
    ('對照_拖框點在裁剪框外', dict(picked=((-90000, 12000), (-27000, 9000))), False),
    ('正確_樓層區間L2到L3', dict(level=dict(start='L2', end='L3', offset_mm=500.0)), True),
    ('正確_樓層區間_天花板平面旋轉', dict(vt=2, angle=30, level=dict(start='L2', end='L3', offset_mm=500.0)), True),
    ('正確_樓層區間_迄最高層用替代值', dict(level=dict(start='L3', end='R2', offset_mm=500.0)), True),
    ('正確_樓層區間_紀錄的z寫錯也不影響', dict(level=dict(start='L2', end='L3', offset_mm=500.0, lr_z=(0.0, 1.0))), True),
    ('對照_樓層區間_上緣用了結束樓層', dict(level=dict(start='L2', end='L3', offset_mm=500.0, box_top_level='L3')), False),
    ('對照_樓層區間_下緣沒扣外擴', dict(box_z_shift=500.0, level=dict(start='L2', end='L3', offset_mm=500.0)), False),
    ('對照_樓層區間_紀錄的上一層名稱錯', dict(level=dict(start='L2', end='L3', offset_mm=500.0, lr_top_level='R2')), False),
]
bad = 0
for name, kw, want in CASES:
    e = run(scenario(name, **kw))
    if 'error' in e:
        print('錯誤', name, e['error']); bad += 1; continue
    got = e['checks'].get('all_pass')
    ok = got == want
    bad += not ok
    print('OK ' if ok else 'BAD', name, 'all_pass=%s' % got, {k: v for k, v in e['checks'].items() if v is False})

e = run(scenario('只點一下', last_result='box_too_small'))
ok = e.get('checks') == {'last_run_ok': False}
bad += not ok
print('OK ' if ok else 'BAD', '只點一下', e.get('checks'), e.get('error'))

e = run(scenario('頂部無限制', top=(EId(-2), 0.0)))
ok = e['checks'].get('all_pass') is True and e['view_range']['top']['kind'] == 'Unlimited'
bad += not ok
print('OK ' if ok else 'BAD', '頂部無限制', e['expected']['z_mm'], e['actual']['z_mm'])

# 紀錄裡的樓層名稱在模型找不到：不能擲例外中斷，要記成 levels_found=False 且整體不過
doc = scenario('樓層名稱找不到', level=dict(start='L2', end='L3', offset_mm=500.0))
lr_path = os.path.join(WORK, 'BoxTo3D', 'last-run.json')
lr = json.load(open(lr_path, encoding='utf-8'))
lr['start_level'] = '別的模型的樓層'
json.dump(lr, open(lr_path, 'w', encoding='utf-8'), ensure_ascii=False)
e = run(doc)
ok = 'error' not in e and e['checks'].get('levels_found') is False and e['checks'].get('all_pass') is False
bad += not ok
print('OK ' if ok else 'BAD', '樓層名稱找不到', e.get('checks'), e.get('error'))

e = run(scenario('樓層區間數值', level=dict(start='L2', end='L3', offset_mm=500.0)))
ok = e['expected']['z_mm'] == [1963.8, 10304.4] and e['level_range']['top_level'] == 'L4'
bad += not ok
print('OK ' if ok else 'BAD', '樓層區間數值 L2−500～L4＋500', e['expected']['z_mm'], e['level_range'])

runs = json.load(open(os.path.join(WORK, 'P02-boxcheck.json'), encoding='utf-8'))['runs']
print('runs 累積筆數', len(runs))
sys.exit(1 if bad else 0)
