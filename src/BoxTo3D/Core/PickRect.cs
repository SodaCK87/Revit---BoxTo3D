using System;

namespace BoxTo3D.Core
{
    /// <summary>拖框在平面視圖座標（沿 RightDirection 的 u、沿 UpDirection 的 v）上的矩形，已逐軸排序。</summary>
    public sealed class PickRect
    {
        public double UMin { get; }
        public double UMax { get; }
        public double VMin { get; }
        public double VMax { get; }

        private PickRect(double uMin, double uMax, double vMin, double vMax)
        {
            UMin = uMin;
            UMax = uMax;
            VMin = vMin;
            VMax = vMax;
        }

        /// <summary>
        /// PickedBox 的 Min／Max 是拖框的起點與終點，不保證 Min 小於 Max，所以逐軸排序。
        /// 任一邊短於 minSize（只點一下沒拖）回 null：SetSectionBox 遇到零厚度的框會擲 ArgumentException。
        /// </summary>
        public static PickRect Normalize(double u1, double v1, double u2, double v2, double minSize)
        {
            double uMin = Math.Min(u1, u2), uMax = Math.Max(u1, u2);
            double vMin = Math.Min(v1, v2), vMax = Math.Max(v1, v2);
            if (uMax - uMin < minSize || vMax - vMin < minSize)
                return null;
            return new PickRect(uMin, uMax, vMin, vMax);
        }
    }
}
