using System.Reflection;
using Autodesk.Revit.UI;

namespace BoxTo3D
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            var panel = application.CreateRibbonPanel("框選 3D");
            var path = Assembly.GetExecutingAssembly().Location;

            var viewRange = new PushButtonData(
                "BoxTo3D.ViewRange",
                "框選3D\n視圖範圍",
                path,
                typeof(ViewRangeBoxCommand).FullName)
            {
                ToolTip = "在平面視圖拖一個矩形，用它和平面的視圖範圍（頂部到視景深度）更新你的 3D 視圖剖面框。",
                LongDescription = "3D 視圖每人一張（框選3D - 使用者名稱），重複使用；已轉好的視角會保留。可在「快速鍵」對話框替這個指令指派快速鍵。",
                AvailabilityClassName = typeof(PlanViewAvailability).FullName,
            };
            panel.AddItem(viewRange);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
    }
}
