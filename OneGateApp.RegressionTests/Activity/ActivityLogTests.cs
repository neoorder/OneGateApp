using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Services;
using Xunit;

namespace OneGateApp.RegressionTests;

public class ActivityLogTests
{
    static readonly DApp App = new() { Id = 7 };

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(51)]
    [InlineData(100)]
    public async Task StoredRecordsMatchTheRecentWindow(int count)
    {
        using var store = new SqliteStore();
        var log = new ActivityLogService(store.ScopeFactory);
        for (int i = 0; i < count; i++)
            await log.RecordDAppConnectionAsync(App);

        var expected = Enumerable.Range(1, count).Reverse().Take(50).ToArray();
        Assert.Equal(expected, await store.Database.ActivityRecords.OrderByDescending(p => p.Id).Select(p => p.Id).ToArrayAsync());
        Assert.Equal(expected, (await log.GetRecentAsync()).Select(p => p.Id));
    }

    [Fact]
    public async Task NextWriteRepairsAnOverfullLogInReadOrder()
    {
        using var store = new SqliteStore();
        var log = new ActivityLogService(store.ScopeFactory);
        var db = store.Database;
        db.ActivityRecords.AddRange(Enumerable.Range(1, 50).Select(id => new ActivityRecord
        {
            Id = id,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(51 - id)
        }));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_cleanup BEFORE DELETE ON ActivityRecords
            BEGIN SELECT RAISE(ABORT, 'delete failed'); END;
            """);
        await log.RecordSignatureAsync(App);
        Assert.Equal(51, await db.ActivityRecords.CountAsync());
        Assert.Equal(ActivityRecordKind.Signature, (await log.GetRecentAsync())[0].Kind);

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_cleanup");
        await log.RecordWalletAuthorizationAsync(App);
        Assert.Equal(Enumerable.Range(3, 50), await db.ActivityRecords.OrderBy(p => p.Id).Select(p => p.Id).ToArrayAsync());
        Assert.Equal(ActivityRecordKind.WalletAuthorization, (await log.GetRecentAsync())[0].Kind);
    }
}
