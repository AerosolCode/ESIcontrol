using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ESIcontrol.Tests
{
    /// <summary>
    /// 新しい設定・列がないときに、変更前（GitHub main 6f4b405）と同じ命令列になることの確認。
    /// 期待値は変更前の MainForm.cs / PumpController.cs を読んで書き起こしたもの（行番号はコメント）。
    /// </summary>
    internal static class LegacyBehaviorTests
    {
        // 変更前の ConditionPoint のコンストラクタ（MainForm.cs 897〜902 行）をそのまま写したもの。
        private static void LegacyFormula(double qInf, double qWd, int tInf, int offset,
            out int tWd, out double vInf, out double vWd)
        {
            tWd = (int)(tInf * qInf / qWd * 1.00) + offset;
            vInf = qInf * tInf / 60000.0 + qWd * offset / 60000.0;
            vWd = qWd * (double)tWd / 60000.0;
        }

        [Test]
        public static void 命令文字列の書式が変更前と同じ()
        {
            double[] values = { 0.001, 0.0015, 0.002, 0.003, 0.005, 0.01, 0.05, 0.5, 1.0, 1.25, 10.0, 0.0001 };
            foreach (double v in values)
            {
                // 変更前の PumpController.cs 71・75・86・106 行の書式
                Assert.Equal(string.Format("RAT {0:0.###} MM", v), PumpCommandText.Rate(v, "MM"), "RAT MM " + v);
                Assert.Equal(string.Format("RAT {0:0.###} UM", v * 1000), PumpCommandText.Rate(v, "UM"), "RAT UM " + v);
                Assert.Equal(string.Format("VOL {0:0.###}", v), PumpCommandText.Volume(v), "VOL " + v);
                Assert.Equal(string.Format("DIA {0:0.###}", v), PumpCommandText.Diameter(v), "DIA " + v);
            }
            Assert.Equal("DIA 5", PumpCommandText.Diameter(5.0), "既定の内径");
            Assert.Equal("VOL 10", PumpCommandText.Volume(10.0), "既定の VOL");
            // 参考：1.5 µL/min は MM 単位では 0.002 に丸められる（変更前からの動き）
            Assert.Equal("RAT 0.002 MM", PumpCommandText.Rate(0.0015, "MM"), "1.5 µL/min の丸め");
        }

        [Test]
        public static void 既存CSV_40cと43aの読み込み結果が変更前の計算と同じ()
        {
            foreach (string name in new[] { "sample_40c.csv", "sample_43a.csv" })
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", name);
                var log = new List<string>();
                List<ConditionPoint> list = MainForm.LoadConditionsFromCsv(path, log.Add);
                Assert.Equal(0, log.Count, name + " の読み込みエラー（" + string.Join(" / ", log) + "）");
                string[] rows = File.ReadAllLines(path).Skip(1).Where(l => l.Trim().Length > 0).ToArray();
                Assert.Equal(rows.Length, list.Count, name + " の条件数");

                for (int i = 0; i < rows.Length; i++)
                {
                    string[] f = rows[i].Split(',');
                    double qInf = double.Parse(f[0]), qWd = double.Parse(f[1]);
                    int tInf = int.Parse(f[2]), offset = int.Parse(f[6]);
                    LegacyFormula(qInf, qWd, tInf, offset, out int tWd, out double vInf, out double vWd);

                    ConditionPoint c = list[i];
                    Assert.Equal(tWd, c.TimeWithdrawMs, $"{name} {i + 1} 行目 TimeWithdrawMs");
                    Assert.Equal(offset, c.TimeInfuseOffsetMs, $"{name} {i + 1} 行目 TimeInfuseOffsetMs");
                    Assert.Equal(vInf, c.InfuseVolumeMl, $"{name} {i + 1} 行目 InfuseVolumeMl");
                    Assert.Equal(vWd, c.WithdrawVolumeMl, $"{name} {i + 1} 行目 WithdrawVolumeMl");
                    Assert.Equal(qWd, c.FlowRateWithdrawMlMin, $"{name} {i + 1} 行目 補充の速さ");
                }
            }

            // 40c の 1 行目の値を手計算でも確認：補充 = 420000×0.001/0.05 + 4800 = 13200 ms
            List<ConditionPoint> c40 = MainForm.LoadConditionsFromCsv(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "sample_40c.csv"), s => { });
            Assert.Equal(13200, c40[0].TimeWithdrawMs, "40c 補充時間");
            Assert.Near(0.011, c40[0].InfuseVolumeMl, 1e-12, "40c 補充量（送液 7 µL + 先押し 4 µL）");
        }

        /// <summary>変更前のコードを読んで書き起こした、1 条件分の命令列。</summary>
        internal static List<string> LegacyConditionCommands(double hvKv, double gasLpm, int withdrawPos,
            string withdrawRate, string infuseRate)
        {
            string hvAo = (hvKv / 2.0).ToString("0.####");          // HvController: 10 V → 20 kV
            string gasAo = gasLpm.ToString("0.####");                // MfcController: 1 V / LPM
            return new List<string>
            {
                // MainForm.cs 433〜447 行：初期化と補充
                "PUMP STP", "PUMP CLD WDR", "PUMP VOL 10",
                "PUMP DIR WDR", "VALVE " + withdrawPos, "PUMP RAT " + withdrawRate + " MM", "PUMP RUN",
                "PUMP STP", "PUMP STP",
                // 449〜454 行：MFC と HV
                "AO Dev4/ao0 " + gasAo,
                "AO Dev4/ao1 " + hvAo, "DO Dev4/port0/line0 Low",
                // 456〜465 行：先押し（補充の速さで timeInfuseOffset だけ）
                "PUMP CLD INF", "PUMP DIR INF", "VALVE 5", "PUMP RAT " + withdrawRate + " MM", "PUMP RUN",
                "PUMP STP", "PUMP STP",
                // 236〜272 行：送液の窓
                "PUMP RAT " + infuseRate + " MM", "PUMP RUN", "PUMP STP",
                // 476〜480 行：条件の終わり
                "AO Dev4/ao1 0", "DO Dev4/port0/line0 High",
                "AO Dev4/ao0 0",
            };
        }

        internal static List<string> LegacyStartupCommands()
        {
            return new List<string>
            {
                "AO Dev4/ao1 0", "DO Dev4/port0/line0 High",   // HvController.Initialize
                "AO Dev4/ao0 0",                               // MfcController.Initialize
                "PUMP DIA 5", "PUMP DIS",                      // 85・87 行
            };
        }

        internal static List<string> LegacyShutdownCommands()
        {
            return new List<string>
            {
                "AO Dev4/ao1 0", "DO Dev4/port0/line0 High",   // SafeStop: HV
                "AO Dev4/ao0 0",                               // SafeStop: MFC
                "PUMP STP",                                    // SafeStop: ポンプ
            };
        }

        internal const string ShortCsv =
            SequenceHarness.Header + "\n" +
            "0.001,0.05,1500,2.30,2,0.5,200,1,50,5000,12,5,5\n" +
            "0.002,0.05,1500,2.10,3,0.0,0,1,50,5000,12,5,5\n";

        [Test]
        public static void 既定の設定と既存の列だけのCSVで命令列が変更前と同じ()
        {
            SequenceRun run = SequenceHarness.Run(ShortCsv);

            var expected = new List<string>();
            expected.AddRange(LegacyStartupCommands());
            expected.AddRange(LegacyConditionCommands(2.30, 0.5, 2, "0.05", "0.001"));
            expected.AddRange(LegacyConditionCommands(2.10, 0.0, 3, "0.05", "0.002"));
            expected.AddRange(LegacyShutdownCommands());

            Assert.Sequence(expected, run.Commands, "命令列");
            Assert.True(run.Log.Contains("Sequence finished."), "シーケンスが最後まで終わる");
            Assert.True(run.Camera.Received.Count >= 2, "カメラの命令が出ている");
        }
    }
}
