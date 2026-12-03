using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ESIcontrol
{
    public class CameraRecordEvent
    {
        private readonly string _commandsDir;
        private readonly string _doneDir;
        private readonly string _errorDir;
        private readonly object _commandLock = new object();
        private readonly List<string> _publishedCommandIds = new List<string>();
        private string _publicationError;

        private readonly object _lifecycleLock = new object();
        private bool _running;
        private CancellationTokenSource _cts;
        private Task _workerTask;

        public event Action<string> OnLog;

        public bool IsRunning => _running;

        /// <summary>記録間隔[ms]。Start() 前に設定すれば次回開始から反映される。</summary>
        public int IntervalMs { get; set; }
        public string ExperimentId { get; set; }
        public string ConditionId { get; set; }

        /// <summary>使ったシリンジ（記録用。cameraControl は命令を capture.json にそのまま残す）。</summary>
        public string SyringeName { get; set; }
        public double? SyringeDiameterMm { get; set; }

        public CameraRecordEvent(string commandsDir, int intervalMs = 60000)
        {
            _commandsDir = commandsDir;
            string baseDir = Directory.GetParent(_commandsDir)?.FullName
                ?? throw new ArgumentException("commandsDir must have a parent directory.", nameof(commandsDir));
            _doneDir = Path.Combine(baseDir, "done");
            _errorDir = Path.Combine(baseDir, "error");
            IntervalMs = intervalMs;

            Directory.CreateDirectory(_commandsDir);
            Directory.CreateDirectory(_doneDir);
            Directory.CreateDirectory(_errorDir);
        }

        public void Start()
        {
            lock (_lifecycleLock)
            {
                if (_running) return;
                if (IntervalMs <= 0)
                    throw new InvalidOperationException("Camera interval must be positive.");

                _cts = new CancellationTokenSource();
                _running = true;
                lock (_commandLock)
                {
                    _publishedCommandIds.Clear();
                    _publicationError = null;
                }
                _workerTask = Task.Run(() => PeriodicCameraAsync(_cts.Token));
            }

            OnLog?.Invoke("Camera periodic recording started.");
        }

        public async Task StopAsync()
        {
            CancellationTokenSource cts;
            Task worker;

            lock (_lifecycleLock)
            {
                if (!_running) return;
                _running = false;

                cts = _cts;
                worker = _workerTask;
                _cts = null;
                _workerTask = null;
            }

            try
            {
                cts?.Cancel();
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"Camera stop cancel failed: {ex.Message}");
            }

            if (worker != null)
            {
                try
                {
                    await worker.ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                }
                catch (Exception ex)
                {
                    OnLog?.Invoke($"Camera worker stopped with error: {ex.Message}");
                }
            }

            cts?.Dispose();

            OnLog?.Invoke("Camera periodic recording stopped.");
        }

        public void EnqueueRecordNow()
        {
            try
            {
                EnqueueCameraRecordCommand();
                OnLog?.Invoke("Camera record command queued.");
            }
            catch (Exception ex)
            {
                lock (_commandLock) _publicationError = ex.Message;
                OnLog?.Invoke($"Failed to queue camera record command: {ex.Message}");
            }
        }

        public async Task WaitForPublishedCommandsAsync(TimeSpan timeout, CancellationToken token)
        {
            string[] ids;
            string publicationError;
            lock (_commandLock)
            {
                ids = _publishedCommandIds.ToArray();
                publicationError = _publicationError;
            }
            if (publicationError != null)
                throw new InvalidOperationException("Camera command publication failed: " + publicationError);

            DateTime deadline = DateTime.UtcNow + timeout;
            foreach (string id in ids)
            {
                string done = Path.Combine(_doneDir, id + ".json");
                string error = Path.Combine(_errorDir, id + ".json");

                while (!File.Exists(done))
                {
                    token.ThrowIfCancellationRequested();
                    if (File.Exists(error))
                        throw new InvalidOperationException("Camera command failed: " + id);
                    if (DateTime.UtcNow >= deadline)
                        throw new TimeoutException("Timed out waiting for camera command: " + id);
                    await Task.Delay(200, token).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// CameraFailurePolicy=Continue 用。WaitForPublishedCommandsAsync と同じ待ち方（全体で timeout）だが、
        /// 失敗・時間切れ・命令ファイルの書き込み失敗を例外にせず、結果として返す。中止（token）だけは例外。
        /// </summary>
        public async Task<CameraOutcome> CollectOutcomeAsync(TimeSpan timeout, CancellationToken token)
        {
            string[] ids;
            var outcome = new CameraOutcome();
            lock (_commandLock)
            {
                ids = _publishedCommandIds.ToArray();
                outcome.PublicationError = _publicationError;
            }
            outcome.PublishedCount = ids.Length;

            var pending = new List<string>(ids);
            DateTime deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                foreach (string id in pending.ToArray())
                {
                    if (File.Exists(Path.Combine(_doneDir, id + ".json")))
                        pending.Remove(id);
                    else if (File.Exists(Path.Combine(_errorDir, id + ".json")))
                    {
                        pending.Remove(id);
                        outcome.FailedIds.Add(id);
                    }
                }
                if (pending.Count == 0) break;
                if (DateTime.UtcNow >= deadline)
                {
                    outcome.TimedOutIds.AddRange(pending);
                    break;
                }
                await Task.Delay(200, token).ConfigureAwait(false);
            }
            return outcome;
        }

        private void EnqueueCameraRecordCommand()
        {
            string id = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" +
                Guid.NewGuid().ToString("N").Substring(0, 8);

            string tmp = Path.Combine(_commandsDir, $"tmp_{id}.json");
            string dst = Path.Combine(_commandsDir, $"{id}.json");

            var cmd = new
            {
                id = id,
                type = "record",
                priority = 0,
                experimentId = ExperimentId,
                conditionId = ConditionId,
                syringeName = SyringeName,
                syringeDiameterMm = SyringeDiameterMm,
                requestedAt = DateTimeOffset.Now.ToString("O")
            };

            var options = new JsonSerializerOptions
            {
                WriteIndented = true
            };

            File.WriteAllText(tmp, JsonSerializer.Serialize(cmd, options));
            File.Move(tmp, dst);
            lock (_commandLock) _publishedCommandIds.Add(id);
        }

        private async Task PeriodicCameraAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    EnqueueCameraRecordCommand();
                    OnLog?.Invoke("Periodic camera record command queued.");
                }
                catch (Exception ex)
                {
                    lock (_commandLock) _publicationError = ex.Message;
                    OnLog?.Invoke($"Failed to queue periodic camera command: {ex.Message}");
                }

                try
                {
                    await Task.Delay(IntervalMs, token).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }
    }
}
