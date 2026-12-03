using System;
using System.Configuration;

namespace ESIcontrol
{
    /// <summary>先押しの止め方。</summary>
    public enum PushStopMode
    {
        /// <summary>既定・今の動き。計算した押し時間だけ待って STP で止める。</summary>
        Time,
        /// <summary>
        /// pushVolumeUl を VOL（Volume to be Dispensed）に入れ、ポンプ自身に止めさせる。
        /// CSV で pushVolumeUl・pushRateUlMin を指定した条件だけに効く。legacy_5.0 では使えない。
        /// </summary>
        Volume
    }

    /// <summary>
    /// ESIcontrol.exe.config（App.config）の appSettings。キーがなければ既定（今の動き）。
    /// 値が読めないときも既定に戻し、理由をログに出す。
    /// </summary>
    internal static class EsiSettings
    {
        public const string PushStopModeKey = "PushStopMode";
        public const string CameraFailurePolicyKey = "CameraFailurePolicy";

        /// <summary>Volume 方式で、計算した押し時間に足す待ち時間 [ms]（ポンプが量で止まるのを待つ余裕）。</summary>
        public const int PushVolumeModeMarginMs = 1000;

        public static T ReadEnum<T>(string key, T defaultValue, Action<string> log) where T : struct
        {
            string raw;
            try
            {
                raw = ConfigurationManager.AppSettings[key];
            }
            catch (Exception ex)
            {
                log?.Invoke($"Setting {key} could not be read ({ex.Message}); using {defaultValue}.");
                return defaultValue;
            }

            if (string.IsNullOrWhiteSpace(raw)) return defaultValue;

            T value;
            if (Enum.TryParse(raw.Trim(), true, out value) && Enum.IsDefined(typeof(T), value))
                return value;

            log?.Invoke($"Setting {key}=\"{raw}\" is not valid ({string.Join(" / ", Enum.GetNames(typeof(T)))}); using {defaultValue}.");
            return defaultValue;
        }
    }
}
