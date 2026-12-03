using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ESIcontrol
{
    /// <summary>カメラが失敗したときの方針（App.config の CameraFailurePolicy）。</summary>
    public enum CameraFailurePolicy
    {
        /// <summary>既定・今の動き。カメラの命令が失敗・時間切れならシーケンス全体を止める。</summary>
        Stop,
        /// <summary>警告を出し、条件の記録に「カメラ失敗」と失敗した命令の ID を残して次の条件へ進む。</summary>
        Continue
    }

    /// <summary>1 条件ぶんのカメラの命令の結果（Continue のときに集める）。</summary>
    public sealed class CameraOutcome
    {
        public int PublishedCount { get; set; }
        public List<string> FailedIds { get; } = new List<string>();
        public List<string> TimedOutIds { get; } = new List<string>();
        /// <summary>命令ファイルを書けなかったときの理由（なければ null）。</summary>
        public string PublicationError { get; set; }

        public bool Ok => FailedIds.Count == 0 && TimedOutIds.Count == 0 && PublicationError == null;

        public string Describe()
        {
            var parts = new List<string> { $"published={PublishedCount}" };
            if (FailedIds.Count > 0) parts.Add("failed=" + string.Join(",", FailedIds));
            if (TimedOutIds.Count > 0) parts.Add("timedOut=" + string.Join(",", TimedOutIds));
            if (PublicationError != null) parts.Add("publicationError=" + PublicationError);
            return string.Join("; ", parts);
        }
    }

    /// <summary>cameraControl が書く Camera/status.json を読む（読むだけ。書かない）。</summary>
    internal static class CameraStatusFile
    {
        public static string DefaultPath =>
            Path.Combine(Directory.GetParent(AppPaths.CameraCommands).FullName, "status.json");

        /// <summary>state と last_error を読む。ファイルがない・読めないときは false。</summary>
        public static bool TryRead(string path, out string state, out string lastError)
        {
            state = null;
            lastError = null;
            try
            {
                if (!File.Exists(path)) return false;
                using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    JsonElement root = doc.RootElement;
                    if (root.TryGetProperty("state", out JsonElement s) && s.ValueKind == JsonValueKind.String)
                        state = s.GetString();
                    if (root.TryGetProperty("last_error", out JsonElement e) && e.ValueKind == JsonValueKind.String)
                        lastError = e.GetString();
                }
                return state != null;
            }
            catch (Exception)
            {
                return false;   // cameraControl が書き換え中など。警告の判断材料がないだけで、動きには影響しない
            }
        }
    }
}
