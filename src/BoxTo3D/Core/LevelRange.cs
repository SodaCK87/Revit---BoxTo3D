using System;
using System.Collections.Generic;
using System.Linq;

namespace BoxTo3D.Core
{
    /// <summary>一個樓層：名稱與高程（單位由呼叫端決定，對話框拿 mm 顯示，算剖面框拿英尺）。</summary>
    public sealed class LevelEntry
    {
        public string Name { get; }
        public double Elevation { get; }

        public LevelEntry(string name, double elevation)
        {
            Name = name ?? string.Empty;
            Elevation = elevation;
        }
    }

    /// <summary>樓層區間模式的 Z 範圍：起始樓層往下外擴，到「結束樓層的上一層」往上外擴。</summary>
    public sealed class LevelRangeResult
    {
        public HeightRange Range { get; }

        /// <summary>實際當上緣的「上一層」索引；結束樓層已是最高層時為 null（改用最高樓層＋替代值）。</summary>
        public int? TopIndex { get; }

        public LevelRangeResult(HeightRange range, int? topIndex)
        {
            Range = range;
            TopIndex = topIndex;
        }
    }

    public static class LevelRange
    {
        /// <summary>依高程由低到高排；同高程照名稱排，讓清單順序穩定。</summary>
        public static List<LevelEntry> Sort(IEnumerable<LevelEntry> levels) =>
            levels.OrderBy(l => l.Elevation).ThenBy(l => l.Name, StringComparer.Ordinal).ToList();

        /// <summary>
        /// sortedElevations 須由低到高。上一層＝高程嚴格高於結束樓層的最低一層（同高程的樓層不算上一層，與 PlaneRef 的 LevelAbove 一致）。
        /// 沒有上一層時上緣＝最高樓層＋unlimitedMargin，不再加外擴（與視圖範圍模式「無限制」的替代值一致）。
        /// </summary>
        public static LevelRangeResult Compute(
            IReadOnlyList<double> sortedElevations, int startIndex, int endIndex,
            double offset, double unlimitedMargin, double tolerance = 1e-6)
        {
            if (sortedElevations == null || sortedElevations.Count == 0)
                throw new ArgumentException("沒有樓層。", nameof(sortedElevations));
            if (startIndex < 0 || startIndex >= sortedElevations.Count)
                throw new ArgumentOutOfRangeException(nameof(startIndex));
            if (endIndex < 0 || endIndex >= sortedElevations.Count)
                throw new ArgumentOutOfRangeException(nameof(endIndex));
            if (endIndex < startIndex)
                throw new ArgumentException("結束樓層不可低於起始樓層。", nameof(endIndex));
            if (offset < 0)
                throw new ArgumentOutOfRangeException(nameof(offset));

            double zMin = sortedElevations[startIndex] - offset;
            double endElevation = sortedElevations[endIndex];
            for (int i = endIndex + 1; i < sortedElevations.Count; i++)
            {
                if (sortedElevations[i] > endElevation + tolerance)
                    return new LevelRangeResult(HeightRange.Create(zMin, sortedElevations[i] + offset, false), i);
            }
            double highest = sortedElevations.Max();
            return new LevelRangeResult(HeightRange.Create(zMin, highest + unlimitedMargin, true), null);
        }
    }
}
