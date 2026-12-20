using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BoxTo3D.Core
{
    /// <summary>對照圖紙的視圖名稱、圖紙編號與組標題。</summary>
    public static class CompareNaming
    {
        public const string SheetPrefix = "BXT";
        public const string SheetNamePrefix = "框選對照";

        /// <summary>「框選3D - 使用者 - 組序號 - 樓層」，各段先清掉 Revit 不接受的字元。</summary>
        public static string ViewName(string userName, int groupIndex, string levelName)
        {
            var user = ViewNaming.Clean(userName);
            var parts = new List<string> { ViewNaming.Prefix };
            if (user.Length > 0)
                parts.Add(user);
            parts.Add(groupIndex.ToString(CultureInfo.InvariantCulture));
            var level = ViewNaming.Clean(levelName);
            parts.Add(level.Length > 0 ? level : "_");
            return string.Join(" - ", parts);
        }

        /// <summary>
        /// 名稱已被佔用就依序加「 (2)」「 (3)」…；比對不分大小寫，寧可多避開一個也不撞名讓整組回滾。
        /// 回傳的名稱會加進 taken，同一組連續呼叫不會彼此撞名。
        /// </summary>
        public static string Unique(string name, ISet<string> taken)
        {
            if (taken == null)
                throw new ArgumentNullException(nameof(taken));
            var candidate = name;
            for (int n = 2; Contains(taken, candidate); n++)
                candidate = name + " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
            taken.Add(candidate);
            return candidate;
        }

        public static string SheetNumber(string userName)
        {
            var user = ViewNaming.Clean(userName);
            return user.Length == 0 ? SheetPrefix : SheetPrefix + "-" + user;
        }

        public static string SheetName(string userName)
        {
            var user = ViewNaming.Clean(userName);
            return user.Length == 0 ? SheetNamePrefix : SheetNamePrefix + " - " + user;
        }

        /// <summary>第 1 張是「BXT-使用者」，第 2 張起「BXT-使用者-2」「-3」…</summary>
        public static string SheetNumber(string userName, int seq) =>
            seq <= 1 ? SheetNumber(userName) : SheetNumber(userName) + "-" + seq.ToString(CultureInfo.InvariantCulture);

        /// <summary>第 1 張是「框選對照 - 使用者」，第 2 張起後面帶「 - 2」「 - 3」…，與編號的序號一致。</summary>
        public static string SheetName(string userName, int seq) =>
            seq <= 1 ? SheetName(userName) : SheetName(userName) + " - " + seq.ToString(CultureInfo.InvariantCulture);

        /// <summary>新圖紙的序號：從 1 起第一個編號沒被佔用的；比對不分大小寫，寧可跳過也不撞號讓整組回滾。</summary>
        public static int NextSheetSeq(string userName, IEnumerable<string> existingNumbers)
        {
            var taken = new HashSet<string>(
                (existingNumbers ?? Enumerable.Empty<string>()).Where(n => n != null), StringComparer.OrdinalIgnoreCase);
            int seq = 1;
            while (taken.Contains(SheetNumber(userName, seq)))
                seq++;
            return seq;
        }

        /// <summary>下拉清單顯示的「編號　名稱」。</summary>
        public static string SheetDisplay(string number, string name) =>
            (number ?? string.Empty) + "　" + (name ?? string.Empty);

        /// <summary>例：「第 3 組　12/20 14:05　B1、1F、2F」，樓層由低到高。</summary>
        public static string GroupTitle(int groupIndex, DateTime time, IEnumerable<string> levelNames) =>
            "第 " + groupIndex.ToString(CultureInfo.InvariantCulture) + " 組　"
            + time.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) + "　"
            + string.Join("、", levelNames ?? Enumerable.Empty<string>());

        /// <summary>
        /// 新一組的組序號：已用號碼（同一張圖紙上的）裡沒出現的最小正整數，刪掉的號碼會被遞補。
        /// 0 與負數視同沒用到。
        /// </summary>
        public static int FirstFreeGroupIndex(IEnumerable<int> used)
        {
            var set = new HashSet<int>((used ?? Enumerable.Empty<int>()).Where(i => i > 0));
            int n = 1;
            while (set.Contains(n))
                n++;
            return n;
        }

        private static bool Contains(ISet<string> taken, string s) =>
            taken.Contains(s) || taken.Any(t => string.Equals(t, s, StringComparison.OrdinalIgnoreCase));
    }
}
