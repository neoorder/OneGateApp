using CommunityToolkit.Maui.Alerts;
using Neo;
using Neo.Wallets;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;

namespace NeoOrder.OneGate.Pages;

public partial class WalletPage : ContentPage
{
    readonly ApplicationDbContext dbContext;
    readonly TokenManager tokenManager;

    public LoadingService LoadingService { get; set { field = value; OnPropertyChanged(); } }
    public Wallet Wallet { get; set { field = value; OnPropertyChanged(); } }
    public bool ShowBalance { get; set { field = value; OnPropertyChanged(); } }
    public WalletAccount DefaultAccount => Wallet.GetDefaultAccount()!;
    public UInt160 ScriptHash => DefaultAccount.ScriptHash;
    public IReadOnlyList<AssetInfo>? Assets { get; set { field = value; OnPropertyChanged(); } }
    public IReadOnlyList<NFT>? NFTs { get; set { field = value; OnPropertyChanged(); } }
    public string TotalValuation { get; set { field = value; OnPropertyChanged(); } } = "N/A";

    public WalletPage(ApplicationDbContext dbContext, IWalletProvider walletProvider, TokenManager tokenManager, TransactionHistoryDataSource transactionHistoryDataSource)
    {
        this.LoadingService = new(RefreshWallet, LoadAssetsAsync, LoadNFTsAsync);
        this.dbContext = dbContext;
        this.tokenManager = tokenManager;
        Wallet = walletProvider.GetWallet()!;
        ShowBalance = dbContext.Settings.Get<bool>("wallet/showBalance");
        InitializeComponent();
        Appearing += (_, _) => transactionHistoryDataSource.PrefetchTransfers(ScriptHash.ToString(), DefaultAccount.Address);
        LoadingService.BeginLoad();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoadingService.LoadFinished += RefreshIfNeeded;
        RefreshIfNeeded();
    }

    protected override void OnDisappearing()
    {
        LoadingService.LoadFinished -= RefreshIfNeeded;
        base.OnDisappearing();
    }

    void RefreshIfNeeded()
    {
        // ShouldRefresh consumes the flag, so only check it when a load can start.
        if (!LoadingService.IsLoading && this.ShouldRefresh())
            LoadingService.BeginLoad();
    }

    async void OnToggleShowBalance(object? sender, EventArgs e)
    {
        if (sender is not Button { IsEnabled: true } toggle) return;
        toggle.IsEnabled = false;
        try
        {
            bool show = !ShowBalance;
            await dbContext.Settings.PutAsync("wallet/showBalance", show);
            ShowBalance = show;
        }
        catch
        {
            await Toast.Show(Strings.OperationFailed);
        }
        finally
        {
            toggle.IsEnabled = true;
        }
    }

    Task RefreshWallet()
    {
        OnPropertyChanged(nameof(Wallet));
        return Task.CompletedTask;
    }

    async Task LoadAssetsAsync()
    {
        var assets = await tokenManager.LoadBalancesAsync();
        TotalValuation = "N/A";
        Assets = assets;
        await tokenManager.LoadPricesAsync(assets);
        if (AssetInfo.GetTotalValuation(assets) is decimal total)
            TotalValuation = $"$ {total:N2}";
    }

    async Task LoadNFTsAsync()
    {
        NFTs = await tokenManager.LoadNFTsAsync();
    }

    async void OnSendClicked(object? sender, EventArgs e)
    {
        if (Assets is null)
        {
            LoadingService.BeginLoad();
            await Toast.Show(Strings.LoadingWalletData + "…");
            return;
        }
        await Shell.Current.GoToAsync("//wallet/send", new Dictionary<string, object>
        {
            ["assets"] = Assets
        });
    }

    async void OnAssetTapped(object? sender, TappedEventArgs e)
    {
        AssetInfo asset = (AssetInfo)e.Parameter!;
        await Shell.Current.GoToAsync("//wallet/asset/details", new Dictionary<string, object> { ["asset"] = asset });
    }

    async void OnNFTTapped(object? sender, TappedEventArgs e)
    {
        NFT nft = (NFT)e.Parameter!;
        await Shell.Current.GoToAsync("//wallet/nft/details", new Dictionary<string, object> { ["nft"] = nft });
    }
}
