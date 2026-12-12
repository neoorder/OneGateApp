namespace NeoOrder.OneGate.Models.AppLinks;

// Scanned game links have one app ID after /play/. Other HTTPS links
// continue to open in the system browser.
static class NeoOSGameLink
{
    public static bool IsGamePlayUrl(Uri uri)
    {
        return uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps
            && uri.Authority.Equals("apps.neoos.network", StringComparison.OrdinalIgnoreCase)
            && uri.Segments is ["/", "play/", var appId]
            && !string.IsNullOrWhiteSpace(Uri.UnescapeDataString(appId.TrimEnd('/')));
    }
}
