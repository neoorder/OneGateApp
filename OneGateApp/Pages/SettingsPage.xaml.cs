using CommunityToolkit.Maui.Alerts;
using Microsoft.EntityFrameworkCore;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Globalization;

namespace NeoOrder.OneGate.Pages;

public partial class SettingsPage : ContentPage
{
    readonly ApplicationDbContext dbContext;
    readonly WalletAuthorizationService walletAuthorizationService;
    readonly TokenManager tokenManager;
    readonly ActivityLogService activityLogService;
    readonly IDbContextFactory<CacheDbContext> cacheDbContextFactory;
    bool restoringPreferences;

    public LoadingService LoadingService { get; set { field = value; OnPropertyChanged(); } }
    public SettingEntryGroup[]? SettingEntries { get; set { field = value; OnPropertyChanged(); } }

    public SettingsPage(ApplicationDbContext dbContext, WalletAuthorizationService walletAuthorizationService, TokenManager tokenManager,
        ActivityLogService activityLogService, IDbContextFactory<CacheDbContext> cacheDbContextFactory)
    {
        this.LoadingService = new(LoadSettingsAsync);
        this.dbContext = dbContext;
        this.walletAuthorizationService = walletAuthorizationService;
        this.tokenManager = tokenManager;
        this.activityLogService = activityLogService;
        this.cacheDbContextFactory = cacheDbContextFactory;
        InitializeComponent();
        LoadingService.BeginLoad();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (this.ShouldRefresh())
            LoadingService.BeginLoad();
    }

    async Task LoadSettingsAsync()
    {
        SettingEntries = await GetAllSettingEntries()
            .GroupBy(p => p.GroupName, p => p.Entry)
            .Select(p => SettingEntryGroup.Create(p.Key, p))
            .ToArrayAsync();
    }

    async IAsyncEnumerable<(string GroupName, SettingEntry Entry)> GetAllSettingEntries()
    {
        yield return (Strings.General, new SettingEntry(Strings.Language)
        {
            CurrentValue = await GetCurrentLanguageNameAsync(),
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/language"
        });
        yield return (Strings.General, new SettingEntry(Strings.NotificationSettings)
        {
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/notifications"
        });
        yield return (Strings.General, new SettingEntry(Strings.ChatSettings)
        {
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/chat-settings"
        });
        yield return (Strings.General, new SettingEntry(Strings.NewsCategories)
        {
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/news"
        });
        yield return (Strings.General, new SettingEntry(Strings.ContentSettings)
        {
            CurrentValue = await DAppCatalogPolicy.GetAllowRestrictedContentAsync(dbContext) ? Strings.Enabled : Strings.Disabled,
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/content"
        });
        yield return (Strings.General, new SettingEntry(Strings.HiddenAssets)
        {
            CurrentValue = (await tokenManager.GetHiddenTokenCountAsync()).ToString(),
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/assets/hidden"
        });
        if (await LegacyPreferences.ReadAsync(dbContext) is not null)
        {
            yield return (Strings.General, new SettingEntry(Strings.RestorePreferences)
            {
                CurrentValue = Strings.Review,
                Command = new AsyncCommand(_ => RestorePreferencesAsync())
            });
        }
        yield return (Strings.General, new SettingEntry(Strings.ActivityHistory)
        {
            CurrentValue = await GetActivitySummaryTextAsync(),
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/activity"
        });
        yield return (Strings.Security, new SettingEntry(Strings.SecurityCenter)
        {
            CurrentValue = Strings.Review,
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/security"
        });
        yield return (Strings.Security, new SettingEntry(Strings.WalletSettings)
        {
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/wallet/details"
        });
        if (await DataProtectionService.CheckAvailabilityAsync())
        {
            bool enabled = await walletAuthorizationService.IsBiometricEnabledAsync();
            yield return (Strings.Security, new SettingEntry(Strings.BiometricAuthentication)
            {
                CurrentValue = enabled ? Strings.Enabled : null,
                Command = Commands.GotoPage,
                CommandParameter = enabled ? "//home/settings/biometric/disable" : "//home/settings/biometric/create"
            });
        }
        yield return (Strings.Others, new SettingEntry(Strings.ContactUs)
        {
            CurrentValue = SharedOptions.ContactEmail,
            Command = Commands.LaunchUrl,
            CommandParameter = $"mailto:{SharedOptions.ContactEmail}"
        });
        yield return (Strings.Others, new SettingEntry(Strings.DeveloperTools)
        {
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/developer"
        });
        yield return (Strings.Others, new SettingEntry(Strings.About)
        {
            Command = Commands.GotoPage,
            CommandParameter = "//home/settings/about"
        });
    }

    async Task RestorePreferencesAsync()
    {
        if (restoringPreferences) return;
        restoringPreferences = true;
        try
        {
            var pending = await LegacyPreferences.ReadAsync(dbContext);
            if (pending is null) return;
            string message = string.Format(Strings.RestorePreferencesPreview, pending.Favorites.Length,
                pending.Recent.Length, pending.Hidden.Length, pending.Excluded.Length);
            if (!await DisplayAlertAsync(Strings.RestorePreferences, message, Strings.RestorePreferences, Strings.Cancel))
                return;

            if (pending.Excluded.Length > 0)
                await CachedCollection<News>.InvalidateAsync(cacheDbContextFactory);
            await using (var transaction = await dbContext.Database.BeginTransactionAsync())
            {
                await pending.ImportAsync(dbContext);
                await transaction.CommitAsync();
            }
            GlobalStates.Invalidate<DAppsPage>();
            GlobalStates.Invalidate<GamingPage>();
            GlobalStates.Invalidate<GlobalSearchPage>();
            GlobalStates.Invalidate<WalletPage>();
            LoadingService.BeginLoad();
        }
        catch
        {
            await Toast.Show(Strings.OperationFailed);
        }
        finally
        {
            restoringPreferences = false;
        }
    }

    async Task<string> GetCurrentLanguageNameAsync()
    {
        string? lang = await dbContext.Settings.GetAsync("preference/language");
        if (string.IsNullOrEmpty(lang)) return Strings.SystemLanguage;
        CultureInfo culture = new(lang);
        return culture.NativeName;
    }

    async Task<string> GetActivitySummaryTextAsync()
    {
        int count = (await activityLogService.GetRecentAsync()).Count;
        return count == 0 ? Strings.NoActivityRecords : string.Format(Strings.ActivityRecordCount, count);
    }
}
