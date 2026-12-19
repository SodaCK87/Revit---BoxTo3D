using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>讀平面視圖的視圖範圍，轉成 Core 的 PlaneRef，並把讀到的原值記進紀錄。</summary>
    internal static class ViewRangeReader
    {
        // 樓層與視圖範圍都沒有界線時，往外推這麼多當剖面框的邊
        private const double UnlimitedMarginMm = 10000;

        public static HeightRange Read(ViewPlan plan, IDictionary<string, object> log)
        {
            var doc = plan.Document;
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
            var elevations = levels.Select(l => l.ProjectElevation).ToList();
            // 高程一律用 ProjectElevation：剖面框座標是專案內部座標，Elevation 會跟著高程基準點變
            double current = plan.GenLevel?.ProjectElevation ?? 0;

            var range = plan.GetViewRange();
            var planes = new Dictionary<string, object>();
            double? Resolve(PlanViewPlane p, string name)
            {
                var pr = ToPlaneRef(doc, range, p, out var levelName);
                var z = pr.Resolve(current, elevations);
                planes[name] = new Dictionary<string, object>
                {
                    ["kind"] = pr.Kind.ToString(),
                    ["level"] = levelName,
                    ["offset_mm"] = RevitConvert.Mm(pr.Offset),
                    ["elevation_mm"] = z.HasValue ? (object)RevitConvert.Mm(z.Value) : null,
                };
                return z;
            }

            var top = Resolve(PlanViewPlane.TopClipPlane, "top");
            var cut = Resolve(PlanViewPlane.CutPlane, "cut");
            Resolve(PlanViewPlane.BottomClipPlane, "bottom");
            var depth = Resolve(PlanViewPlane.ViewDepthPlane, "view_depth");
            log["view_range"] = planes;
            log["gen_level"] = plan.GenLevel?.Name;
            log["gen_level_elevation_mm"] = RevitConvert.Mm(current);

            var kind = plan.ViewType == ViewType.CeilingPlan ? PlanKind.CeilingPlan : PlanKind.FloorPlan;
            return HeightRange.FromViewRange(
                kind, top, cut, depth,
                elevations.Count > 0 ? elevations.Min() : current,
                elevations.Count > 0 ? elevations.Max() : current,
                RevitConvert.MmToFt(UnlimitedMarginMm));
        }

        private static PlaneRef ToPlaneRef(Document doc, PlanViewRange range, PlanViewPlane plane, out string levelName)
        {
            var id = range.GetLevelId(plane);
            var offset = range.GetOffset(plane);
            levelName = null;

            // 特殊值用 PlanViewRange 的靜態屬性比對，不比 IntegerValue（2026 已移除）
            if (id.Equals(PlanViewRange.Unlimited) || id == ElementId.InvalidElementId)
                return new PlaneRef(PlaneLevelKind.Unlimited, 0, offset);
            if (id.Equals(PlanViewRange.LevelAbove))
                return new PlaneRef(PlaneLevelKind.LevelAbove, 0, offset);
            if (id.Equals(PlanViewRange.LevelBelow))
                return new PlaneRef(PlaneLevelKind.LevelBelow, 0, offset);
            if (id.Equals(PlanViewRange.Current))
                return new PlaneRef(PlaneLevelKind.Current, 0, offset);

            var level = doc.GetElement(id) as Level;
            if (level == null)
                return new PlaneRef(PlaneLevelKind.Unlimited, 0, offset);
            levelName = level.Name;
            return new PlaneRef(PlaneLevelKind.Specific, level.ProjectElevation, offset);
        }
    }
}
