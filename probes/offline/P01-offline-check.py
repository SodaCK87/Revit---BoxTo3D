# -*- coding: utf-8 -*-
"""離線跑 P01：用假的 Revit 型別頂替 clr／RevitAPI，抓 Python 執行期錯誤並做陽性對照。

用法：python -X utf8 probes/offline/P01-offline-check.py [替代的 P01 原始檔]   （全部 OK 才 rc=0）
交給使用者在 Revit 跑之前先過這支：Dynamo 裡出錯要使用者重跑一輪才看得到。
假型別只模擬 P01 用到的成員，數字取自 probes/out/P01-sectionbox-viewrange.json（Snowdon Towers HVAC）。
"""
import json
import os
import sys
import tempfile
import types
from pathlib import Path

SRC = sys.argv[1] if len(sys.argv) > 1 else str(Path(__file__).resolve().parent.parent / 'dynamo' / 'P01-sectionbox-viewrange.py')
WORK = tempfile.mkdtemp(prefix='bx3-p01-')
FT = 304.8


class EId:
    def __init__(self, v): self.Value = v
    def Equals(self, o): return isinstance(o, (EId, OldEId)) and _v(o) == _v(self)


class OldEId:
    # 舊 API（2023 以前）只有 IntegerValue
    def __init__(self, v): self.IntegerValue = v
    def Equals(self, o): return isinstance(o, (EId, OldEId)) and _v(o) == _v(self)


def _v(e): return e.Value if hasattr(e, 'Value') else e.IntegerValue


class Enum:
    # 模擬 IronPython／.NET enum：只能拿成員比，str() 給名稱
    def __init__(self, n): self.n = n
    def __str__(self): return self.n


class XYZ:
    def __init__(self, x, y, z): self.X, self.Y, self.Z = x, y, z


class Transform:
    def __init__(self, bx=(1, 0, 0), by=(0, 1, 0), bz=(0, 0, 1), o=(0, 0, 0)):
        self.BasisX, self.BasisY, self.BasisZ, self.Origin = XYZ(*bx), XYZ(*by), XYZ(*bz), XYZ(*o)
    def OfPoint(self, p):
        b = (self.BasisX, self.BasisY, self.BasisZ)
        return XYZ(*[getattr(self.Origin, c) + p.X * getattr(b[0], c) + p.Y * getattr(b[1], c) + p.Z * getattr(b[2], c) for c in 'XYZ'])


class BB:
    def __init__(self, mn, mx): self.Min, self.Max, self.Transform = XYZ(*mn), XYZ(*mx), Transform()


class Level:
    def __init__(self, name, mm_, eid): self.Name, self.ProjectElevation, self.Id = name, mm_ / FT, eid


class VR:
    def __init__(self, planes): self.planes = planes  # which -> (EId, offset_ft)
    def GetLevelId(self, w): return self.planes[w][0]
    def GetOffset(self, w): return self.planes[w][1]


class ViewPlan:
    IsTemplate = False
    def __init__(self, vt, gen, vr, boom=False):
        self.Name, self.ViewType, self.GenLevel, self._vr, self._boom = 'L3', vt, gen, vr, boom
        self.RightDirection, self.UpDirection = XYZ(1, 0, 0), XYZ(0, 1, 0)
    def GetViewRange(self):
        if self._boom:
            raise RuntimeError('假的：讀視圖範圍失敗')
        return self._vr


class View3D:
    IsTemplate = False
    IsSectionBoxActive = True
    def __init__(self, name, bb): self.Name, self._bb = name, bb
    def GetSectionBox(self): return self._bb


class Doc:
    Title = 'fake'
    Application = types.SimpleNamespace(VersionNumber='2025', VersionBuild='fake', Username='tester')
    def __init__(self, els): self.els = els
    def GetElement(self, eid): return next((e for e in self.els if isinstance(e, Level) and e.Id.Equals(eid)), None)


class FEC:
    def __init__(self, doc): self.doc = doc
    def OfClass(self, cls): return [e for e in self.doc.els if isinstance(e, cls)]


def install(doc, vt_enum, mk):
    db = types.ModuleType('Autodesk.Revit.DB')
    db.XYZ, db.Level, db.ViewPlan, db.View3D, db.FilteredElementCollector = XYZ, Level, ViewPlan, View3D, FEC
    db.PlanViewRange = types.SimpleNamespace(Unlimited=mk(-2), LevelAbove=mk(-3), LevelBelow=mk(-4), Current=mk(-5))
    db.PlanViewPlane = types.SimpleNamespace(TopClipPlane='top', CutPlane='cut', BottomClipPlane='bottom', ViewDepthPlane='depth')
    db.ViewType = vt_enum
    db.UnitTypeId = types.SimpleNamespace(Millimeters='mm')
    db.UnitUtils = types.SimpleNamespace(ConvertFromInternalUnits=lambda v, u: v * FT)
    db.__all__ = [k for k in vars(db) if not k.startswith('_')]
    sys.modules['Autodesk'] = types.ModuleType('Autodesk')
    sys.modules['Autodesk.Revit'] = types.ModuleType('Autodesk.Revit')
    sys.modules['Autodesk.Revit.DB'] = db
    sys.modules['clr'] = types.SimpleNamespace(AddReference=lambda n: None)
    rs = types.ModuleType('RevitServices.Persistence')
    rs.DocumentManager = types.SimpleNamespace(Instance=types.SimpleNamespace(
        CurrentDBDocument=doc, CurrentUIDocument=types.SimpleNamespace(ActiveView=types.SimpleNamespace(Name='L3'))))
    sys.modules['RevitServices'] = types.ModuleType('RevitServices')
    sys.modules['RevitServices.Persistence'] = rs


def scenario(*, depth_level='L2', mine_zmin=2463.8, o2v_ztop=8282.0, boom=False, old_api=False, int_enum=False):
    mk = OldEId if old_api else EId
    vt = types.SimpleNamespace(FloorPlan=1, CeilingPlan=2, ThreeD=4) if int_enum else \
        types.SimpleNamespace(FloorPlan=Enum('FloorPlan'), CeilingPlan=Enum('CeilingPlan'), ThreeD=Enum('ThreeD'))
    L = {n: Level(n, e, mk(i)) for i, (n, e) in enumerate(
        [('Parking', -5156.2), ('L2', 2463.8), ('L3', 5740.4), ('L4', 9804.4), ('R2', 17932.4)], start=100)}
    floor = VR({'top': (L['L4'].Id, -1524 / FT), 'cut': (L['L3'].Id, 914.4 / FT),
                'bottom': (L['L3'].Id, 0.0), 'depth': (L[depth_level].Id, 0.0)})
    ceil = VR({'top': (L['L4'].Id, 0.0), 'cut': (L['L3'].Id, 1828.8 / FT),
               'bottom': (L['L3'].Id, 1828.8 / FT), 'depth': (L['L4'].Id, 0.0)})
    o2v = View3D('{3D}', BB((-35154.8 / FT, -14332.8 / FT, 5738.8 / FT), (27083.7 / FT, 21790.5 / FT, o2v_ztop / FT)))
    mine = View3D('框選3D - tester', BB((-30027.5 / FT, 9267.4 / FT, mine_zmin / FT), (-26854.4 / FT, 12382.9 / FT, 8280.4 / FT)))
    els = list(L.values()) + [ViewPlan(vt.FloorPlan, L['L3'], floor, boom), ViewPlan(vt.CeilingPlan, L['L3'], ceil, boom),
                              ViewPlan(vt.FloorPlan, L['L2'], floor), o2v, mine]
    return Doc(els), vt, mk


def run(doc, vt, mk):
    install(doc, vt, mk)
    out = os.path.join(WORK, 'P01-sectionbox-viewrange.json')
    if os.path.exists(out):
        os.remove(out)
    code = open(SRC, encoding='utf-8').read().replace('__OUT_DIR__', WORK.replace('\\', '/'))
    exec(compile(code, SRC, 'exec'), {})
    return json.load(open(out, encoding='utf-8'))


KEYS = ('l3_view_depth_is_l2', 'orient_to_view_matches', 'boxto3d_bottom_is_view_depth')


def expect_all_true(r):
    c = r.get('checks', {})
    return 'error' not in r and all(c.get(k) is True for k in KEYS) and bool(r.get('section_boxes')) and bool(r.get('l3_plans'))


def expect_only_false(key):
    def f(r):
        c = r.get('checks', {})
        return 'error' not in r and c.get(key) is False and all(c.get(k) is True for k in KEYS if k != key)
    return f


def expect_error_but_boxes(r):
    return 'error' in r and len(r.get('section_boxes') or []) == 2


CASES = [
    ('正確_實測數字', dict(), expect_all_true),
    ('正確_舊API只有IntegerValue', dict(old_api=True), expect_all_true),
    ('正確_ViewType轉成int', dict(int_enum=True), expect_all_true),
    ('正確_舊API加int列舉', dict(old_api=True, int_enum=True), expect_all_true),
    ('對照_視景深度在L3', dict(depth_level='L3'), expect_only_false('l3_view_depth_is_l2')),
    ('對照_框選3D下緣5739', dict(mine_zmin=5739.0), expect_only_false('boxto3d_bottom_is_view_depth')),
    ('對照_{3D}上緣差10mm', dict(o2v_ztop=8292.0), expect_only_false('orient_to_view_matches')),
    ('對照_讀平面擲例外', dict(boom=True), expect_error_but_boxes),
]
bad = 0
for name, kw, judge in CASES:
    r = run(*scenario(**kw))
    ok = judge(r)
    bad += not ok
    err = r['error'].strip().splitlines()[-1] if 'error' in r else None
    print('OK ' if ok else 'BAD', name, {k: r.get('checks', {}).get(k) for k in KEYS},
          'boxes=%d plans=%d' % (len(r.get('section_boxes') or []), len(r.get('l3_plans') or [])), err or '')

r = run(*scenario())
plan_types = [p['type'] for p in r['l3_plans']]
ok = plan_types == ['FloorPlan', 'CeilingPlan'] and r['l3_plans'][0]['view_range']['view_depth'].get('elevation_mm') == 2463.8
bad += not ok
print('OK ' if ok else 'BAD', '平面型別與視景深度高程', plan_types, r['l3_plans'][0]['view_range']['view_depth'])
sys.exit(1 if bad else 0)
