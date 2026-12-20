using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>視圖範圍模式：平面拖框，XY＝框、Z＝平面視圖範圍（頂部到視景深度），更新個人的 3D 視圖剖面框。</summary>
    [Transaction(TransactionMode.Manual)]
    public class ViewRangeBoxCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiapp = commandData.Application;
            var log = SectionBoxFlow.NewLog(uiapp, nameof(ViewRangeBoxCommand));
            try
            {
                if (!SectionBoxFlow.TryGetPlan(uiapp.ActiveUIDocument, log, out var plan))
                    return Result.Cancelled;
                return SectionBoxFlow.PickAndApply(uiapp, plan, l => ViewRangeReader.Read(plan, l), log);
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
                var ended = DateTime.Now;
                if (log.TryGetValue("timing_ms", out var t) && t is StepTimer timer)
                    timer.Total("total");
                log["execute_ended_at"] = ended.ToString(RunClock.TimeFormat);
                var path = PathOf();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, MiniJson.Serialize(log), new System.Text.UTF8Encoding(false));
                log.TryGetValue("command", out var command);
                log.TryGetValue("result", out var result);
                RunClock.Save(RunClock.DefaultPath(), new PreviousRun(ended, command as string, result as string));
            }
            catch
            {
                // 紀錄寫不出來不該讓指令失敗
            }
        }
    }
}
