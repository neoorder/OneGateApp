using Meshline.Models.Client;
using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using System.Diagnostics;

namespace NeoOrder.OneGate.Services.Messaging;

public sealed partial class MessagingService
{
    readonly object draftsLock = new();
    // Keep editing in memory; persist changed conversations in the background.
    readonly Dictionary<(string AccountId, string Address), StoredChatDraft> chatDrafts = [];

    public (string Text, MessageRef? ReplyTo) GetChatDraft(string localAccountId, string address)
    {
        lock (draftsLock)
            return chatDrafts.TryGetValue((localAccountId, address.Trim()), out var draft)
                ? (new ChatMessageContent(draft.Text).ToEditorText(), draft.ReplyTo) : ("", null);
    }

    public DateTimeOffset? GetChatDraftUpdatedAt(string localAccountId, string address)
    {
        lock (draftsLock)
            return chatDrafts.GetValueOrDefault((localAccountId, address.Trim()))?.UpdatedAt;
    }

    Dictionary<string, (string Text, DateTimeOffset UpdatedAt)> GetChatDrafts(string localAccountId)
    {
        lock (draftsLock)
            return chatDrafts.Where(p => p.Key.AccountId == localAccountId
                    && (!string.IsNullOrWhiteSpace(p.Value.Text) || p.Value.ReplyTo is not null))
                .ToDictionary(p => p.Key.Address,
                    p => (string.IsNullOrWhiteSpace(p.Value.Text) ? Strings.ChatQuotedMessage : p.Value.Text, p.Value.UpdatedAt),
                    StringComparer.Ordinal);
    }

    public void SetChatDraft(string localAccountId, string address, string text, MessageRef? replyTo = null)
    {
        lock (draftsLock)
        {
            var key = (localAccountId, address.Trim());
            if (text.Length == 0 && replyTo is null)
            {
                if (!chatDrafts.Remove(key)) return;
                pendingDraftWrites[key] = null;
            }
            else
            {
                string plainText = ChatMessageContent.FromEditor(text).Text;
                if (chatDrafts.TryGetValue(key, out var draft) && draft.Text == plainText && draft.ReplyTo == replyTo) return;
                var updated = new StoredChatDraft(plainText, DateTimeOffset.UtcNow, replyTo);
                chatDrafts[key] = updated;
                pendingDraftWrites[key] = updated;
            }
            ScheduleDraftSave();
        }
    }

    sealed record StoredChatDraft(string Text, DateTimeOffset UpdatedAt, MessageRef? ReplyTo = null);

    readonly SemaphoreSlim draftStorageLock = new(1, 1);
    readonly HashSet<string> loadedDraftAccounts = [];
    readonly HashSet<string> draftLoadErrors = [];
    readonly HashSet<string> draftSaveErrors = [];
    readonly Dictionary<(string AccountId, string Address), StoredChatDraft?> pendingDraftWrites = [];
    CancellationTokenSource? draftSaveDelay;

    // A draft belongs to its queued message until the transfer or a newer edit commits.
    readonly Dictionary<(string AccountId, string Address), Guid> draftMoves = [];

    void TakeChatDraft(PendingChatMessage message)
    {
        lock (draftsLock)
        {
            var key = (message.LocalAccountId, message.Address);
            draftMoves[key] = message.Id;
            chatDrafts.Remove(key);
            pendingDraftWrites.Remove(key);
        }
    }

    public event EventHandler? DraftStorageChanged;

    public bool HasDraftStorageError(string localAccountId)
    {
        lock (draftsLock) return draftLoadErrors.Contains(localAccountId) || draftSaveErrors.Contains(localAccountId);
    }

    public async Task RetryChatDraftStorageAsync(string localAccountId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Commit local edits/deletions before retrying restoration. Canceling the wait must not discard a save.
        await Task.Run(() => SaveChatDraftsAsync(localAccountId)).WaitAsync(cancellationToken);
        await Task.Run(() => LoadChatDraftsAsync(localAccountId, cancellationToken, force: true), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        NotifyChanged();
    }

    async Task LoadChatDraftsAsync(string accountId, CancellationToken cancellationToken, bool force = false)
    {
        lock (draftsLock)
            if (!force && loadedDraftAccounts.Contains(accountId)) return;
        await draftStorageLock.WaitAsync(cancellationToken);
        try
        {
            lock (draftsLock)
                if (!force && loadedDraftAccounts.Contains(accountId)) return;
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var rows = await database.ChatDrafts.AsNoTracking().Where(p => p.LocalAccountId == accountId)
                .ToArrayAsync(cancellationToken);
            var drafts = new Dictionary<string, StoredChatDraft>(StringComparer.Ordinal);
            bool invalidDrafts = false;
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (row.Text is null || row.UpdatedAt == default
                    || (row.ReplyToSenderAccountId is null) != (row.ReplyToMessageId is null))
                {
                    Debug.WriteLine("[Meshline] Stored draft has missing or invalid fields.");
                    invalidDrafts = true;
                    continue;
                }
                try
                {
                    // SQLite does not preserve DateTime.Kind; stored draft timestamps are always UTC.
                    var updatedAt = new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc));
                    MessageRef? replyTo = row.ReplyToSenderAccountId is null ? null
                        : new() { Sender = row.ReplyToSenderAccountId, MessageId = row.ReplyToMessageId! };
                    drafts[row.PeerAddress] = new(row.Text, updatedAt, replyTo);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    Debug.WriteLine($"[Meshline] Stored draft could not be read: {ex}");
                    invalidDrafts = true;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            lock (draftsLock)
                foreach (var (address, draft) in drafts)
                {
                    var key = (accountId, address);
                    // An edit or deletion made while reading always wins over the stored snapshot.
                    if (!chatDrafts.ContainsKey(key) && !pendingDraftWrites.ContainsKey(key) && !draftMoves.ContainsKey(key))
                        chatDrafts[key] = draft;
                }
            // Keep valid drafts usable without repeatedly reading a damaged row on every chat operation.
            // Explicit retry can reread the snapshot; malformed records remain untouched on disk.
            lock (draftsLock) loadedDraftAccounts.Add(accountId);
            SetDraftStorageError(accountId, loading: true, failed: invalidDrafts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Meshline] Draft loading failed: {ex}");
            // Leave both disk and in-memory drafts intact; a later opening can retry the read.
            SetDraftStorageError(accountId, loading: true, failed: true);
        }
        finally { draftStorageLock.Release(); }
    }

    // Called under draftsLock. Debounce keystrokes without delaying editor updates.
    void ScheduleDraftSave()
    {
        draftSaveDelay?.Cancel();
        draftSaveDelay?.Dispose();
        draftSaveDelay = new();
        var token = draftSaveDelay.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(350, token);
                await SaveChatDraftsAsync();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        });
    }

    public Task FlushChatDraftsAsync()
    {
        lock (draftsLock)
        {
            draftSaveDelay?.Cancel();
            draftSaveDelay?.Dispose();
            draftSaveDelay = null;
            return pendingDraftWrites.Count == 0 ? Task.CompletedTask : Task.Run(() => SaveChatDraftsAsync());
        }
    }

    async Task SaveChatDraftsAsync(string? onlyAccountId = null)
    {
        await draftStorageLock.WaitAsync();
        try
        {
            ILookup<string, (string Address, StoredChatDraft? Draft, Guid MoveId)> snapshot;
            lock (draftsLock)
                snapshot = pendingDraftWrites
                    .Where(p => onlyAccountId is null || p.Key.AccountId == onlyAccountId)
                    .ToLookup(p => p.Key.AccountId, p => (p.Key.Address, p.Value, draftMoves.GetValueOrDefault(p.Key)));

            // A failed transaction must leave other accounts free to save.
            foreach (var account in snapshot)
                await SaveAccountDraftsAsync(account.Key, account);
        }
        finally { draftStorageLock.Release(); }
    }

    async Task SaveAccountDraftsAsync(string accountId, IEnumerable<(string Address, StoredChatDraft? Draft, Guid MoveId)> drafts)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var transaction = await database.Database.BeginTransactionAsync();
            foreach (var (address, draft, _) in drafts)
            {
                if (draft is null)
                    await database.ChatDrafts.Where(p => p.LocalAccountId == accountId && p.PeerAddress == address)
                        .ExecuteDeleteAsync();
                else
                    await database.Database.ExecuteSqlAsync($"""
                        INSERT INTO [ChatDrafts]([LocalAccountId], [PeerAddress], [Text], [UpdatedAt], [ReplyToSenderAccountId], [ReplyToMessageId])
                        VALUES({accountId}, {address}, {draft.Text}, {draft.UpdatedAt.UtcDateTime},
                            {draft.ReplyTo?.Sender}, {draft.ReplyTo?.MessageId})
                        ON CONFLICT([LocalAccountId], [PeerAddress]) DO UPDATE SET
                            [Text] = excluded.[Text], [UpdatedAt] = excluded.[UpdatedAt],
                            [ReplyToSenderAccountId] = excluded.[ReplyToSenderAccountId], [ReplyToMessageId] = excluded.[ReplyToMessageId]
                        """);
            }
            await transaction.CommitAsync();
            lock (draftsLock)
                foreach (var (address, draft, moveId) in drafts)
                {
                    var key = (accountId, address);
                    if (pendingDraftWrites.TryGetValue(key, out var current) && current == draft)
                        pendingDraftWrites.Remove(key);
                    // A newer edit may still be pending, but this commit supersedes the captured move.
                    if (draftMoves.TryGetValue(key, out var owner) && owner == moveId)
                        draftMoves.Remove(key);
                }
            SetDraftStorageError(accountId, loading: false, failed: false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Meshline] Draft saving failed: {ex}");
            // Keep dirty entries for the next edit, navigation or app lifecycle save attempt.
            SetDraftStorageError(accountId, loading: false, failed: true);
        }
    }

    void SetDraftStorageError(string accountId, bool loading, bool failed)
    {
        lock (draftsLock)
        {
            var errors = loading ? draftLoadErrors : draftSaveErrors;
            if (!(failed ? errors.Add(accountId) : errors.Remove(accountId))) return;
        }
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (isForeground && !disposed) DraftStorageChanged?.Invoke(this, EventArgs.Empty);
        });
    }
}
