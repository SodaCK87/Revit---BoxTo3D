using System;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BoxTo3D.Core;
using BoxTo3D.Ui;

namespace BoxTo3D
{
    /// <summary>
    /// 樓層區間模式：先選起訖樓層與外擴，再拖框。Z 下緣＝起始樓層−外擴，上緣＝結束樓層的上一層＋外擴；
    /// 結束樓層已是最高層時上緣＝最高樓層＋10 m 並標 unlimited_fallback。
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class LevelRangeBoxCommand : IExternalCommand
    {
        // 與視圖範圍模式「無限制」的替代值一致
        private const double UnlimitedMarginMm = 10000;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var uidoc = uiapp.ActiveUIDocument;
            var log = SectionBoxFlow.NewLog(uiapp, nameof(LevelRangeBoxCommand));
            log["mode"] = "level_range";
            var timer = SectionBoxFlow.Timer(log);
            try
            {
                if (!SectionBoxFlow.TryGetPlan(uidoc, log, out var plan))
                    return Result.Cancelled;

                // 高程一律用 ProjectElevation：剖面框座標是專案內部座標
                var levels = new FilteredElementCollector(uidoc.Document).OfClass(typeof(Level)).Cast<Level>()
                    .Select(l => new LevelEntry(l.Name, l.ProjectElevation));
                var sorted = LevelRange.Sort(levels);
                if (sorted.Count == 0)
                {
                    TaskDialog.Show(SectionBoxFlow.Title, "這個模型沒有樓層，無法用樓層區間。");
                    log["result"] = "no_levels";
                    return Result.Cancelled;
                }

                var names = sorted.Select(l => l.Name).ToList();
                var genName = plan.GenLevel?.Name;
                int genIndex = Math.Max(0, names.IndexOf(genName));
                var memoryPath = LevelRangeMemory.DefaultPath();
                var remembered = LevelRangeMemory.Load(memoryPath);
                var (start, end) = LevelRangeMemory.Resolve(remembered, names, genIndex);

                LevelRangeChoice choice;
                var forDialog = sorted.Select(l => new LevelEntry(l.Name, RevitConvert.FtToMm(l.Elevation))).ToList();
                using (var dlg = new LevelRangeDialog(forDialog, start, end, remembered.OffsetCm))
                {
                    var owner = OwnerWindow.For(uiapp);
                    timer.Mark("before_dialog");
                    dlg.ShowDialog(owner);
                    choice = dlg.Choice;
                }
                timer.Mark("dialog");
                if (choice == null)
                {
                    log["result"] = "dialog_cancelled";
                    return Result.Cancelled;
                }

                LevelRangeMemory.Save(memoryPath, new LevelRangeSettings(
                    names[choice.StartIndex], names[choice.EndIndex], choice.OffsetCm));

                double offsetMm = choice.OffsetCm * 10.0;
                var computed = LevelRange.Compute(
                    sorted.Select(l => l.Elevation).ToList(), choice.StartIndex, choice.EndIndex,
                    RevitConvert.MmToFt(offsetMm), RevitConvert.MmToFt(UnlimitedMarginMm));
                log["start_level"] = names[choice.StartIndex];
                log["end_level"] = names[choice.EndIndex];
                log["top_level"] = computed.TopIndex.HasValue ? names[computed.TopIndex.Value] : null;
                log["offset_mm"] = offsetMm;
                log["gen_level"] = genName;

                return SectionBoxFlow.PickAndApply(uiapp, plan, l => computed.Range, log);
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

        /// <summary>把 Revit 主視窗包成 WinForms 的 owner，對話框才不會被壓到 Revit 後面。</summary>
        internal sealed class OwnerWindow : System.Windows.Forms.IWin32Window
        {
            public OwnerWindow(IntPtr handle) => Handle = handle;

            public IntPtr Handle { get; }

            /// <summary>
            /// 用 Revit 自己回報的主視窗，不用 Process.MainWindowHandle：後者是「第一個可見的無主視窗」，
            /// 0.5.0 實測挑到失效的視窗，ShowDialog 擲「控制代碼無效」。兩者都失效時回 null（不設 owner 照樣能開）。
            /// </summary>
            public static OwnerWindow For(Autodesk.Revit.UI.UIApplication uiapp)
            {
                IntPtr h = IntPtr.Zero;
                try { h = uiapp.MainWindowHandle; } catch (Exception) { }
                if (!IsWindow(h))
                    h = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
                return IsWindow(h) ? new OwnerWindow(h) : null;
            }

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern bool IsWindow(IntPtr hWnd);
        }
    }
}
