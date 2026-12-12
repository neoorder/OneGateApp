// Native controls and network/persistence are test boundaries. Actual page and
// LoadingService source is compiled unchanged into this project.
using System.Collections.ObjectModel;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Services;

public class ContentPage
{
    protected virtual void OnAppearing() { }
    protected virtual void OnDisappearing() { }
    protected virtual void OnSizeAllocated(double width, double height) { }
    protected void OnPropertyChanged(string? property = null) { }
}
public class TestItemsLayout { public int Span { get; set; } = 1; }
public class Button { public object CommandParameter { get; set; } = new(); }
public class Shell
{
    public static Shell Current { get; } = new();
    public Task GoToAsync(string route, Dictionary<string, object> parameters) => Task.CompletedTask;
}
public class TestServices(params object[] services) : IServiceProvider
{
    public object? GetService(Type type) => services.Single(item => item.GetType() == type);
}
namespace CommunityToolkit.Maui.Alerts { }
namespace NeoOrder.OneGate.Controls
{
    public static class Toast { public static Task Show(string text) => Task.CompletedTask; }
}
namespace NeoOrder.OneGate.Controls.Views
{
    public class TabBar { public IReadOnlyList<string>? Tabs { get; set; } = ["All"]; public string? SelectedTab { get; set; } = "All"; }
}
namespace NeoOrder.OneGate.Data
{
    public class ApplicationDbContext
    {
        public List<ExcludedCategory> ExcludedNewsCategories { get; } = [];
    }
    public record ExcludedCategory(string Category);
    public class DApp
    {
        public int Id { get; set; }
        public bool IsGamingApp { get; set; } = true;
        public bool IsRegularApp => !IsGamingApp;
        public string? GameType { get; set; } = "Action";
        public string? GameTypeDisplayName => GameType;
        public string[]? Tags { get; set; }
        public static string? LocalizeGameType(string? gameType) => gameType;
        public static string LocalizeTag(string tag) => tag;
    }
    public class Banner { }
    public class News { }
}
namespace NeoOrder.OneGate.Models
{
    public class CachedCollection<T> : ObservableCollection<T>
    {
        public event EventHandler? CollectionLoaded;
        public List<bool> ForcedRequests { get; } = [];
        public Func<Task> Load { get; set; } = () => Task.CompletedTask;
        public Task LoadAsync(string url, TimeSpan ttl, bool forceRefresh = false)
        {
            ForcedRequests.Add(forceRefresh);
            CollectionLoaded?.Invoke(this, EventArgs.Empty);
            return Load();
        }
    }
}
namespace NeoOrder.OneGate.Services
{
    public class DAppUsageService
    {
        public Task<List<int>> GetRecentIdsAsync(bool isGame) => Task.FromResult(new List<int>());
    }
    public static class DAppCatalogPolicy
    {
        public static Task<bool> GetAllowRestrictedContentAsync(ApplicationDbContext db) => Task.FromResult(false);
        public static Task<bool> GetDeveloperModeEnabledAsync(ApplicationDbContext db) => Task.FromResult(false);
        public static bool IsVisible(DApp app, bool restricted, bool developer) => true;
    }
    public static class Extensions
    {
        public static T GetServiceOrCreateInstance<T>(this IServiceProvider services) => (T)services.GetService(typeof(T))!;
        public static bool ShouldRefresh(this ContentPage page) => false;
    }
}
namespace NeoOrder.OneGate.Properties { public static class Strings { public static string All => "All"; } }
namespace NeoOrder.OneGate.Pages
{
    public partial class GamingPage
    {
        readonly TestItemsLayout GamesItemsLayout = new();
        readonly Controls.Views.TabBar gameTypeTabBar = new();
        void InitializeComponent() { }
    }
    public partial class HomePage
    {
        readonly ApplicationDbContext dbContext;
        public LoadingService LoadingService { get; }
        public CachedCollection<Banner> Banners { get; }
        public CachedCollection<News> News { get; }
        public HomePage(IServiceProvider services, ApplicationDbContext database)
        {
            dbContext = database;
            Banners = services.GetServiceOrCreateInstance<CachedCollection<Banner>>();
            News = services.GetServiceOrCreateInstance<CachedCollection<News>>();
            LoadingService = new(LoadBannersAsync, LoadNewsAsync);
        }
    }
}
namespace Microsoft.EntityFrameworkCore
{
    public static class QueryExtensions
    {
        public static Task<T[]> ToArrayAsync<T>(this IEnumerable<T> values) => Task.FromResult(values.ToArray());
    }
}
