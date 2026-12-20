using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>一張圖紙上的一組：帶同一個 group_id 標記的視埠（連同它的 3D 視圖）與組標題。</summary>
    internal sealed class SheetGroup
    {
        public string GroupId { get; }
        public List<GroupMarkData> Marks { get; } = new List<GroupMarkData>();
        public List<Viewport> Viewports { get; } = new List<Viewport>();
        public List<TextNote> Titles { get; } = new List<TextNote>();

        public SheetGroup(string groupId) => GroupId = groupId;
    }

    /// <summary>一張外掛建的對照圖紙。HasSheetMark＝false 是 v0.4 建的、還沒補寫圖紙標記的那種。</summary>
    internal sealed class CompareSheetEntry
    {
        public ViewSheet Sheet { get; }
        public bool HasSheetMark { get; }
        public Dictionary<string, SheetGroup> Groups { get; }

        public CompareSheetEntry(ViewSheet sheet, bool hasSheetMark, Dictionary<string, SheetGroup> groups)
        {
            Sheet = sheet;
            HasSheetMark = hasSheetMark;
            Groups = groups;
        }
    }

    /// <summary>
    /// 讀圖紙上的組別標記。只認帶標記的 3D 視圖與組標題，使用者手動放的東西一律不算進組、也不會被刪或移。
    /// </summary>
    internal static class CompareSheetStore
    {
        /// <summary>外掛的對照圖紙：有圖紙標記，或圖紙上有帶 view 標記的視圖（v0.4 建的那張沒有圖紙標記）。依編號排。</summary>
        public static List<CompareSheetEntry> Collect(Document doc)
        {
            var list = new List<CompareSheetEntry>();
            // 文字一次收齊、依所屬圖紙分好，不必每張圖紙各掃一次全模型
            var notesBySheet = AllNotes(doc).ToLookup(n => RevitConvert.IdValue(n.OwnerViewId));
            foreach (var sheet in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                if (sheet.IsPlaceholder || sheet.IsTemplate)
                    continue;
                var mark = GroupMark.Read(sheet);
                bool hasSheetMark = mark != null && mark.IsSheet;
                var groups = ReadGroups(doc, sheet, notesBySheet[RevitConvert.IdValue(sheet.Id)]);
                bool hasViews = groups.Values.Any(g => g.Viewports.Count > 0);
                if (hasSheetMark || hasViews)
                    list.Add(new CompareSheetEntry(sheet, hasSheetMark, groups));
            }
            return list.OrderBy(e => e.Sheet.SheetNumber, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>讀一張圖紙上的組：只讀標記（Extensible Storage），不量任何外框。notes 不給就自己找這張圖紙的文字。</summary>
        public static Dictionary<string, SheetGroup> ReadGroups(Document doc, ViewSheet sheet, IEnumerable<TextNote> notes = null)
        {
            var groups = new Dictionary<string, SheetGroup>(StringComparer.Ordinal);
            SheetGroup Get(string id)
            {
                if (!groups.TryGetValue(id, out var g))
                    groups[id] = g = new SheetGroup(id);
                return g;
            }

            foreach (var id in sheet.GetAllViewports())
            {
                if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View3D view))
                    continue;
                var m = GroupMark.Read(view);
                if (m == null || m.IsSheet || m.Role != GroupMarkData.RoleView)
                    continue;
                var g = Get(m.GroupId);
                g.Marks.Add(m);
                g.Viewports.Add(vp);
            }
            foreach (var note in notes ?? NotesOn(doc, sheet))
            {
                var m = GroupMark.Read(note);
                if (m == null || m.IsSheet || m.Role != GroupMarkData.RoleTitle)
                    continue;
                var g = Get(m.GroupId);
                g.Marks.Add(m);
                g.Titles.Add(note);
            }
            return groups;
        }

        /// <summary>
        /// 圖紙上的文字：全模型的文字依 OwnerViewId 篩，不用以圖紙為範圍的收集器。
        /// 以視圖為範圍的收集器要先算出該視圖看得到什麼，列清單時不該為了讀標記去逼圖紙算一次（v0.4.2 卡頓懷疑點）。
        /// </summary>
        public static IEnumerable<TextNote> NotesOn(Document doc, ViewSheet sheet)
        {
            long id = RevitConvert.IdValue(sheet.Id);
            return AllNotes(doc).Where(n => RevitConvert.IdValue(n.OwnerViewId) == id);
        }

        private static IEnumerable<TextNote> AllNotes(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>();

        /// <summary>組的上下範圍（紙面 mm）：頂＝組標題插入點，底＝視埠（含視埠標題）最低處。</summary>
        public static GroupBand Band(SheetGroup g)
        {
            double? titleTop = g.Titles.Count == 0 ? (double?)null : g.Titles.Max(t => RevitConvert.FtToMm(t.Coord.Y));
            return GroupBand.From(g.GroupId, titleTop, g.Viewports.Select(SheetGeometry.UnionMm));
        }

        /// <summary>整份模型裡帶這個 group_id 標記的 3D 視圖與文字（視圖刪了，視埠跟著消失）。</summary>
        public static List<ElementId> MarkedElements(Document doc, string groupId)
        {
            var ids = new List<ElementId>();
            var elements = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<Element>()
                .Concat(new FilteredElementCollector(doc).OfClass(typeof(TextNote)));
            foreach (var e in elements)
            {
                var m = GroupMark.Read(e);
                if (m != null && !m.IsSheet && string.Equals(m.GroupId, groupId, StringComparison.Ordinal))
                    ids.Add(e.Id);
            }
            return ids;
        }
    }

    /// <summary>視埠在圖紙上的外框（紙面 mm）。</summary>
    internal static class SheetGeometry
    {
        /// <summary>視埠框與視埠標題的聯集。</summary>
        public static SheetRect UnionMm(Viewport vp)
        {
            var box = vp.GetBoxOutline();
            double minX = box.MinimumPoint.X, minY = box.MinimumPoint.Y, maxX = box.MaximumPoint.X, maxY = box.MaximumPoint.Y;
            Outline label = null;
            try
            {
                label = vp.GetLabelOutline();
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // 視埠類型不顯示標題時可能沒有標題外框，只算框
            }
            if (label != null && !label.IsEmpty)
            {
                minX = Math.Min(minX, label.MinimumPoint.X);
                minY = Math.Min(minY, label.MinimumPoint.Y);
                maxX = Math.Max(maxX, label.MaximumPoint.X);
                maxY = Math.Max(maxY, label.MaximumPoint.Y);
            }
            return new SheetRect(RevitConvert.FtToMm(minX), RevitConvert.FtToMm(minY), RevitConvert.FtToMm(maxX), RevitConvert.FtToMm(maxY));
        }
    }
}
