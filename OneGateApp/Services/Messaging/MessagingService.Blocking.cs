using Meshline;
using Meshline.Components;
using Meshline.Identity;
using Meshline.Models.Client;
using Meshline.Models.Protocol;
using Meshline.Storage;
using Meshline.Transport;
using NeoOrder.OneGate.Properties;
using System.Globalization;

namespace NeoOrder.OneGate.Services.Messaging;

public sealed partial class MessagingService
{
    string ChatAccountPrefix => $"neo:{registry.Context.Reference.ToString(CultureInfo.InvariantCulture)}:";

    internal bool IsChatBlocked(string address) => ChatBlockList.Contains(ChatAccountPrefix + address);

    internal string[] GetBlockedChatAddresses() => ChatBlockList.Read()
        .Where(peer => peer.StartsWith(ChatAccountPrefix, StringComparison.Ordinal))
        .Select(peer => peer[ChatAccountPrefix.Length..]).Order(StringComparer.Ordinal).ToArray();

    internal async Task SetChatBlockedAsync(string address, bool blocked, string? localAccountId = null,
        CancellationToken cancellationToken = default)
    {
        await lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            string peer = ChatAccountPrefix + address;
            if (AccountAdapter.ValidateAccountId(peer) is not null) throw new ArgumentException(Strings.ChatInvalidAddress, nameof(address));
            if (localAccountId is not null)
            {
                if (!IsEnabled || AccountId != localAccountId) throw new InvalidOperationException(Strings.ChatAccountChanged);
                EnsureCurrentAccount(sessionWallet!, sessionAccount!);
                _ = GetContactAccountId(address);
            }

            var accounts = ChatBlockList.Read(forUpdate: true);
            if (blocked)
            {
                // Make filtering effective before a read-position update can raise UI or push callbacks.
                if (accounts.Add(peer)) SaveChatBlockList(accounts);
                await MarkBlockedPeerReadInStoredWalletsAsync(peer, cancellationToken);
            }
            else if (accounts.Remove(peer))
            {
                await MarkBlockedPeerReadInStoredWalletsAsync(peer, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                SaveChatBlockList(accounts);
            }
        }
        finally { lifecycleLock.Release(); }
    }

    void SaveChatBlockList(HashSet<string> accounts)
    {
        ChatBlockList.Write(accounts);
        Interlocked.Increment(ref unreadRevision);
        NotifyChanged(MessagingChangeKind.Records | MessagingChangeKind.ReadState);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (isForeground && !disposed) UnreadCountChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    string ChatDatabaseDirectory => Path.Combine(FileSystem.AppDataDirectory, "meshline",
        registry.Context.Reference.ToString(CultureInfo.InvariantCulture), registry.Context.Registry);

    async Task MarkBlockedPeerReadInStoredWalletsAsync(string peer, CancellationToken cancellationToken)
    {
        if (client is not null && AccountId != peer) await MarkChatReadCoreAsync(peer, null, cancellationToken);
        if (!Directory.Exists(ChatDatabaseDirectory)) return;

        foreach (string directory in Directory.EnumerateDirectories(ChatDatabaseDirectory))
        {
            string local = ChatAccountPrefix + Path.GetFileName(directory);
            string path = Path.Combine(directory, "messages.db3");
            if (local == AccountId || local == peer || !File.Exists(path) || AccountAdapter.ValidateAccountId(local) is not null) continue;

            // Use the same local SDK path for inactive wallets, without starting a relay session.
            var options = new ClientOptions { Context = registry.Context, AccountId = local };
            var database = new DatabaseOptions { Path = path };
            await MeshlineDatabase.MigrateAsync(database, cancellationToken);
            await using var pool = new RelayClientPool(options, registry);
            await using var inactive = new MeshlineClient(options, database, pool, new MeshlineSecretProtector());
            await inactive.InitializeAsync(cancellationToken);
            await inactive.MarkReadAsync(peer, cancellationToken);
        }
    }

    async Task MarkStoredBlockedChatsReadAsync(MeshlineClient current, CancellationToken cancellationToken)
    {
        var blockedAccounts = ChatBlockList.Read();
        if (blockedAccounts.Count == 0) return;
        var unread = new List<string>();
        await using (var reader = await current.GetConversationsAsync(
            new() { Kind = ConversationKind.Direct, UnreadOnly = true }, cancellationToken))
        {
            while (await reader.ReadNextAsync(100, cancellationToken) is { Count: > 0 } batch)
                foreach (var conversation in batch)
                    if (blockedAccounts.Contains(conversation.ConversationId)) unread.Add(conversation.ConversationId);
        }
        foreach (string peer in unread) await current.MarkReadAsync(peer, cancellationToken);
    }

    void OnIncomingBlockedChats(object? sender, MessageReceivedEventArgs args)
    {
        var current = client;
        string? local = AccountId;
        if (current is null || !ReferenceEquals(sender, current.MessageManager) || local is null) return;
        var blockedAccounts = ChatBlockList.Read();
        if (blockedAccounts.Count == 0) return;
        var arrivals = args.Messages.Where(message => message.Recipient == local && message.Key.Sender != local
            && message.LocalSequence > 0 && blockedAccounts.Contains(message.Key.Sender))
            .GroupBy(message => message.Key.Sender)
            .Select(group => (Peer: group.Key, Sequence: group.Max(message => message.LocalSequence))).ToArray();
        if (arrivals.Length > 0) _ = MarkIncomingBlockedChatsReadAsync(current, arrivals);
    }

    async Task MarkIncomingBlockedChatsReadAsync(MeshlineClient current, (string Peer, long Sequence)[] arrivals)
    {
        await lifecycleLock.WaitAsync();
        try
        {
            if (disposed || !ReferenceEquals(client, current)) return;
            using var operation = CreateOperation(CancellationToken.None);
            foreach (var (peer, sequence) in arrivals) await MarkChatReadCoreAsync(peer, sequence, operation.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Chat] Could not mark blocked chat messages read: {ex.GetType().Name}."); }
        finally { lifecycleLock.Release(); }
    }
}
