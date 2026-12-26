#if ANDROID
using AndroidX.WebKit;
using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Pages;

partial class LaunchDAppPage
{
    internal static (bool CanLaunch, bool CanPreview, string? PackageName) GetWebViewSupport()
    {
        string? packageName = null;
        try
        {
            packageName = WebViewCompat.GetCurrentWebViewPackage(global::Android.App.Application.Context)?.PackageName;
            if (packageName is null) return (false, false, null);
            return (WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript), true, packageName);
        }
        catch (Exception)
        {
            // A broken provider may still have a known store listing.
            return (false, false, packageName);
        }
    }

    void PromptForWebViewUpdate(string? packageName, bool canPreview)
    {
        TaskCompletionSource? pageLoaded = null;
        if (!canPreview)
        {
            launchState = LaunchState.ShowingUpdate;
        }
        else
        {
            // Show the site behind the alert without exposing the wallet bridge.
            var preview = new WebView { IsEnabled = false, InputTransparent = true };
            preview.HandlerChanged += (_, _) =>
            {
                // Suppress JavaScript dialogs without disabling page rendering.
                if (preview.Handler?.PlatformView is global::Android.Webkit.WebView native)
                    native.SetWebChromeClient(null);
            };
            preview.Navigating += OnNavigating;
            pageLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
            preview.Navigated += (_, _) => pageLoaded.TrySetResult();
            Content = preview;
            SafeAreaEdges = SafeAreaEdges.All;
            Shell.SetTabBarIsVisible(this, false);
        }
        Unloaded += (_, _) =>
        {
            launchState = LaunchState.Closed;
            if (Content is WebView preview)
                preview.Handler?.DisconnectHandler();
        };
        Loaded += OnLoaded;

        async void OnLoaded(object? sender, EventArgs e)
        {
            Loaded -= OnLoaded;
            // A slow or unresponsive site must not prevent the update prompt.
            if (pageLoaded is not null)
                await Task.WhenAny(pageLoaded.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            if (launchState == LaunchState.Closed || !IsLoaded) return;

            launchState = LaunchState.ShowingUpdate;
            bool update = await DisplayAlertAsync(Strings.WebViewUpdateRequired, Strings.WebViewUpdateRequiredText, Strings.UpdateNow, Strings.CloseDApp);
            if (launchState == LaunchState.Closed) return;
            launchState = LaunchState.Closed;
            if (update)
            {
                string id = Uri.EscapeDataString(packageName ?? "com.google.android.webview");
                if (!await TryOpenStoreAsync($"market://details?id={id}") &&
                    !await TryOpenStoreAsync($"https://play.google.com/store/apps/details?id={id}"))
                    await DisplayAlertAsync(Strings.WebViewUpdateRequired, Strings.WebViewUpdateOpenFailed, Strings.OK);
            }
            await CloseDAppAsync();
        }
    }

    static async Task<bool> TryOpenStoreAsync(string uri)
    {
        try
        {
            // Open directly so Android package visibility does not hide an installed store.
            return await Launcher.OpenAsync(uri);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
#endif
