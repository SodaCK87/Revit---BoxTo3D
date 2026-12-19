using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BoxTo3D
{
    /// <summary>只在樓板平面與天花板平面亮起按鈕（快速鍵同樣受它管）。</summary>
    public class PlanViewAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
        {
            var view = applicationData.ActiveUIDocument?.ActiveView;
            return IsSupported(view);
        }

        internal static bool IsSupported(View view) =>
            view is ViewPlan plan && !plan.IsTemplate &&
            (plan.ViewType == ViewType.FloorPlan || plan.ViewType == ViewType.CeilingPlan);
    }
}
