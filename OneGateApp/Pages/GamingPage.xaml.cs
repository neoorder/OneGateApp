using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Collections.ObjectModel;
using TabBar = NeoOrder.OneGate.Controls.Views.TabBar;

namespace NeoOrder.OneGate.Pages;

public partial class GamingPage : ContentPage
{
    const double GameItemMinWidth = 520;
    const double HorizontalPageMargin = 40;
    const int MaxGameColumns = 3;

    readonly ApplicationDbContext dbContext;
    readonly DAppUsageService dappUsage;
    bool allowRestrictedContent;
    bool developerModeEnabled;

    public LoadingService LoadingService { get; }
    public CachedCollection<DApp> DApps { get; }
    public List<int> GamesIdRecent { get; private set; } = [];
    public ObservableCollection<DApp> GamesRecent { get; private set { field = value; OnPropertyChanged(); } } = [];
    public bool HasRecentGames { get; private set { field = value; OnPropertyChanged(); } }
    public DApp[] Games { get; private set { field = value; OnPropertyChanged(); } } = [];
    public DApp[] GamesFiltered { get; private set { field = value; OnPropertyChanged(); } } = [];
    public string[] GameTypes { get; private set { field = value; OnPropertyChanged(); } } = [Strings.All];
    public bool HasGameTypeFilters { get; private set { field = value; OnPropertyChanged(); } }

    public GamingPage(IServiceProvider serviceProvider, ApplicationDbContext dbContext, DAppUsageService dappUsage)
    {
        this.LoadingService = new(LoadSettingsAsync, LoadDAppsAsync) { ShowErrorToast = false };
        this.dbContext = dbContext;
        this.dappUsage = dappUsage;
        this.DApps = serviceProvider.GetServiceOrCreateInstance<CachedCollection<DApp>>();
        InitializeComponent();
#if WINDOWS
        // Disable the search handler on Windows because it can cause layout issues there.
        Shell.SetSearchHandler(this, null);
#endif
        DApps.CollectionLoaded += OnDataLoaded;
        LoadingService.BeginLoad();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (this.ShouldRefresh())
        {
            if (LoadingService.IsLoading) ResetCatalogPolicy();
            LoadingService.RequestRefresh();
        }
        else
            LoadRecentGames();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        UpdateGamesItemsLayout(width);
    }

    void ResetCatalogPolicy()
    {
        allowRestrictedContent = false;
        developerModeEnabled = false;
        if (DApps.Count > 0) OnDataLoaded(this, EventArgs.Empty);
    }

    async Task LoadSettingsAsync()
    {
        // The disk cache can arrive while the preference reads are still pending.
        ResetCatalogPolicy();
        bool allowRestrictedContent = await DAppCatalogPolicy.GetAllowRestrictedContentAsync(dbContext);
        bool developerModeEnabled = await DAppCatalogPolicy.GetDeveloperModeEnabledAsync(dbContext);
        List<int> recent = await dappUsage.GetRecentIdsAsync(isGame: true);
        if (LoadingService.RefreshPending) return;
        this.allowRestrictedContent = allowRestrictedContent;
        this.developerModeEnabled = developerModeEnabled;
        GamesIdRecent = recent;
        if (DApps.Count > 0) OnDataLoaded(this, EventArgs.Empty);
    }

    async Task LoadDAppsAsync()
    {
        await DApps.LoadAsync("/api/dapps", TimeSpan.FromDays(1));
    }

    void OnGameTypeChanged(object? sender, EventArgs e)
    {
        if (sender is TabBar tabBar) ApplyGameTypeFilter(tabBar);
    }

    void UpdateGamesItemsLayout(double pageWidth)
    {
        if (pageWidth <= 0) return;
        var contentWidth = Math.Max(0, pageWidth - HorizontalPageMargin);
        var span = Math.Clamp((int)(contentWidth / GameItemMinWidth), 1, MaxGameColumns);
        if (GamesItemsLayout.Span != span)
            GamesItemsLayout.Span = span;
    }

    void OnDataLoaded(object? sender, EventArgs e)
    {
        Games = DApps
            .Where(p => p.IsGamingApp
                && DAppCatalogPolicy.IsVisible(p, allowRestrictedContent, developerModeEnabled))
            .ToArray();
        GameTypes = Games
            .Select(p => p.GameType)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(DApp.LocalizeGameType)
            .OfType<string>()
            .Order()
            .Prepend(Strings.All)
            .ToArray();
        HasGameTypeFilters = GameTypes.Length > 2;
        ApplyGameTypeFilter(gameTypeTabBar);
        LoadRecentGames();
    }

    void LoadRecentGames()
    {
        GamesRecent = new(GamesIdRecent
            .Select(id => Games.FirstOrDefault(p => p.Id == id))
            .OfType<DApp>());
        HasRecentGames = GamesRecent.Count > 0;
    }

    void ApplyGameTypeFilter(TabBar tabBar)
    {
        if (tabBar.Tabs is not { Count: > 0 } tabs)
        {
            GamesFiltered = Games;
            return;
        }

        if (tabBar.SelectedTab is null)
        {
            tabBar.SelectedTab = tabs[0];
            return;
        }

        if (tabBar.SelectedTab == tabs[0])
        {
            GamesFiltered = Games;
            return;
        }

        GamesFiltered = Games
            .Where(p => string.Equals(p.GameTypeDisplayName, tabBar.SelectedTab, StringComparison.CurrentCulture))
            .ToArray();
    }

    async void OnDetailsClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: { } dapp }) return;
        await Shell.Current.GoToAsync("//gaming/details", new Dictionary<string, object>
        {
            ["dapp"] = dapp
        });
    }
}
