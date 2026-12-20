using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace BoxTo3D.Core
{
    /// <summary>
    /// 執行紀錄的分段計時（毫秒）。本身就是 last-run 裡 timing_ms 那個物件，MiniJson 照字典寫出。
    /// Mark＝上一個記號到現在，Total＝從開始到現在；同名再記一次時自動加「_2」「_3」，不覆寫前一筆。
    /// </summary>
    public sealed class StepTimer : Dictionary<string, object>
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private TimeSpan _last = TimeSpan.Zero;

        public StepTimer() : base(StringComparer.Ordinal)
        {
        }

        /// <summary>記下上一個記號到現在的時間，回傳實際用的名稱。</summary>
        public string Mark(string name)
        {
            var now = _watch.Elapsed;
            var key = Put(name, now - _last);
            _last = now;
            return key;
        }

        /// <summary>記下從開始到現在的時間；不移動 Mark 的起點。</summary>
        public string Total(string name) => Put(name, _watch.Elapsed);

        private string Put(string name, TimeSpan span)
        {
            var key = name;
            for (int n = 2; ContainsKey(key); n++)
                key = name + "_" + n.ToString(CultureInfo.InvariantCulture);
            this[key] = Math.Round(span.TotalMilliseconds, 1);
            return key;
        }
    }

    /// <summary>上一次指令結束的時間，讓「生成後第一次」與「第二次」可以對照：%LOCALAPPDATA%\BoxTo3D\last-end.txt。</summary>
    public sealed class PreviousRun
    {
        public DateTime EndedAt { get; }
        public string Command { get; }
        public string Result { get; }

        public PreviousRun(DateTime endedAt, string command, string result)
        {
            EndedAt = endedAt;
            Command = command ?? string.Empty;
            Result = result ?? string.Empty;
        }
    }

    public static class RunClock
    {
        public const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fff";

        public static string DefaultPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoxTo3D", "last-end.txt");

        /// <summary>一行「時間\t指令\t結果」；指令與結果裡的 Tab 與換行換成空白。</summary>
        public static string Format(PreviousRun run) =>
            run.EndedAt.ToString(TimeFormat, CultureInfo.InvariantCulture) + "\t" + Clean(run.Command) + "\t" + Clean(run.Result);

        /// <summary>讀不懂回 null。</summary>
        public static PreviousRun Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var line = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
            var parts = line.Split('\t');
            if (!DateTime.TryParseExact(parts[0].Trim(), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                return null;
            return new PreviousRun(t, parts.Length > 1 ? parts[1] : string.Empty, parts.Length > 2 ? parts[2] : string.Empty);
        }

        /// <summary>檔案不存在或讀不懂回 null；不擲例外（計時不該讓指令失敗）。</summary>
        public static PreviousRun Load(string path)
        {
            try
            {
                return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
            }
            catch
            {
                return null;
            }
        }

        public static void Save(string path, PreviousRun run)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Format(run), new System.Text.UTF8Encoding(false));
            }
            catch
            {
                // 寫不出來不該讓指令失敗
            }
        }

        private static string Clean(string s) =>
            (s ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
