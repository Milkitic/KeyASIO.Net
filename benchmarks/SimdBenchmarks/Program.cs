using BenchmarkDotNet.Running;

namespace SimdBenchmarks
{
    internal class Program
    {
        static void Main(string[] args)
        {
            var benchmarks = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly);
            benchmarks.Run(args.Length == 0 ? ["--filter", "*"] : args);
        }
    }
}
