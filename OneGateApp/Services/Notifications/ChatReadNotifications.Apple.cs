#if IOS || MACCATALYST
using UserNotifications;

namespace NeoOrder.OneGate.Services.Notifications;

internal static partial class ChatReadNotifications
{
    static async Task<List<Entry>> LoadAsync()
    {
        List<Entry> entries = [];
        foreach (var item in await UNUserNotificationCenter.Current.GetDeliveredNotificationsAsync())
        {
            var request = item.Request;
            if (FromData(request.Identifier, PushNotificationDelegate.ReadData(request.Content.UserInfo)) is not { } entry)
                continue;
            if (request.Trigger is UNPushNotificationTrigger
#if MACCATALYST
                || request.Identifier == "onegate.local." + entry.Identity
#endif
                ) entries.Add(entry);
        }
        return entries;
    }

    static Task RemoveAsync(List<string> ids)
    {
        UNUserNotificationCenter.Current.RemoveDeliveredNotifications(ids.ToArray());
        return Task.CompletedTask;
    }
}
#endif
