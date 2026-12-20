using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BoxTo3D.Core;
using BoxTo3D.Ui;

namespace BoxTo3D
{
    /// <summary>
    /// 對照圖紙模式：先選幾個樓層與外擴，再拖框；每層建一張新的 3D 視圖（XY＝拖框，Z＝該層到上一層、上下外擴），
    /// 全部排到使用者自己的圖紙「BXT-使用者」上，一次拖框＝一組＝一列，新的一組加在最下面，不取代舊的。
    /// 建視圖、設剖面框、建圖紙、放視埠、寫組別標記在同一個交易裡，任一步失敗整組回滾。
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class CompareSheetCommand : IExternalCommand
    {
        // 與另外兩個指令「無限制」的替代值一致
        private const double UnlimitedMarginMm = 10000;
        private const int ViewScale = 100;

        // 紙面間距（mm）
        private static readonly LayoutSpacing Spacing = new LayoutSpacing
        {
            Left = 0,
            EmptyTop = 0,
            GroupGap = 20,
            ColumnGap = 10,
            TitleGap = 5,
        };

        // 量不到標題文字外框時用的高度（紙面 mm）
        private const double FallbackTitleHeightMm = 6;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var uidoc = uiapp.ActiveUIDocument;
            var log = SectionBoxFlow.NewLog(uiapp, nameof(CompareSheetCommand));
            log["mode"] = "compare_sheet";
            try
            {
                if (!SectionBoxFlow.TryGetPlan(uidoc, log, out var plan))
                    return Result.Cancelled;
                var doc = uidoc.Document;

                var sorted = LevelRange.Sort(new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                    .Select(l => new LevelEntry(l.Name, l.ProjectElevation)));
                if (sorted.Count == 0)
                {
                    TaskDialog.Show(SectionBoxFlow.Title, "這個模型沒有樓層，無法建立對照圖紙。");
                    log["result"] = "no_levels";
                    return Result.Cancelled;
                }

                var names = sorted.Select(l => l.Name).ToList();
                var genName = plan.GenLevel?.Name;
                int genIndex = Math.Max(0, names.IndexOf(genName));
                var memoryPath = CompareSheetMemory.DefaultPath();
                var remembered = CompareSheetMemory.Load(memoryPath);
                var preselect = CompareSheetMemory.Resolve(remembered, names, genIndex);

                CompareSheetChoice choice;
                var forDialog = sorted.Select(l => new LevelEntry(l.Name, RevitConvert.FtToMm(l.Elevation))).ToList();
                using (var dlg = new CompareSheetDialog(forDialog, preselect, remembered.OffsetCm))
                {
                    var owner = new LevelRangeBoxCommand.OwnerWindow(System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle);
                    dlg.ShowDialog(owner);
                    choice = dlg.Choice;
                }
                if (choice == null)
                {
                    log["result"] = "dialog_cancelled";
                    return Result.Cancelled;
                }

                var chosenNames = choice.Indices.Select(i => names[i]).ToList();
                CompareSheetMemory.Save(memoryPath, new CompareSheetSettings(chosenNames, choice.OffsetCm));
                double offsetMm = choice.OffsetCm * 10.0;
                log["offset_mm"] = offsetMm;
                log["gen_level"] = genName;
                log["selected_levels"] = chosenNames;

                if (!SectionBoxFlow.TryPick(uidoc, plan, "拖一個矩形，決定對照視圖的平面範圍（Esc 取消）", log, out var frame, out var rect))
                    return Result.Cancelled;
                log["frame_basis_x"] = frame.BasisX.ToString();
                log["frame_basis_y"] = frame.BasisY.ToString();

                // 每層：該層−外擴 到 上一層＋外擴（最高層走替代值、不加外擴），等於起訖同一層的樓層區間
                var elevations = sorted.Select(l => l.Elevation).ToList();
                var plans = choice.Indices.Select(i => new LevelPlan(
                    names[i],
                    LevelRange.Compute(elevations, i, i, RevitConvert.MmToFt(offsetMm), RevitConvert.MmToFt(UnlimitedMarginMm)),
                    names)).ToList();

                return Build(uidoc, plan, frame, rect, plans, offsetMm, log);
            }
            catch (Exception ex)
            {
                log["result"] = "error";
                log["error"] = ex.ToString();
                message = ex.Message;
                return Result.Failed;
            }
            finally
            {
                RunLog.Write(log);
            }
        }

        private sealed class LevelPlan
        {
            public string Name { get; }
            public HeightRange Range { get; }
            public string TopLevel { get; }

            public LevelPlan(string name, LevelRangeResult r, IReadOnlyList<string> names)
            {
                Name = name;
                Range = r.Range;
                TopLevel = r.TopIndex.HasValue ? names[r.TopIndex.Value] : null;
            }
        }

        private static Result Build(UIDocument uidoc, ViewPlan plan, PlanFrame frame, PickRect rect,
            List<LevelPlan> plans, double offsetMm, IDictionary<string, object> log)
        {
            var doc = uidoc.Document;
            var user = uidoc.Application.Application.Username;
            var sheetNumber = CompareNaming.SheetNumber(user);
            log["user"] = user;
            log["sheet_number"] = sheetNumber;

            var levelLogs = new List<Dictionary<string, object>>();
            log["levels"] = levelLogs;

            ViewSheet sheet;
            using (var tx = new Transaction(doc, "框選 3D 對照圖紙"))
            {
                tx.Start();
                try
                {
                    var now = DateTime.Now;
                    var groupIndex = CompareNaming.NextGroupIndex(ExistingGroupIndexes(doc, user));
                    var mark = new GroupMarkData(Guid.NewGuid().ToString("D"), groupIndex,
                        now.ToString("yyyy-MM-dd HH:mm:ss"), user, string.Empty, offsetMm, GroupMarkData.RoleView);
                    log["group_id"] = mark.GroupId;
                    log["group_index"] = groupIndex;
                    log["created"] = mark.Created;

                    sheet = FindSheet(doc, sheetNumber);
                    log["sheet_created"] = sheet == null;
                    if (sheet == null)
                    {
                        // 不放圖框：每人一張的工作圖紙，只拿來對照
                        sheet = ViewSheet.Create(doc, ElementId.InvalidElementId);
                        sheet.SheetNumber = sheetNumber;
                        sheet.Name = CompareNaming.SheetName(user);
                    }
                    log["sheet_name"] = sheet.Name;

                    // 1. 每層一張 3D 視圖：剖面框、比例、組別標記
                    var taken = new HashSet<string>(
                        new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name),
                        StringComparer.Ordinal);
                    var views = new List<View3D>();
                    foreach (var lp in plans)
                    {
                        var name = CompareNaming.Unique(CompareNaming.ViewName(user, groupIndex, lp.Name), taken);
                        var view = BoxView3D.Create(doc, name, plan);
                        if (BoxView3D.IsSectionBoxLockedByTemplate(view, out var templateName))
                        {
                            tx.RollBack();
                            TaskDialog.Show(SectionBoxFlow.Title,
                                $"新建的 3D 視圖套了視圖樣板「{templateName}」，樣板鎖住了剖面框。請在 3D 視圖類型取消預設樣板，或在樣板裡取消勾選剖面框。");
                            log["result"] = "locked_by_template";
                            return Result.Cancelled;
                        }
                        bool scaleSet = TrySetScale(view, ViewScale);
                        view.IsSectionBoxActive = true;
                        view.SetSectionBox(SectionBoxFlow.MakeSectionBox(frame, rect, lp.Range));
                        GroupMark.Write(view, mark.WithRole(GroupMarkData.RoleView, lp.Name));
                        views.Add(view);
                        levelLogs.Add(new Dictionary<string, object>
                        {
                            ["level"] = lp.Name,
                            ["view"] = name,
                            ["z_min_mm"] = RevitConvert.Mm(lp.Range.ZMin),
                            ["z_max_mm"] = RevitConvert.Mm(lp.Range.ZMax),
                            ["top_level"] = lp.TopLevel,
                            ["fallback"] = lp.Range.UsedUnlimitedFallback,
                            ["scale_set"] = scaleSet,
                        });
                    }

                    // 2. 先量圖紙上既有東西的最低緣，再放新的（新的視埠與標題還沒建，不會把自己量進去）
                    doc.Regenerate();
                    var existing = ExistingRectsMm(doc, sheet);
                    var groupTop = SheetLayout.GroupTop(SheetLayout.LowestBottom(existing), Spacing);
                    log["sheet_existing_items"] = existing.Count;

                    // 3. 組標題：放在列的上方靠左，量它的外框決定視埠列從哪裡開始
                    double titleHeightMm = FallbackTitleHeightMm;
                    var noteTypeId = TextNoteTypeId(doc);
                    if (noteTypeId != ElementId.InvalidElementId)
                    {
                        var title = CompareNaming.GroupTitle(groupIndex, now, plans.Select(p => p.Name));
                        var note = TextNote.Create(doc, sheet.Id,
                            new XYZ(RevitConvert.MmToFt(Spacing.Left), RevitConvert.MmToFt(groupTop), 0), title, noteTypeId);
                        GroupMark.Write(note, mark.WithRole(GroupMarkData.RoleTitle, string.Empty));
                        doc.Regenerate();
                        var bb = note.get_BoundingBox(sheet);
                        if (bb != null)
                            titleHeightMm = Math.Max(0, groupTop - RevitConvert.FtToMm(bb.Min.Y));
                        log["title"] = title;
                    }
                    else
                    {
                        log["title"] = null;
                    }
                    log["title_height_mm"] = Math.Round(titleHeightMm, 1);

                    // 4. 視埠：先放在原點，量框與視埠標題的聯集，再照排版移過去
                    var viewports = new List<Viewport>();
                    foreach (var view in views)
                    {
                        if (!Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id))
                            throw new InvalidOperationException($"3D 視圖「{view.Name}」無法放到圖紙 {sheetNumber}。");
                        viewports.Add(Viewport.Create(doc, sheet.Id, view.Id, XYZ.Zero));
                    }
                    doc.Regenerate();
                    var extents = viewports.Select(Extent).ToList();
                    var placement = SheetLayout.Place(extents, groupTop, titleHeightMm, Spacing);
                    for (int i = 0; i < viewports.Count; i++)
                    {
                        var c = placement.Centers[i];
                        viewports[i].SetBoxCenter(new XYZ(RevitConvert.MmToFt(c.X), RevitConvert.MmToFt(c.Y), 0));
                        var r = placement.Rects[i];
                        levelLogs[i]["viewport_mm"] =
                            $"({Math.Round(r.MinX, 1)}, {Math.Round(r.MinY, 1)}) - ({Math.Round(r.MaxX, 1)}, {Math.Round(r.MaxY, 1)})";
                    }
                    log["group_top_mm"] = Math.Round(groupTop, 1);
                    log["group_bottom_mm"] = Math.Round(placement.Bottom, 1);

                    tx.Commit();
                }
                catch
                {
                    if (tx.HasStarted() && !tx.HasEnded())
                        tx.RollBack();
                    throw;
                }
            }

            ShowSheet(uidoc, sheet, log);
            log["result"] = "ok";
            return Result.Succeeded;
        }

        private static IEnumerable<int> ExistingGroupIndexes(Document doc, string user)
        {
            var elements = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<Element>()
                .Concat(new FilteredElementCollector(doc).OfClass(typeof(TextNote)));
            foreach (var e in elements)
            {
                var m = GroupMark.Read(e);
                if (m != null && string.Equals(m.Creator, user, StringComparison.Ordinal))
                    yield return m.GroupIndex;
            }
        }

        private static ViewSheet FindSheet(Document doc, string number) =>
            new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .FirstOrDefault(s => !s.IsPlaceholder && s.SheetNumber == number);

        /// <summary>視圖樣板管著比例時改不動，不去動樣板，照樣板的比例放。</summary>
        private static bool TrySetScale(View view, int scale)
        {
            var p = view.get_Parameter(BuiltInParameter.VIEW_SCALE);
            if (p == null || p.IsReadOnly)
                return false;
            view.Scale = scale;
            return true;
        }

        private static ElementId TextNoteTypeId(Document doc)
        {
            var id = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
            if (id != ElementId.InvalidElementId && doc.GetElement(id) is TextNoteType)
                return id;
            return new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).FirstElementId();
        }

        /// <summary>圖紙上既有的視埠（框＋視埠標題）與文字的外框，紙面 mm。</summary>
        private static List<SheetRect> ExistingRectsMm(Document doc, ViewSheet sheet)
        {
            var rects = new List<SheetRect>();
            foreach (var id in sheet.GetAllViewports())
            {
                if (doc.GetElement(id) is Viewport vp)
                    rects.Add(UnionMm(vp));
            }
            foreach (var note in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                var bb = note.get_BoundingBox(sheet);
                if (bb != null)
                    rects.Add(new SheetRect(RevitConvert.FtToMm(bb.Min.X), RevitConvert.FtToMm(bb.Min.Y),
                        RevitConvert.FtToMm(bb.Max.X), RevitConvert.FtToMm(bb.Max.Y)));
            }
            return rects;
        }

        private static SheetRect UnionMm(Viewport vp)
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

        private static ViewportExtent Extent(Viewport vp)
        {
            var c = vp.GetBoxCenter();
            return ViewportExtent.Around(RevitConvert.FtToMm(c.X), RevitConvert.FtToMm(c.Y), UnionMm(vp));
        }

        /// <summary>圖紙已開在別的視窗就只更新、不切換；沒開才切過去。</summary>
        private static void ShowSheet(UIDocument uidoc, ViewSheet sheet, IDictionary<string, object> log)
        {
            var open = uidoc.GetOpenUIViews().FirstOrDefault(u => u.ViewId == sheet.Id);
            log["sheet_was_open"] = open != null;
            if (open == null)
                uidoc.ActiveView = sheet;
            log["switched"] = uidoc.ActiveView.Id == sheet.Id;
        }
    }
}
