using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ESIcontrol
{
    /// <summary>
    /// 各条件の記録。Logs/ESIcontrol/conditions_&lt;実験ID&gt;.jsonl に、1 条件 1 行の JSON で追記する。
    /// 使ったシリンジ、先押し、カメラの結果など、ログを読まなくても後で条件と結び付けられるようにする。
    /// 機器への命令には関係しない（記録のファイルが増えるだけ）。
    /// </summary>
    internal sealed class ConditionRecordWriter
    {
        private static readonly object FileLock = new object();
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = false };

        public ConditionRecordWriter(string directory, string experimentId)
        {
            Directory.CreateDirectory(directory);
            Path = System.IO.Path.Combine(directory, "conditions_" + experimentId + ".jsonl");
        }

        public string Path { get; }

        public void Write(IDictionary<string, object> record)
        {
            string line = JsonSerializer.Serialize(record, Options);
            lock (FileLock)
                File.AppendAllText(Path, line + Environment.NewLine, new UTF8Encoding(false));
        }
    }
}
