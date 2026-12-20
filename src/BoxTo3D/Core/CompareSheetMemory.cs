using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BoxTo3D.Core
{
    /// <summary>
    /// 對照圖紙對話框上次按確定時的選擇：樓層名稱集合、外擴（公分）、放到哪張圖紙（圖紙編號，沒有時為 null）、
    /// 是否選「新增一張圖紙」、這次是新增一組還是取代某一組，與取代的組序號（沒有時為 null）。
    /// </summary>
    public sealed class CompareSheetSettings
    {
        public IReadOnlyList<string> Levels { get; }
        public double OffsetCm { get; }
        public string Sheet { get; }
        public bool NewSheet { get; }
        public bool Replace { get; }
        public int? ReplaceGroup { get; }

        public CompareSheetSettings(IEnumerable<string> levels, double offsetCm, string sheet = null,
            bool newSheet = false, bool replace = false, int? replaceGroup = null)
        {
            Sheet = string.IsNullOrWhiteSpace(sheet) ? null : sheet.Trim();
            Levels = (levels ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            OffsetCm = LevelRangeSettings.IsValidOffset(offsetCm) ? offsetCm : LevelRangeSettings.DefaultOffsetCm;
            NewSheet = newSheet;
            Replace = replace;
            ReplaceGroup = replaceGroup.HasValue && replaceGroup.Value > 0 ? replaceGroup : null;
        }

        public static CompareSheetSettings Default => new CompareSheetSettings(null, LevelRangeSettings.DefaultOffsetCm);
    }

    /// <summary>
    /// 記憶檔讀寫：key=value 逐行，UTF-8 無 BOM。每個樓層一行 level=名稱（同一個 key 重複出現），
    /// 換行是唯一的分隔，不必挑一個「名稱裡不會出現」的字元；名稱裡的換行寫出時壓成空白。
    /// 壞行、不認得的 key、壞掉的數字一律略過，不讓壞檔擋住指令。
    /// </summary>
    public static class CompareSheetMemory
    {
        public static string DefaultPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BoxTo3D", "compare-sheet.txt");

        public static CompareSheetSettings Parse(string text)
        {
            var levels = new List<string>();
            double offset = LevelRangeSettings.DefaultOffsetCm;
            string sheet = null;
            bool newSheet = false;
            bool replace = false;
            int? replaceGroup = null;
            foreach (var raw in (text ?? string.Empty).Split('\n'))
            {
                var line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.Length == 0 || line.StartsWith("#") || eq <= 0)
                    continue;
                var key = line.Substring(0, eq).Trim().ToLowerInvariant();
                var value = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "level":
                        levels.Add(value);
                        break;
                    case "offset_cm":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var cm)
                            && LevelRangeSettings.IsValidOffset(cm))
                            offset = cm;
                        break;
                    case "sheet":
                        sheet = value;
                        break;
                    case "new_sheet":
                        if (bool.TryParse(value, out var ns))
                            newSheet = ns;
                        break;
                    case "action":
                        if (string.Equals(value, "replace", StringComparison.OrdinalIgnoreCase))
                            replace = true;
                        else if (string.Equals(value, "append", StringComparison.OrdinalIgnoreCase))
                            replace = false;
                        break;
                    case "replace_group":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gi) && gi > 0)
                            replaceGroup = gi;
                        break;
                }
            }
            return new CompareSheetSettings(levels, offset, sheet, newSheet, replace, replaceGroup);
        }

        public static string Format(CompareSheetSettings s)
        {
            var sb = new StringBuilder();
            foreach (var name in s.Levels)
                sb.Append("level=").Append(OneLine(name)).Append('\n');
            sb.Append("offset_cm=").Append(s.OffsetCm.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            if (s.Sheet != null)
                sb.Append("sheet=").Append(OneLine(s.Sheet)).Append('\n');
            sb.Append("new_sheet=").Append(s.NewSheet ? "true" : "false").Append('\n');
            sb.Append("action=").Append(s.Replace ? "replace" : "append").Append('\n');
            if (s.ReplaceGroup.HasValue)
                sb.Append("replace_group=").Append(s.ReplaceGroup.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
            return sb.ToString();
        }

        public static CompareSheetSettings Load(string path)
        {
            try
            {
                return File.Exists(path) ? Parse(File.ReadAllText(path, Encoding.UTF8)) : CompareSheetSettings.Default;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return CompareSheetSettings.Default;
            }
        }

        public static bool Save(string path, CompareSheetSettings s)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Format(s), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// 名稱換成排序後清單的索引（由低到高、不重複）；找不到的名稱略過。
        /// 一個都找不到（含沒有記憶）時改選 fallbackIndex（目前平面的樓層），對話框一開就能按確定。
        /// </summary>
        public static List<int> Resolve(CompareSheetSettings s, IReadOnlyList<string> sortedNames, int fallbackIndex)
        {
            if (sortedNames == null || sortedNames.Count == 0)
                throw new ArgumentException("沒有樓層。", nameof(sortedNames));
            var wanted = new HashSet<string>(s?.Levels ?? new List<string>(), StringComparer.Ordinal);
            var found = new List<int>();
            for (int i = 0; i < sortedNames.Count; i++)
                if (wanted.Contains(sortedNames[i]))
                    found.Add(i);
            if (found.Count == 0)
                found.Add(Math.Max(0, Math.Min(sortedNames.Count - 1, fallbackIndex)));
            return found;
        }

        /// <summary>
        /// 下拉清單的預設：記得的圖紙編號在清單裡就選它；找不到或沒記錄選第一張；
        /// 一張對照圖紙都沒有時回 0，也就是排在最後的「新增一張圖紙」。比對不分大小寫（Revit 圖紙編號不分）。
        /// 上次選的是「新增一張圖紙」（newSheet）就回 sheetNumbers.Count，也就是最後那一項。
        /// </summary>
        public static int ResolveSheet(string remembered, IReadOnlyList<string> sheetNumbers, bool newSheet = false)
        {
            if (newSheet)
                return sheetNumbers?.Count ?? 0;
            if (sheetNumbers == null || sheetNumbers.Count == 0 || string.IsNullOrWhiteSpace(remembered))
                return 0;
            for (int i = 0; i < sheetNumbers.Count; i++)
                if (string.Equals(sheetNumbers[i], remembered.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i;
            return 0;
        }

        private static string OneLine(string v) => (v ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
    }
}
