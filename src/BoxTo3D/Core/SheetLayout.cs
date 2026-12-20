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
    }
}
