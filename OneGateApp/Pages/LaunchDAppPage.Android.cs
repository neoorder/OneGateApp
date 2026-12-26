#if ANDROID
using AndroidX.WebKit;
using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Pages;

partial class LaunchDAppPage
{
    internal static bool IsWebViewSupported(out string? packageName)
    {
        packageName = null;
        try
        {
            packageName = WebViewCompat.GetCurrentWebViewPackage(global::Android.App.Application.Context)?.PackageName;
            return packageName is not null && WebViewFeature.IsFeatureSupported(WebViewFeature.DocumentStartScript);
        }
        catch (Exception)
        {
            // AndroidX can fail to initialize a disabled or broken WebView provider.
            return false;
        }
    }

    void PromptForWebViewUpdate(string? packageName)
    {
        Loaded += OnLoaded;

        async void OnLoaded(object? sender, EventArgs e)
        {
            Loaded -= OnLoaded;
            if (await DisplayAlertAsync(Strings.WebViewUpdateRequired, Strings.WebViewUpdateRequiredText, Strings.UpdateNow, Strings.CloseDApp))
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
