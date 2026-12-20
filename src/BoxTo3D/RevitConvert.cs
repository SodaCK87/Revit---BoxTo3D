using Autodesk.Revit.DB;
using BoxTo3D.Core;

namespace BoxTo3D
{
    /// <summary>Revit 型別與 Core 型別之間的轉換，以及跨版本差異的集中處。</summary>
    internal static class RevitConvert
    {
        public static Vec3 ToVec(this XYZ p) => new Vec3(p.X, p.Y, p.Z);

        public static XYZ ToXyz(this Vec3 v) => new XYZ(v.X, v.Y, v.Z);

        public static double MmToFt(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);

        public static double FtToMm(double ft) => UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Millimeters);

        /// <summary>寫紀錄用的毫米值，取到 0.1 mm。</summary>
        public static double Mm(double ft) => System.Math.Round(FtToMm(ft), 1);

        /// <summary>ElementId 的數值：2024 起是 Value（long），IntegerValue 在 2026 已移除。</summary>
        public static long IdValue(ElementId id)
        {
#if REVIT2022 || REVIT2023
            return id.IntegerValue;
#else
            return id.Value;
#endif
        }

        /// <summary>IdValue 的反向：2024 起建構子收 long，之前只有 int。</summary>
        public static ElementId ToElementId(long value)
        {
#if REVIT2022 || REVIT2023
            return new ElementId((int)value);
#else
            return new ElementId(value);
#endif
        }

        /// <summary>給管理視窗當節點 Key 的字串。</summary>
        public static string Key(ElementId id) => IdValue(id).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static ElementId FromKey(string key) =>
            long.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var v)
                ? ToElementId(v) : ElementId.InvalidElementId;
    }
}
