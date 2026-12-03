// テスト専用：NI-DAQmx の型の代用品。DAQ には一切つながず、書いた値を DeviceLog に記録する。
// 実機用のビルド（ESIcontrol.csproj）では使わない。
using System;
using System.Threading;
using ESIcontrol.Tests;

namespace NationalInstruments.DAQmx
{
    public enum AOVoltageUnits { Volts }
    public enum AIVoltageUnits { Volts }
    public enum AITerminalConfiguration { Rse, Nrse, Differential, Pseudodifferential }
    public enum ChannelLineGrouping { OneChannelForEachLine, OneChannelForAllLines }
    public enum SampleClockActiveEdge { Rising, Falling }
    public enum SampleQuantityMode { ContinuousSamples, FiniteSamples }

    public class DaqStream
    {
        internal string Channel;
    }

    public class AOChannelCollection
    {
        internal DaqStream Stream;
        public void CreateVoltageChannel(string physicalChannel, string name, double min, double max, AOVoltageUnits units)
        {
            Stream.Channel = physicalChannel;
        }
    }

    public class AIChannelCollection
    {
        public void CreateVoltageChannel(string physicalChannel, string name, AITerminalConfiguration config,
            double min, double max, AIVoltageUnits units) { }
    }

    public class DOChannelCollection
    {
        internal DaqStream Stream;
        public void CreateChannel(string lines, string name, ChannelLineGrouping grouping)
        {
            Stream.Channel = lines;
        }
    }

    public class Timing
    {
        public void ConfigureSampleClock(string source, double rate, SampleClockActiveEdge edge,
            SampleQuantityMode mode, int samplesPerChannel) { }
    }

    public class Task : IDisposable
    {
        public Task()
        {
            AOChannels = new AOChannelCollection { Stream = Stream };
            DOChannels = new DOChannelCollection { Stream = Stream };
        }
        public AOChannelCollection AOChannels { get; }
        public AIChannelCollection AIChannels { get; } = new AIChannelCollection();
        public DOChannelCollection DOChannels { get; }
        public Timing Timing { get; } = new Timing();
        public DaqStream Stream { get; } = new DaqStream();
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    public class AnalogSingleChannelWriter
    {
        private readonly DaqStream _stream;
        public AnalogSingleChannelWriter(DaqStream stream) { _stream = stream; }
        public void WriteSingleSample(bool autoStart, double value)
        {
            DeviceLog.Add($"AO {_stream.Channel} {value:0.####}");
        }
    }

    public class DigitalSingleChannelWriter
    {
        private readonly DaqStream _stream;
        public DigitalSingleChannelWriter(DaqStream stream) { _stream = stream; }
        public void WriteSingleSampleSingleLine(bool autoStart, bool value)
        {
            DeviceLog.Add($"DO {_stream.Channel} {(value ? "High" : "Low")}");
        }
    }

    public class AnalogSingleChannelReader
    {
        public AnalogSingleChannelReader(DaqStream stream) { }
        public double ReadSingleSample() { return 0.0; }
    }

    public class AnalogMultiChannelReader
    {
        public AnalogMultiChannelReader(DaqStream stream) { }
        public double[,] ReadMultiSample(int samplesPerChannel)
        {
            Thread.Sleep(200);
            return new double[16, samplesPerChannel];
        }
    }
}
