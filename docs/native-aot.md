# Native AOT on Windows x64

This branch can publish the full desktop executable with .NET 10 Native AOT. Treat the
result as an experimental build. The existing release workflow still publishes managed
builds with its usual signing and runtime choices. The checked-in `global.json` selects the
.NET 10 SDK used by the validation below.

## Build and check

Use a Windows x64 machine with the [.NET Native AOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
including the Visual Studio C++ desktop workload and Windows SDK. Initialize the Git
submodules as described in the [build instructions](../README.md#build).

Run these commands from the repository root. Keep the native dependencies, resources,
configuration and license next to the executable.

```text
dotnet publish src/Apps/KeyAsio -r win-x64 -c Release -p:KeyAsioNativeAot=true -p:TrimmerSingleWarn=false -p:DisableUnsupportedError=true -o src/Apps/KeyAsio/bin/NativeAot/win-x64
src\Apps\KeyAsio\bin\NativeAot\win-x64\KeyASIO.exe --aot-smoke-test
```

On a machine with AVX2 support, build the optimized variant separately.

```text
dotnet publish src/Apps/KeyAsio -r win-x64 -c Release -p:KeyAsioNativeAot=true -p:TrimmerSingleWarn=false -p:DisableUnsupportedError=true -p:IlcInstructionSet=avx2 -o src/Apps/KeyAsio/bin/NativeAot/win-x64-avx2
src\Apps\KeyAsio\bin\NativeAot\win-x64-avx2\KeyASIO.exe --aot-smoke-test
```

Run the two publishes sequentially. The AVX2 variant has its own native object directory
and requires AVX2 at runtime. The baseline build reported `Avx2.IsSupported == false`
on the same machine. It used the stock NAudio converters. The optimized variant reported
`true` and can select the stereo float-to-Float32, Int32 and Int16 AVX2 converters.
The normal JIT build selects them at runtime on supported processors.

`DisableUnsupportedError=true` is needed with the current .NET 10 Native AOT targets because
the framework-library subproject loses the Windows target during its internal MSBuild call.
The command still resolves the `win-x64` Native AOT runtime pack and the produced executable
passed the smoke test. `KeyAsioNativeAot` sets `PublishAot` on the executable project only. Passing the latter as
a global property also opts multi-targeted dependencies into AOT analysis for
`netstandard2.0`, which fails with NETSDK1207. The native build skips the Satori CoreCLR
replacement and the managed publish signing step. It uses the AOT runtime's default COM
settings. The normal release path is unchanged.

## What the check covers

The smoke test exits with code 0 on success and 1 on failure. It checks that dynamic code
is disabled, round-trips a non-default sample rate and ASIO configuration through YAML,
builds the service container, initializes Avalonia, constructs the audio settings page,
volume mixer and setup wizard audio view, triggers a language change and enumerates output
entries. It avoids loading personal settings, taking the main instance mutex, installing
hooks, opening a playback stream or running the host. Log files may be written.

Separate local tests decoded WAV, MP3, Ogg Vorbis and AIFF in a native audio probe.
NAudio's simulated ASIO driver passed 53 checks under JIT and both AOT instruction sets.
The checked-in `AudioTests` project runs those driver checks and compares the selected
converters byte-for-byte with the pinned upstream implementation. See the
[NAudio 3 migration guide](https://github.com/naudio/NAudio/blob/v3.4.0/Docs/MigratingFromNAudio2.md)
and [ASIO guide](https://github.com/naudio/NAudio/blob/v3.4.0/Docs/AsioMigration.md).

## Measurements and diagnostics

For a local comparison on a Ryzen 7 6800H, run the [BenchmarkDotNet project](../benchmarks/SimdBenchmarks/AsioStereoBenchmark.cs)
in Release mode. The following JIT measurements used a short in-process run with four warmups,
six measured iterations and 128 stereo frames per call. Both implementations showed zero
managed allocations per operation.

```text
dotnet run -c Release --project benchmarks/SimdBenchmarks -- --filter "*AsioStereoBenchmark*" --inProcess --job short --warmupCount 4 --iterationCount 6 --iterationTime 250
```

| Driver format | NAudio 3.4.0 mean | Selected AVX2 mean |
| --- | ---: | ---: |
| Float32LSB | 639.29 ns | 53.81 ns |
| Int32LSB | 456.63 ns | 75.93 ns |
| Int16LSB | 497.68 ns | 95.68 ns |

These values measure CPU time spent on sample conversion. They do not predict the latency
of the audio device or the performance of the entire native application.

With detailed warnings enabled, each of the two win-x64 publishes emitted 85 IL diagnostics.
YamlDotNet accounted for 36, Octokit for 20 and Avalonia for 11. No IL diagnostics
identified NAudio, KeyAsio.Asio or KeyAsio.Core.Audio. Counts depend on the SDK, package
versions and whether the native compilation step ran.

## Before distributing a native build

- Review the remaining trim and AOT diagnostics. `rd.xml` preserves the current and legacy
  YAML models, the audio device description and Octokit metadata. Verify real legacy
  configurations, update checks, UI navigation, resource loading and reporting features.
  Metadata alone cannot guarantee that dynamically constructed generic code is available.
- The existing official-build check depends on a separate managed entry assembly.
  `Assembly.Location` is empty in a native executable. Native builds remain unverified.
  A release would need a signing and verification workflow for the native artifact.
- Test startup and shutdown of the full application, audio device changes and rollback,
  ASIO resets, WASAPI shared and exclusive playback, and synchronization with real audio.
  Measure dropouts and latency under sustained load with physical devices before choosing
  a release variant. The local test machine had no physical ASIO driver.
- Verify the dynamic generic calls reported under `KeyAsio.Core.Memory` and test the full
  synchronization path. The startup check deliberately leaves hosted services stopped.
