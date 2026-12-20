using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BoxTo3D.Core
{
    /// <summary>樓層區間對話框上次的選擇。樓層記名稱，名稱在別的模型找不到時由 Resolve 換成目前平面的樓層。</summary>
    public sealed class LevelRangeSettings
    {
        public const double DefaultOffsetCm = 50;
        public const double MinOffsetCm = 0;
        public const double MaxOffsetCm = 2000;

        public string StartLevel { get; }
        public string EndLevel { get; }
        public double OffsetCm { get; }

        public LevelRangeSettings(string startLevel, string endLevel, double offsetCm)
        {
            StartLevel = string.IsNullOrWhiteSpace(startLevel) ? null : startLevel;
            EndLevel = string.IsNullOrWhiteSpace(endLevel) ? null : endLevel;
            OffsetCm = IsValidOffset(offsetCm) ? offsetCm : DefaultOffsetCm;
        }

        public static LevelRangeSettings Default => new LevelRangeSettings(null, null, DefaultOffsetCm);

        public static bool IsValidOffset(double cm) =>
            !double.IsNaN(cm) && !double.IsInfinity(cm) && cm >= MinOffsetCm && cm <= MaxOffsetCm;
    }

    /// <summary>
    /// 記憶檔讀寫：key=value 逐行（start_level、end_level、offset_cm），UTF-8 無 BOM。
    /// 不認得的 key、沒有等號的行、數字壞掉的值一律略過，用預設值補，不讓壞檔擋住指令。
    /// </summary>
    public static class LevelRangeMemory
    {
        public static string DefaultPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BoxTo3D", "level-range.txt");

        public static LevelRangeSettings Parse(string text)
        {
            string start = null, end = null;
            double offset = LevelRangeSettings.DefaultOffsetCm;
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
                    case "start_level":
                        start = value;
                        break;
                    case "end_level":
                        end = value;
                        break;
                    case "offset_cm":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var cm)
                            && LevelRangeSettings.IsValidOffset(cm))
                            offset = cm;
                        break;
                }
            }
            return new LevelRangeSettings(start, end, offset);
        }

        public static string Format(LevelRangeSettings s)
        {
            var sb = new StringBuilder();
            sb.Append("start_level=").Append(OneLine(s.StartLevel)).Append('\n');
            sb.Append("end_level=").Append(OneLine(s.EndLevel)).Append('\n');
            sb.Append("offset_cm=").Append(s.OffsetCm.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            return sb.ToString();
        }

        /// <summary>檔案不存在或讀不出來回預設值。</summary>
        public static LevelRangeSettings Load(string path)
        {
            try
            {
                return File.Exists(path) ? Parse(File.ReadAllText(path, Encoding.UTF8)) : LevelRangeSettings.Default;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return LevelRangeSettings.Default;
            }
        }

        /// <summary>寫不出來回 false，不擲例外：記不住上次的值不該讓指令失敗。</summary>
        public static bool Save(string path, LevelRangeSettings s)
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
        /// 名稱換成排序後清單的索引；找不到的那一端改用 fallbackIndex（目前平面的樓層）。
        /// 換完結束仍低於起始時把結束拉到起始，對話框一開就是可以按確定的狀態。
        /// </summary>
        public static (int Start, int End) Resolve(LevelRangeSettings s, IReadOnlyList<string> sortedNames, int fallbackIndex)
        {
            if (sortedNames == null || sortedNames.Count == 0)
                throw new ArgumentException("沒有樓層。", nameof(sortedNames));
            int fallback = Math.Max(0, Math.Min(sortedNames.Count - 1, fallbackIndex));
            int Find(string name)
            {
                if (name == null)
                    return fallback;
                for (int i = 0; i < sortedNames.Count; i++)
                    if (string.Equals(sortedNames[i], name, StringComparison.Ordinal))
                        return i;
                return fallback;
            }
            int start = Find(s?.StartLevel);
            int end = Find(s?.EndLevel);
            return (start, Math.Max(start, end));
        }

        // 樓層名稱裡的換行會把一行拆成兩行
        private static string OneLine(string v) => (v ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
    }
}
