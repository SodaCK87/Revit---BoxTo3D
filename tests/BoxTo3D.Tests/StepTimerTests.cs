using System;
using System.IO;
using System.Linq;
using System.Threading;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    public class StepTimerTests
    {
        [Test]
        public void 分段計時_依序記下_同名不覆寫_總計不移動起點()
        {
            var t = new StepTimer();
            Thread.Sleep(20);
            t.Mark("a");
            t.Mark("regenerate");
            Thread.Sleep(20);
            t.Mark("regenerate");
            t.Total("total");
            Thread.Sleep(5);
            t.Mark("b");
            Assert.That(t.Keys.ToArray(), Is.EqualTo(new[] { "a", "regenerate", "regenerate_2", "total", "b" }));
            Assert.That((double)t["a"], Is.GreaterThanOrEqualTo(15));
            Assert.That((double)t["regenerate"], Is.LessThan((double)t["regenerate_2"]));
            Assert.That((double)t["total"], Is.GreaterThanOrEqualTo((double)t["a"] + (double)t["regenerate_2"] - 0.2));
            Assert.That((double)t["b"], Is.LessThan((double)t["total"]), "Total 不移動 Mark 的起點：b 從上一個 Mark 算起，不從頭算");
        }

        [Test]
        public void 寫進紀錄是一個物件()
        {
            var t = new StepTimer();
            t.Mark("dialog");
            var json = MiniJson.Serialize(new System.Collections.Generic.Dictionary<string, object> { ["timing_ms"] = t });
            Assert.That(json, Does.Contain("\"timing_ms\": {"));
            Assert.That(json, Does.Contain("\"dialog\": "));
        }

        [Test]
        public void 上一次結束時間_寫出再讀回()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bxt-runclock-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(dir, "last-end.txt");
            try
            {
                Assert.That(RunClock.Load(path), Is.Null, "檔案不存在回 null");
                var when = new DateTime(2026, 12, 20, 14, 5, 6, 789);
                RunClock.Save(path, new PreviousRun(when, "CompareSheet\tCommand", "ok"));
                var back = RunClock.Load(path);
                Assert.That(back.EndedAt, Is.EqualTo(when));
                Assert.That(back.Command, Is.EqualTo("CompareSheet Command"), "Tab 換成空白，不拆欄");
                Assert.That(back.Result, Is.EqualTo("ok"));
                File.WriteAllText(path, "壞掉的內容");
                Assert.That(RunClock.Load(path), Is.Null);
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
        }

        [Test]
        public void 上一次結束時間檔在LOCALAPPDATA的BoxTo3D底下()
        {
            var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoxTo3D", "last-end.txt");
            Assert.That(RunClock.DefaultPath(), Is.EqualTo(expected));
        }
    }
}
