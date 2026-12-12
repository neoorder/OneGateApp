using Microsoft.EntityFrameworkCore;
using System.Net;

namespace NeoOrder.OneGate.Pages;

public partial class HomePage
{
    async Task LoadBannersAsync()
    {
        await Banners.LoadAsync("/api/banners", TimeSpan.FromDays(1), forceRefresh: LoadingService.IsReloading);
    }

    async Task LoadNewsAsync()
    {
        string url = "/api/news";
        string[] excluded = await dbContext.ExcludedNewsCategories.Select(p => p.Category).ToArrayAsync();
        if (excluded.Length > 0)
            url += "?" + string.Join('&', excluded.Select(p => "x=" + WebUtility.UrlEncode(p)));
        await News.LoadAsync(url, TimeSpan.FromMinutes(15), forceRefresh: LoadingService.IsReloading);
    }
}
