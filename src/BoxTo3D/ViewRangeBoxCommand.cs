using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>視圖範圍模式：平面拖框，XY＝框、Z＝平面視圖範圍（頂部到視景深度），更新個人的 3D 視圖剖面框。</summary>
    [Transaction(TransactionMode.Manual)]
    public class ViewRangeBoxCommand : IExternalCommand
    {
        private const string Title = "框選 3D";

        // 短於這個長度的邊視為「只點一下沒拖」
        private const double MinPickSizeMm = 10;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var uidoc = uiapp.ActiveUIDocument;
            var doc = uidoc.Document;
            var log = new Dictionary<string, object>
            {
                ["command"] = nameof(ViewRangeBoxCommand),
                ["time"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["revit"] = uiapp.Application.VersionNumber + " " + uiapp.Application.VersionBuild,
                ["addin_version"] = typeof(ViewRangeBoxCommand).Assembly.GetName().Version.ToString(),
            };

            try
            {
                if (!(uidoc.ActiveView is ViewPlan plan) || !PlanViewAvailability.IsSupported(plan))
                {
                    TaskDialog.Show(Title, "請在樓板平面圖或天花板平面圖執行。");
                    log["result"] = "unsupported_view";
                    return Result.Cancelled;
                }
                log["plan"] = plan.Name;
                log["plan_type"] = plan.ViewType.ToString();
                log["right_direction"] = plan.RightDirection.ToVec().ToString();
                log["up_direction"] = plan.UpDirection.ToVec().ToString();

                PickedBox picked;
                try
                {
                    picked = uidoc.Selection.PickBox(PickBoxStyle.Enclosing, "拖一個矩形，決定 3D 剖面框的平面範圍（Esc 取消）");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    log["result"] = "cancelled";
                    return Result.Cancelled;
                }
                log["picked_min_mm"] = MmText(picked.Min);
                log["picked_max_mm"] = MmText(picked.Max);

                var frame = PlanFrame.FromView(plan.RightDirection.ToVec(), plan.UpDirection.ToVec());
                log["frame_flipped"] = frame.Flipped;
                var a = picked.Min.ToVec();
                var b = picked.Max.ToVec();
                var rect = PickRect.Normalize(frame.U(a), frame.V(a), frame.U(b), frame.V(b), RevitConvert.MmToFt(MinPickSizeMm));
                if (rect == null)
                {
                    TaskDialog.Show(Title, "沒有拖出矩形：請按住滑鼠左鍵拖一個框再放開。");
                    log["result"] = "box_too_small";
                    return Result.Cancelled;
                }

                var z = ViewRangeReader.Read(plan, log);
                log["z_min_mm"] = RevitConvert.Mm(z.ZMin);
                log["z_max_mm"] = RevitConvert.Mm(z.ZMax);
                log["unlimited_fallback"] = z.UsedUnlimitedFallback;

                var box = new BoundingBoxXYZ
                {
                    Transform = MakeTransform(frame),
                    Min = new XYZ(rect.UMin, rect.VMin, z.ZMin),
                    Max = new XYZ(rect.UMax, rect.VMax, z.ZMax),
                };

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

    /// <summary>每次執行寫一份 JSON 紀錄，給探針與除錯讀：%LOCALAPPDATA%\BoxTo3D\last-run.json。</summary>
    internal static class RunLog
    {
        public static string PathOf() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoxTo3D", "last-run.json");

        public static void Write(IDictionary<string, object> log)
        {
            try
            {
                var path = PathOf();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, MiniJson.Serialize(log), new System.Text.UTF8Encoding(false));
            }
            catch
            {
                // 紀錄寫不出來不該讓指令失敗
            }
        }
    }
}
