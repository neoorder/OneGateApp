using Meshline.Identity;
using Meshline.Models;
using Meshline.Models.Protocol;
using NeoOrder.OneGate.Pages;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services.Messaging;

namespace NeoOrder.OneGate.Services.Notifications;

/// <summary>Notification data is an untrusted navigation hint, never a message or read receipt.</summary>
public sealed class PushNavigationService(MessagingService messaging)
{
    internal static readonly string[] Keys = ["og_v", "og_network", "og_to", "og_device", "og_kind", "og_from", "og_message", "og_subject"];
    Target? pending;
    readonly HashSet<Target> handled = [];
    readonly Queue<Target> history = [];
    bool opening;
    bool foreground;
    bool interrupted;

    public void Receive(IReadOnlyDictionary<string, string> values)
    {
        if (Parse(values) is not { } target) return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (handled.Contains(target)) return;
            // A duplicate can arrive before the in-flight navigation reaches its finally block.
            if (pending is { } previous && previous != target) Remember(previous);
            pending = target;
            TryOpen();
        });
    }

    void Remember(Target target)
    {
        if (!handled.Add(target)) return;
        history.Enqueue(target);
        if (history.Count > 128) handled.Remove(history.Dequeue());
    }

    public void SetForeground(bool visible)
    {
        foreground = visible;
        if (!visible && opening) interrupted = true;
        if (visible) TryOpen();
    }

    public void TryOpen() => MainThread.BeginInvokeOnMainThread(OpenAsync);

    async void OpenAsync()
    {
        if (opening || !foreground || pending is not { } target || Shell.Current is not AppShell shell) return;
        bool IsCurrent() => !interrupted && foreground && Shell.Current == shell && pending == target;
        bool consumed = false;
        interrupted = false;
        opening = true;
        try
        {
            var identity = await messaging.GetPushNavigationIdentityAsync();
            if (!IsCurrent()) return;
            if (identity is null) return; // App startup / wallet entry will notify us again.
            consumed = true;
            if (identity.Value.Network != target.Network || identity.Value.Account != target.Account)
            {
                await shell.GoToAsync("//home");
                if (!IsCurrent()) { consumed = false; return; }
                await shell.DisplayAlertAsync(Strings.ChatEnableNotifications, Strings.ChatPushOtherAccount, Strings.OK);
                return;
            }
            if (identity.Value.Device != target.Device) return;
            if (target.Kind == "direct" && shell.CurrentPage is ChatPage current && current.Address == target.Sender.Split(':')[2]) return;
            await shell.GoToAsync("//home");
            // A later tap can replace this one while Shell is navigating. Keep an interrupted tap for resume.
            if (!IsCurrent()) { consumed = false; return; }
            if (shell.CurrentPage is HomePage home) home.ShowChatSection();
            if (target.Kind != "direct") return;
            // Account/wallet changes during navigation must not open another account's conversation.
            var latest = await messaging.GetPushNavigationIdentityAsync();
            if (!IsCurrent()) { consumed = false; return; }
            if (latest != identity) return;
            await shell.GoToAsync("chat", new ShellNavigationQueryParameters { ["address"] = target.Sender.Split(':')[2], ["pushIdentity"] = identity.Value });
        }
        catch (OperationCanceledException) when (interrupted) { consumed = false; }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Push] Navigation failed: {ex.GetType().Name}."); }
        finally
        {
            if (consumed && pending == target)
            {
                pending = null;
                Remember(target);
            }
            opening = false;
            // Resume can arrive before the previous await completes and find opening still set.
            if (foreground && pending is not null && !IsCurrent()) TryOpen();
        }
    }

    static Target? Parse(IReadOnlyDictionary<string, string> values)
    {
        string Read(string key) => values.GetValueOrDefault(key) ?? "";
        if (Read("og_v") != "1" || !NetworkContext.TryParse(Read("og_network"), out var network)) return null;
        string account = Read("og_to"), sender = Read("og_from"), device = Read("og_device"), message = Read("og_message");
        // AccountAdapter throws for missing or unsupported namespaces.
        string prefix = $"neo:{network.Reference}:";
        if (!account.StartsWith(prefix, StringComparison.Ordinal) || !sender.StartsWith(prefix, StringComparison.Ordinal)) return null;
        if (AccountAdapter.ValidateAccountId(account) is not null || AccountAdapter.ValidateAccountId(sender) is not null
            || Identifiers.ValidateDeviceId(device) is not null || Identifiers.ValidateMessageId(message) is not null) return null;
        string kind = Read("og_kind") is "direct" ? "direct" : "other";
        return new(network.ToString(), account, device, sender, message, kind);
    }

    sealed record Target(string Network, string Account, string Device, string Sender, string Message, string Kind);
}
