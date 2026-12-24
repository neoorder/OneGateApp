using NeoOrder.OneGate.Pages;
using NeoOrder.OneGate.Services;

namespace NeoOrder.OneGate.Models.AppLinks;

// Scanned game links have one app ID after /play/. Other HTTPS links
// continue to open in the system browser.
sealed class NeoOSGameLink : AppLinkAction
{
    readonly Uri uri;

    NeoOSGameLink(Uri uri) => this.uri = uri;

    public static new NeoOSGameLink? TryCreate(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Authority.Equals("apps.neoos.network", StringComparison.OrdinalIgnoreCase)
            || uri.UserInfo.Length != 0 || uri.Segments is not ["/", "play/", var segment])
            return null;

        string appId = Uri.UnescapeDataString(segment.TrimEnd('/'));
        return string.IsNullOrWhiteSpace(appId) || appId.Contains('/') || appId.Contains('\\')
            ? null : new NeoOSGameLink(uri);
    }

    protected override string Route => "launch";

    protected override Page CreatePage(IServiceProvider serviceProvider) =>
        serviceProvider.GetServiceOrCreateInstance<LaunchDAppPage>();

    protected override IDictionary<string, object> CreateQuery() =>
        new Dictionary<string, object> { ["uri"] = uri };
}
