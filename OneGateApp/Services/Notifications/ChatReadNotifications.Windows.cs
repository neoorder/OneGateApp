#if WINDOWS
using Microsoft.Windows.AppNotifications;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace NeoOrder.OneGate.Services.Notifications;

internal static partial class ChatReadNotifications
{
    static async Task<List<Entry>> LoadAsync()
    {
        List<Entry> entries = [];
        foreach (var notification in await AppNotificationManager.Default.GetAllAsync())
        {
            if (notification.Group != "messages" || notification.Id == 0) continue;
            string? launch;
            try { launch = (string?)XElement.Parse(notification.Payload).Attribute("launch"); }
            catch (XmlException) { continue; }
            if (string.IsNullOrEmpty(launch)) continue;

            // AppNotificationBuilder.AddArgument encodes the launch arguments as key=value;key=value.
            var data = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string pair in launch.Split(';'))
            {
                int separator = pair.IndexOf('=');
                if (separator > 0) data[pair[..separator]] = Uri.UnescapeDataString(pair[(separator + 1)..]);
            }
            var entry = FromData(notification.Id.ToString(CultureInfo.InvariantCulture), data);
            if (entry is not null && notification.Tag == entry.Identity[..16]) entries.Add(entry);
        }
        return entries;
    }

    static async Task RemoveAsync(List<string> ids)
    {
        var manager = AppNotificationManager.Default;
        await Task.WhenAll(ids.Select(id => manager.RemoveByIdAsync(uint.Parse(id, CultureInfo.InvariantCulture)).AsTask()));
    }
}
#endif
