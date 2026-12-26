using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Collections.ObjectModel;
using TabBar = NeoOrder.OneGate.Controls.Views.TabBar;

namespace NeoOrder.OneGate.Pages;

public partial class DAppsPage : ContentPage
{
    readonly ApplicationDbContext dbContext;
    readonly DAppUsageService dappUsage;
    bool allowRestrictedContent;
    bool developerModeEnabled;

    public LoadingService LoadingService { get; }
    public CachedCollection<DApp> DApps { get; }
    public DApp[] DAppsRegular { get; private set { field = value; OnPropertyChanged(); } } = [];
    public string[] DAppCategories { get; private set { field = value; OnPropertyChanged(); } } = [Strings.All];
    public DApp[] DAppsFiltered { get; private set { field = value; OnPropertyChanged(); } } = [];
    public List<int> DAppsIdFavorite { get; private set; } = [];
    public ObservableCollection<DApp> DAppsFavorite { get; private set; } = [];
    public List<int> DAppsIdRecent { get; private set; } = [];
    public ObservableCollection<DApp> DAppsRecent { get; private set; } = [];
    public ObservableCollection<DApp>? DAppsFavoriteOrRecent { get; set { field = value; OnPropertyChanged(); } }
    public bool HasFavoriteOrRecent { get; private set { field = value; OnPropertyChanged(); } }

    public DAppsPage(IServiceProvider serviceProvider, ApplicationDbContext dbContext, DAppUsageService dappUsage)
    {
        this.LoadingService = new(LoadSettingsAsync, LoadDAppsAsync);
        this.dbContext = dbContext;
        this.dappUsage = dappUsage;
        this.DApps = serviceProvider.GetServiceOrCreateInstance<CachedCollection<DApp>>();
        InitializeComponent();
#if WINDOWS
        // Disable the search handler on Windows
        // The search handler is not well supported on Windows and can cause issues with the layout
        Shell.SetSearchHandler(this, null);
#endif
        LoadingService.Loaded += (_, _) => UpdateDApps();
        LoadingService.BeginLoad();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (this.ShouldRefresh())
            LoadingService.BeginLoad();
        else if (!LoadingService.IsLoading)
            UpdateDApps();
    }

    void FavoriteOrRecent_SelectedTabChanged(object? sender, EventArgs e)
    {
        if (sender is not TabBar tabBar) return;
        if (tabBar.SelectedTab == tabBar.Tabs![0])
            DAppsFavoriteOrRecent = DAppsRecent;
        else
            DAppsFavoriteOrRecent = DAppsFavorite;
    }

    void OnCategoryChanged(object? sender, EventArgs e)
    {
        if (sender is TabBar tabBar) ApplyCategoryFilter(tabBar);
    }

    void ApplyCategoryFilter(TabBar tabBar)
    {
        if (tabBar.Tabs is not { Count: > 0 } tabs)
        {
            DAppsFiltered = DAppsRegular;
            return;
        }

        if (tabBar.SelectedTab is null)
        {
            tabBar.SelectedTab = tabs[0];
            return;
        }

        if (tabBar.SelectedTab == tabs[0])
            DAppsFiltered = DAppsRegular;
        else
            DAppsFiltered = DAppsRegular.Where(p => p.Tags?.Select(DApp.LocalizeTag).Contains(tabBar.SelectedTab) == true).ToArray();
    }

    async void OnDetailsClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: { } dapp }) return;
        await Shell.Current.GoToAsync("//dapps/details", new Dictionary<string, object>
        {
            ["dapp"] = dapp
        });
    }

    async Task LoadSettingsAsync()
    {
        allowRestrictedContent = await DAppCatalogPolicy.GetAllowRestrictedContentAsync(dbContext);
        developerModeEnabled = await DAppCatalogPolicy.GetDeveloperModeEnabledAsync(dbContext);
        DAppsIdFavorite = await dappUsage.GetFavoriteIdsAsync();
        DAppsIdRecent = await dappUsage.GetRecentIdsAsync(isGame: false);
    }

    async Task LoadDAppsAsync()
    {
        await DApps.LoadAsync("/api/dapps", TimeSpan.FromDays(1));
    }

    void UpdateDApps()
    {
        DAppsRegular = DApps
            .Where(p => p.IsRegularApp
                && DAppCatalogPolicy.IsVisible(p, allowRestrictedContent, developerModeEnabled))
            .ToArray();
        DAppsFiltered = DAppsRegular;
        DAppCategories = DAppsRegular
            .SelectMany(p => p.Tags ?? [])
            .Distinct()
            .Select(DApp.LocalizeTag)
            .Prepend(Strings.All)
            .ToArray();
        ApplyCategoryFilter(tabbarCategory);

        DAppsFavorite = new(DAppsIdFavorite.Select(id => DAppsRegular.FirstOrDefault(p => p.Id == id)).OfType<DApp>());
        DAppsRecent = new(DAppsIdRecent.Select(id => DAppsRegular.FirstOrDefault(p => p.Id == id)).OfType<DApp>());
        HasFavoriteOrRecent = DAppsFavorite.Count > 0 || DAppsRecent.Count > 0;
        if (tabbarFavoriteOrRecent.SelectedTab == tabbarFavoriteOrRecent.Tabs![0])
            DAppsFavoriteOrRecent = DAppsRecent;
        else
            DAppsFavoriteOrRecent = DAppsFavorite;
    }
}
