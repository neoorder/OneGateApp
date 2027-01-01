using Meshline;
using Meshline.Models;
using Meshline.Models.Client;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace NeoOrder.OneGate.Services.Notifications;

internal static partial class ChatReadNotifications
{
    internal sealed record Entry(string Id, string MessageId, string Identity, string Peer)
    {
        internal long? Sequence { get; set; }
    }

    static Entry? FromData(string id, IReadOnlyDictionary<string, string> data) =>
        data.GetValueOrDefault("og_kind") == "direct" && PushNotificationHistory.GetIdentifier(data) is { } identity
            ? new(id, data["og_message"], identity, data["og_from"]) : null;

    static volatile Session? current;

    internal static void EnterForeground(MeshlineClient client, NetworkContext network, CancellationToken token)
    {
        if (current?.Client == client) return;
        var session = new Session(client, network, token);
        current = session;
        _ = Task.Run(session.RefreshAsync);
    }

    internal static void LeaveForeground() => current = null;

    // A background post can finish just after the foreground snapshot started.
    internal static void Posted()
    {
        if (current is { } session) _ = Task.Run(session.RefreshAsync);
    }

    internal static void Read(MeshlineClient client, string peer, long? through)
    {
        if (current is { } session && session.Client == client) session.Read(peer, through);
    }

    sealed class Session(MeshlineClient client, NetworkContext network, CancellationToken token)
    {
        readonly SemaphoreSlim gate = new(1, 1);
        readonly ConcurrentDictionary<string, List<Entry>> pending = new(StringComparer.Ordinal);
        internal MeshlineClient Client => client;
        bool IsCurrent => current == this && !token.IsCancellationRequested;

        internal void Read(string peer, long? through)
        {
            // A read racing the initial scan is covered by the persisted state check below.
            if (pending.ContainsKey(peer)) _ = Task.Run(() => ReconcileAsync(peer, through));
        }

        internal async Task RefreshAsync()
        {
            await gate.WaitAsync();
            try
            {
                if (!IsCurrent || client.Device is not { } device) return;
                var entries = await LoadAsync();
                if (!IsCurrent) return;
                var identity = new Dictionary<string, string>
                {
                    ["og_v"] = "1", ["og_network"] = network.ToString(), ["og_to"] = device.Account,
                    ["og_device"] = device.GetDeviceId(network)
                };
                pending.Clear();
                foreach (var entry in entries)
                {
                    identity["og_from"] = entry.Peer;
                    identity["og_message"] = entry.MessageId;
                    if (PushNotificationHistory.GetIdentifier(identity) != entry.Identity) continue;
                    pending.GetOrAdd(entry.Peer, _ => []).Add(entry);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Push] Could not index chat notifications: {ex.GetType().Name}.");
                return;
            }
            finally { gate.Release(); }

            // Includes late alerts for messages already read before this activation.
            foreach (string peer in pending.Keys) await ReconcileAsync(peer, null);
        }

        async Task ReconcileAsync(string peer, long? through)
        {
            await gate.WaitAsync();
            try
            {
                if (!IsCurrent || !pending.TryGetValue(peer, out var entries)) return;
                foreach (var entry in entries)
                {
                    if (entry.Sequence.HasValue) continue;
                    var message = await client.MessageManager.GetMessageAsync(new() { Sender = peer, MessageId = entry.MessageId }, token);
                    if (message is not null && message.Recipient == client.Device?.Account)
                        entry.Sequence = message.LocalSequence;
                }
                if (entries.Min(entry => entry.Sequence) is not { } first || !IsCurrent) return;
                long limit = through ?? await GetReadLimitAsync(peer, first);
                var ids = entries.Where(entry => entry.Sequence <= limit).Select(entry => entry.Id).ToList();
                if (ids.Count == 0 || !IsCurrent) return;
                await RemoveAsync(ids);
                entries.RemoveAll(entry => entry.Sequence <= limit);
                if (entries.Count == 0) pending.TryRemove(peer, out _);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Push] Could not dismiss chat notifications: {ex.GetType().Name}.");
            }
            finally { gate.Release(); }
        }

        async Task<long> GetReadLimitAsync(string peer, long first)
        {
            // The SDK exposes an unread count, not the cursor. Freeze history first so a later
            // arrival can only increase the count and leave more notifications intact.
            await using var history = await client.MessageManager.GetMessageHistoryAsync(peer,
                new HistoryRange { After = first - 1, Before = 9_007_199_254_740_991 }, token);
            var conversation = await client.GetConversationAsync(peer, token);
            if (conversation is null) return 0;
            long unread = conversation.UnreadCount;
            if (unread == 0) return long.MaxValue;
            while (await history.ReadNextAsync(32, token) is { Count: > 0 } batch)
                for (int i = batch.Count - 1; i >= 0; i--)
                    if (batch[i].Key.Sender == peer && --unread == 0) return batch[i].LocalSequence - 1;
            return 0;
        }
    }
}
