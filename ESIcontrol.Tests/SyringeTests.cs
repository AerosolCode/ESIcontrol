using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ESIcontrol.Tests
{
    /// <summary>タスク 1：シリンジの登録・切り替え・読み返し・開始前の検査。</summary>
    internal static class SyringeTests
    {
        private static string RepoSyringes =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, SyringeCatalog.FileName);

        [Test]
        public static void 登録表_legacyが先頭で既定_Hamiltonの内径と容量()
        {
            var log = new List<string>();
            List<SyringeDefinition> list = SyringeCatalog.Load(RepoSyringes, log.Add);
            Assert.Equal(0, log.Count, "読み込みの警告（" + string.Join(" / ", log) + "）");
            Assert.Equal("legacy_5.0", list[0].Name, "先頭");
            Assert.True(list[0].Legacy && list[0].DiameterMm == 5.0, "legacy は 5.0 mm");

            SyringeDefinition h50 = list.Single(s => s.Name == "Hamilton_50uL");
            Assert.Equal(1.03, h50.DiameterMm, "50 µL の内径");
            Assert.Equal(50.0, h50.CapacityUl.Value, "50 µL の容量");
            SyringeDefinition h1000 = list.Single(s => s.Name == "Hamilton_1000uL");
            Assert.Equal(4.61, h1000.DiameterMm, "1.0 mL の内径");
            Assert.Equal(1000.0, h1000.CapacityUl.Value, "1.0 mL の容量");
        }

        [Test]
        public static void 登録表_ファイルがなければlegacyだけ_不正な項目は飛ばす()
        {
            var log = new List<string>();
            List<SyringeDefinition> none = SyringeCatalog.Load(Path.Combine(Path.GetTempPath(), "no_such_syringes.json"), log.Add);
            Assert.Equal(1, none.Count, "ファイルなし");
            Assert.Equal("legacy_5.0", none[0].Name, "ファイルなしの中身");

            string path = Path.Combine(Path.GetTempPath(), "syringes_test_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, @"{ ""syringes"": [
                { ""name"": ""ok"", ""diameterMm"": 2.3, ""capacityUl"": 250 },
                { ""name"": ""too_wide"", ""diameterMm"": 60, ""capacityUl"": 10 },
                { ""name"": ""no_capacity"", ""diameterMm"": 1.0 },
                { ""name"": ""ok"", ""diameterMm"": 1.0, ""capacityUl"": 5 },
                { ""name"": ""legacy_5.0"", ""diameterMm"": 4.0, ""capacityUl"": 5 },
                { ""name"": ""four_decimals"", ""diameterMm"": 1.0305, ""capacityUl"": 5 }
            ] }");
            log.Clear();
            List<SyringeDefinition> list = SyringeCatalog.Load(path, log.Add);
            File.Delete(path);
            Assert.Sequence(new[] { "legacy_5.0", "ok" }, list.Select(s => s.Name).ToList(), "残る項目");
            Assert.Equal(5.0, list[0].DiameterMm, "legacy_5.0 はファイルで変えられない");
            Assert.Equal(4, log.Count, "飛ばした項目のログ（legacy_5.0 の上書きは黙って無視）");
        }

        [Test]
        public static void 流量の範囲がマニュアルの表と合う()
        {
            // 表（12.7 節）：1.03 mm は 2549 µL/hr〜0.036 µL/hr、4.606 mm は 50.99 mL/hr〜0.701 µL/hr
            Assert.Near(2549 / 60.0, PumpLimits.MaxRateUlMin(1.03), 0.05, "1.03 mm の上限 [µL/min]");
            Assert.Near(0.036 / 60.0, PumpLimits.MinRateUlMin(1.03), 0.00002, "1.03 mm の下限 [µL/min]");
            Assert.Near(50.99 * 1000 / 60.0, PumpLimits.MaxRateUlMin(4.606), 0.5, "4.606 mm の上限 [µL/min]");
            Assert.Near(0.701 / 60.0, PumpLimits.MinRateUlMin(4.606), 1e-9, "4.606 mm の下限 [µL/min]");

            Assert.True(PumpLimits.CheckRate("x", 0.02, 1.03) == null, "1.03 mm で 20 µL/min は範囲内");
            Assert.True(PumpLimits.CheckRate("x", 0.05, 1.03) != null, "1.03 mm で 50 µL/min は上限超え");
            Assert.True(PumpLimits.CheckRate("x", 0.05, 4.61) == null, "4.61 mm で 50 µL/min は範囲内");
            Assert.True(PumpLimits.CheckRate("x", 0.0015, 1.03) == null, "1.5 µL/min は UM なら丸めずに送れる");
            Assert.True(PumpLimits.CheckRate("x", 0.0000123456, 1.03) != null, "小数点以下 4 桁以上は送れない");
        }

        [Test]
        public static void ポンプの返答の読み取り()
        {
            double v; string u, e;
            Assert.True(PumpResponse.TryParseNumber("\u000200S1.030\u0003", out v, out u, out e), "DIA の返答");
            Assert.Equal(1.03, v, "DIA の値");
            Assert.True(PumpResponse.TryParseNumber("00S50.00UL", out v, out u, out e), "VOL の返答");
            Assert.Equal(50.0, v, "VOL の値");
            Assert.Equal("UL", u, "VOL の単位");
            Assert.True(PumpResponse.TryParseNumber("00P10.00 ML", out v, out u, out e), "一時停止中の返答");
            Assert.Equal("ML", u, "ML");
            Assert.True(!PumpResponse.TryParseNumber("00S?OOR", out v, out u, out e), "範囲外のエラー");
            Assert.True(!PumpResponse.TryParseNumber("", out v, out u, out e), "返答なし");
            Assert.True(!PumpResponse.TryParseNumber("00SI0.000W0.000UL", out v, out u, out e), "DIS の形は DIA としては読まない");
        }

        // 50 µL（1.03 mm）で範囲に入る条件：補充 20 µL/min、送液 1 µL/min・1.5 s
        internal const string Csv50uLOk =
            SequenceHarness.Header + "\n" +
            "0.001,0.02,1500,2.30,2,0.5,200,1,50,5000,12,5,5\n";

        [Test]
        public static void 選んだシリンジ50uLで_DIAを送って読み返し_VOLはUL固定で容量_流量はUM()
        {
            var pump = new FakePump { VolumeUnits = "ML" };   // 開始前は mL に固定されていた、という想定
            SequenceRun run = SequenceHarness.Run(Csv50uLOk, pump,
                beforeStart: f => Assert.True(f.SelectSyringe("Hamilton_50uL"), "選択"));

            var expected = new List<string>();
            expected.AddRange(LegacyBehaviorTests.LegacyStartupCommands());   // 起動時は今と同じ DIA 5
            expected.AddRange(new[]
            {
                "PUMP STP", "PUMP VOL",                 // 元の単位の確認
                "PUMP DIA 1.03", "PUMP DIA",            // 内径を送って読み返す
                "PUMP VOL UL", "PUMP VOL",              // 単位を µL に固定して読み返す
                "PUMP STP", "PUMP CLD WDR", "PUMP VOL 50",
                "PUMP DIR WDR", "VALVE 2", "PUMP RAT 20 UM", "PUMP RUN", "PUMP STP", "PUMP STP",
                "AO Dev4/ao0 0.5", "AO Dev4/ao1 1.15", "DO Dev4/port0/line0 Low",
                "PUMP CLD INF", "PUMP DIR INF", "VALVE 5", "PUMP RAT 20 UM", "PUMP RUN", "PUMP STP", "PUMP STP",
                "PUMP RAT 1 UM", "PUMP RUN", "PUMP STP",
                "AO Dev4/ao1 0", "DO Dev4/port0/line0 High", "AO Dev4/ao0 0",
            });
            expected.AddRange(LegacyBehaviorTests.LegacyShutdownCommands());
            expected.AddRange(new[] { "PUMP STP", "PUMP DIA 5", "PUMP VOL ML" });   // 起動時の状態に戻す

            Assert.Sequence(expected, run.Commands, "命令列");
            Assert.True(run.Log.Contains("Syringe diameter set and confirmed: DIA 1.03 mm"), "読み返しのログ");
            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる");

            // 記録：カメラの命令と条件の記録にシリンジ名と内径が入る
            Assert.True(run.Camera.ReceivedJson.All(j => j.Contains("\"syringeName\": \"Hamilton_50uL\"") &&
                                                          j.Contains("\"syringeDiameterMm\": 1.03")), "カメラの命令のメタデータ");
            string record = File.ReadAllLines(Directory.GetFiles(AppPaths.EsiLogDirectory, "conditions_*.jsonl").Single()).Single();
            Assert.True(record.Contains("\"syringeName\":\"Hamilton_50uL\"") && record.Contains("\"syringeDiameterMm\":1.03"),
                "条件の記録：" + record);
        }

        [Test]
        public static void 選んだシリンジ1000uLではDIA_4_61を送る()
        {
            var pump = new FakePump();
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv, pump,
                beforeStart: f => f.SelectSyringe("Hamilton_1000uL"));
            Assert.True(run.Commands.Contains("PUMP DIA 4.61"), "DIA 4.61");
            Assert.True(run.Commands.Contains("PUMP VOL 1000"), "VOL 1000（µL）");
            Assert.True(run.Commands.Contains("PUMP RAT 50 UM"), "補充 50 µL/min を UM で");
            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる");
        }

        [Test]
        public static void 内径の読み返しが一致しなければ開始しない()
        {
            var pump = new FakePump { DiameterReadbackOffset = 0.01 };
            SequenceRun run = SequenceHarness.Run(Csv50uLOk, pump,
                beforeStart: f => f.SelectSyringe("Hamilton_50uL"));
            Assert.True(run.Log.Contains("does not match"), "不一致のログ");
            Assert.True(!run.Commands.Contains("PUMP CLD WDR"), "補充に進まない");
            Assert.True(!run.Commands.Any(c => c.StartsWith("DO Dev4/port0/line0 Low")), "HV をオンにしない");
            Assert.Equal("PUMP DIA 5", run.Commands[run.Commands.Count - 1], "最後に DIA 5 に戻す");
        }

        [Test]
        public static void 補充量が容量の90パーセントを超えるCSVでは開始しない()
        {
            // 送液 10 µL/min × 300 s = 50 µL > 45 µL（50 µL の 90%）
            string csv = SequenceHarness.Header + "\n" + "0.01,0.02,300000,2.30,2,0.5,0,60,50,5000,12,5,5\n";
            SequenceRun run = SequenceHarness.Run(csv, new FakePump(), beforeStart: f => f.SelectSyringe("Hamilton_50uL"));
            Assert.True(run.Log.Contains("Pre-start check failed") && run.Log.Contains("90%"), "検査のログ");
            Assert.True(run.Log.Contains("Sequence not started."), "開始しない");
            Assert.True(!run.Commands.Contains("PUMP DIA 1.03"), "ポンプの設定にも進まない");
            Assert.True(!run.Commands.Contains("PUMP CLD WDR"), "補充しない");
        }

        [Test]
        public static void 流量が範囲外のCSVでは開始しない()
        {
            // 補充 50 µL/min は 1.03 mm の上限 42.5 µL/min を超える（既存の CSV の補充の速さ）
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv, new FakePump(),
                beforeStart: f => f.SelectSyringe("Hamilton_50uL"));
            Assert.True(run.Log.Contains("補充の流量 50 µL/min") && run.Log.Contains("上限"), "検査のログ");
            Assert.True(!run.Commands.Contains("PUMP CLD WDR"), "補充しない");
        }
    }
}
