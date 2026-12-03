using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ESIcontrol
{
    /// <summary>
    /// NE-1000 の問い合わせの返答（DIA・VOL など）を読む。
    /// 返答の形（マニュアル 10.2 節）：[STX] 番地(2 桁) 状態(I/W/S/P/T/U/X) データ [ETX]。
    /// 例：DIA → "00S4.610"、VOL → "00S50.00UL"。エラーは "00S?OOR" のように '?' が付く。
    /// </summary>
    public static class PumpResponse
    {
        private static readonly Regex Pattern = new Regex(
            @"^\s*(?:\d{1,2})?[ISWPTUX]?\s*(?<v>\d*\.?\d+)\s*(?<u>UL|ML)?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool TryParseNumber(string raw, out double value, out string units, out string error)
        {
            value = double.NaN;
            units = null;
            error = null;

            if (raw == null)
            {
                error = "no response";
                return false;
            }

            var sb = new StringBuilder();
            foreach (char ch in raw)
                if (!char.IsControl(ch)) sb.Append(ch);
            string text = sb.ToString().Trim();

            if (text.Length == 0)
            {
                error = "empty response";
                return false;
            }
            if (text.IndexOf('?') >= 0)
            {
                error = "pump returned an error: " + text;
                return false;
            }

            Match m = Pattern.Match(text);
            if (!m.Success)
            {
                error = "unexpected response: " + text;
                return false;
            }

            value = double.Parse(m.Groups["v"].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (m.Groups["u"].Success)
                units = m.Groups["u"].Value.ToUpperInvariant();
            return true;
        }
    }
}
