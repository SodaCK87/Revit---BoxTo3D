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
    /// 框選3D 視圖管理：以組為單位列出對照圖紙上的 3D 視圖，可開啟、刪一組、清除自己的全部組。
    /// 刪除在對話框開著時就做（模態對話框仍在指令的呼叫裡，可以開交易）；每次刪除一個交易、一份 last-run。
    /// 開啟視圖要等對話框關掉、交易外再切。
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class ManageGroupsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var uidoc = uiapp.ActiveUIDocument;
            var log = SectionBoxFlow.NewLog(uiapp, nameof(ManageGroupsCommand));
            log["mode"] = "manage_groups";
            log["action"] = "browse";
            var timer = SectionBoxFlow.Timer(log);
            bool changed = false;
            try
            {
                if (uidoc == null)
                {
                    log["result"] = "no_document";
                    return Result.Cancelled;
                }
                var doc = uidoc.Document;
                var user = uiapp.Application.Username;
                log["user"] = user;
                var model = ManageModel.Read(doc);
                log["groups_found"] = model.Tree.GroupCount;
                log["sheets_found"] = model.Tree.Sheets.Count;
                timer.Mark("read_model");

                ManageOpen open;
                using (var dlg = new ManageGroupsDialog(model.Tree, user,
                    gid =>
                    {
                        var r = DeleteGroups(uidoc, m => new List<string> { gid }, "delete_group");
                        changed |= r.Tree != null;
                        return r;
                    },
                    () =>
                    {
                        var r = DeleteGroups(uidoc, m => m.Tree.GroupsOf(user).Select(g => g.GroupId).ToList(), "clear_mine");
                        changed |= r.Tree != null;
                        return r;
                    }))
                {
                    var owner = new LevelRangeBoxCommand.OwnerWindow(System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle);
                    timer.Mark("dialog_setup");
                    dlg.ShowDialog(owner);
                    open = dlg.OpenRequest;
                }
                timer.Mark("dialog");

                if (open != null)
                {
                    var view = doc.GetElement(RevitConvert.FromKey(open.Key)) as View;
                    log["open_kind"] = open.IsSheet ? "sheet" : "view3d";
                    log["open_name"] = view?.Name;
                    if (view != null)
                        uidoc.ActiveView = view;
                    log["result"] = view != null ? "opened" : "open_missing";
                    timer.Mark("open");
                }
                else
                {
                    log["result"] = "closed";
                }
                return changed || open != null ? Result.Succeeded : Result.Cancelled;
            }
            catch (Exception ex)
            {
                log["result"] = "error";
                log["error"] = ex.ToString();
                // 指令回 Failed／Cancelled 時 Revit 會把整個指令做過的變更撤掉，已提交的刪除不能因後面出錯而消失
                if (changed)
                    return Result.Succeeded;
                message = ex.Message;
                return Result.Failed;
            }
            finally
            {
                // 這次有刪過東西時，last-run 留給最後一次刪除（P04 要讀），開啟或關閉不覆蓋
                if (!changed)
                    RunLog.Write(log);
            }
        }

        /// <summary>
        /// 刪掉 pick 選出的組：視圖（視埠跟著消失）與組標題，各圖紙上下面的組往上補位，空了的圖紙一起刪。
        /// 作用中視圖要被刪時先切到另一個已開視圖，找不到就中止、不刪任何東西。整個一個交易，失敗整個回滾。
        /// 回傳重讀後的樹；沒動模型時 Tree 是 null。
        /// </summary>
        private static ManageActionResult DeleteGroups(UIDocument uidoc, Func<ManageModel, List<string>> pick, string action)
        {
            var uiapp = uidoc.Application;
            var doc = uidoc.Document;
            var log = SectionBoxFlow.NewLog(uiapp, nameof(ManageGroupsCommand));
            log["mode"] = "manage_groups";
            log["action"] = action;
            log["user"] = uiapp.Application.Username;
            var timer = SectionBoxFlow.Timer(log);
            try
            {
                var model = ManageModel.Read(doc);
                var ids = new HashSet<string>((pick(model) ?? new List<string>()).Where(model.Groups.ContainsKey), StringComparer.Ordinal);
                timer.Mark("read_model");
                if (ids.Count == 0)
                {
                    log["result"] = "nothing";
                    return new ManageActionResult(model.Tree, action == "clear_mine" ? ManageGroupsDialog.NoMineText : "這一組已經不在了。", false);
                }
                var groups = ids.Select(id => model.Groups[id]).ToList();
                var doomed = groups.SelectMany(g => g.Views.Select(v => v.Id).Concat(g.Titles.Select(t => t.Id))).ToList();
                int viewCount = groups.Sum(g => g.Views.Count);

                // 每張受影響的圖紙：留下的組各移多少、刪完還有沒有別的東西
                var plans = new List<SheetPlan>();
                foreach (var sheet in groups.Where(g => g.Sheet != null).Select(g => g.Sheet)
                    .GroupBy(s => RevitConvert.IdValue(s.Id)).Select(x => x.First()))
                    plans.Add(SheetPlan.Make(doc, sheet, ids));
                var doomedSheets = plans.Where(p => p.DeleteSheet).Select(p => p.Sheet).ToList();
                timer.Mark("plan");

                // Revit 不能刪作用中的視圖：先切到一個不刪的已開視圖，找不到就整個不做
                var doomedViewKeys = new HashSet<string>(groups.SelectMany(g => g.Views).Select(v => RevitConvert.Key(v.Id))
                    .Concat(doomedSheets.Select(s => RevitConvert.Key(s.Id))), StringComparer.Ordinal);
                var activeKey = RevitConvert.Key(uidoc.ActiveView.Id);
                var openKeys = uidoc.GetOpenUIViews().Select(u => RevitConvert.Key(u.ViewId)).ToList();
                if (GroupCleanup.MustAbort(activeKey, openKeys, doomedViewKeys))
                {
                    log["result"] = "active_view_blocked";
                    log["active_view"] = uidoc.ActiveView.Name;
                    return new ManageActionResult(null, ManageGroupsDialog.ActiveViewText, true);
                }
                var switchKey = GroupCleanup.SwitchTarget(activeKey, openKeys, doomedViewKeys);
                if (switchKey != activeKey && doc.GetElement(RevitConvert.FromKey(switchKey)) is View switchTo)
                {
                    log["active_view_switched_from"] = uidoc.ActiveView.Name;
                    uidoc.ActiveView = switchTo;
                    log["active_view_switched_to"] = switchTo.Name;
                    timer.Mark("switch_active_view");
                }

                log["deleted_group_ids"] = groups.Select(g => g.GroupId).ToList();
                log["deleted_groups"] = groups.Select(g => new Dictionary<string, object>
                {
                    ["group_id"] = g.GroupId,
                    ["group_index"] = g.Mark.GroupIndex,
                    ["creator"] = g.Mark.Creator,
                    ["sheet_number"] = g.Sheet?.SheetNumber,
                    ["views"] = g.Views.Count,
                    ["titles"] = g.Titles.Count,
                }).ToList();

                using (var tx = new Transaction(doc, action == "clear_mine" ? "框選 3D 清除我的全部組" : "框選 3D 刪除一組"))
                {
                    tx.Start();
                    try
                    {
                        doc.Delete(doomed);
                        timer.Mark("delete_groups");
                        foreach (var p in plans.Where(p => !p.DeleteSheet))
                            p.ShiftRemaining(doc);
                        timer.Mark("shift_below");
                        if (doomedSheets.Count > 0)
                            doc.Delete(doomedSheets.Select(s => s.Id).ToList());
                        timer.Mark("delete_sheets");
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

                log["deleted_views"] = viewCount;
                log["deleted_titles"] = groups.Sum(g => g.Titles.Count);
                log["deleted_elements"] = doomed.Count;
                log["sheets"] = plans.Select(p => p.ToLog()).ToList();
                log["deleted_sheets"] = plans.Where(p => p.DeleteSheet).Select(p => new Dictionary<string, object>
                {
                    ["sheet_number"] = p.Number,
                    ["sheet_id"] = p.IdValue,
                }).ToList();
                log["result"] = "ok";
                var after = ManageModel.Read(doc);
                timer.Mark("reread");
                int shifted = plans.Count(p => !p.DeleteSheet && p.Shifts.Values.Any(v => Math.Abs(v) > 1e-6));
                return new ManageActionResult(after.Tree, ManageMessages.Deleted(groups.Count, viewCount, shifted, doomedSheets.Count));
            }
            catch (Exception ex)
            {
                log["result"] = "error";
                log["error"] = ex.ToString();
                return new ManageActionResult(null, "刪除失敗，模型沒有變動：" + ex.Message, true);
            }
            finally
            {
                RunLog.Write(log);
            }
        }

        /// <summary>一張受影響圖紙的處理計畫：交易前先量好，交易裡照做。</summary>
        private sealed class SheetPlan
        {
            public ViewSheet Sheet { get; private set; }
            public string Number { get; private set; }
            public long IdValue { get; private set; }
            public Dictionary<string, SheetGroup> Groups { get; private set; }
            public List<string> DeletedHere { get; private set; }
            public Dictionary<string, double> Shifts { get; private set; }
            public int RemainingGroups { get; private set; }
            public int OtherElements { get; private set; }
            public Dictionary<string, int> OtherCategories { get; private set; }
            public bool DeleteSheet { get; private set; }

            public static SheetPlan Make(Document doc, ViewSheet sheet, ICollection<string> deleteIds)
            {
                var groups = CompareSheetStore.ReadGroups(doc, sheet);
                var here = groups.Keys.Where(deleteIds.Contains).ToList();
                var bands = groups.Values.Select(CompareSheetStore.Band).Where(b => b != null).ToList();
                var shifts = SheetLayout.DeleteShifts(bands, here);
                int remaining = groups.Keys.Count(k => !deleteIds.Contains(k));
                var others = CountOthers(doc, sheet);
                int otherCount = others.Values.Sum();
                return new SheetPlan
                {
                    Sheet = sheet,
                    Number = sheet.SheetNumber,
                    IdValue = RevitConvert.IdValue(sheet.Id),
                    Groups = groups,
                    DeletedHere = here,
                    Shifts = shifts,
                    RemainingGroups = remaining,
                    OtherElements = otherCount,
                    OtherCategories = others,
                    DeleteSheet = GroupCleanup.CanDeleteSheet(remaining, otherCount),
                };
            }

            /// <summary>
            /// 圖紙上不是外掛標記的東西（使用者手放的視埠、文字、標註、圖框…），依類別名稱計數。
            /// 用元素擁有者篩選的全模型收集器，不逼圖紙重算。沒有類別的內部元素不算；拿不準的一律算進去，寧可留圖紙。
            /// </summary>
            private static Dictionary<string, int> CountOthers(Document doc, ViewSheet sheet)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var e in new FilteredElementCollector(doc).OwnedByView(sheet.Id).WhereElementIsNotElementType())
                {
                    if (e.Category == null || IsPluginElement(doc, e))
                        continue;
                    var name = e.Category.Name;
                    counts[name] = counts.TryGetValue(name, out var n) ? n + 1 : 1;
                }
                return counts;
            }

            private static bool IsPluginElement(Document doc, Element e)
            {
                if (e is Viewport vp)
                {
                    var m = doc.GetElement(vp.ViewId) is View3D v ? GroupMark.Read(v) : null;
                    return m != null && !m.IsSheet && m.Role == GroupMarkData.RoleView;
                }
                if (e is TextNote)
                {
                    var m = GroupMark.Read(e);
                    return m != null && !m.IsSheet && m.Role == GroupMarkData.RoleTitle;
                }
                return false;
            }

            /// <summary>留下的組整體移動（帶標記的視埠與標題），與取代時搬下面各組同一個做法。</summary>
            public void ShiftRemaining(Document doc)
            {
                foreach (var kv in Shifts)
                {
                    if (Math.Abs(kv.Value) <= 1e-6 || !Groups.TryGetValue(kv.Key, out var g))
                        continue;
                    var shift = new XYZ(0, RevitConvert.MmToFt(kv.Value), 0);
                    foreach (var vp in g.Viewports)
                        vp.SetBoxCenter(vp.GetBoxCenter() + shift);
                    if (g.Titles.Count > 0)
                        ElementTransformUtils.MoveElements(doc, g.Titles.Select(t => t.Id).ToList(), shift);
                }
            }

            public Dictionary<string, object> ToLog() => new Dictionary<string, object>
            {
                ["sheet_number"] = Number,
                ["sheet_id"] = IdValue,
                ["deleted_here"] = DeletedHere,
                ["shift_mm"] = Shifts.ToDictionary(kv => kv.Key, kv => (object)Math.Round(kv.Value, 1)),
                ["remaining_groups"] = RemainingGroups,
                ["other_elements"] = OtherElements,
                ["other_categories"] = OtherCategories.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
                ["sheet_deleted"] = DeleteSheet,
            };
        }
    }

    /// <summary>模型裡的一組：帶同一個 group_id 標記的 3D 視圖與組標題，以及它所在的圖紙。</summary>
    internal sealed class ModelGroup
    {
        public string GroupId { get; }
        public GroupMarkData Mark { get; set; }
        public List<View3D> Views { get; } = new List<View3D>();
        public List<TextNote> Titles { get; } = new List<TextNote>();
        public ViewSheet Sheet { get; set; }

        public ModelGroup(string groupId) => GroupId = groupId;
    }

    /// <summary>從整份模型讀組別標記，組出管理視窗的樹。只認標記，不靠名稱。</summary>
    internal sealed class ManageModel
    {
        public Dictionary<string, ModelGroup> Groups { get; private set; }
        public ManageTree Tree { get; private set; }

        public static ManageModel Read(Document doc)
        {
            var groups = new Dictionary<string, ModelGroup>(StringComparer.Ordinal);
            ModelGroup Get(string id, GroupMarkData m)
            {
                if (!groups.TryGetValue(id, out var g))
                    groups[id] = g = new ModelGroup(id);
                if (g.Mark == null || (g.Mark.Role != GroupMarkData.RoleView && m.Role == GroupMarkData.RoleView))
                    g.Mark = m;
                return g;
            }

            var elevations = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
                if (!elevations.ContainsKey(l.Name))
                    elevations[l.Name] = RevitConvert.FtToMm(l.ProjectElevation);

            // 視圖在哪張圖紙：一次收齊所有視埠
            var sheetOfView = new Dictionary<long, ElementId>();
            foreach (var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
                sheetOfView[RevitConvert.IdValue(vp.ViewId)] = vp.SheetId;

            var levelOfView = new Dictionary<long, string>();
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>())
            {
                if (v.IsTemplate)
                    continue;
                var m = GroupMark.Read(v);
                if (m == null || m.IsSheet || m.Role != GroupMarkData.RoleView)
                    continue;
                var g = Get(m.GroupId, m);
                g.Views.Add(v);
                levelOfView[RevitConvert.IdValue(v.Id)] = m.Level;
                if (g.Sheet == null && sheetOfView.TryGetValue(RevitConvert.IdValue(v.Id), out var sid))
                    g.Sheet = doc.GetElement(sid) as ViewSheet;
            }
            foreach (var n in new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>())
            {
                var m = GroupMark.Read(n);
                if (m == null || m.IsSheet || m.Role != GroupMarkData.RoleTitle)
                    continue;
                Get(m.GroupId, m).Titles.Add(n);
            }
            // 視埠都不在圖紙上時，才以組標題所在的圖紙為準
            foreach (var g in groups.Values.Where(x => x.Sheet == null))
                g.Sheet = g.Titles.Select(t => doc.GetElement(t.OwnerViewId) as ViewSheet).FirstOrDefault(s => s != null);

            var sheets = new Dictionary<long, ViewSheet>();
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                if (s.IsPlaceholder || s.IsTemplate)
                    continue;
                var m = GroupMark.Read(s);
                if (m != null && m.IsSheet)
                    sheets[RevitConvert.IdValue(s.Id)] = s;
            }
            foreach (var g in groups.Values.Where(x => x.Sheet != null))
                sheets[RevitConvert.IdValue(g.Sheet.Id)] = g.Sheet;

            var managed = groups.Values.Select(g => new ManagedGroup(g.GroupId, g.Mark.GroupIndex, g.Mark.Created, g.Mark.Creator,
                g.Sheet == null ? null : RevitConvert.Key(g.Sheet.Id),
                g.Views.Select(v =>
                {
                    var level = levelOfView[RevitConvert.IdValue(v.Id)];
                    return new ManagedView(RevitConvert.Key(v.Id), v.Name, level,
                        elevations.TryGetValue(level, out var e) ? e : (double?)null);
                }))).ToList();
            var tree = ManageTree.Build(sheets.Values.Select(s => new SheetRef(RevitConvert.Key(s.Id), s.SheetNumber, s.Name)), managed);
            return new ManageModel { Groups = groups, Tree = tree };
        }
    }
}
