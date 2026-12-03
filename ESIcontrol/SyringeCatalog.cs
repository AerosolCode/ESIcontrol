using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace ESIcontrol
{
    /// <summary>登録したシリンジ 1 本分（syringes.json の 1 項目）。</summary>
    public sealed class SyringeDefinition
    {
        public string Name { get; set; }

        /// <summary>内径 [mm]。ポンプへ DIA で送る値。</summary>
        public double DiameterMm { get; set; }

        /// <summary>容量 [µL]。legacy では未設定（null）。</summary>
        public double? CapacityUl { get; set; }

        /// <summary>
        /// true なら従来の動き（起動時に DIA 5 を送るだけ、VOL 10、流量は mL/min で送る、開始前の検査なし）。
        /// </summary>
        public bool Legacy { get; set; }

        public override string ToString()
        {
            string cap = CapacityUl.HasValue
                ? CapacityUl.Value.ToString("0.###", CultureInfo.InvariantCulture) + " µL"
                : "容量未登録";
            return $"{Name}（内径 {DiameterMm.ToString("0.###", CultureInfo.InvariantCulture)} mm、{cap}）";
        }
    }

    /// <summary>
    /// シリンジの登録表。実行ファイルと同じフォルダーの syringes.json を読む。
    /// legacy_5.0（今の動き）は常に先頭に入り、既定で選ばれる。
    /// </summary>
    public static class SyringeCatalog
    {
        public const string FileName = "syringes.json";
        public const string LegacyName = "legacy_5.0";
        public const double LegacyDiameterMm = 5.0;

        // NE-1000 マニュアル 7.1 節：設定できる内径は 0.1〜50.0 mm
        public const double MinDiameterMm = 0.1;
        public const double MaxDiameterMm = 50.0;

        public static SyringeDefinition CreateLegacy()
        {
            return new SyringeDefinition
            {
                Name = LegacyName,
                DiameterMm = LegacyDiameterMm,
                CapacityUl = null,
                Legacy = true
            };
        }

        public static string DefaultPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

        /// <summary>
        /// 登録表を読む。ファイルがない・読めないときは legacy_5.0 だけを返す（今の動きのまま）。
        /// 不正な項目は飛ばし、理由を log に出す。
        /// </summary>
        public static List<SyringeDefinition> Load(string path, Action<string> log)
        {
            var list = new List<SyringeDefinition> { CreateLegacy() };
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { LegacyName };

            if (!File.Exists(path))
            {
                log?.Invoke("Syringe list not found (" + path + "); only " + LegacyName + " is available.");
                return list;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(File.ReadAllText(path),
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            }
            catch (Exception ex)
            {
                log?.Invoke("Syringe list could not be read: " + ex.Message + "; only " + LegacyName + " is available.");
                return list;
            }

            using (doc)
            {
                JsonElement items;
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("syringes", out items) ||
                    items.ValueKind != JsonValueKind.Array)
                {
                    log?.Invoke("Syringe list has no \"syringes\" array; only " + LegacyName + " is available.");
                    return list;
                }

                int index = 0;
                foreach (JsonElement item in items.EnumerateArray())
                {
                    index++;
                    try
                    {
                        SyringeDefinition s = ParseItem(item);
                        if (string.Equals(s.Name, LegacyName, StringComparison.OrdinalIgnoreCase))
                        {
                            // legacy_5.0 は今の動きを守るため、ファイルの内容では変えない。
                            continue;
                        }
                        if (!names.Add(s.Name))
                            throw new InvalidDataException("duplicate name: " + s.Name);
                        list.Add(s);
                    }
                    catch (Exception ex)
                    {
                        log?.Invoke($"Syringe list item {index} skipped: {ex.Message}");
                    }
                }
            }

            return list;
        }

        private static SyringeDefinition ParseItem(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("item is not an object");

            string name = GetString(item, "name");
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("name is empty");

            double diameter = GetDouble(item, "diameterMm")
                ?? throw new InvalidDataException("diameterMm is missing");
            double? capacity = GetDouble(item, "capacityUl");

            var s = new SyringeDefinition
            {
                Name = name.Trim(),
                DiameterMm = diameter,
                CapacityUl = capacity,
                Legacy = false
            };
            Validate(s);
            return s;
        }

        /// <summary>内径・容量がポンプに送れる値かを確かめる。だめなら例外。</summary>
        public static void Validate(SyringeDefinition s)
        {
            if (double.IsNaN(s.DiameterMm) || s.DiameterMm < MinDiameterMm || s.DiameterMm > MaxDiameterMm)
                throw new InvalidDataException(
                    $"diameterMm {s.DiameterMm} is outside {MinDiameterMm}–{MaxDiameterMm} mm (NE-1000 manual 7.1)");
            if (!PumpLimits.IsSendableNumber(s.DiameterMm))
                throw new InvalidDataException(
                    $"diameterMm {s.DiameterMm} cannot be sent exactly (max 4 digits, 3 decimals)");
            if (!s.Legacy)
            {
                if (!s.CapacityUl.HasValue || double.IsNaN(s.CapacityUl.Value) || s.CapacityUl.Value <= 0)
                    throw new InvalidDataException("capacityUl must be positive");
                if (!PumpLimits.IsSendableNumber(s.CapacityUl.Value))
                    throw new InvalidDataException(
                        $"capacityUl {s.CapacityUl} cannot be sent exactly as VOL (max 4 digits, 3 decimals)");
            }
        }

        private static string GetString(JsonElement item, string name)
        {
            foreach (JsonProperty p in item.EnumerateObject())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                    return p.Value.GetString();
            return null;
        }

        private static double? GetDouble(JsonElement item, string name)
        {
            foreach (JsonProperty p in item.EnumerateObject())
            {
                if (!string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (p.Value.ValueKind == JsonValueKind.Number) return p.Value.GetDouble();
                if (p.Value.ValueKind == JsonValueKind.Null) return null;
                throw new InvalidDataException(name + " is not a number");
            }
            return null;
        }
    }
}
