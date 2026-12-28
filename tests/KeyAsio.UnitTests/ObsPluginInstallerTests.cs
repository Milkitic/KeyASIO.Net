using System.Runtime.InteropServices;
using KeyAsio.Services;

namespace KeyAsio.UnitTests;

public sealed class ObsPluginInstallerTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"keyasio-obs-test-{Guid.NewGuid():N}");

    [Fact]
    public void InstallAndUninstallManageFilesAndStatus()
    {
        var installer = new ObsPluginInstaller();
        Assert.Equal(ObsPluginInstallStatus.NotInstalled, installer.GetStatus(_tempRoot));

        if (!installer.IsBundled)
            return;

        var installResult = installer.Install(_tempRoot);
        Assert.True(installResult.IsSuccess, installResult.ErrorMessage);
        Assert.Equal(ObsPluginInstallStatus.Installed, installer.GetStatus(_tempRoot));

        var dllPath = ObsPluginInstaller.GetDllPath(_tempRoot);
        var localeDir = ObsPluginInstaller.GetLocaleDirectory(_tempRoot);
        Assert.True(File.Exists(dllPath));
        Assert.True(File.Exists(Path.Combine(localeDir, "en-US.ini")));
        Assert.True(File.Exists(Path.Combine(localeDir, "zh-CN.ini")));
        Assert.True(File.Exists(Path.Combine(localeDir, "ja-JP.ini")));

        // Corrupting installed binary should report UpdateAvailable.
        File.WriteAllBytes(dllPath, [1, 2, 3, 4]);
        Assert.Equal(ObsPluginInstallStatus.UpdateAvailable, installer.GetStatus(_tempRoot));

        // Re-install restores matching hash.
        var updateResult = installer.Install(_tempRoot);
        Assert.True(updateResult.IsSuccess, updateResult.ErrorMessage);
        Assert.Equal(ObsPluginInstallStatus.Installed, installer.GetStatus(_tempRoot));

        // Uninstall removes plugin folder.
        var uninstallResult = installer.Uninstall(_tempRoot);
        Assert.True(uninstallResult.IsSuccess, uninstallResult.ErrorMessage);
        Assert.False(Directory.Exists(_tempRoot));
        Assert.Equal(ObsPluginInstallStatus.NotInstalled, installer.GetStatus(_tempRoot));
    }

    [Fact]
    public void BundledPluginExportsValidObsModuleMetadata()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var installer = new ObsPluginInstaller();
        if (!installer.IsBundled)
            return;

        var installResult = installer.Install(_tempRoot);
        Assert.True(installResult.IsSuccess, installResult.ErrorMessage);

        var dllPath = ObsPluginInstaller.GetDllPath(_tempRoot);
        nint handle = NativeLibrary.Load(dllPath);
        try
        {
            var verPtr = NativeLibrary.GetExport(handle, "obs_module_ver");
            var namePtr = NativeLibrary.GetExport(handle, "obs_module_name");
            var authorPtr = NativeLibrary.GetExport(handle, "obs_module_author");

            var getVer = Marshal.GetDelegateForFunctionPointer<ObsModuleVerDelegate>(verPtr);
            var getName = Marshal.GetDelegateForFunctionPointer<ObsModuleStringDelegate>(namePtr);
            var getAuthor = Marshal.GetDelegateForFunctionPointer<ObsModuleStringDelegate>(authorPtr);

            Assert.Equal(28u << 24, getVer());
            Assert.Equal("KeyASIO Audio Capture", Marshal.PtrToStringUTF8(getName()));
            Assert.Equal("Milkitic / KeyASIO", Marshal.PtrToStringUTF8(getAuthor()));
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint ObsModuleVerDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint ObsModuleStringDelegate();

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
