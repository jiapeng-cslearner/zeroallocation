using BenchmarkDotNet.Running;

namespace ZeroAllocation.Benchmarks;

public class Program
{
    public static void Main(string[] args)
    {
        BenchmarkRunner.Run<AsyncPipelineBenchmark>(args: args);
    }
}
