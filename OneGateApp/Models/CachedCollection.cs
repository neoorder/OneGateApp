using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Collections.ObjectModel;
using System.Net.Http.Json;

namespace NeoOrder.OneGate.Models;

public class CachedCollection<T>(IDbContextFactory<CacheDbContext> dbContextFactory, HttpClient httpClient) : ObservableCollection<T> where T : class, IComparable<T>, ICachedEntity
{
    public event EventHandler? CollectionLoaded;

    static readonly string cache_name = typeof(T).Name.ToLowerInvariant();
    static readonly SemaphoreSlim sync_lock = new(1, 1);
    bool loaded = false;

    public new void Add(T item)
    {
        for (int i = 0; i < Count; i++)
        {
            if (base[i].Id != item.Id) continue;
            if (base[i].CompareTo(item) == 0)
            {
                base.SetItem(i, item);
                return;
            }
            base.RemoveItem(i);
            break;
        }
        int index = BinarySearch(item);
        base.InsertItem(index < 0 ? ~index : index, item);
    }

    public void AddRange(IEnumerable<T> items)
    {
        foreach (var item in items)
            Add(item);
    }

    public int BinarySearch(T item)
    {
        int low = 0;
        int high = Count - 1;
        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            int compare = base[mid].CompareTo(item);
            if (compare < 0)
                low = mid + 1;
            else if (compare > 0)
                high = mid - 1;
            else
                return mid;
        }
        return ~low;
    }

    public async Task LoadAsync(string url, TimeSpan duration)
    {
        await sync_lock.WaitAsync();
        try
        {
            var dbContext = await dbContextFactory.CreateInitializedDbContextAsync();
            using (dbContext)
            {
                var state = await dbContext.CacheStates.AsTracking().SingleOrDefaultAsync(p => p.Name == cache_name);
                T[]? cachedItems = null;
                if (!loaded)
                {
                    cachedItems = await dbContext.Set<T>().AsNoTracking().ToArrayAsync();
                    if (Count == 0)
                    {
                        foreach (T item in cachedItems.Order())
                            base.InsertItem(Count, item);
                    }
                    else
                        AddRange(cachedItems);
                    loaded = true;
                    CollectionLoaded?.Invoke(this, EventArgs.Empty);
                }
                if (state is not null && DateTime.SpecifyKind(state.LastUpdatedAt, DateTimeKind.Utc) > DateTime.UtcNow - duration) return;
                var items_new = await httpClient.GetFromJsonAsync<T[]>(url)
                    ?? throw new InvalidDataException(Strings.OperationFailed);
                // Validate the complete response before marking any stored rows for deletion.
                var incomingById = new Dictionary<int, T>(items_new.Length);
                foreach (T item in items_new)
                    if (item is null || !incomingById.TryAdd(item.Id, item))
                        throw new InvalidDataException(Strings.OperationFailed);
                cachedItems ??= await dbContext.Set<T>().AsNoTracking().ToArrayAsync();
                var cachedById = cachedItems.ToDictionary(p => p.Id);
                foreach (T item in cachedItems)
                {
                    if (!incomingById.ContainsKey(item.Id))
                        dbContext.Entry(item).State = EntityState.Deleted;
                }
                foreach (T item in items_new)
                {
                    if (!cachedById.TryGetValue(item.Id, out T? cached))
                        dbContext.Entry(item).State = EntityState.Added;
                    else if (ShouldReplace(cached, item))
                        dbContext.Entry(item).State = EntityState.Modified;
                }
                if (state is null)
                {
                    state = new CacheState { Name = cache_name };
                    dbContext.CacheStates.Add(state);
                }
                state.LastUpdatedAt = DateTime.UtcNow;
                // SaveChanges commits the cache rows and their freshness marker in one transaction.
                await dbContext.SaveChangesAsync();

                // Keep the displayed collection intact if downloading or saving fails.
                bool cacheNeedsSeeding = cachedItems.Length == 0 && Count > 0;
                for (int i = Count - 1; i >= 0; i--)
                {
                    T item = base[i];
                    if (!incomingById.Remove(item.Id, out T? incoming))
                    {
                        base.RemoveItem(i);
                        continue;
                    }
                    if (!cacheNeedsSeeding && !ShouldReplace(item, incoming)) continue;
                    if (item.CompareTo(incoming) == 0)
                        base.SetItem(i, incoming);
                    else
                    {
                        // Defer insertion until the reverse pass has finished.
                        base.RemoveItem(i);
                        incomingById.Add(incoming.Id, incoming);
                    }
                }
                foreach (T item in incomingById.Values)
                {
                    int index = BinarySearch(item);
                    base.InsertItem(index < 0 ? ~index : index, item);
                }
                CollectionLoaded?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            sync_lock.Release();
        }
    }

    public static async Task InvalidateAsync(IDbContextFactory<CacheDbContext> dbContextFactory)
    {
        await sync_lock.WaitAsync();
        try
        {
            if (!File.Exists(SharedOptions.CacheDbPath)) return;
            using var dbContext = await dbContextFactory.CreateInitializedDbContextAsync();
            await dbContext.CacheStates.Where(p => p.Name == cache_name).ExecuteDeleteAsync();
        }
        finally { sync_lock.Release(); }
    }

    static bool ShouldReplace(T current, T incoming)
    {
        return current is not IVersioned currentVersioned
            || incoming is not IVersioned incomingVersioned
            || currentVersioned.Version != incomingVersioned.Version;
    }
}
