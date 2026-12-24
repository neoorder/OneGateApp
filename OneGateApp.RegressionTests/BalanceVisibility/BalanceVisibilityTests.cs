using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Pages;
using NeoOrder.OneGate.Services.RPC;
using Xunit;

namespace OneGateApp.RegressionTests;

public class BalanceVisibilityTests : IDisposable
{
    const string Key = "wallet/showBalance";
    readonly SqliteConnection connection = new("Data Source=:memory:");
    readonly ApplicationDbContext database;
    int writes;

    public BalanceVisibilityTests()
    {
        connection.Open();
        database = new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
        database.Database.EnsureCreated();
        connection.CreateFunction("count_write", () => ++writes);
    }

    public void Dispose()
    {
        database.Dispose();
        connection.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UserChangesAreSavedWhileStatusIsPending(bool initial)
    {
        database.Settings.Put(Key, initial);
        database.Database.ExecuteSqlRaw("CREATE TRIGGER track BEFORE INSERT ON Settings BEGIN SELECT count_write(); END");
        var rpc = new RpcClient();
        var page = new SecurityCenterPage(database, new(), rpc);
        var refresh = page.RefreshForTestAsync();

        Assert.False(refresh.IsCompleted);
        Assert.Equal(!initial, page.PrivacySwitch.IsToggled);
        Assert.Equal(0, writes);
        page.PrivacySwitch.IsToggled = initial;
        Assert.Equal(!initial, database.Settings.Get<bool>(Key));
        page.PrivacySwitch.IsToggled = !initial;
        Assert.Equal(initial, database.Settings.Get<bool>(Key));
        Assert.Equal(2, writes);

        rpc.Height.SetResult(42);
        await refresh;
        Assert.Equal(!database.Settings.Get<bool>(Key), page.IsPrivacyModeEnabled);
        Assert.Equal(2, writes);
    }

    [Fact]
    public async Task FailedWriteRestoresSwitchWithoutWritingAgain()
    {
        database.Database.ExecuteSqlRaw("""
            CREATE TRIGGER fail_once BEFORE INSERT ON Settings
            WHEN count_write() = 1 BEGIN SELECT RAISE(ABORT, 'unavailable'); END
            """);
        var rpc = new RpcClient();
        rpc.Height.SetResult(42);
        var page = new SecurityCenterPage(database, new(), rpc);
        await page.RefreshForTestAsync();

        page.PrivacySwitch.IsToggled = false;

        Assert.True(page.PrivacySwitch.IsToggled);
        Assert.True(page.IsPrivacyModeEnabled);
        Assert.False(database.Settings.Get<bool>(Key));
        Assert.Equal(1, writes);
    }
}
