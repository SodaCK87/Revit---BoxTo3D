using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>
    /// 指令共用的流程：檢查平面 → 拖框 → 算 XY → 開交易設剖面框 → 切換縮放。
    /// Z 範圍由各指令提供；紀錄的欄位與順序與 v0.1 相同，P02 探針照舊讀得懂。
    /// </summary>
    internal static class SectionBoxFlow
    {
        public const string Title = "框選 3D";

        // 短於這個長度的邊視為「只點一下沒拖」
        private const double MinPickSizeMm = 10;

        public static Dictionary<string, object> NewLog(UIApplication uiapp, string command) => new Dictionary<string, object>
        {
            ["command"] = command,
            ["time"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["revit"] = uiapp.Application.VersionNumber + " " + uiapp.Application.VersionBuild,
            ["addin_version"] = typeof(SectionBoxFlow).Assembly.GetName().Version.ToString(),
        };

        /// <summary>目前視圖不是樓板／天花板平面時提示並回 false。</summary>
        public static bool TryGetPlan(UIDocument uidoc, IDictionary<string, object> log, out ViewPlan plan)
        {
            plan = uidoc.ActiveView as ViewPlan;
            if (plan == null || !PlanViewAvailability.IsSupported(plan))
            {
                TaskDialog.Show(Title, "請在樓板平面圖或天花板平面圖執行。");
                log["result"] = "unsupported_view";
                plan = null;
                return false;
            }
            log["plan"] = plan.Name;
            log["plan_type"] = plan.ViewType.ToString();
            log["right_direction"] = plan.RightDirection.ToVec().ToString();
            log["up_direction"] = plan.UpDirection.ToVec().ToString();
            return true;
        }

        /// <summary>拖框並套用剖面框。zProvider 在拖框成功後才呼叫，可以往紀錄寫它自己的欄位。</summary>
        public static Result PickAndApply(
            UIApplication uiapp, ViewPlan plan, Func<IDictionary<string, object>, HeightRange> zProvider,
            IDictionary<string, object> log)
        {
            var uidoc = uiapp.ActiveUIDocument;
            var doc = uidoc.Document;

            if (!TryPick(uidoc, plan, "拖一個矩形，決定 3D 剖面框的平面範圍（Esc 取消）", log, out var frame, out var rect))
                return Result.Cancelled;

            var z = zProvider(log);
            log["z_min_mm"] = RevitConvert.Mm(z.ZMin);
            log["z_max_mm"] = RevitConvert.Mm(z.ZMax);
            log["unlimited_fallback"] = z.UsedUnlimitedFallback;

            var box = MakeSectionBox(frame, rect, z);

            var name = ViewNaming.For(uiapp.Application.Username);
            log["view3d"] = name;
            View3D view3d;
            using (var tx = new Transaction(doc, "框選 3D 更新剖面框"))
            {
                tx.Start();
                view3d = BoxView3D.Find(doc, name);
                log["view3d_created"] = view3d == null;
                if (view3d == null)
                    view3d = BoxView3D.Create(doc, name, plan);

                if (BoxView3D.IsSectionBoxLockedByTemplate(view3d, out var templateName))
                {
                    tx.RollBack();
                    TaskDialog.Show(Title, $"3D 視圖「{name}」套了視圖樣板「{templateName}」，樣板鎖住了剖面框。請先移除樣板或在樣板裡取消勾選剖面框。");
                    log["result"] = "locked_by_template";
                    return Result.Cancelled;
                }

                view3d.IsSectionBoxActive = true;
                view3d.SetSectionBox(box);
                tx.Commit();
            }

            ShowAndZoom(uidoc, view3d, frame, rect, z, log);
            log["result"] = "ok";
            return Result.Succeeded;
        }

        /// <summary>
        /// 拖框並換成平面方向上的矩形。取消或只點一下時提示、在紀錄寫 result 並回 false（呼叫端回 Cancelled）。
        /// 紀錄依序寫 picked_min_mm、picked_max_mm、frame_flipped，與 v0.1 相同。
        /// </summary>
        public static bool TryPick(UIDocument uidoc, ViewPlan plan, string prompt, IDictionary<string, object> log,
            out PlanFrame frame, out PickRect rect)
        {
            frame = null;
            rect = null;
            PickedBox picked;
            try
            {
                picked = uidoc.Selection.PickBox(PickBoxStyle.Enclosing, prompt);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                log["result"] = "cancelled";
                return false;
            }
            log["picked_min_mm"] = MmText(picked.Min);
            log["picked_max_mm"] = MmText(picked.Max);

            frame = PlanFrame.FromView(plan.RightDirection.ToVec(), plan.UpDirection.ToVec());
            log["frame_flipped"] = frame.Flipped;
            var a = picked.Min.ToVec();
            var b = picked.Max.ToVec();
            rect = PickRect.Normalize(frame.U(a), frame.V(a), frame.U(b), frame.V(b), RevitConvert.MmToFt(MinPickSizeMm));
            if (rect == null)
            {
                TaskDialog.Show(Title, "沒有拖出矩形：請按住滑鼠左鍵拖一個框再放開。");
                log["result"] = "box_too_small";
                return false;
            }
            return true;
        }

        /// <summary>剖面框：XY＝拖框（平面方向的本地座標），Z＝世界高程。</summary>
        public static BoundingBoxXYZ MakeSectionBox(PlanFrame frame, PickRect rect, HeightRange z) => new BoundingBoxXYZ
        {
            Transform = MakeTransform(frame),
            Min = new XYZ(rect.UMin, rect.VMin, z.ZMin),
            Max = new XYZ(rect.UMax, rect.VMax, z.ZMax),
        };

        private static Transform MakeTransform(PlanFrame frame)
        {
            var t = Transform.Identity;
            t.Origin = XYZ.Zero;
            t.BasisX = frame.BasisX.ToXyz();
            t.BasisY = frame.BasisY.ToXyz();
            t.BasisZ = frame.BasisZ.ToXyz();
            return t;
        }

        /// <summary>3D 已開在別的視窗就只更新、不切換；沒開才切過去。兩種情況都縮放對準剖面框，不動視角。</summary>
        private static void ShowAndZoom(UIDocument uidoc, View3D view3d, PlanFrame frame, PickRect rect, HeightRange z, IDictionary<string, object> log)
        {
            var open = uidoc.GetOpenUIViews().FirstOrDefault(u => u.ViewId == view3d.Id);
            log["view3d_was_open"] = open != null;
            if (open == null)
            {
                uidoc.ActiveView = view3d;
                open = uidoc.GetOpenUIViews().FirstOrDefault(u => u.ViewId == view3d.Id);
            }
            log["switched"] = uidoc.ActiveView.Id == view3d.Id;

            if (open == null)
            {
                log["zoomed"] = false;
                return;
            }
            var c1 = frame.ToWorld(rect.UMin, rect.VMin, z.ZMin).ToXyz();
            var c2 = frame.ToWorld(rect.UMax, rect.VMax, z.ZMax).ToXyz();
            open.ZoomAndCenterRectangle(c1, c2);
            log["zoomed"] = true;
        }

        private static string MmText(XYZ p) => $"({RevitConvert.Mm(p.X)}, {RevitConvert.Mm(p.Y)}, {RevitConvert.Mm(p.Z)})";
    }
}
