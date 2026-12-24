using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace KeyAsio.Common;

public class RuntimeInfo
{
    // Single-file CoreCLR lives in the host and has no separate coreclr.dll to inspect.
    public static bool IsSatori { get; } = GC.GetConfigurationVariables().ContainsKey("SatoriGC");

    public static void CheckCoreClr(ILogger<RuntimeInfo> logger)
    {
        logger.LogInformation("[CoreCLR] {Runtime}, GC: {Collector}",
            RuntimeInformation.FrameworkDescription, IsSatori ? "Satori" : "Default");
    }
}
