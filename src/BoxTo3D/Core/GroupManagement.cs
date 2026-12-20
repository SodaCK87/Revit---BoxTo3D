using System;
using System.Collections.Generic;
using System.Linq;

namespace BoxTo3D.Core
{
    /// <summary>管理視窗裡的一張 3D 視圖。Key 是外掛自己認的識別（元素編號字串），不顯示。</summary>
    public sealed class ManagedView
    {
        public string Key { get; }
        public string Name { get; }
        public string Level { get; }

        /// <summary>樓層高程（mm）；讀不到樓層時為 null，排在最後。</summary>
        public double? ElevationMm { get; }

        public ManagedView(string key, string name, string level, double? elevationMm)
        {
            Key = key ?? string.Empty;
            Name = name ?? string.Empty;
            Level = level ?? string.Empty;
            ElevationMm = elevationMm;
        }

        public override string ToString() => Name;
    }

    /// <summary>管理視窗裡的一組（一次拖框）：組別靠標記的 group_id 認，不靠名稱。</summary>
    public sealed class ManagedGroup
    {
        public string GroupId { get; }
        public int GroupIndex { get; }
        public string Created { get; }
        public string Creator { get; }

        /// <summary>這組所在圖紙的 Key；視埠不在任何圖紙上時為 null。</summary>
        public string SheetKey { get; }

        public IReadOnlyList<ManagedView> Views { get; }

        public ManagedGroup(string groupId, int groupIndex, string created, string creator, string sheetKey, IEnumerable<ManagedView> views)
        {
            GroupId = groupId ?? string.Empty;
            GroupIndex = groupIndex;
            Created = created ?? string.Empty;
            Creator = creator ?? string.Empty;
            SheetKey = string.IsNullOrEmpty(sheetKey) ? null : sheetKey;
            // 視圖依樓層高程由低到高；讀不到高程的排最後、再依樓層名稱與視圖名稱
            Views = (views ?? Enumerable.Empty<ManagedView>())
                .Where(v => v != null)
                .OrderBy(v => v.ElevationMm.HasValue ? 0 : 1)
                .ThenBy(v => v.ElevationMm ?? 0)
                .ThenBy(v => v.Level, StringComparer.Ordinal)
                .ThenBy(v => v.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>例「第 2 組　12/20 10:27　L2、L3　ben 建立」；與圖紙上的組標題同一個開頭。</summary>
        public string Display
        {
            get
            {
                var summary = new GroupSummary(GroupId, GroupIndex, Created, Views.Select(v => v.Level).Where(l => l.Length > 0).ToList());
                return Creator.Length == 0 ? summary.Display : summary.Display + "　" + Creator + " 建立";
            }
        }

        public override string ToString() => Display;
    }

    /// <summary>管理視窗裡的一張對照圖紙。</summary>
    public sealed class ManagedSheet
    {
        public string Key { get; }
        public string Number { get; }
        public string Name { get; }
        public IReadOnlyList<ManagedGroup> Groups { get; }

        public ManagedSheet(string key, string number, string name, IReadOnlyList<ManagedGroup> groups)
        {
            Key = key ?? string.Empty;
            Number = number ?? string.Empty;
            Name = name ?? string.Empty;
            Groups = groups ?? new List<ManagedGroup>();
        }

        public string Display => CompareNaming.SheetDisplay(Number, Name);

        public override string ToString() => Display;
    }

    /// <summary>圖紙在模型裡的基本資料（還沒掛上組）。</summary>
    public sealed class SheetRef
    {
        public string Key { get; }
        public string Number { get; }
        public string Name { get; }

        public SheetRef(string key, string number, string name)
        {
            Key = key ?? string.Empty;
            Number = number ?? string.Empty;
            Name = name ?? string.Empty;
        }
    }

    /// <summary>
    /// 管理視窗的樹：圖紙 → 組 → 視圖。圖紙依編號、組依組序號（同號再依建立時間）、視圖依樓層高程。
    /// 視埠不在任何圖紙上（或所在圖紙不在清單裡）的組放進 OffSheet。
    /// </summary>
    public sealed class ManageTree
    {
        public IReadOnlyList<ManagedSheet> Sheets { get; }
        public IReadOnlyList<ManagedGroup> OffSheet { get; }

        private ManageTree(IReadOnlyList<ManagedSheet> sheets, IReadOnlyList<ManagedGroup> offSheet)
        {
            Sheets = sheets;
            OffSheet = offSheet;
        }

        public static ManageTree Empty { get; } = new ManageTree(new List<ManagedSheet>(), new List<ManagedGroup>());

        public static ManageTree Build(IEnumerable<SheetRef> sheets, IEnumerable<ManagedGroup> groups)
        {
            var sheetList = (sheets ?? Enumerable.Empty<SheetRef>()).Where(s => s != null)
                .GroupBy(s => s.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
            var known = new HashSet<string>(sheetList.Select(s => s.Key), StringComparer.Ordinal);
            var all = (groups ?? Enumerable.Empty<ManagedGroup>()).Where(g => g != null).ToList();

            List<ManagedGroup> Order(IEnumerable<ManagedGroup> gs) => gs
                .OrderBy(g => g.GroupIndex)
                .ThenBy(g => g.Created, StringComparer.Ordinal)
                .ThenBy(g => g.GroupId, StringComparer.Ordinal)
                .ToList();

            var bySheet = all.Where(g => g.SheetKey != null && known.Contains(g.SheetKey))
                .ToLookup(g => g.SheetKey, StringComparer.Ordinal);
            var built = sheetList
                .Select(s => new ManagedSheet(s.Key, s.Number, s.Name, Order(bySheet[s.Key])))
                .OrderBy(s => s.Number, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Key, StringComparer.Ordinal)
                .ToList();
            var off = Order(all.Where(g => g.SheetKey == null || !known.Contains(g.SheetKey)));
            return new ManageTree(built, off);
        }

        public IEnumerable<ManagedGroup> AllGroups => Sheets.SelectMany(s => s.Groups).Concat(OffSheet);

        /// <summary>「清除我的全部組」要刪的組：建立者等於目前使用者（大小寫視為不同，與標記寫入的字串逐字比對）。</summary>
        public List<ManagedGroup> GroupsOf(string creator) =>
            string.IsNullOrEmpty(creator)
                ? new List<ManagedGroup>()
                : AllGroups.Where(g => string.Equals(g.Creator, creator, StringComparison.Ordinal)).ToList();

        public ManagedGroup FindGroup(string groupId) =>
            AllGroups.FirstOrDefault(g => string.Equals(g.GroupId, groupId, StringComparison.Ordinal));

        public int GroupCount => Sheets.Sum(s => s.Groups.Count) + OffSheet.Count;
    }

    /// <summary>刪組時的判斷：圖紙要不要一起刪、作用中視圖要不要先切走。</summary>
    public static class GroupCleanup
    {
        /// <summary>
        /// 圖紙上外掛的組全刪光、而且沒有任何非外掛的東西（使用者手放的視埠、文字、標註、圖框等）才一起刪（使用者定案）。
        /// </summary>
        public static bool CanDeleteSheet(int remainingGroups, int otherElements) => remainingGroups <= 0 && otherElements <= 0;

        /// <summary>
        /// 作用中視圖要被刪時，回傳要先切過去的已開視圖；不必切回 active 本身，找不到能切的回 null。
        /// openKeys 依 Revit 列出的順序，取第一個不刪的。
        /// </summary>
        public static string SwitchTarget(string activeKey, IEnumerable<string> openKeys, ICollection<string> doomedKeys)
        {
            if (activeKey == null || doomedKeys == null || !doomedKeys.Contains(activeKey))
                return activeKey;
            return (openKeys ?? Enumerable.Empty<string>()).FirstOrDefault(k => k != null && !doomedKeys.Contains(k));
        }

        /// <summary>作用中視圖要被刪、又沒有別的已開視圖可切時為 true（呼叫端提示並中止，不刪任何東西）。</summary>
        public static bool MustAbort(string activeKey, IEnumerable<string> openKeys, ICollection<string> doomedKeys) =>
            activeKey != null && doomedKeys != null && doomedKeys.Contains(activeKey) && SwitchTarget(activeKey, openKeys, doomedKeys) == null;
    }
}
