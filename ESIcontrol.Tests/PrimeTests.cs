using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ESIcontrol.Tests
{
    /// <summary>送り込み（Prime）：管を液で満たす回を、その条件の補充の前に別に行う。</summary>
    internal static class PrimeTests
    {
        [Test]
        public static void CSVの送り込みの列_2列そろったときだけ有効_片方だけはエラー()
        {
            string path = Path.Combine(Path.GetTempPath(), "prime_" + Guid.NewGuid().ToString("N") + ".csv");
            File.WriteAllText(path,
                SequenceHarness.Header + ",primeVolumeUl,primeRateUlMin\n" +
                "0.001,0.02,420000,2.30,2,0.5,0,60,50,5000,12,5,5,60,40\n" +
                "0.001,0.02,420000,2.30,2,0.5,0,60,50,5000,12,5,5,,\n" +
                "0.001,0.02,420000,2.30,2,0.5,0,60,50,5000,12,5,5,60,\n");
            var log = new List<string>();
            List<ConditionPoint> list = MainForm.LoadConditionsFromCsv(path, log.Add);
            File.Delete(path);

            Assert.Equal(2, list.Count, "読めた行");
            Assert.True(list[0].HasPrime, "1 行目は送り込みあり");
            Assert.Near(0.060, list[0].PrimeVolumeMl, 1e-12, "量");
            Assert.Near(0.040, list[0].PrimeRateMlMin, 1e-12, "速さ");
            Assert.True(!list[1].HasPrime, "2 行目はなし（今の動き）");
            Assert.Equal(21000, list[0].TimeWithdrawMs, "送り込みは補充の時間に影響しない（7 µL ÷ 20 µL/min）");
            Assert.Equal(1, log.Count, "エラーの行数");
            Assert.True(log[0].Contains("line 4") && log[0].Contains("together"), "片方だけのエラー");
        }

        [Test]
        public static void 容量の90パーセントを超える量は等分して何回かに分ける()
        {
            var s50 = new SyringeDefinition { Name = "Hamilton_50uL", DiameterMm = 1.03, CapacityUl = 50 };
            var session = new SyringeSession(new FakePump(), s50, _ => { });
            List<double> a = session.SplitPrime(0.060);
            Assert.Equal(2, a.Count, "60 µL は 2 回");
            Assert.Near(0.030, a[0], 1e-12, "1 回 30 µL");
            Assert.Equal(1, session.SplitPrime(0.045).Count, "45 µL ちょうどは 1 回");
            Assert.Equal(3, session.SplitPrime(0.100).Count, "100 µL は 3 回（33.3 µL ずつ）");

            var legacy = new SyringeSession(new FakePump(), SyringeCatalog.CreateLegacy(), _ => { });
            Assert.Equal(1, legacy.SplitPrime(0.060).Count, "legacy は容量が分からないので 1 回");
        }

        [Test]
        public static void 送り込みの命令列_補充して管側へ押すを分けた回数だけ_HVはオフのまま()
        {
            // 小さな容量（1 µL、90% は 0.9 µL）のシリンジで、1.5 µL を 2 回（0.75 µL ずつ）に分けて送る。
            // 補充 40 µL/min・送り込み 30 µL/min。
            string csv = SequenceHarness.Header + ",primeVolumeUl,primeRateUlMin\n" +
                         "0.001,0.04,1500,2.30,2,0.5,0,1,50,5000,12,5,5,1.5,30\n";
            SequenceRun run = SequenceHarness.Run(csv, new FakePump(), beforeStart: f =>
            {
                var combo = SequenceHarness.GetPrivateField<ComboBox>(f, "cmbSyringe");
                combo.Items.Add(new SyringeDefinition { Name = "Tiny_1uL", DiameterMm = 1.03, CapacityUl = 1 });
                Assert.True(f.SelectSyringe("Tiny_1uL"), "選択");
            });

            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる（" + run.Log.Split('\n').LastOrDefault() + "）");
            Assert.True(run.Log.Contains("Prime: V=1.5 uL at 30 uL/min in 2 stroke(s)"), "送り込みのログ");

            int start = run.Commands.IndexOf("PUMP VOL", run.Commands.IndexOf("PUMP VOL UL") + 1) + 1;
            var stroke = new List<string>
            {
                "PUMP STP", "PUMP CLD WDR", "PUMP VOL 1", "PUMP DIR WDR", "VALVE 2", "PUMP RAT 40 UM", "PUMP RUN", "PUMP STP", "PUMP STP",
                "PUMP CLD INF", "PUMP DIR INF", "VALVE 5", "PUMP RAT 30 UM", "PUMP RUN", "PUMP STP", "PUMP STP",
            };
            var expected = new List<string>();
            expected.AddRange(stroke);
            expected.AddRange(stroke);
            // そのあと、いつもの補充が始まる
            expected.AddRange(new[] { "PUMP STP", "PUMP CLD WDR", "PUMP VOL 1", "PUMP DIR WDR", "VALVE 2" });
            Assert.Sequence(expected, run.Commands.GetRange(start, expected.Count), "送り込みの命令列");

            int hvOn = run.Commands.IndexOf("DO Dev4/port0/line0 Low");
            Assert.True(hvOn > start + 2 * stroke.Count, "HV をオンにするのは送り込みのあと");
            string record = File.ReadAllLines(Directory.GetFiles(AppPaths.EsiLogDirectory, "conditions_*.jsonl").Single()).Single();
            Assert.True(record.Contains("\"primeStrokes\":2") && record.Contains("\"primeVolumeUl\":1.5"), "記録：" + record);
        }

        [Test]
        public static void 送り込みの流量が範囲外なら開始しない()
        {
            // 1.03 mm の上限 42.5 µL/min を超える 50 µL/min
            string csv = SequenceHarness.Header + ",primeVolumeUl,primeRateUlMin\n" +
                         "0.001,0.02,1500,2.30,2,0.5,0,1,50,5000,12,5,5,4,50\n";
            SequenceRun run = SequenceHarness.Run(csv, new FakePump(), beforeStart: f => f.SelectSyringe("Hamilton_50uL"));
            Assert.True(run.Log.Contains("送り込みの流量 50 µL/min") && run.Log.Contains("Sequence not started."), "検査のログ");
            Assert.True(!run.Commands.Contains("PUMP CLD WDR"), "補充しない");
        }

        [Test]
        public static void 例のCSV_50uL_1uLmin_最初の行だけ送り込み_最後まで動く()
        {
            string csv = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "example_50uL_1uLmin_prime.csv"));
            List<ConditionPoint> parsed = MainForm.LoadConditionsFromCsv(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "example_50uL_1uLmin_prime.csv"), _ => { });
            Assert.Equal(3, parsed.Count, "3 \u884C\u8AAD\u3081\u308B");
            Assert.True(parsed[0].HasPrime && !parsed[1].HasPrime && !parsed[2].HasPrime, "\u9001\u308A\u8FBC\u307F\u306F 1 \u884C\u76EE\u3060\u3051");
            Assert.Equal(180000, parsed[0].TimeInfuseMs, "\u9001\u6DB2 180 s\uFF081 \u00B5L/min \u3067 3 \u00B5L\uFF09");
            // \u5B9F\u6642\u9593\u3067\u5F85\u305F\u306A\u3044\u3088\u3046\u3001\u30C6\u30B9\u30C8\u3067\u306F\u9001\u6DB2\u306E\u6642\u9593\u3060\u3051 1.5 s \u306B\u7E2E\u3081\u3066\u6700\u5F8C\u307E\u3067\u52D5\u304B\u3059
            csv = csv.TrimStart('\uFEFF').Replace(",180000,", ",1500,");
            SequenceRun run = SequenceHarness.Run(csv, new FakePump(), beforeStart: f => Assert.True(f.SelectSyringe("Hamilton_50uL"), "選択"));
            string[] lines = run.Log.Split('\n');
            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる（" + lines.LastOrDefault() + "）");
            Assert.True(run.Log.Contains("Prime: V=4 uL at 40 uL/min in 1 stroke(s)"), "1 行目の送り込み");
            Assert.Equal(1, lines.Count(l => l.Contains("Prime: V=")), "送り込みは 1 行目だけ");
            string[] records = File.ReadAllLines(Directory.GetFiles(AppPaths.EsiLogDirectory, "conditions_*.jsonl").Single());
            Assert.Equal(3, records.Length, "3 条件");
        }
    }
}
