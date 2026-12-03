using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace ESIcontrol.Tests
{
    /// <summary>ポンプ・バルブ・DAQ（HV・MFC）へ送った命令を、送った順に記録する。</summary>
    internal static class DeviceLog
    {
        private static readonly object Lock = new object();
        private static readonly List<string> Entries = new List<string>();

        public static void Add(string entry)
        {
            lock (Lock) Entries.Add(entry);
        }

        public static void Clear()
        {
            lock (Lock) Entries.Clear();
        }

        public static List<string> Snapshot()
        {
            lock (Lock) return Entries.ToList();
        }
    }

    /// <summary>
    /// NE-1000 のダミー。命令は実機と同じ文字列（PumpCommandText）で "PUMP ..." として記録する。
    /// 問い合わせの返答は Responses で決める（未登録なら停止中の空の返答）。
    /// </summary>
    internal class FakePump : IPumpCommands
    {
        /// <summary>問い合わせ命令 → 返答（実機の返答の形：番地 00、状態 S）。</summary>
        public readonly Dictionary<string, Func<string>> Responses = new Dictionary<string, Func<string>>();

        public double DiameterMm = double.NaN;
        public string VolumeUnits = "UL";
        public double VolumeValue = 10.0;
        /// <summary>DIA の読み返しをわざとずらす（読み返しの検査のテスト用）。</summary>
        public double DiameterReadbackOffset = 0.0;

        public FakePump()
        {
            Responses["DIS"] = () => "00SI0.000W0.000" + VolumeUnits;
            Responses["DIA"] = () => "00S" + (DiameterMm + DiameterReadbackOffset).ToString("0.000",
                System.Globalization.CultureInfo.InvariantCulture) + "";
            Responses["VOL"] = () => "00S" + VolumeValue.ToString("0.000",
                System.Globalization.CultureInfo.InvariantCulture) + VolumeUnits + "";
        }

        protected void Send(string command)
        {
            DeviceLog.Add("PUMP " + command);
        }

        protected string SendAndRead(string command)
        {
            Send(command);
            Func<string> r;
            return Responses.TryGetValue(command, out r) ? r() : "00S";
        }

        public void SetRate(double valueMlMin, string Unit) { Send(PumpCommandText.Rate(valueMlMin, Unit)); }
        public void Run() { Send(PumpCommandText.Run); }
        public void SetVolumeMl(double volumeMl) { VolumeValue = volumeMl; Send(PumpCommandText.Volume(volumeMl)); }
        public void SetVolumeUl(double volumeUl) { VolumeValue = volumeUl; Send(PumpCommandText.Volume(volumeUl)); }
        public virtual void SetVolumeUnits(string units) { VolumeUnits = units; Send(PumpCommandText.VolumeUnits(units)); }
        public string QueryDiameter() { return SendAndRead(PumpCommandText.QueryDiameter); }
        public string QueryVolume() { return SendAndRead(PumpCommandText.QueryVolume); }
        public void ClearWithdrawDispensed() { Send(PumpCommandText.ClearWithdraw); }
        public void ClearInfuseDispensed() { Send(PumpCommandText.ClearInfuse); }
        public void Stop() { Send(PumpCommandText.Stop); }
        public void Diameter(double valueMM) { DiameterMm = valueMM; Send(PumpCommandText.Diameter(valueMM)); }
        public void SetDirectionWithdraw() { Send(PumpCommandText.DirectionWithdraw); }
        public void SetDirectionInfuse() { Send(PumpCommandText.DirectionInfuse); }
        public string GetVersion() { return SendAndRead(PumpCommandText.QueryDispensed); }

        public PumpController.DispensedVolume GetDispensed()
        {
            SendAndRead(PumpCommandText.QueryDispensed);
            return new PumpController.DispensedVolume { InfuseMl = 0, WithdrawMl = 0, Units = "ML", Raw = "" };
        }

        public void Dispose() { }
    }

    internal sealed class FakeValve : IValveCommands
    {
        public void Change(int position) { DeviceLog.Add("VALVE " + position); }
        public void Dispose() { }
    }

    internal enum ServiceMode { Done, Error, NoResponse }

    /// <summary>
    /// cameraControl / DmaCpcWatcherGui の代わり。命令ファイルを受け取り、done か error へ移すだけ。
    /// </summary>
    internal sealed class FakeFileService : IDisposable
    {
        private readonly string _incoming;
        private readonly string _done;
        private readonly string _error;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Task _loop;
        public ServiceMode Mode;
        public readonly List<string> Received = new List<string>();
        public readonly List<string> ReceivedJson = new List<string>();

        public FakeFileService(string incoming, ServiceMode mode)
        {
            _incoming = incoming;
            string baseDir = Directory.GetParent(incoming).FullName;
            _done = Path.Combine(baseDir, "done");
            _error = Path.Combine(baseDir, "error");
            Directory.CreateDirectory(_incoming);
            Directory.CreateDirectory(_done);
            Directory.CreateDirectory(_error);
            Mode = mode;
            _loop = Task.Run(() => LoopAsync(_cts.Token));
        }

        private async Task LoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                foreach (string f in Directory.GetFiles(_incoming, "*.json"))
                {
                    string name = Path.GetFileName(f);
                    if (name.StartsWith("tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Mode == ServiceMode.NoResponse) continue;
                    try
                    {
                        string json = File.ReadAllText(f);
                        string target = Path.Combine(Mode == ServiceMode.Done ? _done : _error, name);
                        File.Move(f, target);
                        lock (Received)
                        {
                            Received.Add(Path.GetFileNameWithoutExtension(name));
                            ReceivedJson.Add(json);
                        }
                    }
                    catch (IOException) { }
                }
                try { await Task.Delay(50, token); } catch (TaskCanceledException) { }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _loop.Wait(2000); } catch { }
        }
    }

    /// <summary>MainForm を機器なしで起動し、シーケンスを最後まで走らせる。</summary>
    internal sealed class SequenceRun
    {
        public List<string> Commands;
        public string Log;
        public FakeFileService Camera;
        public FakeFileService Dma;
        public MainForm Form;
    }

    internal static class SequenceHarness
    {
        public static string Root => Environment.GetEnvironmentVariable("ESI_SUITE_ROOT");

        public static void ResetRoot()
        {
            foreach (string sub in new[] { "Camera", "DMA", "Config", "Logs", "Data" })
            {
                string p = Path.Combine(Root, sub);
                if (Directory.Exists(p)) Directory.Delete(p, true);
            }
            AppPaths.EnsureDirectories();
        }

        /// <summary>
        /// csv を Config/conditions.csv に置き、MainForm を作ってシーケンスを 1 回走らせる。
        /// beforeStart で画面の設定（シリンジの選択など）を変えられる。
        /// </summary>
        public static SequenceRun Run(
            string csv,
            FakePump pump = null,
            ServiceMode cameraMode = ServiceMode.Done,
            ServiceMode dmaMode = ServiceMode.Done,
            Action<MainForm> beforeStart = null,
            Action<string> cameraStatus = null,
            TimeSpan? timeout = null)
        {
            ResetRoot();
            File.WriteAllText(AppPaths.ConditionsCsv, csv);
            DeviceLog.Clear();

            pump = pump ?? new FakePump();
            var run = new SequenceRun
            {
                Camera = new FakeFileService(AppPaths.CameraCommands, cameraMode),
                Dma = new FakeFileService(AppPaths.DmaIncoming, dmaMode)
            };
            cameraStatus?.Invoke(Path.Combine(Root, "Camera", "status.json"));

            try
            {
                run.Form = new MainForm(new DeviceOverrides { Pump = pump, Valve = new FakeValve() });
                beforeStart?.Invoke(run.Form);
                Task t = run.Form.RunSequenceAsync();
                if (!t.Wait(timeout ?? TimeSpan.FromSeconds(120)))
                    throw new TimeoutException("シーケンスが時間内に終わらない");
                t.GetAwaiter().GetResult();
            }
            finally
            {
                run.Camera.Dispose();
                run.Dma.Dispose();
            }

            run.Commands = DeviceLog.Snapshot();
            // 画面のログ（txtLog）はハンドルがないと追記されないので、同じ内容のログファイルを読む。
            run.Log = File.ReadAllText(GetPrivateField<string>(run.Form, "_logFilePath"));
            return run;
        }

        public static T GetPrivateField<T>(object obj, string name)
        {
            FieldInfo f = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new MissingFieldException(obj.GetType().Name, name);
            return (T)f.GetValue(obj);
        }

        public const string Header =
            "flowInfuseMlMin,flowWithdrawMlMin,timeInfuseMs,hvKv,withdrawPosition,flowRateGas,timeInfuseOffset," +
            "cameraIntervalSec,startHv,stopHv,pointsPerDecade,dwellTimeSec,settlingTimeSec";
    }
}
