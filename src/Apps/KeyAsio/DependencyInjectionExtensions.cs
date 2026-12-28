using KeyAsio.Services;
using KeyAsio.Services.Localization;
using KeyAsio.Application.Localization;
using KeyAsio.Application.Abstractions;
using KeyAsio.ViewModels;
using KeyAsio.ViewModels.Dialogs;
using KeyAsio.Views;
using Microsoft.Extensions.DependencyInjection;
using SukiUI.Dialogs;
using SukiUI.Toasts;

namespace KeyAsio;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddGuiModule(this IServiceCollection services)
    {
        services.AddSingleton<IApplicationDispatcher, AvaloniaApplicationDispatcher>();
        services.AddSingleton<ILauncherService, AvaloniaLauncherService>();
        services.AddSingleton<IStorageDialogService, AvaloniaStorageDialogService>();

        services.AddSingleton<ISukiDialogManager, SukiDialogManager>();
        services.AddSingleton<ISukiToastManager, SafeSukiToastManager>();

        services.AddSingleton<LanguageManager>();
        services.AddSingleton<SettingsManager>();
        services.AddSingleton<PresetManager>();
        services.AddSingleton<ObsPluginInstaller>();
        services.AddSingleton<IAudioDeviceOperationCoordinator, AudioDeviceOperationCoordinator>();
        services.AddTransient<IWizardTestSoundService, WizardTestSoundService>();

        services.AddTransient<MainWindow>();
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<ObsPluginViewModel>();
        services.AddTransient<WizardViewModel>();
        services.AddTransient<WizardAudioConfigViewModel>();
        services.AddSingleton<AudioSettingsViewModel>();
        services.AddTransient<PresetSelectionDialogViewModel>();
        services.AddTransient<KeyBindingViewModel>();

        services.AddSingleton<KeyboardBindingInitializer>();

        services.AddSingleton<ILanguagePreferenceStore, AppSettingsLanguagePreferenceStore>();

        services.AddHostedService<IpcService>();
        services.AddHostedService<GuiStartupService>();
        return services;
    }
}
