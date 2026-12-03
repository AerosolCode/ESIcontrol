using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ESIcontrol.Tests
{
    /// <summary>タスク 4：カメラが失敗したときの方針（Stop／Continue）。</summary>
    internal static class CameraPolicyTests
    {
        private static string[] Records() =>
            File.ReadAllLines(Directory.GetFiles(AppPaths.EsiLogDirectory, "conditions_*.jsonl").Single());

        [Test]
        public static void 既定はStop_カメラが失敗すると今と同じく止まる()
        {
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv, cameraMode: ServiceMode.Error);
            Assert.Equal(CameraFailurePolicy.Stop, run.Form.CameraPolicy, "既定");
            Assert.True(run.Log.Contains("Camera command failed"), "失敗のログ");
            Assert.True(!run.Commands.Contains("VALVE 3"), "2 つ目の条件に進まない");
            Assert.True(!run.Log.Contains("HV=2.100"), "2 つ目の条件を始めない");

            // 終わりは今と同じ安全停止（HV・MFC・ポンプ）
            List<string> shutdown = LegacyBehaviorTests.LegacyShutdownCommands();
            Assert.Sequence(shutdown, run.Commands.Skip(run.Commands.Count - shutdown.Count).ToList(), "安全停止");
        }

        [Test]
        public static void Continueではカメラが失敗しても最後まで進み_ポンプとHVの命令は今と同じ()
        {
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv, cameraMode: ServiceMode.Error,
                beforeStart: f => f.CameraPolicy = CameraFailurePolicy.Continue);

            var expected = new List<string>();
            expected.AddRange(LegacyBehaviorTests.LegacyStartupCommands());
            expected.AddRange(LegacyBehaviorTests.LegacyConditionCommands(2.30, 0.5, 2, "0.05", "0.001"));
            expected.AddRange(LegacyBehaviorTests.LegacyConditionCommands(2.10, 0.0, 3, "0.05", "0.002"));
            expected.AddRange(LegacyBehaviorTests.LegacyShutdownCommands());
            Assert.Sequence(expected, run.Commands, "命令列（ポンプ・バルブ・HV・MFC）");
            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる");
            Assert.True(run.Log.Contains("WARNING: camera failed in this condition; continuing"), "警告のログ");

            string[] records = Records();
            Assert.Equal(2, records.Length, "条件の記録の行数");
            foreach (string r in records)
            {
                Assert.True(r.Contains("\"cameraResult\":\"\\u30AB\\u30E1\\u30E9\\u5931\\u6557\"") ||
                            r.Contains("\"cameraResult\":\"カメラ失敗\""), "カメラ失敗の記録：" + r);
                Assert.True(r.Contains("\"cameraFailurePolicy\":\"Continue\""), "方針の記録");
                Assert.True(!r.Contains("\"cameraFailedCommandIds\":[]"), "失敗した命令の ID：" + r);
            }
        }

        [Test]
        public static void Continueでカメラが成功すればokと記録()
        {
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv,
                beforeStart: f => f.CameraPolicy = CameraFailurePolicy.Continue);
            Assert.True(run.Log.Contains("Sequence finished."), "最後まで終わる");
            Assert.True(!run.Log.Contains("WARNING: camera"), "警告なし");
            Assert.True(Records().All(r => r.Contains("\"cameraResult\":\"ok\"") && r.Contains("\"cameraFailedCommandIds\":[]")),
                "ok の記録");
        }

        [Test]
        public static void 条件の前にstatus_jsonがerrorなら警告する()
        {
            SequenceRun run = SequenceHarness.Run(LegacyBehaviorTests.ShortCsv,
                cameraStatus: p => File.WriteAllText(p, "{ \"state\": \"error\", \"last_error\": \"camera busy\" }"));
            Assert.True(run.Log.Contains("WARNING: camera status is error before this condition: camera busy"), "警告のログ");
            Assert.True(Records().All(r => r.Contains("\"cameraStateBefore\":\"error\"")), "記録");
            Assert.True(run.Log.Contains("Sequence finished."), "警告だけで止めない（カメラの命令は成功）");
        }

        [Test]
        public static void 結果の集計_返事がない命令は時間切れとして返す()
        {
            string root = Path.Combine(Path.GetTempPath(), "cam_" + Guid.NewGuid().ToString("N"));
            var cam = new CameraRecordEvent(Path.Combine(root, "commands"), 60000);
            cam.Start();                                  // すぐに 1 件出る
            Thread.Sleep(300);
            cam.StopAsync().GetAwaiter().GetResult();

            CameraOutcome o = cam.CollectOutcomeAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert.Equal(1, o.PublishedCount, "出した命令");
            Assert.Equal(1, o.TimedOutIds.Count, "時間切れ");
            Assert.True(!o.Ok, "失敗扱い");

            // done に移れば成功
            string id = o.TimedOutIds[0];
            File.Move(Path.Combine(root, "commands", id + ".json"), Path.Combine(root, "done", id + ".json"));
            o = cam.CollectOutcomeAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(o.Ok, "成功");
            Directory.Delete(root, true);
        }
    }
}
