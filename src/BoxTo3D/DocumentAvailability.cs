using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BoxTo3D
{
    /// <summary>有開著的專案就亮起按鈕，不限視圖類型（視圖管理在圖紙、3D 視圖裡也要能按）。</summary>
    public class DocumentAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) =>
            applicationData.ActiveUIDocument?.Document != null;
    }
}
