#if ANDROID
using Android.App;

namespace NeoOrder.OneGate.Services.Notifications;

internal static partial class ChatReadNotifications
{
    static NotificationManager? Manager => (NotificationManager?)global::Android.App.Application.Context
        .GetSystemService(global::Android.Content.Context.NotificationService);

    static Task<List<Entry>> LoadAsync()
    {
        List<Entry> entries = [];
        foreach (var item in Manager?.GetActiveNotifications() ?? [])
        {
            if (item.Id != 0 || item.Tag is not { } tag || item.Notification?.Extras is not { } extras
                || extras.GetString("og_message") is not { Length: > 0 } message
                || extras.GetString("og_from") is not { Length: > 0 } peer) continue;
            entries.Add(new(tag, message, tag, peer));
        }
        return Task.FromResult(entries);
    }

    static Task RemoveAsync(List<string> ids)
    {
        var manager = Manager;
        foreach (var tag in ids) manager?.Cancel(tag, 0);
        return Task.CompletedTask;
    }
}
#endif
