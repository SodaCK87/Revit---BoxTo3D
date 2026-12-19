using System.Linq;
using Autodesk.Revit.DB;

namespace BoxTo3D
{
    /// <summary>每人一張的「框選3D - 使用者名稱」：找到就沿用、沒有就新建；只動剖面框。</summary>
    internal static class BoxView3D
    {
        public static View3D Find(Document doc, string name) =>
            new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name == name);

        /// <summary>要在交易裡呼叫。新建的視圖從來源平面複製「階段」，否則預設階段可能看不到現況元件。</summary>
        public static View3D Create(Document doc, string name, View source)
        {
            var typeId = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .First(t => t.ViewFamily == ViewFamily.ThreeDimensional)
                .Id;
            var view = View3D.CreateIsometric(doc, typeId);
            view.Name = name;

            var srcPhase = source.get_Parameter(BuiltInParameter.VIEW_PHASE);
            var dstPhase = view.get_Parameter(BuiltInParameter.VIEW_PHASE);
            if (srcPhase != null && dstPhase != null && !dstPhase.IsReadOnly)
                dstPhase.Set(srcPhase.AsElementId());
            return view;
        }

        /// <summary>套了視圖樣板而且樣板管著剖面框時回 true，這時不能改，也不去改使用者的樣板。</summary>
        public static bool IsSectionBoxLockedByTemplate(View3D view, out string templateName)
        {
            templateName = null;
            if (view.ViewTemplateId == ElementId.InvalidElementId)
                return false;
            var template = view.Document.GetElement(view.ViewTemplateId) as View;
            if (template == null)
                return false;
            templateName = template.Name;
            var sectionBox = new ElementId(BuiltInParameter.VIEWER_MODEL_CLIP_BOX_ACTIVE);
            return template.GetTemplateParameterIds().Contains(sectionBox)
                && !template.GetNonControlledTemplateParameterIds().Contains(sectionBox);
        }
    }
}
