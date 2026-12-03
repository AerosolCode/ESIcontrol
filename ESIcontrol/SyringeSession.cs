using System;
using System.Collections.Generic;
using System.Globalization;

namespace ESIcontrol
{
    /// <summary>
    /// 1 回のシーケンスで使うシリンジと、それに合わせたポンプへの送り方。
    /// legacy_5.0 では、命令は変更前とまったく同じ（DIA は起動時の 1 回だけ、VOL 10、流量は MM）。
    /// それ以外では：
    ///   開始時に DIA を送って読み返し、量の単位を VOL UL で µL に固定して読み返す（一致しなければ開始しない）。
    ///   各条件の VOL はシリンジの容量 [µL]、流量は RAT ... UM（µL/min）で送る。
    ///   終了時に DIA 5（起動時の値）と、開始前の量の単位に戻す。
    /// </summary>
    internal sealed class SyringeSession
    {
        private readonly IPumpCommands _pump;
        private readonly Action<string> _log;
        private string _originalVolumeUnits;

        public SyringeSession(IPumpCommands pump, SyringeDefinition syringe, Action<string> log)
        {
            _pump = pump ?? throw new ArgumentNullException(nameof(pump));
            Syringe = syringe ?? throw new ArgumentNullException(nameof(syringe));
            _log = log ?? (s => { });
        }

        public SyringeDefinition Syringe { get; }
        public bool IsLegacy => Syringe.Legacy;

        /// <summary>流量の単位。legacy は今と同じ "MM"、それ以外は丸めの少ない "UM"。</summary>
        public string RateUnit => IsLegacy ? "MM" : "UM";

        public void SetRate(double rateMlMin)
        {
            _pump.SetRate(rateMlMin, RateUnit);
        }

        /// <summary>
        /// 先押しの速さ。CSV で量と速さを指定した条件は、どのシリンジでも µL/min（UM）で送る。
        /// 指定がなければ変更前と同じ（補充の速さ、legacy では MM）。
        /// </summary>
        public void SetPushRate(ConditionPoint c)
        {
            if (c.PushByVolume)
                _pump.SetRate(c.PushRateMlMin, "UM");
            else
                SetRate(c.PushRateMlMin);
        }

        /// <summary>VOL で止める方式：先押しの量を VOL に入れる（単位は µL に固定済み）。</summary>
        public void SetPushVolume(ConditionPoint c)
        {
            if (IsLegacy)
                throw new InvalidOperationException("Volume push mode is not available for legacy_5.0.");
            _pump.SetVolumeUl(c.PushVolumeMl * 1000.0);
        }

        /// <summary>各条件の頭で送る「Volume to be Dispensed」（ポンプが自分で止まる量）。</summary>
        public void SetVolumeLimit()
        {
            if (IsLegacy)
                _pump.SetVolumeMl(10.0);   // 変更前と同じ命令（VOL 10）
            else
                _pump.SetVolumeUl(Syringe.CapacityUl.Value);   // 単位は Prepare() で µL に固定済み
        }

        /// <summary>
        /// 送り込む量を、1 回が容量の 90% 以下になるよう等分する [mL]。legacy は容量が分からないので 1 回。
        /// </summary>
        public List<double> SplitPrime(double primeVolumeMl)
        {
            var list = new List<double>();
            if (!(primeVolumeMl > 0)) return list;
            if (IsLegacy)
            {
                list.Add(primeVolumeMl);
                return list;
            }
            double maxMl = Syringe.CapacityUl.Value * SyringePlanCheck.MaxFillFraction / 1000.0;
            int n = Math.Max(1, (int)Math.Ceiling(primeVolumeMl / maxMl - 1e-9));
            for (int i = 0; i < n; i++) list.Add(primeVolumeMl / n);
            return list;
        }

        /// <summary>
        /// シーケンス開始時の準備。legacy では何も送らない。
        /// それ以外で読み返しが一致しなければ InvalidOperationException（シーケンスを始めない）。
        /// </summary>
        public void Prepare()
        {
            if (IsLegacy) return;

            // 一時停止の状態だと DIA を受け付けないことがあるので、先に止める（止まっていれば何も起きない）
            _pump.Stop();

            // 元の量の単位を覚えておく（終了時に戻すため）
            string before = _pump.QueryVolume();
            double v;
            string units, error;
            if (PumpResponse.TryParseNumber(before, out v, out units, out error) && units != null)
                _originalVolumeUnits = units;
            _log($"Pump volume units before start: {units ?? "unknown"} (response: {Printable(before)})");

            _pump.Diameter(Syringe.DiameterMm);
            string diaResponse = _pump.QueryDiameter();
            if (!PumpResponse.TryParseNumber(diaResponse, out v, out units, out error))
                throw new InvalidOperationException(
                    $"Syringe diameter read-back failed ({error}). Sequence not started.");
            if (Math.Abs(v - Syringe.DiameterMm) > 0.0005)
                throw new InvalidOperationException(
                    $"Syringe diameter read-back {v:0.###} mm does not match {Syringe.DiameterMm:0.###} mm. Sequence not started.");
            _log($"Syringe diameter set and confirmed: DIA {v.ToString("0.###", CultureInfo.InvariantCulture)} mm");

            _pump.SetVolumeUnits("UL");
            string volResponse = _pump.QueryVolume();
            if (!PumpResponse.TryParseNumber(volResponse, out v, out units, out error))
                throw new InvalidOperationException(
                    $"Volume units read-back failed ({error}). Sequence not started.");
            if (units != "UL")
                throw new InvalidOperationException(
                    $"Volume units read-back is {units ?? "missing"}, not UL. Sequence not started.");
            _log("Pump volume units set and confirmed: UL");
        }

        /// <summary>
        /// シーケンス終了時の後片付け。legacy では何も送らない。
        /// 起動時と同じ DIA 5 に戻し、量の単位を開始前の単位に戻す。
        /// </summary>
        public void Restore()
        {
            if (IsLegacy) return;

            _pump.Stop();   // 中断で一時停止のまま残っていても、DIA を送れる状態にする
            _pump.Diameter(SyringeCatalog.LegacyDiameterMm);
            if (_originalVolumeUnits != null && _originalVolumeUnits != "UL")
                _pump.SetVolumeUnits(_originalVolumeUnits);
            _log($"Pump restored to DIA {SyringeCatalog.LegacyDiameterMm:0.###} mm" +
                 (_originalVolumeUnits != null ? $", volume units {_originalVolumeUnits}" : ""));
        }

        private static string Printable(string s)
        {
            if (s == null) return "(none)";
            var chars = new List<char>();
            foreach (char ch in s) if (!char.IsControl(ch)) chars.Add(ch);
            return new string(chars.ToArray());
        }
    }

    /// <summary>
    /// 開始前の検査（legacy では行わない＝今の動き）。どれかに当たれば開始しない。
    ///   ・各条件の補充量（送液＋先押し）が容量の 90% を超える
    ///   ・補充・先押し・送液の流量が、選んだシリンジでポンプの出せる範囲に入らない、または丸めずに送れない
    /// </summary>
    internal static class SyringePlanCheck
    {
        public const double MaxFillFraction = 0.90;

        public static List<string> Check(SyringeDefinition syringe, IList<ConditionPoint> conditions)
        {
            var problems = new List<string>();
            if (syringe.Legacy) return problems;

            double capacity = syringe.CapacityUl.Value;
            double limit = capacity * MaxFillFraction;

            for (int i = 0; i < conditions.Count; i++)
            {
                ConditionPoint c = conditions[i];
                string at = $"条件 {i + 1}: ";

                double fillUl = Math.Max(c.InfuseVolumeMl, c.WithdrawVolumeMl) * 1000.0;
                if (fillUl > limit + 1e-9)
                    problems.Add(at + $"補充量 {fillUl:0.###} µL が容量 {capacity:0.###} µL の 90%（{limit:0.###} µL）を超える");

                AddRate(problems, at, "補充の流量", c.FlowRateWithdrawMlMin, syringe.DiameterMm);
                // 先押しの速さ（CSV で指定がなければ補充と同じなので、上の検査に含まれる）
                if (c.PushByVolume)
                    AddRate(problems, at, "先押しの流量", c.PushRateMlMin, syringe.DiameterMm);
                if (c.HasPrime)
                    AddRate(problems, at, "送り込みの流量", c.PrimeRateMlMin, syringe.DiameterMm);
                AddRate(problems, at, "送液の流量", c.FlowRateInfuseMlMin, syringe.DiameterMm);
            }
            return problems;
        }

        private static void AddRate(List<string> problems, string at, string label, double rateMlMin, double d)
        {
            string p = PumpLimits.CheckRate(label, rateMlMin, d);
            if (p != null) problems.Add(at + p);
        }
    }
}
