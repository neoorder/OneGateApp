using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Models.AppLinks;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;

namespace NeoOrder.OneGate.Pages;

static class Commands
{
    public static AsyncCommand Copy { get; } = new(static async obj =>
    {
        await Clipboard.SetTextAsync(obj?.ToString());
#if !ANDROID
        await Toast.Show(Strings.CopiedToClipboard);
#endif
    });

    public static AsyncCommand<string> OpenUrl { get; } = new(static async url =>
    {
        await Browser.OpenAsync(url, BrowserLaunchMode.SystemPreferred);
    });

    public static AsyncCommand<string> LaunchUrl { get; } = new(static async url =>
    {
        if (!await Launcher.TryOpenAsync(url))
            await Browser.OpenAsync(url, BrowserLaunchMode.External);
    });

    public static AsyncCommand<IShareable> Share { get; } = new(static async shareable =>
    {
        await Microsoft.Maui.ApplicationModel.DataTransfer.Share.RequestAsync(new ShareTextRequest
        {
            Text = shareable.Text,
            Uri = shareable.Uri
        });
    });

    public static AsyncCommand<string> GotoPage { get; } = new(static async route =>
    {
        await Shell.Current.GoToAsync(route);
    });

    public static AsyncCommand<string> ScanQRCode { get; } = new(static async query =>
    {
        await Shell.Current.GoToAsync("scan" + query);
    });

    public static AsyncCommand<DApp> AddToFavorites { get; } = new(static async dapp =>
    {
        var dappUsage = Application.Current!.Handler.GetRequiredService<DAppUsageService>();
        await dappUsage.ToggleFavoriteAsync(dapp.Id);
        if (dapp.IsRegularApp) GlobalStates.Invalidate<DAppsPage>();
    });

    public static AsyncCommand<DApp> AddToHomeScreen { get; } = new(static async dapp =>
    {
        IHomeShortcutService service = Application.Current!.Handler.GetRequiredService<IHomeShortcutService>();
        await service.AddShortcutAsync(dapp);
    });

    public static AsyncCommand LaunchDApp { get; } = new(static async parameter =>
    {
        DApp? dapp = parameter as DApp;
        Uri? uri = parameter as Uri;
        if (dapp is null && uri is null) throw new ArgumentException("Invalid parameter type.");
        if (dapp is not null && !DAppCatalogPolicy.IsSupportedOnCurrentPlatform(dapp))
        {
            await Toast.Show(Strings.DAppUnavailableOnCurrentPlatform);
            return;
        }
        uri ??= new($"https://{SharedOptions.OneGateDomain}/app/{dapp!.Id}");
#if ANDROID
        var activity = Platform.CurrentActivity!;
        var intent = new Android.Content.Intent(activity, typeof(Platforms.Android.DocumentLinkActivity));
        intent.SetAction(Android.Content.Intent.ActionView);
        intent.SetData(Android.Net.Uri.Parse(uri.AbsoluteUri));
        intent.AddFlags(Android.Content.ActivityFlags.NewDocument);
        activity.StartActivity(intent);
#else
#if IOS || MACCATALYST
        bool supportOpenWithDeepLink = false;
#else
        bool supportOpenWithDeepLink = NeoOSGameLink.TryCreate(uri) is null;
#endif
        if (!supportOpenWithDeepLink || !await Launcher.TryOpenAsync(uri))
        {
            Dictionary<string, object> parameters = new();
            if (dapp != null) parameters["dapp"] = dapp;
            parameters["uri"] = uri;
#if IOS
            bool supportMultiWindow = DeviceInfo.Idiom == DeviceIdiom.Desktop || DeviceInfo.Idiom == DeviceIdiom.Tablet;
#else
            bool supportMultiWindow = true;
#endif
            if (supportMultiWindow)
            {
                LaunchDAppPage page = Application.Current!.Handler.GetServiceProvider().GetServiceOrCreateInstance<LaunchDAppPage>();
                page.ApplyQueryAttributes(parameters);
#if MACCATALYST
                Application.Current.OpenWindow(Platforms.MacCatalyst.DAppWindow.Create(page));
#else
                Application.Current.OpenWindow(new Window(new NavigationPage(page)));
#endif
            }
            else
            {
                await Shell.Current.GoToAsync("launch", parameters);
            }
        }
#endif
    });

    internal static Task LaunchDAppUrlAsync(Uri uri)
    {
        AppShell shell = Application.Current?.Windows
            .OrderByDescending(window => window.IsActivated)
            .Select(window => window.Page)
            .OfType<AppShell>()
            .FirstOrDefault()
            ?? throw new InvalidOperationException("An open OneGate main window is required to open a DApp URL.");
        return shell.GoToAsync("launch", new ShellNavigationQueryParameters { ["uri"] = uri });
    }

    public static AsyncCommand CheckForUpdates { get; } = new(static async parameter =>
    {
        bool silent = parameter is true;
        if (!silent) await Toast.Show(Strings.CheckingForUpdates + "…");
        UpdateService service = Application.Current!.Handler.GetRequiredService<UpdateService>();
        bool updateAvailable;
        try
        {
            updateAvailable = await service.CheckForUpdatesAsync(automatic: silent);
        }
        catch
        {
            if (!silent) await Toast.Show(Strings.OperationFailed);
            return;
        }
        if (updateAvailable)
        {
            if (!silent) await Toast.Show(Strings.NewVersionAvailable);
        }
        else
        {
            if (!silent) await Toast.Show(Strings.NoUpdatesAvailable);
        }
    });

    public static AsyncCommand UpdateApp { get; } = new(static async _ =>
    {
        UpdateService service = Application.Current!.Handler.GetRequiredService<UpdateService>();
        try
        {
            await service.UpdateAsync();
        }
        catch (UpdateUnavailableException)
        {
            await Toast.Show(Strings.NoUpdatesAvailable);
        }
        catch (Exception ex)
        {
            await Toast.Show(ex.Message);
        }
    });
}

partial class AsyncCommand(Func<object?, Task> execute) : Command(async p => await execute(p))
{
    public Task ExecuteAsync(object? parameter = null) => execute(parameter);
}

partial class AsyncCommand<T>(Func<T, Task> execute) : Command(async p => await execute((T)p))
{
    public Task ExecuteAsync(T parameter) => execute(parameter);
}
