using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Data;
using Xunit;

namespace OneGateApp.RegressionTests;

public class PreferenceUpgradeTests : IDisposable
{
    const string Hash = "0xf0151f528127558851b39c2cd8aa47da7418ab28";
    readonly SqliteConnection connection = new("Data Source=:memory:");

    public PreferenceUpgradeTests() => connection.Open();
    public void Dispose() => connection.Dispose();

    ApplicationDbContext Open() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseSqlite(connection).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    static async Task SeedAsync(ApplicationDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY NOT NULL, Value TEXT)");
        db.Settings.AddRange(
            new Setting { Key = "dapps/favorite", Value = "[27,12,27,0,-1,null,2147483648]" },
            new Setting { Key = "dapps/recent", Value = "[12,27,39]" },
            new Setting { Key = "tokens/hidden", Value = $"[\"{Hash}\",\"bad\",\"{Hash}\"]" },
            new Setting { Key = "news/categories/excluded", Value = """["Category", "", "Category"]""" },
            new Setting { Key = "wallet/showBalance", Value = "true" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task FirstUpgradePreservesOrderAndDoesNotResurrectRemovedRows()
    {
        using (var db = Open())
        {
            await SeedAsync(db);
            await db.EnsureSchemaAsync();
            Assert.Equal(new[] { 27, 12 }, await db.DAppFavorites.OrderByDescending(p => p.CreatedAt).Select(p => p.DAppId).ToArrayAsync());
            Assert.Equal(new[] { 12, 27, 39 }, await db.DAppRecentVisits.OrderByDescending(p => p.LastOpenedAt).Select(p => p.DAppId).ToArrayAsync());
            Assert.Equal(Hash, (await db.HiddenTokens.SingleAsync()).Hash);
            Assert.Equal("Category", (await db.ExcludedNewsCategories.SingleAsync()).Category);
            Assert.Equal("true", (await db.Settings.SingleAsync(p => p.Key == "wallet/showBalance")).Value);
            await db.DAppFavorites.ExecuteDeleteAsync();
            await db.HiddenTokens.ExecuteDeleteAsync();
        }

        using var restart = Open();
        restart.EnsureSchema();
        Assert.False(await restart.DAppFavorites.AnyAsync());
        Assert.False(await restart.HiddenTokens.AnyAsync());
    }

    [Fact]
    public async Task MalformedPreferenceDoesNotBlockValidSiblings()
    {
        using var db = Open();
        await SeedAsync(db);
        await db.Settings.Where(p => p.Key == "dapps/favorite").ExecuteUpdateAsync(p => p.SetProperty(x => x.Value, "["));
        await db.Settings.Where(p => p.Key == "dapps/recent").ExecuteDeleteAsync();
        await db.EnsureSchemaAsync();

        Assert.False(await db.DAppFavorites.AnyAsync());
        Assert.False(await db.DAppRecentVisits.AnyAsync());
        Assert.Equal(Hash, (await db.HiddenTokens.SingleAsync()).Hash);
    }

    [Fact]
    public async Task ExistingTablesAreNotAnInvitationToImport()
    {
        using var db = Open();
        await db.EnsureSchemaAsync();
        await SeedAsync(db);
        await db.EnsureSchemaAsync();
        Assert.False(await db.DAppFavorites.AnyAsync());
        Assert.False(await db.DAppRecentVisits.AnyAsync());
        Assert.False(await db.HiddenTokens.AnyAsync());
        Assert.False(await db.ExcludedNewsCategories.AnyAsync());
    }

    [Fact]
    public async Task FailedImportRollsBackSchemaAndCanBeRetried()
    {
        using var db = Open();
        await SeedAsync(db);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_import BEFORE INSERT ON Settings
            WHEN NEW.Key = 'system/legacyPreferencesHandled'
            BEGIN SELECT RAISE(ABORT, 'interrupted'); END
            """);
        await Assert.ThrowsAsync<SqliteException>(() => db.EnsureSchemaAsync());

        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sqlite_master WHERE name='DAppFavorites'").SingleAsync());
        Assert.Equal(5, await db.Settings.CountAsync());
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_import");
        using var restart = Open();
        await restart.EnsureSchemaAsync();
        Assert.Equal(2, await restart.DAppFavorites.CountAsync());
        Assert.Equal(3, await restart.DAppRecentVisits.CountAsync());
    }

    [Fact]
    public async Task ExistingDataRequiresAnExplicitImportAndWinsOverOlderEntries()
    {
        using var db = Open();
        await db.EnsureSchemaAsync();
        await SeedAsync(db);
        db.DAppFavorites.Add(new() { DAppId = 12, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        await db.EnsureSchemaAsync();
        var pending = Assert.IsType<LegacyPreferences>(await LegacyPreferences.ReadAsync(db));
        Assert.Equal(new[] { 27 }, pending.Favorites);
        Assert.Equal(1, await db.DAppFavorites.CountAsync());
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await pending.ImportAsync(db);
            await tx.CommitAsync();
        }
        Assert.Equal(new[] { 12, 27 }, await db.DAppFavorites.OrderByDescending(p => p.CreatedAt).Select(p => p.DAppId).ToArrayAsync());
        await db.DAppFavorites.ExecuteDeleteAsync();
        Assert.Null(await LegacyPreferences.ReadAsync(db));
        await using var retry = await db.Database.BeginTransactionAsync();
        await pending.ImportAsync(db);
        await retry.CommitAsync();
        Assert.False(await db.DAppFavorites.AnyAsync());
    }

    [Fact]
    public async Task CatalogCanArriveInPartsWithoutOverwritingLaterVisits()
    {
        using var db = Open();
        await SeedAsync(db);
        await db.EnsureSchemaAsync();
        var catalog = new CachedCollection<DApp> { Offline = true };
        using var services = new ServiceCollection().AddScoped(_ => Open()).AddSingleton(catalog).BuildServiceProvider();
        var usage = new DAppUsageService(services.GetRequiredService<IServiceScopeFactory>());
        Assert.Empty(await usage.GetRecentIdsAsync(false));
        Assert.Empty(await usage.GetRecentIdsAsync(true));
        Assert.Equal(3, await db.DAppRecentVisits.CountAsync(p => p.NeedsClassification));

        catalog.AddRange([new() { Id = 12 }, new() { Id = 27, IsGamingApp = true }]);
        Assert.Equal(new[] { 12 }, await usage.GetRecentIdsAsync(false));
        Assert.Equal(new[] { 27 }, await usage.GetRecentIdsAsync(true));
        await usage.RecordOpenedAsync(39, true);
        catalog.Offline = false;
        catalog.Add(new() { Id = 39 });
        int before = catalog.Loads;
        Assert.Equal(new[] { 39, 27 }, await usage.GetRecentIdsAsync(true));
        Assert.Equal(before, catalog.Loads);
        Assert.False(await db.DAppRecentVisits.AnyAsync(p => p.NeedsClassification));
    }

    [Fact]
    public async Task UnknownGamesDoNotCompeteWithNewRegularVisits()
    {
        using var db = Open();
        await SeedAsync(db);
        await db.EnsureSchemaAsync();
        var catalog = new CachedCollection<DApp> { Offline = true };
        using var services = new ServiceCollection().AddScoped(_ => Open()).AddSingleton(catalog).BuildServiceProvider();
        var usage = new DAppUsageService(services.GetRequiredService<IServiceScopeFactory>());
        for (int i = 1; i <= 10; i++) await usage.RecordOpenedAsync(i, false);

        catalog.Offline = false;
        catalog.AddRange([new() { Id = 12 }, new() { Id = 27 }, new() { Id = 39, IsGamingApp = true }]);
        Assert.Equal(new[] { 39 }, await usage.GetRecentIdsAsync(true));
        Assert.Equal(Enumerable.Range(1, 10), (await usage.GetRecentIdsAsync(false)).Order());
        Assert.Equal(11, await db.DAppRecentVisits.CountAsync());
    }

    [Fact]
    public async Task ExistingVisitKeepsItsCategoryWhenAddingTheClassificationColumn()
    {
        using var db = Open();
        await SeedAsync(db);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE DAppRecentVisits (DAppId INTEGER PRIMARY KEY NOT NULL, IsGame INTEGER NOT NULL, LastOpenedAt TEXT NOT NULL);
            INSERT INTO DAppRecentVisits VALUES (12, 1, '2026-01-01 00:00:00');
            """);
        await db.EnsureSchemaAsync();

        var recent = await db.DAppRecentVisits.SingleAsync();
        Assert.True(recent.IsGame);
        Assert.False(recent.NeedsClassification);
        Assert.Equal(12, recent.DAppId);
        var preview = Assert.IsType<LegacyPreferences>(await LegacyPreferences.ReadAsync(db));
        Assert.Equal(new[] { 27, 39 }, preview.Recent);
    }

    [Fact]
    public async Task InterruptedManualRestoreKeepsThePreviewAndNoPartialWrites()
    {
        using var db = Open();
        await db.EnsureSchemaAsync();
        await SeedAsync(db);
        var preview = Assert.IsType<LegacyPreferences>(await LegacyPreferences.ReadAsync(db));
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_last BEFORE INSERT ON ExcludedNewsCategories
            BEGIN SELECT RAISE(ABORT, 'interrupted'); END
            """);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await Assert.ThrowsAsync<SqliteException>(() => preview.ImportAsync(db));
        }
        Assert.False(await db.DAppFavorites.AnyAsync());
        Assert.False(await db.DAppRecentVisits.AnyAsync());
        Assert.False(await db.HiddenTokens.AnyAsync());
        Assert.NotNull(await LegacyPreferences.ReadAsync(db));
    }
}
