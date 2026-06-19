using System.Threading.Channels;
using ZeroAllocation.Core;
using ZeroAllocation.Simulators;
namespace ZeroAllocation.Tests;

public class AsyncPipelineTests
{
    [Fact]
    public async Task Pipeline_SimulatorToReader_ProduceValidFrames()
    {
        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(10)
        {
            SingleReader = true,
            SingleWriter = true,
        });
        var simulator = new AsyncProtocolSimulator(channel.Writer);
        using var reader = new AsyncProtocolReader(channel.Reader);
        using var cts = new CancellationTokenSource();

        var simTask = Task.Run(() => simulator.RunAsync(cts.Token));
        var frames = new List<SensorDataDto>();

        try
        {
            await foreach (var frame in reader.ReadFramesAsync(CancellationToken.None))
            {
                frames.Add(frame);
                if (frames.Count >= 3)
                {
                    cts.Cancel();
                    break;
                }
            }

            await simTask;
        }
        catch (OperationCanceledException) { }

        channel.Writer.Complete();
        Assert.Equal(3, frames.Count);
        Assert.All(frames, f => { Assert.Equal(0x01, f.Address); Assert.Equal(0x03, f.FuncCode); });
    }
}
