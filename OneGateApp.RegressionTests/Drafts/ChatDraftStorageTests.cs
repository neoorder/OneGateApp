using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using NeoOrder.OneGate.Services.Messaging;
using Xunit;

namespace OneGateApp.RegressionTests;

public class ChatDraftStorageTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARejectedWriteRollsBackOnlyItsAccount(bool blockedFirst)
    {
        using var store = new SqliteStore();
        var seed = new MessagingService(store.ScopeFactory);
        seed.SetChatDraft("a", "peer", "old a");
        seed.SetChatDraft("a", "other", "keep");
        seed.SetChatDraft("b", "peer", "old b");
        await seed.FlushChatDraftsAsync();
        var db = store.Database;
        var service = new MessagingService(store.ScopeFactory);
        await service.RestoreAsync("a");
        await service.RestoreAsync("b");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_a BEFORE UPDATE ON ChatDrafts
            WHEN NEW.LocalAccountId = 'a' AND NEW.PeerAddress = 'peer'
                AND NOT EXISTS (SELECT 1 FROM ChatDrafts WHERE LocalAccountId = 'a' AND PeerAddress = 'other')
            BEGIN SELECT RAISE(ABORT, 'write failed'); END;
            """);

        if (!blockedFirst) service.SetChatDraft("b", "peer", "new b");
        service.SetChatDraft("a", "other", "");
        service.SetChatDraft("a", "peer", "new a");
        if (blockedFirst) service.SetChatDraft("b", "peer", "new b");
        await service.FlushChatDraftsAsync();

        Assert.True(service.HasDraftStorageError("a"));
        Assert.False(service.HasDraftStorageError("b"));
        Assert.Equal("new a", service.GetChatDraft("a", "peer").Text);
        Assert.Empty(service.GetChatDraft("a", "other").Text);
        var reopened = new MessagingService(store.ScopeFactory);
        await reopened.RestoreAsync("a");
        await reopened.RestoreAsync("b");
        Assert.Equal("new b", reopened.GetChatDraft("b", "peer").Text);
        Assert.Equal("old a", reopened.GetChatDraft("a", "peer").Text);
        Assert.Equal("keep", reopened.GetChatDraft("a", "other").Text);

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_a");
        await service.RetryChatDraftStorageAsync("a");
        Assert.False(service.HasDraftStorageError("a"));
        var recovered = new MessagingService(store.ScopeFactory);
        await recovered.RestoreAsync("a");
        Assert.Equal("new a", recovered.GetChatDraft("a", "peer").Text);
        Assert.Empty(recovered.GetChatDraft("a", "other").Text);
        Assert.Equal(2, await db.ChatDrafts.CountAsync());
    }

    [Fact]
    public async Task RetryDoesNotCommitAnotherAccountsFailedEdits()
    {
        using var store = new SqliteStore();
        var service = new MessagingService(store.ScopeFactory);
        var db = store.Database;
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_all BEFORE INSERT ON ChatDrafts
            BEGIN SELECT RAISE(ABORT, 'write failed'); END;
            """);
        service.SetChatDraft("a", "peer", "first");
        service.SetChatDraft("b", "peer", "second");
        await service.FlushChatDraftsAsync();
        Assert.True(service.HasDraftStorageError("a"));
        Assert.True(service.HasDraftStorageError("b"));

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_all");
        await service.RetryChatDraftStorageAsync("b");
        Assert.Equal("b", (await db.ChatDrafts.SingleAsync()).LocalAccountId);
        Assert.False(service.HasDraftStorageError("b"));
        Assert.True(service.HasDraftStorageError("a"));

        await service.FlushChatDraftsAsync();
        Assert.False(service.HasDraftStorageError("a"));
        Assert.Equal(2, await db.ChatDrafts.CountAsync());
    }

    [Theory]
    [InlineData("newer")]
    [InlineData("")]
    public async Task AnEditDuringCommitIsStillPending(string edit)
    {
        var pause = new PauseFirstInsert();
        using var store = new SqliteStore(pause);
        var service = new MessagingService(store.ScopeFactory);
        service.SetChatDraft("a", "peer", "initial");
        var saving = service.FlushChatDraftsAsync();
        try
        {
            await pause.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            service.SetChatDraft("a", "peer", edit);
        }
        finally
        {
            pause.Resume.TrySetResult();
        }
        await saving;
        await service.FlushChatDraftsAsync();
        var reopened = new MessagingService(store.ScopeFactory);
        await reopened.RestoreAsync("a");
        Assert.Equal(edit, reopened.GetChatDraft("a", "peer").Text);
        Assert.Equal(edit.Length == 0 ? 0 : 1, await store.Database.ChatDrafts.CountAsync());
    }

    sealed class PauseFirstInsert : DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("INSERT INTO [ChatDrafts]", StringComparison.Ordinal) && Started.TrySetResult())
                await Resume.Task.WaitAsync(cancellationToken);
            return result;
        }
    }
}
