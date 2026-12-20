using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BoxTo3D.Core
{
    /// <summary>圖紙上的一組（一次拖框），給對話框的「取代某一組」清單用。</summary>
    public sealed class GroupSummary
    {
        public string GroupId { get; }
        public int GroupIndex { get; }
        public string Created { get; }
        public IReadOnlyList<string> Levels { get; }

        public GroupSummary(string groupId, int groupIndex, string created, IReadOnlyList<string> levels)
        {
            GroupId = groupId ?? string.Empty;
            GroupIndex = groupIndex;
            Created = created ?? string.Empty;
            Levels = levels ?? new List<string>();
        }

        /// <summary>與圖紙上的組標題同一個格式，例「第 2 組　12/20 10:27　L2、L3」；時間讀不懂就照原字串。</summary>
        public string Display
        {
            get
            {
                if (DateTime.TryParseExact(Created, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                    return CompareNaming.GroupTitle(GroupIndex, t, Levels).TrimEnd('　', ' ');
                return ("第 " + GroupIndex.ToString(CultureInfo.InvariantCulture) + " 組　" + Created + "　"
                    + string.Join("、", Levels)).TrimEnd('　', ' ');
            }
        }

        public override string ToString() => Display;
    }

    /// <summary>一張外掛建的對照圖紙：編號、名稱與上面的組。</summary>
    public sealed class SheetTarget
    {
        public string Number { get; }
        public string Name { get; }
        public IReadOnlyList<GroupSummary> Groups { get; }

        public SheetTarget(string number, string name, IReadOnlyList<GroupSummary> groups)
        {
            Number = number ?? string.Empty;
            Name = name ?? string.Empty;
            Groups = groups ?? new List<GroupSummary>();
        }

        public string Display => CompareNaming.SheetDisplay(Number, Name);

        public override string ToString() => Display;
    }

    public static class CompareGroups
    {
        /// <summary>
        /// 這張圖紙下一組的組序號：只看傳入的（同一張圖紙上的）view／title 標記，取最小空號。
        /// 圖紙標記、沒有 group_id 的、其他角色略過；建立者不分，圖紙上看得到的號碼都算用掉。
        /// </summary>
        public static int NextIndexOnSheet(IEnumerable<GroupMarkData> sheetMarks) =>
            CompareNaming.FirstFreeGroupIndex((sheetMarks ?? Enumerable.Empty<GroupMarkData>())
                .Where(m => m != null && !m.IsSheet && m.GroupId.Length > 0
                    && (m.Role == GroupMarkData.RoleView || m.Role == GroupMarkData.RoleTitle))
                .Select(m => m.GroupIndex));

        /// <summary>
        /// 把一張圖紙上讀到的標記（視圖與組標題）按 group_id 收成組，依組序號排（同號再依建立時間）。
        /// 樓層取 view 標記，依 levelRank 由低到高（不認得的排最後、再依名稱）。圖紙標記與沒有 group_id 的略過。
        /// </summary>
        public static List<GroupSummary> Summarize(IEnumerable<GroupMarkData> marks, Func<string, int> levelRank)
        {
            int Rank(string n) => levelRank == null ? int.MaxValue : levelRank(n);
            return (marks ?? Enumerable.Empty<GroupMarkData>())
                .Where(m => m != null && !m.IsSheet && m.GroupId.Length > 0)
                .GroupBy(m => m.GroupId, StringComparer.Ordinal)
                .Select(g =>
                {
                    var first = g.FirstOrDefault(m => m.Role == GroupMarkData.RoleView) ?? g.First();
                    var levels = g.Where(m => m.Role == GroupMarkData.RoleView && m.Level.Length > 0)
                        .Select(m => m.Level)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(Rank).ThenBy(n => n, StringComparer.Ordinal)
                        .ToList();
                    return new GroupSummary(g.Key, first.GroupIndex, first.Created, levels);
                })
                .OrderBy(s => s.GroupIndex)
                .ThenBy(s => s.Created, StringComparer.Ordinal)
                .ThenBy(s => s.GroupId, StringComparer.Ordinal)
                .ToList();
        }
    }
}
