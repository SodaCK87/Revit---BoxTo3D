using System.Reflection;
using Autodesk.Revit.UI;

namespace BoxTo3D
{
    public class App : IExternalApplication
    {
        // 使用者的自製外掛共用同一個頁籤，每支外掛一個面板（使用者定案）
        internal const string TabName = "蘇打 BIM";
        internal const string PanelName = "局部 3D";

        public Result OnStartup(UIControlledApplication application)
        {
            // 別支外掛可能已建好同名頁籤，這時 CreateRibbonTab 會擲例外
            try { application.CreateRibbonTab(TabName); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            var panel = application.CreateRibbonPanel(TabName, PanelName);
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
            viewRange.LargeImage = RibbonIcons.ViewRange(32);
            viewRange.Image = RibbonIcons.ViewRange(16);
            panel.AddItem(viewRange);

            var levelRange = new PushButtonData(
                "BoxTo3D.LevelRange",
                "框選3D\n樓層區間",
                path,
                typeof(LevelRangeBoxCommand).FullName)
            {
                ToolTip = "先選起始樓層、結束樓層與外擴距離，再在平面視圖拖一個矩形，更新你的 3D 視圖剖面框。",
                LongDescription = "高度從起始樓層到結束樓層的上一層，上下各再外擴；下次會帶上次選的樓層與距離。3D 視圖與「框選3D 視圖範圍」共用同一張。",
                AvailabilityClassName = typeof(PlanViewAvailability).FullName,
            };
            levelRange.LargeImage = RibbonIcons.LevelRange(32);
            levelRange.Image = RibbonIcons.LevelRange(16);
            panel.AddItem(levelRange);

            var compareSheet = new PushButtonData(
                "BoxTo3D.CompareSheet",
                "框選3D\n對照圖紙",
                path,
                typeof(CompareSheetCommand).FullName)
            {
                ToolTip = "先選要對照的樓層與外擴距離，再在平面視圖拖一個矩形；每層建一張 3D 視圖，排到你的對照圖紙上。",
                LongDescription = "樓層可按住 Ctrl 加選、Shift 連續選。每層高度從該層到上一層，上下各再外擴。每次拖框在圖紙上往下加一列，不取代之前的。",
                AvailabilityClassName = typeof(PlanViewAvailability).FullName,
            };
            compareSheet.LargeImage = RibbonIcons.CompareSheet(32);
            compareSheet.Image = RibbonIcons.CompareSheet(16);
            panel.AddItem(compareSheet);

            var manage = new PushButtonData(
                "BoxTo3D.ManageGroups",
                "框選3D\n視圖管理",
                path,
                typeof(ManageGroupsCommand).FullName)
            {
                ToolTip = "以組為單位列出對照圖紙上的 3D 視圖：可開啟、刪掉一整組，或清除你建立的全部組。",
                LongDescription = "刪掉一組會連同它的 3D 視圖與組標題一起刪，下面的組往上補位；圖紙上沒有別的東西就連圖紙一起刪。刪除不再確認，誤刪可用復原。",
                AvailabilityClassName = typeof(DocumentAvailability).FullName,
            };
            manage.LargeImage = RibbonIcons.ManageGroups(32);
            manage.Image = RibbonIcons.ManageGroups(16);
            panel.AddItem(manage);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
    }
}
