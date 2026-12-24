namespace NeoOrder.OneGate.Services;

sealed class WebViewLaunchSupport(bool documentStartScriptSupported, string? providerPackage)
{
    const string DefaultProviderPackage = "com.google.android.webview";

    public bool CanLaunchDApp => documentStartScriptSupported;

    public async Task<bool> OpenUpdateAsync(Func<Uri, Task<bool>> tryOpen)
    {
        string package = Uri.EscapeDataString(string.IsNullOrWhiteSpace(providerPackage)
            ? DefaultProviderPackage
            : providerPackage);
        try
        {
            if (await tryOpen(new Uri($"market://details?id={package}"))) return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failing store handler can still leave a working browser.
        }
        return await tryOpen(new Uri($"https://play.google.com/store/apps/details?id={package}"));
    }
}
