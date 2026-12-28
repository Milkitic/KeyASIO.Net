using System.Reflection;
using System.Security.Cryptography;

namespace KeyAsio.Services;

public enum ObsPluginInstallStatus
{
    NotBundled,
    NotInstalled,
    Installed,
    UpdateAvailable
}

public enum ObsPluginErrorKind
{
    None,
    NotBundled,
    FileLocked,
    PermissionDenied,
    Unknown
}

public sealed record ObsPluginOperationResult(
    bool IsSuccess,
    ObsPluginErrorKind ErrorKind = ObsPluginErrorKind.None,
    string? ErrorMessage = null);

public sealed class ObsPluginInstaller
{
    internal const string DllResourceName = "ObsPlugin.obs-keyasio.dll";
    private static readonly (string ResourceName, string FileName)[] s_localeResources =
    [
        ("ObsPlugin.locale.en-US.ini", "en-US.ini"),
        ("ObsPlugin.locale.zh-CN.ini", "zh-CN.ini"),
        ("ObsPlugin.locale.ja-JP.ini", "ja-JP.ini")
    ];

    private readonly Assembly _resourceAssembly;

    public ObsPluginInstaller() : this(typeof(ObsPluginInstaller).Assembly)
    {
    }

    internal ObsPluginInstaller(Assembly resourceAssembly)
    {
        _resourceAssembly = resourceAssembly;
    }

    public static string GetDefaultInstallRoot()
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return Path.Combine(programData, "obs-studio", "plugins", "obs-keyasio");
    }

    public static string GetDllPath(string? customRoot = null)
    {
        var root = string.IsNullOrWhiteSpace(customRoot) ? GetDefaultInstallRoot() : customRoot;
        return Path.Combine(root, "bin", "64bit", "obs-keyasio.dll");
    }

    public static string GetLocaleDirectory(string? customRoot = null)
    {
        var root = string.IsNullOrWhiteSpace(customRoot) ? GetDefaultInstallRoot() : customRoot;
        return Path.Combine(root, "data", "locale");
    }

    public bool IsBundled => _resourceAssembly.GetManifestResourceInfo(DllResourceName) != null;

    public ObsPluginInstallStatus GetStatus(string? customRoot = null)
    {
        var dllPath = GetDllPath(customRoot);
        var installedExists = File.Exists(dllPath);

        if (!IsBundled)
            return installedExists ? ObsPluginInstallStatus.Installed : ObsPluginInstallStatus.NotBundled;

        if (!installedExists)
            return ObsPluginInstallStatus.NotInstalled;

        try
        {
            var bundledHash = ComputeEmbeddedHash(DllResourceName);
            var installedHash = ComputeFileHash(dllPath);
            return bundledHash.AsSpan().SequenceEqual(installedHash)
                ? ObsPluginInstallStatus.Installed
                : ObsPluginInstallStatus.UpdateAvailable;
        }
        catch
        {
            return ObsPluginInstallStatus.UpdateAvailable;
        }
    }

    public ObsPluginOperationResult Install(string? customRoot = null)
    {
        if (!IsBundled)
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.NotBundled, "OBS plugin binary is not bundled in this build.");

        var root = string.IsNullOrWhiteSpace(customRoot) ? GetDefaultInstallRoot() : customRoot;
        var dllPath = GetDllPath(root);
        var binDir = Path.GetDirectoryName(dllPath)!;
        var localeDir = GetLocaleDirectory(root);

        try
        {
            Directory.CreateDirectory(binDir);
            Directory.CreateDirectory(localeDir);

            ExtractResourceAtomic(DllResourceName, dllPath);

            foreach (var (resourceName, fileName) in s_localeResources)
            {
                if (_resourceAssembly.GetManifestResourceInfo(resourceName) != null)
                {
                    ExtractResourceAtomic(resourceName, Path.Combine(localeDir, fileName));
                }
            }

            return new ObsPluginOperationResult(true);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.PermissionDenied, ex.Message);
        }
        catch (IOException ex) when (IsSharingOrLockViolation(ex))
        {
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.FileLocked, ex.Message);
        }
        catch (Exception ex)
        {
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.Unknown, ex.Message);
        }
    }

    public ObsPluginOperationResult Uninstall(string? customRoot = null)
    {
        var root = string.IsNullOrWhiteSpace(customRoot) ? GetDefaultInstallRoot() : customRoot;
        if (!Directory.Exists(root))
            return new ObsPluginOperationResult(true);

        try
        {
            Directory.Delete(root, recursive: true);
            return new ObsPluginOperationResult(true);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.PermissionDenied, ex.Message);
        }
        catch (IOException ex) when (IsSharingOrLockViolation(ex))
        {
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.FileLocked, ex.Message);
        }
        catch (Exception ex)
        {
            return new ObsPluginOperationResult(false, ObsPluginErrorKind.Unknown, ex.Message);
        }
    }

    private void ExtractResourceAtomic(string resourceName, string targetPath)
    {
        using var stream = _resourceAssembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"Missing embedded resource '{resourceName}'.");

        var tempPath = $"{targetPath}.tmp.{Environment.ProcessId}";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.CopyTo(fs);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
                // Best-effort cleanup of temp file.
            }
        }
    }

    private byte[] ComputeEmbeddedHash(string resourceName)
    {
        using var stream = _resourceAssembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"Missing embedded resource '{resourceName}'.");
        return SHA256.HashData(stream);
    }

    private static byte[] ComputeFileHash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(stream);
    }

    private static bool IsSharingOrLockViolation(IOException ex)
    {
        int code = ex.HResult & 0xFFFF;
        // ERROR_ACCESS_DENIED (5), ERROR_SHARING_VIOLATION (32), ERROR_LOCK_VIOLATION (33)
        return code is 5 or 32 or 33;
    }
}
