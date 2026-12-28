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

    public LoadingService LoadingService { get; set { field = value; OnPropertyChanged(); } }

    public SettingsPage(ApplicationDbContext dbContext, WalletAuthorizationService walletAuthorizationService, TokenManager tokenManager, ActivityLogService activityLogService)
    {
        this.LoadingService = new(LoadSettingsAsync);
        this.dbContext = dbContext;
        this.walletAuthorizationService = walletAuthorizationService;
        this.tokenManager = tokenManager;
        this.activityLogService = activityLogService;
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoadingService.CanExecuteChanged += RefreshWhenIdle;
        // ShouldRefresh consumes the flag. An in-flight load may already have read the old values.
        if (!LoadingService.IsLoading && (this.ShouldRefresh() || primarySettings.Settings is null || DeviceInfo.Idiom == DeviceIdiom.Desktop))
            LoadingService.BeginLoad();
    }

    protected override void OnDisappearing()
    {
        LoadingService.CanExecuteChanged -= RefreshWhenIdle;
        base.OnDisappearing();
    }

    void RefreshWhenIdle(object? sender, EventArgs e)
    {
        if (!LoadingService.IsLoading && this.ShouldRefresh())
            LoadingService.BeginLoad();
    }

    async Task LoadSettingsAsync()
    {
        var groups = await GetAllSettingEntries()
            .GroupBy(p => p.GroupName, p => p.Entry)
            .Select(p => SettingEntryGroup.Create(p.Key, p))
            .ToArrayAsync();
        if (DeviceInfo.Idiom == DeviceIdiom.Desktop)
        {
            primarySettings.Settings = groups.Take(1).ToArray();
            otherSettings.Settings = groups.Skip(1).ToArray();
        }
        else primarySettings.Settings = groups;
    }

    async IAsyncEnumerable<(string GroupName, SettingEntry Entry)> GetAllSettingEntries()
    {
        yield return (Strings.General, new SettingEntry(Strings.Language)
        {
            CurrentValue = await GetCurrentLanguageNameAsync(),
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/language"
        });
        yield return (Strings.General, new SettingEntry(Strings.NotificationSettings)
        {
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/notifications"
        });
        yield return (Strings.General, new SettingEntry(Strings.ChatSettings)
        {
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/chat-settings"
        });
        yield return (Strings.General, new SettingEntry(Strings.NewsCategories)
        {
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/news"
        });
        yield return (Strings.General, new SettingEntry(Strings.ContentSettings)
        {
            CurrentValue = await DAppCatalogPolicy.GetAllowRestrictedContentAsync(dbContext) ? Strings.Enabled : Strings.Disabled,
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/content"
        });
        yield return (Strings.General, new SettingEntry(Strings.HiddenAssets)
        {
            CurrentValue = (await tokenManager.GetHiddenTokenCountAsync()).ToString(),
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/assets/hidden"
        });
        yield return (Strings.General, new SettingEntry(Strings.ActivityHistory)
        {
            CurrentValue = await GetActivitySummaryTextAsync(),
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/activity"
        });
        yield return (Strings.Security, new SettingEntry(Strings.SecurityCenter)
        {
            CurrentValue = Strings.Review,
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/security"
        });
        yield return (Strings.Security, new SettingEntry(Strings.WalletSettings)
        {
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/wallet-details"
        });
        if (await DataProtectionService.CheckAvailabilityAsync())
        {
            bool enabled = await walletAuthorizationService.IsBiometricEnabledAsync();
            yield return (Strings.Security, new SettingEntry(Strings.BiometricAuthentication)
            {
                CurrentValue = enabled ? Strings.Enabled : null,
                Command = Commands.GotoPage,
                CommandParameter = enabled ? $"//{AppShell.SettingsRoute}/biometric/disable" : $"//{AppShell.SettingsRoute}/biometric/create"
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
            CommandParameter = $"//{AppShell.SettingsRoute}/developer"
        });
        yield return (Strings.Others, new SettingEntry(Strings.About)
        {
            Command = Commands.GotoPage,
            CommandParameter = $"//{AppShell.SettingsRoute}/about"
        });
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
