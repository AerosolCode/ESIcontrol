namespace ESIcontrol
{
    /// <summary>
    /// NE-1000 へ送る命令文字列の組み立て（末尾の CR は PumpController が付ける）。
    /// PumpController にあった書式をそのまま移したもの。書式は変えていない。
    /// </summary>
    public static class PumpCommandText
    {
        public static string Rate(double valueMlMin, string Unit)
        {
            if (Unit == "UM")
                return string.Format("RAT {0:0.###} UM", valueMlMin * 1000);
            return string.Format("RAT {0:0.###} MM", valueMlMin);
        }

        public static string Volume(double volume)
        {
            return string.Format("VOL {0:0.###}", volume);
        }

        /// <summary>量の単位の固定（"UL" または "ML"）。マニュアル 10.4.1 節の VOL &lt;volume units&gt;。</summary>
        public static string VolumeUnits(string units)
        {
            if (units != "UL" && units != "ML")
                throw new System.ArgumentException("units must be UL or ML", nameof(units));
            return "VOL " + units;
        }

        public static string Diameter(double valueMM)
        {
            return string.Format("DIA {0:0.###}", valueMM);
        }

        public const string Run = "RUN";
        public const string Stop = "STP";
        public const string ClearWithdraw = "CLD WDR";
        public const string ClearInfuse = "CLD INF";
        public const string DirectionWithdraw = "DIR WDR";
        public const string DirectionInfuse = "DIR INF";
        public const string QueryDispensed = "DIS";
        public const string QueryDiameter = "DIA";
        public const string QueryVolume = "VOL";
    }
}
