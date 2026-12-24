using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using Xunit;

public class ForcedRefreshTests
{
    [Fact]
    public async Task AutomaticLoadHonorsTtlAndForceFetchesFreshResponse()
    {
        using var fixture = new CacheFixture();
        var cache = new CachedCollection<Banner>(fixture, fixture.Client);
        fixture.Respond(new Banner { Id = 1, ImageUrl = "https://example.com/1", TargetUrl = "https://example.com/1" });
        await cache.LoadAsync("/banners", TimeSpan.FromDays(1));
        fixture.Respond(new Banner { Id = 2, ImageUrl = "https://example.com/2", TargetUrl = "https://example.com/2" });
        await cache.LoadAsync("/banners", TimeSpan.FromDays(1));
        Assert.Equal(1, fixture.Handler.Requests);
        Assert.Equal(1, cache.Single().Id);

        await cache.LoadAsync("/banners", TimeSpan.FromDays(1), forceRefresh: true);

        Assert.Equal(2, fixture.Handler.Requests);
        Assert.Equal(2, cache.Single().Id);
    }

    [Fact]
    public async Task SuccessfulRefreshRenewsExistingTimestampAcrossRestarts()
    {
        using var fixture = new CacheFixture();
        using (var db = fixture.CreateDbContext())
        {
            db.CacheStates.Add(new CacheState { Name = "banner", LastUpdatedAt = DateTime.UtcNow.AddDays(-2) });
            await db.SaveChangesAsync();
        }

        var cache = new CachedCollection<Banner>(fixture, fixture.Client);
        await cache.LoadAsync("/banners", TimeSpan.FromDays(1), forceRefresh: true);
        var restarted = new CachedCollection<Banner>(fixture, fixture.Client);
        await restarted.LoadAsync("/banners", TimeSpan.FromDays(1));

        Assert.Equal(1, fixture.Handler.Requests);
    }

    [Fact]
    public async Task AnotherPagesForcedRefreshIsVisibleWithoutAnotherNetworkRequest()
    {
        using var fixture = new CacheFixture();
        var first = new CachedCollection<VersionedItem>(fixture, fixture.Client);
        var second = new CachedCollection<VersionedItem>(fixture, fixture.Client);
        var ttl = TimeSpan.FromDays(1);
        fixture.Respond(new VersionedItem { Id = 1, Version = 1 }, new VersionedItem { Id = 2, Version = 1 });
        await first.LoadAsync("/apps", ttl);
        await second.LoadAsync("/apps", ttl);
        Assert.Equal(1, fixture.Handler.Requests);

        fixture.Respond(new VersionedItem { Id = 1, Version = 2 });
        await first.LoadAsync("/apps", ttl, forceRefresh: true);
        int notifications = 0;
        second.CollectionLoaded += (_, _) => notifications++;
        await second.LoadAsync("/apps", ttl);

        Assert.Equal(2, Assert.Single(second).Version);
        Assert.Equal(1, notifications);
        await second.LoadAsync("/apps", ttl);
        Assert.Equal(1, notifications);
        Assert.Equal(2, fixture.Handler.Requests);
    }

    [Fact]
    public async Task ForceBypassesFutureTimestampAndFailureDoesNotMarkFresh()
    {
        using var fixture = new CacheFixture();
        var future = DateTime.UtcNow.AddDays(3);
        using (var db = fixture.CreateDbContext())
        {
            db.CacheStates.Add(new CacheState { Name = "banner", LastUpdatedAt = future });
            await db.SaveChangesAsync();
        }
        var cache = new CachedCollection<Banner>(fixture, fixture.Client);
        fixture.Handler.Error = new HttpRequestException("Offline");

        await Assert.ThrowsAsync<HttpRequestException>(() => cache.LoadAsync("/banners", TimeSpan.FromDays(1), forceRefresh: true));

        Assert.Equal(1, fixture.Handler.Requests);
        using var verify = fixture.CreateDbContext();
        Assert.Equal(future, (await verify.CacheStates.FindAsync("banner"))!.LastUpdatedAt);
    }
}
