using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using NeoOrder.OneGate.Services.RPC;
using System.Globalization;

namespace NeoOrder.OneGate.Pages;

public partial class SecurityCenterPage : ContentPage
{
    const string ShowBalanceKey = "wallet/showBalance";

    readonly ApplicationDbContext dbContext;
    readonly WalletAuthorizationService walletAuthorizationService;
    readonly RpcClient rpcClient;

    public Command RefreshCommand { get; }
    public bool IsRefreshing { get; set { field = value; OnPropertyChanged(); } }
    public bool CanChangePrivacyMode { get; private set { field = value; OnPropertyChanged(); } } = true;
    public bool IsPrivacyModeEnabled { get; private set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(PrivacyModeStatus)); } }
    public bool IsBiometricAvailable { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(BiometricStatus)); OnPropertyChanged(nameof(BiometricStatusText)); OnPropertyChanged(nameof(BiometricActionText)); } }
    public bool IsBiometricEnabled { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(BiometricStatus)); OnPropertyChanged(nameof(BiometricStatusText)); OnPropertyChanged(nameof(BiometricActionText)); } }
    public string RpcStatus { get; set { field = value; OnPropertyChanged(); } } = Strings.Checking;
    public string RpcStatusText { get; set { field = value; OnPropertyChanged(); } } = "";
    public string LastCheckedText { get; set { field = value; OnPropertyChanged(); } } = "";
    public string PrivacyModeStatus => IsPrivacyModeEnabled ? Strings.Enabled : Strings.Disabled;
    public string BiometricStatus => IsBiometricEnabled ? Strings.Enabled : IsBiometricAvailable ? Strings.Available : Strings.Unavailable;
    public string BiometricStatusText => IsBiometricEnabled
        ? Strings.BiometricEnabledText
        : IsBiometricAvailable
            ? Strings.BiometricAvailableText
            : Strings.BiometricUnavailableSecurityText;
    public string BiometricActionText => IsBiometricEnabled ? Strings.DisableBiometric : Strings.CreateBiometricCredential;

    public SecurityCenterPage(ApplicationDbContext dbContext, WalletAuthorizationService walletAuthorizationService, RpcClient rpcClient)
    {
        this.dbContext = dbContext;
        this.walletAuthorizationService = walletAuthorizationService;
        this.rpcClient = rpcClient;
        RefreshCommand = new Command(async () => await RefreshAsync());
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshCommand.Execute(null);
    }

    async Task RefreshAsync()
    {
        try
        {
            await RefreshPrivacyModeAsync();
            IsBiometricAvailable = await DataProtectionService.CheckAvailabilityAsync();
            IsBiometricEnabled = await walletAuthorizationService.IsBiometricEnabledAsync();
            await RefreshRpcStatusAsync();
        }
        finally
        {
            LastCheckedText = string.Format(Strings.LastCheckedAt, DateTimeOffset.Now.ToString("g", CultureInfo.CurrentCulture));
            IsRefreshing = false;
        }
    }

    async Task RefreshPrivacyModeAsync()
    {
        if (!CanChangePrivacyMode) return;
        CanChangePrivacyMode = false;
        try
        {
            IsPrivacyModeEnabled = !await dbContext.Settings.GetAsync<bool>(ShowBalanceKey);
        }
        finally
        {
            CanChangePrivacyMode = true;
        }
    }

    async Task RefreshRpcStatusAsync()
    {
        try
        {
            uint blockCount = await rpcClient.GetBlockCount().WaitAsync(TimeSpan.FromSeconds(8));
            RpcStatus = Strings.Connected;
            RpcStatusText = string.Format(Strings.RpcStatusConnectedText, SharedOptions.RpcServerUri.Host, blockCount);
        }
        catch
        {
            RpcStatus = Strings.ConnectionIssue;
            RpcStatusText = string.Format(Strings.RpcStatusUnavailableText, SharedOptions.RpcServerUri.Host);
        }
    }

    async void OnPrivacyModeToggled(object? sender, ToggledEventArgs e)
    {
        if (!CanChangePrivacyMode || e.Value == IsPrivacyModeEnabled) return;
        CanChangePrivacyMode = false;
        IsPrivacyModeEnabled = e.Value;
        try
        {
            await dbContext.Settings.PutAsync(ShowBalanceKey, !e.Value);
        }
        catch
        {
            IsPrivacyModeEnabled = !e.Value;
            await Toast.Show(Strings.OperationFailed);
        }
        finally
        {
            CanChangePrivacyMode = true;
        }
    }

    async void OnReviewBackupTapped(object? sender, TappedEventArgs e)
    {
        await Shell.Current.GoToAsync("//wallet/details/export");
    }

    async void OnManagePasswordTapped(object? sender, TappedEventArgs e)
    {
        await Shell.Current.GoToAsync("//wallet/details/password");
    }

    async void OnManageBiometricsTapped(object? sender, TappedEventArgs e)
    {
        if (!IsBiometricAvailable)
        {
            await Toast.Show(Strings.BiometricUnavailableText);
            return;
        }
        string route = IsBiometricEnabled ? "//home/settings/biometric/disable" : "//home/settings/biometric/create";
        await Shell.Current.GoToAsync(route);
    }
}
