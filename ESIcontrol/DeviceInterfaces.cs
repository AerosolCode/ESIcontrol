using System;

namespace ESIcontrol
{
    /// <summary>
    /// シリンジポンプ（NE-1000）への命令。実機は PumpController。
    /// 機器なしのテストでは、同じ命令文字列（PumpCommandText）を記録するダミーに差し替える。
    /// </summary>
    public interface IPumpCommands : IDisposable
    {
        void SetRate(double valueMlMin, string Unit);
        void Run();
        void SetVolumeMl(double volumeMl);
        void ClearWithdrawDispensed();
        void ClearInfuseDispensed();
        void Stop();
        void Diameter(double valueMM);
        void SetDirectionWithdraw();
        void SetDirectionInfuse();
        string GetVersion();
        PumpController.DispensedVolume GetDispensed();
    }

    /// <summary>流路切り替えバルブ（VA-21）への命令。実機は ValveController。</summary>
    public interface IValveCommands : IDisposable
    {
        void Change(int position);
    }

    /// <summary>
    /// テスト用の差し替え口。null の項目は実機（従来どおり COM7 / COM5）を使う。
    /// 通常の起動（引数なしの MainForm()）では使わない。
    /// </summary>
    internal sealed class DeviceOverrides
    {
        public IPumpCommands Pump { get; set; }
        public IValveCommands Valve { get; set; }
    }
}
