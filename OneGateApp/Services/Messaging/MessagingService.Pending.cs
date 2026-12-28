using Meshline.Models.Client;
using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using System.Diagnostics;

namespace NeoOrder.OneGate.Services.Messaging;

public sealed partial class MessagingService
{
    readonly object pendingLock = new();
    readonly Dictionary<Guid, PendingChatMessage> pendingMessages = [];
    readonly Dictionary<(string AccountId, string Address), SemaphoreSlim> submissionLocks = [];

    SemaphoreSlim GetSubmissionLock(string accountId, string address)
    {
        lock (pendingLock)
        {
            var key = (accountId, address.Trim());
            if (!submissionLocks.TryGetValue(key, out var gate)) submissionLocks[key] = gate = new(1, 1);
            return gate;
        }
    }

    internal Guid QueueChatMessage(string localAccountId, string address, ChatMessageContent content,
        MessageRef? replyTo = null, bool clearDraft = false)
    {
        if (string.IsNullOrWhiteSpace(content.Text)) throw new ArgumentException(Strings.ChatMessageEmpty, nameof(content));
        ValidatePendingAccount(localAccountId);
        string recipient = GetContactAccountId(address);
        if (replyTo is not null && replyTo.Sender != localAccountId && replyTo.Sender != recipient)
            throw new InvalidOperationException(Strings.ChatQuotedMessageUnavailable);
        var message = new PendingChatMessage(Guid.NewGuid(), localAccountId, address.Trim(), content.Text, DateTimeOffset.UtcNow)
        {
            ContentType = content.ContentType,
            ReplyTo = replyTo
        };
        lock (pendingLock)
        {
            pendingMessages.Add(message.Id, message);
            // Persist immediately, even while an earlier send holds the conversation queue.
            if (clearDraft) TakeChatDraft(message);
            var stored = QueuePendingMessageStorage(message with { ErrorMessage = Strings.OperationCancelled });
            SubmitPendingMessage(message, stored);
        }
        NotifyChanged();
        return message.Id;
    }

    public void RetryPendingMessage(Guid id)
    {
        lock (pendingLock)
        {
            if (!pendingMessages.TryGetValue(id, out var message) || message.ErrorMessage is null
                || message.SendStatus is not null) return;
            ValidatePendingAccount(message.LocalAccountId);
            message = message with { ErrorMessage = null, HasSubmissionStarted = false };
            pendingMessages[id] = message;
            // The old failure stays retryable on disk until the new attempt reaches the SDK.
            SubmitPendingMessage(message);
        }
        NotifyChanged();
    }

    public PendingChatMessage[] GetPendingChatMessages(string localAccountId, string address)
    {
        lock (pendingLock)
            return pendingMessages.Values.Where(message => message.LocalAccountId == localAccountId && message.Address == address)
                .OrderBy(message => message.CreatedAt).ToArray();
    }

    public (PendingChatMessage[] Confirmed, PendingChatMessage[] Remaining) ReconcilePendingMessages(
        string localAccountId, string address, HashSet<string> savedMessageIds)
    {
        lock (pendingLock)
        {
            var pending = GetPendingChatMessages(localAccountId, address);
            var confirmed = pending.Where(message => message.SendStatus is { } status && savedMessageIds.Contains(status.MessageId)).ToArray();
            foreach (var message in confirmed)
                pendingMessages.Remove(message.Id);
            return (confirmed, pending.Where(message => pendingMessages.ContainsKey(message.Id)).ToArray());
        }
    }

    void ValidatePendingAccount(string localAccountId)
    {
        if (!IsEnabled) throw new InvalidOperationException(Strings.ChatEnableFirst);
        if (AccountId != localAccountId) throw new InvalidOperationException(Strings.ChatAccountChanged);
        EnsureCurrentAccount(sessionWallet!, sessionAccount!);
    }

    // Called under pendingLock. Keep click order and bind queued work to this session.
    void SubmitPendingMessage(PendingChatMessage message, Task? storageReady = null)
    {
        var gate = GetSubmissionLock(message.LocalAccountId, message.Address);
        var cancellation = CreateOperation(CancellationToken.None);
        // Join the conversation queue before scheduling work, preserving click order.
        var ready = gate.WaitAsync(cancellation.Token);
        _ = Task.Run(async () =>
        {
            using (cancellation)
            {
                bool entered = false;
                try
                {
                    await ready;
                    entered = true;
                    if (storageReady is not null) await storageReady;
                    await SubmitChatMessageAsync(message, cancellation.Token);
                }
                catch (Exception ex)
                {
                    Task? save = null;
                    lock (pendingLock)
                        if (pendingMessages.TryGetValue(message.Id, out var current))
                        {
                            pendingMessages[message.Id] = current = current with
                            {
                                ErrorMessage = cancellation.IsCancellationRequested ? Strings.OperationCancelled : ex.Message
                            };
                            if (current.SendStatus is null) save = QueuePendingMessageStorage(current);
                        }
                    // Keep the failed bubble in memory even when local persistence is unavailable.
                    if (save is not null)
                        try { await save; }
                        catch { /* The storage observer reports the failure. */ }
                }
                finally { if (entered) gate.Release(); }
            }
            NotifyChanged();
        });
    }

    readonly HashSet<string> loadedPendingAccounts = [];
    Task pendingStorageWrites = Task.CompletedTask;

    // Called under lifecycleLock, before this account can queue or retry messages.
    async Task LoadPendingMessagesAsync(string accountId, CancellationToken cancellationToken)
    {
        if (loadedPendingAccounts.Contains(accountId)) return;
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await database.UnsentChatMessages.AsNoTracking().Where(p => p.LocalAccountId == accountId)
            .ToArrayAsync(cancellationToken);
        foreach (var stored in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stored.Id == Guid.Empty || string.IsNullOrWhiteSpace(stored.PeerAddress)
                || string.IsNullOrWhiteSpace(stored.Text) || stored.CreatedAt == default
                || (stored.ReplyToSenderAccountId is null) != (stored.ReplyToMessageId is null)) continue;
            try
            {
                // SQLite does not preserve DateTime.Kind; stored message timestamps are always UTC.
                var createdAt = new DateTimeOffset(DateTime.SpecifyKind(stored.CreatedAt, DateTimeKind.Utc));
                MessageRef? replyTo = stored.ReplyToSenderAccountId is null ? null
                    : new() { Sender = stored.ReplyToSenderAccountId, MessageId = stored.ReplyToMessageId! };
                // An interrupted SDK call may already have committed. Never retry it on restart.
                var message = new PendingChatMessage(stored.Id, accountId, stored.PeerAddress, stored.Text, createdAt)
                {
                    ContentType = stored.ContentType, ReplyTo = replyTo, ErrorMessage = stored.ErrorMessage,
                    IsUnconfirmed = stored.ErrorMessage is null
                };
                lock (pendingLock) pendingMessages.TryAdd(message.Id, message);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                Debug.WriteLine($"[Meshline] Unsent message could not be read: {ex}");
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        loadedPendingAccounts.Add(accountId);
    }

    // Called under pendingLock. Preserve write ordering across failures and retries.
    Task QueuePendingMessageStorage(PendingChatMessage message, bool remove = false)
    {
        var previous = pendingStorageWrites;
        var write = Task.Run(async () =>
        {
            try { await previous; }
            catch { /* A previous failed write must not prevent later updates. */ }
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (remove)
            {
                await database.UnsentChatMessages.Where(p => p.Id == message.Id && p.LocalAccountId == message.LocalAccountId)
                    .ExecuteDeleteAsync();
                return;
            }

            var key = (message.LocalAccountId, message.Address);
            bool MovingDraft()
            {
                lock (draftsLock) return draftMoves.GetValueOrDefault(key) == message.Id;
            }

            bool transfer = MovingDraft();
            if (transfer) await draftStorageLock.WaitAsync();
            try
            {
                // A newer draft may have committed while waiting for the writer.
                await using var transaction = transfer && MovingDraft() ? await database.Database.BeginTransactionAsync() : null;
                await database.Database.ExecuteSqlAsync($"""
                    INSERT INTO [UnsentChatMessages]([Id], [LocalAccountId], [PeerAddress], [Text], [ContentType], [CreatedAt],
                        [ReplyToSenderAccountId], [ReplyToMessageId], [ErrorMessage])
                    VALUES({message.Id}, {message.LocalAccountId}, {message.Address}, {message.Text}, {message.ContentType}, {message.CreatedAt.UtcDateTime},
                        {message.ReplyTo?.Sender}, {message.ReplyTo?.MessageId}, {message.ErrorMessage})
                    ON CONFLICT([Id]) DO UPDATE SET
                        [LocalAccountId] = excluded.[LocalAccountId], [PeerAddress] = excluded.[PeerAddress],
                        [Text] = excluded.[Text], [ContentType] = excluded.[ContentType], [CreatedAt] = excluded.[CreatedAt],
                        [ReplyToSenderAccountId] = excluded.[ReplyToSenderAccountId], [ReplyToMessageId] = excluded.[ReplyToMessageId],
                        [ErrorMessage] = excluded.[ErrorMessage]
                    """);
                if (transaction is not null)
                {
                    await database.ChatDrafts.Where(p => p.LocalAccountId == message.LocalAccountId && p.PeerAddress == message.Address)
                        .ExecuteDeleteAsync();
                    await transaction.CommitAsync();
                    lock (draftsLock)
                    {
                        if (draftMoves.GetValueOrDefault(key) != message.Id) return;
                        draftMoves.Remove(key);
                        // Sending can commit the last edit that previously failed to save.
                        if (!draftSaveErrors.Contains(key.LocalAccountId)
                            || pendingDraftWrites.Keys.Any(p => p.AccountId == key.LocalAccountId)
                            || draftMoves.Keys.Any(p => p.AccountId == key.LocalAccountId)) return;
                    }
                    SetDraftStorageError(key.LocalAccountId, loading: false, failed: false);
                }
            }
            finally { if (transfer) draftStorageLock.Release(); }
        });
        pendingStorageWrites = write;
        _ = ObservePendingStorageAsync(write);
        return write;
    }

    static async Task ObservePendingStorageAsync(Task write)
    {
        try { await write; }
        catch (Exception ex) { Debug.WriteLine($"[Meshline] Unsent message storage failed: {ex.Message}"); }
    }

    async Task FlushPendingMessageStorageAsync()
    {
        Task write;
        lock (pendingLock) write = pendingStorageWrites;
        try { await write; }
        catch { /* Already reported; keep in-memory entries available. */ }
    }
}
