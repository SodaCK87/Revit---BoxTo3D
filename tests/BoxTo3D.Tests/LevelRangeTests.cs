using System;
using System.IO;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>樓層高程取自 Snowdon Towers Sample HVAC.rvt（mm）：P＝−5156.2、L2＝2463.8、L3＝5740.4、L4＝9804.4、R2＝17932.4。</summary>
    public class LevelRangeTests
    {
        private static readonly double[] Elev = { -5156.2, 2463.8, 5740.4, 9804.4, 17932.4 };

        [Test]
        public void 起L2迄L3外擴50公分_上緣是L4加外擴()
        {
            var r = LevelRange.Compute(Elev, 1, 2, 500, 10000);
            Assert.That(r.Range.ZMin, Is.EqualTo(1963.8).Within(1e-6));
            Assert.That(r.Range.ZMax, Is.EqualTo(10304.4).Within(1e-6), "上緣要取結束樓層的上一層（L4），不是結束樓層本身");
            Assert.That(r.TopIndex, Is.EqualTo(3));
            Assert.That(r.Range.UsedUnlimitedFallback, Is.False);
        }

        [Test]
        public void 起訖同一層_到上一層()
        {
            var r = LevelRange.Compute(Elev, 2, 2, 0, 10000);
            Assert.That((r.Range.ZMin, r.Range.ZMax), Is.EqualTo((5740.4, 9804.4)));
        }

        [Test]
        public void 結束樓層是最高層_上緣用最高樓層加替代值且不加外擴()
        {
            var r = LevelRange.Compute(Elev, 1, 4, 500, 10000);
            Assert.That(r.Range.ZMax, Is.EqualTo(27932.4).Within(1e-6));
            Assert.That(r.TopIndex, Is.Null);
            Assert.That(r.Range.UsedUnlimitedFallback, Is.True);
        }

        [Test]
        public void 同高程的樓層不算上一層()
        {
            var e = new[] { 0.0, 3000, 3000, 6000 };
            var r = LevelRange.Compute(e, 0, 1, 0, 10000);
            Assert.That(r.TopIndex, Is.EqualTo(3));
            Assert.That(r.Range.ZMax, Is.EqualTo(6000));
        }

        [Test]
        public void 結束低於起始或負外擴_擲例外()
        {
            Assert.Throws<ArgumentException>(() => LevelRange.Compute(Elev, 3, 1, 500, 10000));
            Assert.Throws<ArgumentOutOfRangeException>(() => LevelRange.Compute(Elev, 1, 2, -1, 10000));
            Assert.Throws<ArgumentOutOfRangeException>(() => LevelRange.Compute(Elev, 0, 9, 0, 10000));
        }

        [Test]
        public void 排序_依高程由低到高()
        {
            var sorted = LevelRange.Sort(new[] { new LevelEntry("L4", 9804.4), new LevelEntry("P", -5156.2), new LevelEntry("L2", 2463.8) });
            Assert.That(sorted.ConvertAll(l => l.Name), Is.EqualTo(new[] { "P", "L2", "L4" }));
        }
    }

    public class LevelRangeMemoryTests
    {
        private static readonly string[] Names = { "P", "L2", "L3", "L4", "R2" };

        [Test]
        public void 寫出再讀回_值相同()
        {
            var s = LevelRangeMemory.Parse(LevelRangeMemory.Format(new LevelRangeSettings("L2 樓板", "L3", 75)));
            Assert.That((s.StartLevel, s.EndLevel, s.OffsetCm), Is.EqualTo(("L2 樓板", "L3", 75.0)));
        }

        [Test]
        public void 壞掉的行與未知欄位_略過並用預設值()
        {
            var s = LevelRangeMemory.Parse("垃圾\n=沒有key\nfoo=bar\r\nstart_level = L2 \r\noffset_cm=abc\n");
            Assert.That(s.StartLevel, Is.EqualTo("L2"));
            Assert.That(s.EndLevel, Is.Null);
            Assert.That(s.OffsetCm, Is.EqualTo(LevelRangeSettings.DefaultOffsetCm));
        }

        [TestCase("offset_cm=-5")]
        [TestCase("offset_cm=99999")]
        [TestCase("offset_cm=NaN")]
        public void 外擴超出範圍_用預設值(string text) =>
            Assert.That(LevelRangeMemory.Parse(text).OffsetCm, Is.EqualTo(LevelRangeSettings.DefaultOffsetCm));

        [Test]
        public void 樓層名稱含換行_寫出時壓成一行()
        {
            var text = LevelRangeMemory.Format(new LevelRangeSettings("A\nB", "L3", 50));
            Assert.That(LevelRangeMemory.Parse(text).StartLevel, Is.EqualTo("A B"));
        }

        [Test]
        public void 檔案不存在_回預設值()
        {
            var s = LevelRangeMemory.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "level-range.txt"));
            Assert.That((s.StartLevel, s.EndLevel, s.OffsetCm), Is.EqualTo(((string)null, (string)null, 50.0)));
        }

        [Test]
        public void 存檔再讀檔_無BOM且值相同()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bx3-test-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(dir, "level-range.txt");
            try
            {
                Assert.That(LevelRangeMemory.Save(path, new LevelRangeSettings("地下一層", "L4", 120)), Is.True);
                var bytes = File.ReadAllBytes(path);
                Assert.That(bytes[0], Is.Not.EqualTo(0xEF), "不該寫 BOM");
                var s = LevelRangeMemory.Load(path);
                Assert.That((s.StartLevel, s.EndLevel, s.OffsetCm), Is.EqualTo(("地下一層", "L4", 120.0)));
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
        }

        [Test]
        public void 名稱都找得到_照記憶()
        {
            var (start, end) = LevelRangeMemory.Resolve(new LevelRangeSettings("L2", "L4", 50), Names, 2);
            Assert.That((start, end), Is.EqualTo((1, 3)));
        }

        [Test]
        public void 名稱在目前文件找不到_改用目前平面的樓層()
        {
            var (start, end) = LevelRangeMemory.Resolve(new LevelRangeSettings("別的模型的樓層", "也找不到", 50), Names, 2);
            Assert.That((start, end), Is.EqualTo((2, 2)));
        }

        [Test]
        public void 只有結束找不到且平面樓層低於起始_結束拉到起始()
        {
            var (start, end) = LevelRangeMemory.Resolve(new LevelRangeSettings("L4", "找不到", 50), Names, 1);
            Assert.That((start, end), Is.EqualTo((3, 3)));
        }

        [Test]
        public void 沒有記憶_起訖都是目前平面的樓層()
        {
            Assert.That(LevelRangeMemory.Resolve(LevelRangeSettings.Default, Names, 1), Is.EqualTo((1, 1)));
        }
    }
}
