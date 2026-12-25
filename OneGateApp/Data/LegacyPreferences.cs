using Microsoft.EntityFrameworkCore;
using Neo;
using System.Text.Json;

namespace NeoOrder.OneGate.Data;

sealed record LegacyPreferences(int[] Favorites, int[] Recent, string[] Hidden, string[] Excluded)
{
    const int LegacyRecentLimit = 10;
    const string HandledKey = "system/legacyPreferencesHandled";
    const string FavoriteKey = "dapps/favorite";
    const string RecentKey = "dapps/recent";
    const string HiddenKey = "tokens/hidden";
    const string ExcludedKey = "news/categories/excluded";

    public static async Task<LegacyPreferences?> ReadAsync(ApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        string[] keys = [HandledKey, FavoriteKey, RecentKey, HiddenKey, ExcludedKey];
        var values = await db.Settings.AsNoTracking().Where(p => keys.Contains(p.Key))
            .ToDictionaryAsync(p => p.Key, p => p.Value, cancellationToken).ConfigureAwait(false);
        if (values.Count == 0 || values.ContainsKey(HandledKey)) return null;

        JsonElement[] Items(string key)
        {
            if (values.GetValueOrDefault(key) is not string json) return [];
            try
            {
                return JsonSerializer.Deserialize<JsonElement[]>(json) ?? [];
            }
            catch (JsonException)
            {
                // A damaged setting should not prevent startup or the other lists from migrating.
                return [];
            }
        }

        IEnumerable<int> Ids(string key) => Items(key)
            .Where(p => p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int id) && id > 0)
            .Select(p => p.GetInt32()).Distinct();

        IEnumerable<string> Strings(string key) => Items(key)
            .Where(p => p.ValueKind == JsonValueKind.String)
            .Select(p => p.GetString()!).Where(p => !string.IsNullOrWhiteSpace(p));

        int[] favorites = Ids(FavoriteKey).Except(await db.DAppFavorites.Select(p => p.DAppId)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToArray();
        int[] recent = Ids(RecentKey).Take(LegacyRecentLimit).Except(await db.DAppRecentVisits.Select(p => p.DAppId)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToArray();
        string[] hidden = Strings(HiddenKey)
            .Select(p => UInt160.TryParse(p, out var hash) ? hash.ToString() : null).OfType<string>()
            .Except(await db.HiddenTokens.Select(p => p.Hash).ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToArray();
        string[] excluded = Strings(ExcludedKey).Except(await db.ExcludedNewsCategories.Select(p => p.Category)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToArray();
        if (favorites.Length + recent.Length + hidden.Length + excluded.Length == 0) return null;
        return new(favorites, recent, hidden, excluded);
    }

    public async Task ImportAsync(ApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Import preferences inside a transaction.");

        int claimed = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [Settings]([Key], [Value]) VALUES({HandledKey}, 'true') ON CONFLICT([Key]) DO NOTHING
            """, cancellationToken).ConfigureAwait(false);
        if (claimed == 0) return;

        // The old lists are newest first, without timestamps. Keep them behind any newer choices.
        for (int i = 0; i < Favorites.Length; i++)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [DAppFavorites]([DAppId], [CreatedAt]) VALUES({Favorites[i]}, {DateTime.UnixEpoch.AddSeconds(-i)})
                ON CONFLICT([DAppId]) DO NOTHING
                """, cancellationToken).ConfigureAwait(false);
        for (int i = 0; i < Recent.Length; i++)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [DAppRecentVisits]([DAppId], [IsGame], [NeedsClassification], [LastOpenedAt])
                VALUES({Recent[i]}, 0, 1, {DateTime.UnixEpoch.AddSeconds(-i)})
                ON CONFLICT([DAppId]) DO NOTHING
                """, cancellationToken).ConfigureAwait(false);
        foreach (string hash in Hidden)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [HiddenTokens]([Hash]) VALUES({hash}) ON CONFLICT([Hash]) DO NOTHING
                """, cancellationToken).ConfigureAwait(false);
        foreach (string category in Excluded)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [ExcludedNewsCategories]([Category]) VALUES({category}) ON CONFLICT([Category]) DO NOTHING
                """, cancellationToken).ConfigureAwait(false);
    }
}
