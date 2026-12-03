using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ESIcontrol.Tests
{
    /// <summary>タスク 2：先押しを量と速さで指定する。</summary>
    internal static class PushTests
    {
        [Test]
        public static void 先押し4uL_50uLmin_は4_8秒_補充も同じ量で計算()
        {
            // 40c と同じ送液（1 µL/min × 420 s）、補充 50 µL/min、先押し 4 µL・50 µL/min
            var c = new ConditionPoint(0.001, 0.05, 420000, 2.30, 2, 0.5, 0);
            c.ApplyPushVolumeAndRate(4.0, 50.0);
            Assert.Equal(4800, c.TimeInfuseOffsetMs, "押す時間 = 4 ÷ 50 × 60000");
            Assert.Equal(true, c.PushByVolume, "量で指定");
            Assert.Near(0.004, c.PushVolumeMl, 1e-12, "押す量");
            Assert.Near(0.05, c.PushRateMlMin, 1e-12, "押す速さ");
            // 補充 = 送液 7 µL ÷ 50 µL/min（8400 ms）＋ 先押し 4 µL ÷ 50 µL/min（4800 ms）
            Assert.Equal(13200, c.TimeWithdrawMs, "補充時間");
            Assert.Near(0.011, c.InfuseVolumeMl, 1e-12, "補充量（送液＋先押し）");
            Assert.Near(0.011, c.WithdrawVolumeMl, 1e-12, "吸う量");

            // 変更前の 40c（timeInfuseOffset 4800 ms を補充の速さ 50 µL/min で押す）と同じ数値になる
            var legacy = new ConditionPoint(0.001, 0.05, 420000, 2.30, 2, 0.5, 4800);
            Assert.Equal(legacy.TimeWithdrawMs, c.TimeWithdrawMs, "40c と同じ補充時間");
            Assert.Near(legacy.InfuseVolumeMl, c.InfuseVolumeMl, 1e-12, "40c と同じ補充量");
        }

        [Test]
        public static void 補充の速さが違っても先押しの量と時間は同じ()
        {
            var a = new ConditionPoint(0.001, 0.05, 60000, 2.3, 2, 0.5, 0);
            var b = new ConditionPoint(0.001, 0.02, 60000, 2.3, 2, 0.5, 0);
            a.ApplyPushVolumeAndRate(4.0, 20.0);
            b.ApplyPushVolumeAndRate(4.0, 20.0);
            Assert.Equal(12000, a.TimeInfuseOffsetMs, "a の押し時間");
            Assert.Equal(a.TimeInfuseOffsetMs, b.TimeInfuseOffsetMs, "押し時間は補充の速さによらない");
            Assert.Near(a.InfuseVolumeMl, b.InfuseVolumeMl, 1e-12, "補充量も同じ");
            Assert.Equal(3000 + 12000, b.TimeWithdrawMs, "b の補充時間 = 1 µL ÷ 20 + 4 µL ÷ 20");
        }

        [Test]
        public static void CSVの新しい列_2列そろったときだけ有効_片方だけはその行をエラー()
        {
            string path = Path.Combine(Path.GetTempPath(), "push_" + Guid.NewGuid().ToString("N") + ".csv");
            File.WriteAllText(path,
                SequenceHarness.Header + ",pushVolumeUl,pushRateUlMin\n" +
                "0.001,0.05,420000,2.30,2,0.5,4800,60,50,5000,12,5,5,4,50\n" +   // 量と速さ
                "0.001,0.05,420000,2.30,2,0.5,4800,60,50,5000,12,5,5,,\n" +      // 空＝今の動き
                "0.001,0.05,420000,2.30,2,0.5,4800,60,50,5000,12,5,5,4,\n" +     // 片方だけ → エラー
                "0.001,0.05,420000,2.30,2,0.5,4800,60,50,5000,12,5,5,4,0.0005\n"); // 送れない桁 → エラー
            var log = new List<string>();
            List<ConditionPoint> list = MainForm.LoadConditionsFromCsv(path, log.Add);
            File.Delete(path);

            Assert.Equal(2, list.Count, "読めた行");
            Assert.Equal(true, list[0].PushByVolume, "1 行目は量で指定");
            Assert.Equal(4800, list[0].TimeInfuseOffsetMs, "1 行目の押し時間");
            Assert.Equal(false, list[1].PushByVolume, "2 行目は今の動き");
            Assert.Equal(4800, list[1].TimeInfuseOffsetMs, "2 行目は timeInfuseOffset のまま");
            Assert.Equal(2, log.Count, "エラーの行数（" + string.Join(" / ", log) + "）");
            Assert.True(log[0].Contains("line 4") && log[0].Contains("together"), "片方だけのエラー");
            Assert.True(log[1].Contains("line 5"), "桁のエラー");
        }

        // 先押し 1 µL・40 µL/min（1.5 s）。補充 40 µL/min は 1.03 mm の上限 42.5 µL/min 以内。
        private const string PushCsv =
            SequenceHarness.Header + ",pushVolumeUl,pushRateUlMin\n" +
            "0.001,0.04,1500,2.30,2,0.5,0,1,50,5000,12,5,5,1,40\n";

        private static List<string> PushPart(List<string> commands)
        {
            int start = commands.IndexOf("PUMP CLD INF");
            int end = commands.IndexOf("PUMP RAT 1 UM", start);
            return commands.GetRange(start, end - start);
        }

        [Test]
        public static void 先押し_1mLと50uLで送る量と速さと時間が同じ()
        {
            SequenceRun r1000 = SequenceHarness.Run(PushCsv, new FakePump(), beforeStart: f => f.SelectSyringe("Hamilton_1000uL"));
            SequenceRun r50 = SequenceHarness.Run(PushCsv, new FakePump(), beforeStart: f => f.SelectSyringe("Hamilton_50uL"));

            Assert.True(r1000.Commands.Contains("PUMP DIA 4.61") && r50.Commands.Contains("PUMP DIA 1.03"), "内径はそれぞれ");
            var expected = new List<string>
            {
                "PUMP CLD INF", "PUMP DIR INF", "VALVE 5", "PUMP RAT 40 UM", "PUMP RUN", "PUMP STP", "PUMP STP",
            };
            Assert.Sequence(expected, PushPart(r1000.Commands), "1.0 mL の先押し");
            Assert.Sequence(expected, PushPart(r50.Commands), "50 µL の先押し");
            string line = "Infuse offset: syringe={0}, V=1 uL, rate=40 uL/min, t=1.500 s, from pushVolumeUl/pushRateUlMin, stopped by time";
            Assert.True(r1000.Log.Contains(string.Format(line, "Hamilton_1000uL")), "1.0 mL のログ");
            Assert.True(r50.Log.Contains(string.Format(line, "Hamilton_50uL")), "50 µL のログ");
        }

        [Test]
        public static void 先押しをVOLで止める方式()
        {
            SequenceRun run = SequenceHarness.Run(PushCsv, new FakePump(), beforeStart: f =>
            {
                f.SelectSyringe("Hamilton_50uL");
                f.PushStop = PushStopMode.Volume;
            });
            var expected = new List<string>
            {
                "PUMP CLD INF", "PUMP DIR INF", "VALVE 5",
                "PUMP VOL 1", "PUMP RAT 40 UM", "PUMP RUN",   // 1 µL でポンプが止まる
                "PUMP DIS",                                    // 押した量を読んでログへ
                "PUMP STP", "PUMP STP",
                "PUMP VOL 50",                                 // 送液に向けて容量に戻す
            };
            Assert.Sequence(expected, PushPart(run.Commands), "VOL 方式の先押し");
            Assert.True(run.Log.Contains("stopped by pump volume (VOL)"), "ログ");
            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる");
        }

        [Test]
        public static void VOLで止める方式はlegacyでは開始しない()
        {
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv, new FakePump(),
                beforeStart: f => f.PushStop = PushStopMode.Volume);
            Assert.True(run.Log.Contains("PushStopMode=Volume は legacy_5.0 では使えない"), "検査のログ");
            Assert.True(!run.Commands.Contains("PUMP CLD WDR"), "補充しない");
        }
    }
}
