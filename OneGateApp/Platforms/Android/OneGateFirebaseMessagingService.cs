using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;
using NeoOrder.OneGate.Services.Notifications;

namespace NeoOrder.OneGate.Platforms.Android;

[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class OneGateFirebaseMessagingService : FirebaseMessagingService
{
    public override void OnMessageReceived(RemoteMessage message)
    {
        var data = new Dictionary<string, string>(message.Data, StringComparer.Ordinal);
        if (PushRegistrationService.IsAppForeground || data.GetValueOrDefault("og_kind") != "direct"
            || !data.TryGetValue("og_title", out string? title) || !data.TryGetValue("og_body", out string? body)
            || !NotificationPreferences.Allows(data)) return;

        using var manager = NotificationManagerCompat.From(this);
        if (manager?.AreNotificationsEnabled() != true) return;
        string? identifier = PushNotificationHistory.GetIdentifier(data);
        if (identifier is null || !PushNotificationHistory.Shared.TryClaim(identifier)) return;
        try
        {
            using var intent = new Intent(this, typeof(MainActivity));
            foreach (string key in PushNavigationService.Keys)
                if (data.TryGetValue(key, out string? value)) intent.PutExtra(key, value);
            int id = Guid.NewGuid().GetHashCode();
            using var open = PendingIntent.GetActivity(this, id, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            using var builder = new NotificationCompat.Builder(this, PushRegistrationService.NotificationChannelId);
            builder.SetSmallIcon(Resource.Drawable.ic_stat_onegate);
            builder.SetContentTitle(title);
            builder.SetContentText(body);
            builder.SetContentIntent(open);
            builder.SetAutoCancel(true);
            // The notification must remain identifiable after the app process restarts.
            using var extras = new global::Android.OS.Bundle();
            extras.PutString("og_message", data["og_message"]);
            extras.PutString("og_from", data["og_from"]);
            builder.AddExtras(extras);
            using var notification = builder.Build();
            if (PushRegistrationService.IsAppForeground)
            {
                PushNotificationHistory.Shared.Forget(identifier);
                return;
            }
            manager.Notify(identifier, 0, notification);
            ChatReadNotifications.Posted();
        }
        catch (Java.Lang.SecurityException)
        {
            PushNotificationHistory.Shared.Forget(identifier);
        }
    }

    public override void OnRegistered(string installationId)
    {
        base.OnRegistered(installationId);
        IPlatformApplication.Current!.Services.GetRequiredService<PushRegistrationService>()
            .OnFirebaseRegistered(installationId);
    }
}
