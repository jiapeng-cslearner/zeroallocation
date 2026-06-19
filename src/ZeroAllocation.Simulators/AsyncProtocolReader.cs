using System.Runtime.CompilerServices;
using System.Threading.Channels;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Simulators;

public class AsyncProtocolReader : IDisposable
{
    private readonly StateMachineParser _parser;
    private readonly ChannelReader<byte[]> _reader;

    public AsyncProtocolReader(ChannelReader<byte[]> reader)
    {
        _reader = reader;
        _parser = new StateMachineParser();
    }

    public void Dispose()
    {
        _parser.Dispose();
    }

    public async IAsyncEnumerable<SensorDataDto> ReadFramesAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (byte[] chunk in _reader.ReadAllAsync(ct))
        {
            int offset = 0;
            while(offset < chunk.Length)
            {
                var (result, frame, consumed) = _parser.TryParse(chunk.AsSpan(offset));
                offset += consumed;
                if (result == ParseResult.Success)
                    yield return frame!;
            }
        }
    }

}
