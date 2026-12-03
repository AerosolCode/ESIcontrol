using System;
using System.Globalization;

namespace ESIcontrol
{
    /// <summary>
    /// NE-1000 の流量の範囲と、数値の送り方の制約。
    /// 出典：NE-1000 マニュアル（P:\ESI\1.Manual\SyringePumpManual_NE-1000.pdf）
    ///   12.5 節 最大送り速度 5.1005 cm/min
    ///   12.7 節 内径と流量範囲の表（例：4.606 mm で 50.99 mL/hr〜0.701 µL/hr、1.03 mm で 2549〜0.036 µL/hr）
    ///   10.2.1 節 数値は最大 4 桁、小数点以下は最大 3 桁
    /// 最大は「最大送り速度 × 断面積」、最小は表の 4.606 mm の値を断面積の比で換算した。
    /// </summary>
    public static class PumpLimits
    {
        public const double MaxLinearSpeedCmPerMin = 5.1005;
        private const double ReferenceDiameterMm = 4.606;
        private const double ReferenceMinRateUlPerHour = 0.701;

        /// <summary>内径 d [mm] で出せる最大の流量 [µL/min]。</summary>
        public static double MaxRateUlMin(double diameterMm)
        {
            double radiusCm = diameterMm / 20.0;
            return Math.PI * radiusCm * radiusCm * MaxLinearSpeedCmPerMin * 1000.0;
        }

        /// <summary>内径 d [mm] で出せる最小の流量 [µL/min]。</summary>
        public static double MinRateUlMin(double diameterMm)
        {
            double ratio = diameterMm / ReferenceDiameterMm;
            return ReferenceMinRateUlPerHour / 60.0 * ratio * ratio;
        }

        /// <summary>値が「最大 4 桁、小数点以下最大 3 桁」で丸めずに送れるか。</summary>
        public static bool IsSendableNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) return false;
            string text = value.ToString("0.###", CultureInfo.InvariantCulture);
            double back = double.Parse(text, CultureInfo.InvariantCulture);
            if (Math.Abs(back - value) > 1e-9 * Math.Max(1.0, Math.Abs(value))) return false;
            int digits = 0;
            foreach (char ch in text) if (char.IsDigit(ch)) digits++;
            // 先頭の "0." の 0 は桁に数えない（例 0.05 は 3 桁 "005" でなく "05"）
            if (text.StartsWith("0.", StringComparison.Ordinal)) digits--;
            return digits <= 4;
        }

        /// <summary>
        /// 流量 q [mL/min] を µL/min 単位（RAT ... UM）で丸めずに送れて、内径 d の範囲に入るかを調べる。
        /// 問題がなければ null、あれば理由を返す。
        /// </summary>
        public static string CheckRate(string label, double rateMlMin, double diameterMm)
        {
            double ul = rateMlMin * 1000.0;
            double max = MaxRateUlMin(diameterMm);
            double min = MinRateUlMin(diameterMm);
            if (double.IsNaN(ul) || ul <= 0)
                return $"{label} {ul} µL/min は正の値でない";
            if (ul > max * (1 + 1e-9))
                return $"{label} {ul:0.###} µL/min は内径 {diameterMm:0.###} mm の上限 {max:0.##} µL/min を超える";
            if (ul < min * (1 - 1e-9))
                return $"{label} {ul:0.######} µL/min は内径 {diameterMm:0.###} mm の下限 {min:0.######} µL/min より小さい";
            if (!IsSendableNumber(ul))
                return $"{label} {ul} µL/min は RAT ... UM で丸めずに送れない（最大 4 桁、小数点以下 3 桁）";
            return null;
        }
    }
}
