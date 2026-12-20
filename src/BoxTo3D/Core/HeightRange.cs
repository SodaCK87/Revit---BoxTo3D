using System;
using System.Collections.Generic;
using System.Linq;

namespace BoxTo3D.Core
{
    /// <summary>視圖範圍某一個面參考的樓層：一般樓層，或 PlanViewRange 的四種特殊值。</summary>
    public enum PlaneLevelKind
    {
        Specific,
        Unlimited,
        LevelAbove,
        LevelBelow,
        Current,
    }

    /// <summary>視圖範圍的一個面：參考哪個樓層、該樓層的 ProjectElevation（只有 Specific 用得到）、偏移。</summary>
    public sealed class PlaneRef
    {
        public PlaneLevelKind Kind { get; }
        public double LevelElevation { get; }
        public double Offset { get; }

        public PlaneRef(PlaneLevelKind kind, double levelElevation, double offset)
        {
            Kind = kind;
            LevelElevation = levelElevation;
            Offset = offset;
        }

        /// <summary>算出這個面的高程；null＝無限制（往上或往下沒有界線）。</summary>
        public double? Resolve(double currentLevelElevation, IReadOnlyCollection<double> allLevelElevations, double tolerance = 1e-6)
        {
            switch (Kind)
            {
                case PlaneLevelKind.Unlimited:
                    return null;
                case PlaneLevelKind.Specific:
                    return LevelElevation + Offset;
                case PlaneLevelKind.Current:
                    return currentLevelElevation + Offset;
                case PlaneLevelKind.LevelAbove:
                {
                    var above = allLevelElevations.Where(e => e > currentLevelElevation + tolerance).ToList();
                    return above.Count == 0 ? (double?)null : above.Min() + Offset;
                }
                case PlaneLevelKind.LevelBelow:
                {
                    var below = allLevelElevations.Where(e => e < currentLevelElevation - tolerance).ToList();
                    return below.Count == 0 ? (double?)null : below.Max() + Offset;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(Kind));
            }
        }
    }

    public enum PlanKind
    {
        FloorPlan,
        CeilingPlan,
    }

    /// <summary>剖面框的 Z 範圍（單位跟輸入一致，外掛裡是 Revit 內部單位英尺）。</summary>
    public sealed class HeightRange
    {
        public double ZMin { get; }
        public double ZMax { get; }

        /// <summary>有沒有用到「無限制」的替代值（樓層最高／最低再外推 unlimitedMargin）。</summary>
        public bool UsedUnlimitedFallback { get; }

        private HeightRange(double zMin, double zMax, bool fallback)
        {
            ZMin = zMin;
            ZMax = zMax;
            UsedUnlimitedFallback = fallback;
        }

        /// <summary>直接給上下緣（樓層區間模式用）；上緣不高於下緣時擲例外。</summary>
        public static HeightRange Create(double zMin, double zMax, bool usedUnlimitedFallback)
        {
            if (zMax <= zMin)
                throw new InvalidOperationException($"上緣 {zMax} 不高於下緣 {zMin}。");
            return new HeightRange(zMin, zMax, usedUnlimitedFallback);
        }

        /// <summary>
        /// 樓板平面：上緣取「頂部」、下緣取「視景深度」（機電要看到板下管線，內建轉向至視圖只到「底部」）。
        /// 天花板平面：往上看，下緣取「剖切面」、上緣取「頂部」與「視景深度」較高者。
        /// 面為無限制時用全部樓層的最高／最低高程再外推 unlimitedMargin。
        /// </summary>
        public static HeightRange FromViewRange(
            PlanKind kind, double? top, double? cut, double? viewDepth,
            double lowestLevel, double highestLevel, double unlimitedMargin)
        {
            bool fallback = false;
            double Up(double? v) { if (v.HasValue) return v.Value; fallback = true; return highestLevel + unlimitedMargin; }
            double Down(double? v) { if (v.HasValue) return v.Value; fallback = true; return lowestLevel - unlimitedMargin; }

            double zMin, zMax;
            if (kind == PlanKind.FloorPlan)
            {
                zMax = Up(top);
                zMin = Down(viewDepth);
            }
            else
            {
                zMin = Down(cut);
                zMax = Math.Max(Up(top), Up(viewDepth));
            }

            if (zMax <= zMin)
                throw new InvalidOperationException($"視圖範圍算出的上緣 {zMax} 不高於下緣 {zMin}。");
            return new HeightRange(zMin, zMax, fallback);
        }
    }
}
