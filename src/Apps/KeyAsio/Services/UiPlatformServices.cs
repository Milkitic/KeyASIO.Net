using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KeyAsio.Utils;

namespace KeyAsio.Services;

public interface ILauncherService
{
    Task<bool> LaunchUriAsync(Uri uri);
    Task<bool> LaunchUrlAsync(string url);
}

public sealed class AvaloniaLauncherService : ILauncherService
{
    public static AvaloniaLauncherService Default { get; } = new();

    public async Task<bool> LaunchUriAsync(Uri uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        try
        {
            var launchedByAvalonia = await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var launcher = TopLevel.GetTopLevel(AppExtensions.CurrentDesktop?.MainWindow)?.Launcher;
                if (launcher is null)
                {
                    return (bool?)null;
                }

                return await launcher.LaunchUriAsync(uri);
            });

            if (launchedByAvalonia.HasValue)
            {
                return launchedByAvalonia.Value;
            }

            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public Task<bool> LaunchUrlAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return Task.FromResult(false);
        }

        return LaunchUriAsync(uri);
    }
}

public interface IStorageDialogService
{
    Task<string?> OpenFolderAsync(string title);

    Task<string?> OpenFileAsync(
        string title,
        string filterName,
        IReadOnlyList<string> patterns,
        IReadOnlyList<string>? mimeTypes = null);
}

public sealed class AvaloniaStorageDialogService : IStorageDialogService
{
    public static AvaloniaStorageDialogService Default { get; } = new();

    public Task<string?> OpenFolderAsync(string title)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var storageProvider = TopLevel.GetTopLevel(AppExtensions.CurrentDesktop?.MainWindow)?.StorageProvider;
            if (storageProvider is null)
            {
                return null;
            }

            var result = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });

            return result.Count > 0 ? result[0].Path.LocalPath : null;
        });
    }

    public Task<string?> OpenFileAsync(
        string title,
        string filterName,
        IReadOnlyList<string> patterns,
        IReadOnlyList<string>? mimeTypes = null)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var storageProvider = TopLevel.GetTopLevel(AppExtensions.CurrentDesktop?.MainWindow)?.StorageProvider;
            if (storageProvider is null)
            {
                return null;
            }

            var result = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(filterName)
                    {
                        Patterns = patterns,
                        MimeTypes = mimeTypes
                    }
                ]
            });

            return result.Count > 0 ? result[0].Path.LocalPath : null;
        });
    }
}
