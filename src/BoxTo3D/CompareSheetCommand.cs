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
    /// 對照圖紙模式：先選幾個樓層與外擴、放到哪張對照圖紙、新增一組或取代某一組，再拖框；
    /// 每層建一張新的 3D 視圖（XY＝拖框，Z＝該層到上一層、上下外擴），一次拖框＝一組＝一列。
    /// 新增一組加在最下面；取代某一組時新組放在舊組原本的頂端，它下面的各組整體上移或下移維持組距。
    /// 建視圖、設剖面框、建圖紙、刪舊組、放視埠、搬下面各組、寫標記在同一個交易裡，任一步失敗整組回滾（被取代的那組也原樣留著）。
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class CompareSheetCommand : IExternalCommand
    {
        // 與另外兩個指令「無限制」的替代值一致
        private const double UnlimitedMarginMm = 10000;
        private const int ViewScale = 100;
        private const double CropMarginMm = 300;

        // 對照 3D 只看框到的構件：基準與範圍框會撐大視埠，框到的內容就縮得很小（v0.4 實測視埠約 1060×951 mm）
        private static readonly BuiltInCategory[] HiddenCategories =
        {
            BuiltInCategory.OST_Levels,
            BuiltInCategory.OST_Grids,
            BuiltInCategory.OST_VolumeOfInterest,
            BuiltInCategory.OST_CLines,
            BuiltInCategory.OST_SectionBox,
        };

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
            var timer = SectionBoxFlow.Timer(log);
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
                timer.Mark("read_levels");

                var names = sorted.Select(l => l.Name).ToList();
                var genName = plan.GenLevel?.Name;
                int genIndex = Math.Max(0, names.IndexOf(genName));
                var memoryPath = CompareSheetMemory.DefaultPath();
                var remembered = CompareSheetMemory.Load(memoryPath);
                var preselect = CompareSheetMemory.Resolve(remembered, names, genIndex);

                // 外掛建過的對照圖紙與上面的組，給對話框選：只讀標記組出顯示文字，不量任何外框
                var rank = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++)
                    if (!rank.ContainsKey(names[i]))
                        rank[names[i]] = i;
                var entries = CompareSheetStore.Collect(doc);
                var targets = entries.Select(e => new SheetTarget(e.Sheet.SheetNumber, e.Sheet.Name,
                    CompareGroups.Summarize(e.Groups.Values.SelectMany(g => g.Marks),
                        n => rank.TryGetValue(n, out var r) ? r : int.MaxValue))).ToList();
                int sheetDefault = CompareSheetMemory.ResolveSheet(remembered.Sheet, targets.Select(t => t.Number).ToList(), remembered.NewSheet);
                // 新圖紙的預設名稱與 Build 裡建圖紙時同一個算法（編號序號），對話框才能先帶入
                var user = uiapp.Application.Username;
                int newSeq = CompareNaming.NextSheetSeq(user,
                    new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s => s.SheetNumber));
                var newSheetName = CompareNaming.SheetName(user, newSeq);
                log["compare_sheets_found"] = entries.Count;
                timer.Mark("list_sheets");

                CompareSheetChoice choice;
                var forDialog = sorted.Select(l => new LevelEntry(l.Name, RevitConvert.FtToMm(l.Elevation))).ToList();
                using (var dlg = new CompareSheetDialog(forDialog, preselect, remembered.OffsetCm, targets, sheetDefault,
                    newSheetName, remembered.Replace, remembered.ReplaceGroup))
                {
                    var owner = new LevelRangeBoxCommand.OwnerWindow(System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle);
                    timer.Mark("dialog_setup");
                    timer.Total("before_dialog");
                    dlg.ShowDialog(owner);
                    choice = dlg.Choice;
                }
                timer.Mark("dialog");
                if (choice == null)
                {
                    log["result"] = "dialog_cancelled";
                    return Result.Cancelled;
                }

                var chosenNames = choice.Indices.Select(i => names[i]).ToList();
                var target = choice.IsNewSheet ? null : entries[choice.SheetIndex];
                // 選新增圖紙就記「新增」本身，下次預設仍是新增一張；記成建好的編號會讓下次預設變成那張既有圖紙
                CompareSheetMemory.Save(memoryPath, new CompareSheetSettings(chosenNames, choice.OffsetCm,
                    target?.Sheet.SheetNumber ?? remembered.Sheet, choice.IsNewSheet, choice.IsReplace, choice.ReplaceGroupIndex));
                double offsetMm = choice.OffsetCm * 10.0;
                log["offset_mm"] = offsetMm;
                log["gen_level"] = genName;
                log["selected_levels"] = chosenNames;
                log["sheet_choice"] = target == null ? "new" : "existing";
                log["group_action"] = choice.IsReplace ? "replace" : "append";
                if (choice.IsReplace)
                    log["replaced_group_id"] = choice.ReplaceGroupId;
                timer.Mark("before_pick");

                if (!SectionBoxFlow.TryPick(uidoc, plan, "在平面上按住滑鼠左鍵拖一個框、放開即完成，決定對照視圖的平面範圍；按 Esc 取消", log, out var frame, out var rect))
                    return Result.Cancelled;
                timer.Mark("pick");
                log["frame_basis_x"] = frame.BasisX.ToString();
                log["frame_basis_y"] = frame.BasisY.ToString();

                // 每層：該層−外擴 到 上一層＋外擴（最高層走替代值、不加外擴），等於起訖同一層的樓層區間
                var elevations = sorted.Select(l => l.Elevation).ToList();
                var plans = choice.Indices.Select(i => new LevelPlan(
                    names[i],
                    LevelRange.Compute(elevations, i, i, RevitConvert.MmToFt(offsetMm), RevitConvert.MmToFt(UnlimitedMarginMm)),
                    names)).ToList();

                return Build(uidoc, plan, frame, rect, plans, offsetMm, target, choice.ReplaceGroupId, choice.SheetName, log);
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
            List<LevelPlan> plans, double offsetMm, CompareSheetEntry target, string replaceGroupId, string sheetName,
            IDictionary<string, object> log)
        {
            var doc = uidoc.Document;
            var user = uidoc.Application.Application.Username;
            log["user"] = user;
            var timer = SectionBoxFlow.Timer(log);

            var levelLogs = new List<Dictionary<string, object>>();
            log["levels"] = levelLogs;

            ViewSheet sheet;
            using (var tx = new Transaction(doc, "框選 3D 對照圖紙"))
            {
                tx.Start();
                try
                {
                    var now = DateTime.Now;
                    var created = now.ToString("yyyy-MM-dd HH:mm:ss");

                    // 0. 先量、先決定組序號：交易裡還沒改任何東西，外框是上次提交後的狀態，不必 Regenerate。
                    //    只量選定的這張圖紙；新增一組要既有東西的最低緣，取代要舊組與其他各組的上下範圍。
                    GroupBand oldBand = null;
                    var below = new List<SheetGroup>();
                    var existing = new List<SheetRect>();
                    int existingCount = 0;
                    List<ElementId> doomed = null;
                    int groupIndex;
                    if (target == null)
                    {
                        groupIndex = CompareGroups.NextIndexOnSheet(Enumerable.Empty<GroupMarkData>());
                    }
                    else
                    {
                        var groups = CompareSheetStore.ReadGroups(doc, target.Sheet);
                        if (replaceGroupId != null)
                        {
                            if (!groups.TryGetValue(replaceGroupId, out var old) || (oldBand = CompareSheetStore.Band(old)) == null)
                                throw new InvalidOperationException("要取代的那一組已經不在這張圖紙上，請重新執行。");
                            groupIndex = old.Marks[0].GroupIndex;
                            var bands = groups.Values.Where(g => g.GroupId != replaceGroupId)
                                .Select(g => (g, band: CompareSheetStore.Band(g))).Where(x => x.band != null).ToList();
                            var belowKeys = new HashSet<string>(SheetLayout.Below(bands.Select(x => x.band), oldBand).Select(b => b.Key));
                            below = bands.Where(x => belowKeys.Contains(x.g.GroupId)).Select(x => x.g).ToList();
                            log["replaced_group_index"] = groupIndex;
                            log["replaced_top_mm"] = Math.Round(oldBand.Top, 1);
                            log["replaced_bottom_mm"] = Math.Round(oldBand.Bottom, 1);
                            log["below_groups"] = bands.Where(x => belowKeys.Contains(x.g.GroupId)).Select(x => new Dictionary<string, object>
                            {
                                ["group_id"] = x.g.GroupId,
                                ["top_before_mm"] = Math.Round(x.band.Top, 1),
                                ["bottom_before_mm"] = Math.Round(x.band.Bottom, 1),
                            }).ToList();
                            doomed = CompareSheetStore.MarkedElements(doc, replaceGroupId);
                            // 與 v0.4.1 一樣是「刪掉舊組之後」圖紙上的視埠與文字數
                            var doomedSet = new HashSet<long>(doomed.Select(RevitConvert.IdValue));
                            existingCount = target.Sheet.GetAllViewports()
                                .Select(id => doc.GetElement(id) as Viewport)
                                .Count(vp => vp != null && !doomedSet.Contains(RevitConvert.IdValue(vp.ViewId)))
                                + CompareSheetStore.NotesOn(doc, target.Sheet).Count(n => !doomedSet.Contains(RevitConvert.IdValue(n.Id)));
                        }
                        else
                        {
                            // 組序號只看這張圖紙上的組，取最小空號（刪掉的號碼會被遞補）
                            groupIndex = CompareGroups.NextIndexOnSheet(groups.Values.SelectMany(g => g.Marks));
                            existing = ExistingRectsMm(doc, target.Sheet);
                            existingCount = existing.Count;
                        }
                    }
                    timer.Mark("measure_existing");

                    sheet = target?.Sheet;
                    log["sheet_created"] = sheet == null;
                    bool markSheet = sheet == null || !target.HasSheetMark;
                    bool renamed;
                    if (sheet == null)
                    {
                        // 不放圖框：只拿來對照的工作圖紙；編號往下編，跳過已存在的
                        var numbers = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s => s.SheetNumber);
                        int seq = CompareNaming.NextSheetSeq(user, numbers);
                        var defaultName = CompareNaming.SheetName(user, seq);
                        sheet = ViewSheet.Create(doc, ElementId.InvalidElementId);
                        sheet.SheetNumber = CompareNaming.SheetNumber(user, seq);
                        sheet.Name = string.IsNullOrEmpty(sheetName) ? defaultName : sheetName;
                        renamed = sheet.Name != defaultName;
                    }
                    else
                    {
                        // 改名只動 Name：對照圖紙靠圖紙標記與編號認，改名不影響下次找到它
                        renamed = !string.IsNullOrEmpty(sheetName) && sheet.Name != sheetName;
                        if (renamed)
                            sheet.Name = sheetName;
                    }
                    log["sheet_renamed"] = renamed;
                    // 認得出是外掛的圖紙；v0.4 建的那張第一次用到時補寫
                    if (markSheet)
                        GroupMark.Write(sheet, GroupMarkData.ForSheet(user, created));
                    log["sheet_mark_added"] = markSheet;
                    var sheetNumber = sheet.SheetNumber;
                    log["sheet_number"] = sheetNumber;
                    log["sheet_name"] = sheet.Name;
                    timer.Mark("sheet_ready");

                    // 取代：刪舊組帶標記的視圖（視埠跟著消失）與組標題。刪除當下生效，後面取名與放視埠不必先 Regenerate
                    if (doomed != null)
                    {
                        doc.Delete(doomed);
                        log["deleted_elements"] = doomed.Count;
                        timer.Mark("delete_old");
                    }

                    // 取代時 group_id 換新：一次拖框一個識別，探針與管理視窗才分得出新舊；組序號沿用
                    var mark = new GroupMarkData(Guid.NewGuid().ToString("D"), groupIndex,
                        created, user, string.Empty, offsetMm, GroupMarkData.RoleView);
                    log["group_id"] = mark.GroupId;
                    log["group_index"] = groupIndex;
                    log["created"] = mark.Created;

                    // 1. 每層一張 3D 視圖：剖面框、比例、組別標記。名稱帶組序號，不同圖紙同號靠 Unique 加「 (2)」
                    var taken = new HashSet<string>(
                        new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name),
                        StringComparer.Ordinal);
                    var views = new List<View3D>();
                    foreach (var lp in plans)
                    {
                        var name = CompareNaming.Unique(CompareNaming.ViewName(user, groupIndex, lp.Name), taken);
                        var view = BoxView3D.Create(doc, name, plan);
                        var appliedTemplate = TemplateName(view);
                        bool templateRemoved = RemoveTemplate(view);
                        if (BoxView3D.IsSectionBoxLockedByTemplate(view, out var templateName))
                        {
                            tx.RollBack();
                            TaskDialog.Show(SectionBoxFlow.Title,
                                $"新建的 3D 視圖套了視圖樣板「{templateName}」，樣板鎖住了剖面框。請在 3D 視圖類型取消預設樣板，或在樣板裡取消勾選剖面框。");
                            log["result"] = "locked_by_template";
                            return Result.Cancelled;
                        }
                        int scaleBefore = view.Scale;
                        bool scaleSet = TrySetScale(view, ViewScale, out var scaleError);
                        var hidden = HideCategories(view);
                        view.IsSectionBoxActive = true;
                        view.SetSectionBox(SectionBoxFlow.MakeSectionBox(frame, rect, lp.Range));
                        bool cropSet = TryFitCrop(view, frame, rect, lp.Range, out var cropMm, out var cropError);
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
                            ["scale_before"] = scaleBefore,
                            ["scale_after"] = view.Scale,
                            ["scale_error"] = scaleError,
                            ["template_name"] = appliedTemplate,
                            ["template_removed"] = templateRemoved,
                            ["hidden_categories"] = hidden,
                            ["crop_set"] = cropSet,
                            ["crop_mm"] = cropMm,
                            ["crop_error"] = cropError,
                        });
                    }
                    timer.Mark("create_views");
                    // 新 3D 視圖要先重算一次，放上圖紙的視埠才有外框（0.4.2 拿掉這次後，Extent 擲 NullReferenceException，見 BXT-004）
                    doc.Regenerate();
                    timer.Mark("regenerate_views");

                    var groupTop = oldBand != null ? oldBand.Top : SheetLayout.GroupTop(SheetLayout.LowestBottom(existing), Spacing);
                    log["sheet_existing_items"] = existingCount;

                    // 2. 組標題（列的上方靠左）與各層視埠（先放在原點）一起建好，只 Regenerate 一次再量標題高與視埠外框
                    TextNote note = null;
                    var noteTypeId = TextNoteTypeId(doc);
                    if (noteTypeId != ElementId.InvalidElementId)
                    {
                        var title = CompareNaming.GroupTitle(groupIndex, now, plans.Select(p => p.Name));
                        note = TextNote.Create(doc, sheet.Id,
                            new XYZ(RevitConvert.MmToFt(Spacing.Left), RevitConvert.MmToFt(groupTop), 0), title, noteTypeId);
                        GroupMark.Write(note, mark.WithRole(GroupMarkData.RoleTitle, string.Empty));
                        log["title"] = title;
                    }
                    else
                    {
                        log["title"] = null;
                    }
                    var viewports = new List<Viewport>();
                    foreach (var view in views)
                    {
                        if (!Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id))
                            throw new InvalidOperationException($"3D 視圖「{view.Name}」無法放到圖紙 {sheetNumber}。");
                        viewports.Add(Viewport.Create(doc, sheet.Id, view.Id, XYZ.Zero));
                    }
                    timer.Mark("create_title_and_viewports");
                    doc.Regenerate();
                    timer.Mark("regenerate");

                    double titleHeightMm = FallbackTitleHeightMm;
                    var bb = note?.get_BoundingBox(sheet);
                    if (bb != null)
                        titleHeightMm = Math.Max(0, groupTop - RevitConvert.FtToMm(bb.Min.Y));
                    log["title_height_mm"] = Math.Round(titleHeightMm, 1);
                    var extents = viewports.Select(Extent).ToList();
                    timer.Mark("measure_new");

                    // 3. 視埠照排版移過去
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
                    timer.Mark("place_viewports");

                    // 4. 取代：下面各組（帶標記的視埠與標題）整體移動新舊兩組最低緣的差，組距不變；其他東西不動
                    if (oldBand != null)
                    {
                        double shiftMm = SheetLayout.ReplaceShift(oldBand.Bottom, placement.Bottom);
                        var shift = new XYZ(0, RevitConvert.MmToFt(shiftMm), 0);
                        if (Math.Abs(shiftMm) > 1e-6)
                        {
                            foreach (var g in below)
                            {
                                foreach (var vp in g.Viewports)
                                    vp.SetBoxCenter(vp.GetBoxCenter() + shift);
                                if (g.Titles.Count > 0)
                                    ElementTransformUtils.MoveElements(doc, g.Titles.Select(t => t.Id).ToList(), shift);
                            }
                        }
                        log["shift_mm"] = Math.Round(shiftMm, 1);
                        log["shifted_groups"] = below.Count;
                        timer.Mark("shift_below");
                    }

                    tx.Commit();
                    timer.Mark("commit");
                }
                catch
                {
                    if (tx.HasStarted() && !tx.HasEnded())
                        tx.RollBack();
                    throw;
                }
            }

            ShowSheet(uidoc, sheet, log);
            timer.Mark("show_sheet");
            log["result"] = "ok";
            return Result.Succeeded;
        }

        private static string TemplateName(View view) =>
            view.ViewTemplateId == ElementId.InvalidElementId ? null : (view.Document.GetElement(view.ViewTemplateId) as View)?.Name;

        /// <summary>
        /// 只對外掛剛建的對照 3D：拿掉 3D 視圖類型帶來的預設樣板（v0.4 實測比例設不了），不改樣板本身。
        /// 原本就沒有樣板回 false。
        /// </summary>
        private static bool RemoveTemplate(View view)
        {
            if (view.ViewTemplateId == ElementId.InvalidElementId)
                return false;
            view.ViewTemplateId = ElementId.InvalidElementId;
            return view.ViewTemplateId == ElementId.InvalidElementId;
        }

        /// <summary>隱藏基準與範圍類別，回傳真的隱藏了的類別名稱（模型沒有或不能隱藏的略過）。</summary>
        private static List<string> HideCategories(View view)
        {
            var hidden = new List<string>();
            foreach (var bic in HiddenCategories)
            {
                var cat = Category.GetCategory(view.Document, bic);
                if (cat == null || !view.CanCategoryBeHidden(cat.Id))
                    continue;
                view.SetCategoryHidden(cat.Id, true);
                hidden.Add(bic.ToString());
            }
            return hidden;
        }

        /// <summary>
        /// 視圖樣板管著比例時改不動，不去動樣板，照樣板的比例放。
        /// 不看 VIEW_SCALE 參數的 IsReadOnly：0.4.1／0.4.2 沒套樣板也回唯讀，比例一直沒設上（BXT-002）。
        /// </summary>
        private static bool TrySetScale(View view, int scale, out string error)
        {
            error = null;
            try
            {
                view.Scale = scale;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            return view.Scale == scale;
        }

        /// <summary>
        /// 裁剪框貼著剖面框的投影、外加一段邊，並開啟裁剪、不顯示裁剪框。
        /// 不開裁剪時視埠範圍被剖面框外的東西撐開，撐多少跟樓層高程有關，同一列高低不齊（0.4.2 實測，BXT-005）。
        /// 設不上時照舊放，不中止整組。
        /// </summary>
        private static bool TryFitCrop(View3D view, PlanFrame frame, PickRect rect, HeightRange z, out string cropMm, out string error)
        {
            cropMm = null;
            error = null;
            try
            {
                var crop = view.CropBox;
                var t = crop.Transform;
                var fit = SectionCrop.Fit(frame, rect, z, t.Origin.ToVec(), t.BasisX.ToVec(), t.BasisY.ToVec(),
                    RevitConvert.MmToFt(CropMarginMm));
                view.CropBox = new BoundingBoxXYZ
                {
                    Transform = t,
                    Min = new XYZ(fit.MinX, fit.MinY, crop.Min.Z),
                    Max = new XYZ(fit.MaxX, fit.MaxY, crop.Max.Z),
                };
                view.CropBoxActive = true;
                view.CropBoxVisible = false;
                cropMm = $"{Math.Round(RevitConvert.FtToMm(fit.Width), 1)} x {Math.Round(RevitConvert.FtToMm(fit.Height), 1)}";
                return view.CropBoxActive;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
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
                    rects.Add(SheetGeometry.UnionMm(vp));
            }
            foreach (var note in CompareSheetStore.NotesOn(doc, sheet))
            {
                var bb = note.get_BoundingBox(sheet);
                if (bb != null)
                    rects.Add(new SheetRect(RevitConvert.FtToMm(bb.Min.X), RevitConvert.FtToMm(bb.Min.Y),
                        RevitConvert.FtToMm(bb.Max.X), RevitConvert.FtToMm(bb.Max.Y)));
            }
            return rects;
        }

        private static ViewportExtent Extent(Viewport vp)
        {
            var c = vp.GetBoxCenter();
            return ViewportExtent.Around(RevitConvert.FtToMm(c.X), RevitConvert.FtToMm(c.Y), SheetGeometry.UnionMm(vp));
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
