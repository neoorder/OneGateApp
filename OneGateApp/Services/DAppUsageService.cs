using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using System.Text.Json;

namespace NeoOrder.OneGate.Services;

public sealed class DAppUsageService(IServiceScopeFactory scopeFactory)
{
    const int MaxRecentRecordsPerCategory = 10;
    readonly SemaphoreSlim writeLock = new(1, 1);

    public async Task<List<int>> GetFavoriteIdsAsync(CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await database.DAppFavorites
            .OrderByDescending(p => p.CreatedAt)
            .ThenBy(p => p.DAppId)
            .Select(p => p.DAppId)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> IsFavoriteAsync(int dAppId, CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await database.DAppFavorites.AnyAsync(p => p.DAppId == dAppId, cancellationToken);
    }

    public async Task<bool> ToggleFavoriteAsync(int dAppId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dAppId);
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (await database.DAppFavorites.Where(p => p.DAppId == dAppId).ExecuteDeleteAsync(cancellationToken) > 0)
                return false;
            database.DAppFavorites.Add(new() { DAppId = dAppId, CreatedAt = DateTime.UtcNow });
            await database.SaveChangesAsync(cancellationToken);
            return true;
        }
        finally { writeLock.Release(); }
    }

    public async Task<List<int>> GetRecentIdsAsync(bool isGame, CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var pending = await database.DAppRecentVisits.Where(p => p.NeedsClassification)
            .Select(p => p.DAppId).ToListAsync(cancellationToken);
        if (pending.Count > 0)
        {
            var catalog = scope.ServiceProvider.GetServiceOrCreateInstance<CachedCollection<DApp>>();
            try
            {
                await catalog.LoadAsync("/api/dapps", TimeSpan.FromDays(1));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
            {
                // LoadAsync populates cached entries before refreshing. Leave unknown IDs for a later read.
            }
            cancellationToken.ThrowIfCancellationRequested();
            await ClassifyAsync(database, catalog.Where(p => pending.Contains(p.Id)).ToArray(), cancellationToken);
        }
        return await database.DAppRecentVisits
            .Where(p => !p.NeedsClassification && p.IsGame == isGame)
            .OrderByDescending(p => p.LastOpenedAt)
            .ThenBy(p => p.DAppId)
            .Select(p => p.DAppId)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> IsRecentAsync(int dAppId, CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await database.DAppRecentVisits.AnyAsync(p => p.DAppId == dAppId, cancellationToken);
    }

    public async Task RecordOpenedAsync(int dAppId, bool isGame, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dAppId);
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO [DAppRecentVisits]([DAppId], [IsGame], [LastOpenedAt])
                VALUES({dAppId}, {isGame}, {DateTime.UtcNow})
                ON CONFLICT([DAppId]) DO UPDATE SET
                    [IsGame] = excluded.[IsGame], [LastOpenedAt] = excluded.[LastOpenedAt], [NeedsClassification] = 0
                """, cancellationToken);
            await TrimAsync(database, isGame, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally { writeLock.Release(); }
    }

    // The old global list stored only IDs. Resolve them when the catalog is available, never by guessing.
    async Task ClassifyAsync(ApplicationDbContext database, DApp[] apps, CancellationToken cancellationToken)
    {
        if (apps.Length == 0) return;
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            foreach (var app in apps)
            {
                await database.DAppRecentVisits.Where(p => p.DAppId == app.Id && p.NeedsClassification)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsGame, app.IsGamingApp)
                        .SetProperty(p => p.NeedsClassification, false), cancellationToken);
            }
            await TrimAsync(database, false, cancellationToken);
            await TrimAsync(database, true, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally { writeLock.Release(); }
    }

    static Task TrimAsync(ApplicationDbContext database, bool isGame, CancellationToken cancellationToken) =>
        database.DAppRecentVisits
            .Where(p => !p.NeedsClassification && p.IsGame == isGame)
            .OrderByDescending(p => p.LastOpenedAt)
            .ThenBy(p => p.DAppId)
            .Skip(MaxRecentRecordsPerCategory)
            .ExecuteDeleteAsync(cancellationToken);
}
