using System;
using System.Collections.Generic;
using System.Linq;

namespace BoxTo3D.Core
{
    /// <summary>圖紙上的軸向矩形（圖紙座標，Y 朝上；單位由呼叫端決定，外掛用紙面 mm）。</summary>
    public sealed class SheetRect
    {
        public double MinX { get; }
        public double MinY { get; }
        public double MaxX { get; }
        public double MaxY { get; }

        public SheetRect(double minX, double minY, double maxX, double maxY)
        {
            MinX = Math.Min(minX, maxX);
            MaxX = Math.Max(minX, maxX);
            MinY = Math.Min(minY, maxY);
            MaxY = Math.Max(minY, maxY);
        }

        public double CenterX => (MinX + MaxX) / 2;
        public double CenterY => (MinY + MaxY) / 2;

        /// <summary>邊貼邊不算重疊。</summary>
        public bool Overlaps(SheetRect o, double tolerance = 1e-6) =>
            MinX < o.MaxX - tolerance && o.MinX < MaxX - tolerance &&
            MinY < o.MaxY - tolerance && o.MinY < MaxY - tolerance;
    }

    /// <summary>
    /// 一個視埠佔的範圍，以視埠框中心為原點往四邊的距離（都 ≥ 0）。
    /// 外掛取視埠框與視埠標題聯集，所以標題壓在框外下方也算進去，不會壓到下一組。
    /// </summary>
    public sealed class ViewportExtent
    {
        public double Left { get; }
        public double Right { get; }
        public double Up { get; }
        public double Down { get; }

        public ViewportExtent(double left, double right, double up, double down)
        {
            if (left < 0 || right < 0 || up < 0 || down < 0)
                throw new ArgumentOutOfRangeException(nameof(left), "四邊距離不可為負。");
            Left = left;
            Right = right;
            Up = up;
            Down = down;
        }

        /// <summary>由框中心與聯集外框算四邊距離；外框沒包住中心時以中心為界。</summary>
        public static ViewportExtent Around(double centerX, double centerY, SheetRect union) => new ViewportExtent(
            Math.Max(0, centerX - union.MinX), Math.Max(0, union.MaxX - centerX),
            Math.Max(0, union.MaxY - centerY), Math.Max(0, centerY - union.MinY));
    }

    /// <summary>排版間距（與 ViewportExtent 同單位）。</summary>
    public sealed class LayoutSpacing
    {
        /// <summary>每組左緣的 X。</summary>
        public double Left { get; set; }

        /// <summary>圖紙上還沒有東西時第一組標題的 Y。</summary>
        public double EmptyTop { get; set; }

        /// <summary>上一組最低緣到新一組標題頂的距離。</summary>
        public double GroupGap { get; set; } = 20;

        /// <summary>同一列相鄰兩個視埠之間的水平距離。</summary>
        public double ColumnGap { get; set; } = 10;

        /// <summary>標題底到視埠列頂的距離。</summary>
        public double TitleGap { get; set; } = 5;
    }

    public readonly struct SheetPoint
    {
        public readonly double X;
        public readonly double Y;

        public SheetPoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public override string ToString() => $"({X:0.###}, {Y:0.###})";
    }

    /// <summary>一組的排版結果：標題左上角、各視埠框中心、各視埠佔的範圍、整組最低緣。</summary>
    public sealed class GroupPlacement
    {
        public SheetPoint TitleAnchor { get; }
        public IReadOnlyList<SheetPoint> Centers { get; }
        public IReadOnlyList<SheetRect> Rects { get; }
        public double Bottom { get; }

        public GroupPlacement(SheetPoint titleAnchor, IReadOnlyList<SheetPoint> centers, IReadOnlyList<SheetRect> rects, double bottom)
        {
            TitleAnchor = titleAnchor;
            Centers = centers;
            Rects = rects;
            Bottom = bottom;
        }
    }

    /// <summary>圖紙上一組佔的上下範圍：Top＝組標題的插入點 Y（沒有標題時取視埠最高處），Bottom＝視埠（含視埠標題）最低處。</summary>
    public sealed class GroupBand
    {
        public string Key { get; }
        public double Top { get; }
        public double Bottom { get; }

        public GroupBand(string key, double top, double bottom)
        {
            Key = key ?? string.Empty;
            Top = Math.Max(top, bottom);
            Bottom = Math.Min(top, bottom);
        }

        /// <summary>由組標題插入點與各視埠外框算；兩者都沒有回 null。</summary>
        public static GroupBand From(string key, double? titleTop, IEnumerable<SheetRect> viewportRects)
        {
            var rects = (viewportRects ?? Enumerable.Empty<SheetRect>()).ToList();
            if (rects.Count == 0)
                return titleTop.HasValue ? new GroupBand(key, titleTop.Value, titleTop.Value) : null;
            double top = titleTop ?? rects.Max(r => r.MaxY);
            return new GroupBand(key, Math.Max(top, rects.Max(r => r.MaxY)), rects.Min(r => r.MinY));
        }
    }

    /// <summary>
    /// 對照圖紙的排版：一組一列、一層一欄（呼叫端照高程由低到高給），標題在列的上方靠左，
    /// 新的一組放在圖紙上既有東西的最低緣再往下 GroupGap。各視埠頂端對齊同一條線。
    /// </summary>
    public static class SheetLayout
    {
        /// <summary>既有東西的最低緣；圖紙是空的回 null。</summary>
        public static double? LowestBottom(IEnumerable<SheetRect> existing)
        {
            var list = (existing ?? Enumerable.Empty<SheetRect>()).ToList();
            return list.Count == 0 ? (double?)null : list.Min(r => r.MinY);
        }

        /// <summary>新一組標題頂的 Y。</summary>
        public static double GroupTop(double? existingBottom, LayoutSpacing s) =>
            existingBottom.HasValue ? existingBottom.Value - s.GroupGap : s.EmptyTop;

        public static GroupPlacement Place(IReadOnlyList<ViewportExtent> items, double groupTop, double titleHeight, LayoutSpacing s)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));
            if (titleHeight < 0)
                throw new ArgumentOutOfRangeException(nameof(titleHeight));

            double rowTop = groupTop - titleHeight - s.TitleGap;
            double x = s.Left;
            var centers = new List<SheetPoint>();
            var rects = new List<SheetRect>();
            foreach (var it in items)
            {
                double cx = x + it.Left;
                double cy = rowTop - it.Up;
                centers.Add(new SheetPoint(cx, cy));
                rects.Add(new SheetRect(cx - it.Left, cy - it.Down, cx + it.Right, cy + it.Up));
                x = cx + it.Right + s.ColumnGap;
            }
            double bottom = rects.Count == 0 ? groupTop - titleHeight : rects.Min(r => r.MinY);
            return new GroupPlacement(new SheetPoint(s.Left, groupTop), centers, rects, bottom);
        }

        /// <summary>
        /// 取代某一組後，它下面的各組要移的 Y 距離：新組放在舊組的頂端，新組最低緣與舊組最低緣的差。
        /// 新組比較高時是負的（往下移），比較矮時是正的（往上移），下面各組與它之間、彼此之間的距離都不變。
        /// </summary>
        public static double ReplaceShift(double oldBottom, double newBottom) => newBottom - oldBottom;

        /// <summary>
        /// 刪掉一組後它下面各組要往上移的 Y 距離：最上面那一組補到被刪那組的頂端，
        /// 下面各組彼此之間、與被刪那組上面一組之間的距離都不變（等於拿一組零高度的組去取代它）。
        /// 下面沒有組時回 0。
        /// </summary>
        public static double DeleteShift(GroupBand deleted, IEnumerable<GroupBand> below)
        {
            if (deleted == null)
                throw new ArgumentNullException(nameof(deleted));
            var list = (below ?? Enumerable.Empty<GroupBand>()).Where(b => b != null).ToList();
            return list.Count == 0 ? 0 : deleted.Top - list.Max(b => b.Top);
        }

        /// <summary>
        /// 一張圖紙一次刪掉幾組（「清除我的全部組」）後，留下的各組各要移多少（Key → Y 位移，沒移的是 0）。
        /// 由上往下逐組刪：每刪一組就照 DeleteShift 把它下面（含還沒輪到刪的）整體往上補，與一次刪一組連做幾次結果相同。
        /// </summary>
        public static Dictionary<string, double> DeleteShifts(IEnumerable<GroupBand> bands, ICollection<string> deleteKeys, double tolerance = 1e-6)
        {
            var current = (bands ?? Enumerable.Empty<GroupBand>()).Where(b => b != null)
                .GroupBy(b => b.Key, StringComparer.Ordinal).Select(g => g.First())
                .ToDictionary(b => b.Key, b => b, StringComparer.Ordinal);
            var doomed = new HashSet<string>(deleteKeys ?? (ICollection<string>)new string[0], StringComparer.Ordinal);
            var shifts = current.Keys.Where(k => !doomed.Contains(k)).ToDictionary(k => k, k => 0.0, StringComparer.Ordinal);

            foreach (var key in current.Values.Where(b => doomed.Contains(b.Key)).OrderByDescending(b => b.Top).Select(b => b.Key).ToList())
            {
                var d = current[key];
                current.Remove(key);
                var below = Below(current.Values, d, tolerance);
                double s = DeleteShift(d, below);
                if (Math.Abs(s) <= tolerance)
                    continue;
                foreach (var b in below)
                {
                    current[b.Key] = new GroupBand(b.Key, b.Top + s, b.Bottom + s);
                    if (shifts.ContainsKey(b.Key))
                        shifts[b.Key] += s;
                }
            }
            return shifts;
        }

        /// <summary>
        /// 被取代那組下面的組：整組頂端不高於舊組最低緣。左右並排、上下有重疊的組不算（不去動它）。
        /// 依頂端由高到低回傳。
        /// </summary>
        public static List<GroupBand> Below(IEnumerable<GroupBand> others, GroupBand replaced, double tolerance = 1e-6)
        {
            if (replaced == null)
                throw new ArgumentNullException(nameof(replaced));
            return (others ?? Enumerable.Empty<GroupBand>())
                .Where(b => b != null && !string.Equals(b.Key, replaced.Key, StringComparison.Ordinal)
                    && b.Top <= replaced.Bottom + tolerance)
                .OrderByDescending(b => b.Top)
                .ToList();
        }
    }
}
