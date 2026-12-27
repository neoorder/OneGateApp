using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Extensions;
using Microsoft.EntityFrameworkCore;
using Neo;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.Wallets;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Controls.Popups;
using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Controls.Views.Validation;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Models.Intents;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using NeoOrder.OneGate.Services.RPC;
using System.Numerics;
using Contact = NeoOrder.OneGate.Data.Contact;

namespace NeoOrder.OneGate.Pages;

public partial class SendPage : ContentPage, IQueryAttributable
{
    readonly IServiceProvider serviceProvider;
    readonly ProtocolSettings protocolSettings;
    readonly Wallet wallet;
    readonly RpcClient rpcClient;
    readonly TokenManager tokenManager;
    readonly ApplicationDbContext dbContext;
    Contact[]? contacts;
    bool assetLoadStarted;
    bool submitted;
    int addressInsightVersion;

    public IReadOnlyList<AssetInfo>? Assets { get; set { field = value; OnPropertyChanged(); } }
    public AssetInfo? SelectedAsset { get; set { field = value; OnPropertyChanged(); } }
    public string? ToAddress
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            OnPropertyChanged();
            _ = RefreshAddressInsightsAsync();
        }
    }
    public decimal Amount { get; set { field = value; OnPropertyChanged(); } }
    public Contact? MatchedContact { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasAddressInsight)); OnPropertyChanged(nameof(AddressInsightTitle)); OnPropertyChanged(nameof(AddressInsightText)); } }
    public bool IsOwnWalletAddress { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasAddressInsight)); OnPropertyChanged(nameof(AddressInsightTitle)); OnPropertyChanged(nameof(AddressInsightText)); } }
    public bool IsUnknownValidAddress { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasAddressInsight)); OnPropertyChanged(nameof(AddressInsightTitle)); OnPropertyChanged(nameof(AddressInsightText)); } }
    public bool HasAddressInsight => MatchedContact is not null || IsOwnWalletAddress || IsUnknownValidAddress;
    public string AddressInsightTitle
    {
        get
        {
            if (MatchedContact is not null) return Strings.SavedAddressTitle;
            if (IsOwnWalletAddress) return Strings.OwnWalletAddressTitle;
            if (IsUnknownValidAddress) return Strings.UnknownAddressRiskTitle;
            return string.Empty;
        }
    }
    public string AddressInsightText
    {
        get
        {
            if (MatchedContact is not null) return string.Format(Strings.SavedAddressText, MatchedContact.Label);
            if (IsOwnWalletAddress) return Strings.OwnWalletAddressText;
            if (IsUnknownValidAddress) return Strings.UnknownAddressRiskText;
            return string.Empty;
        }
    }

    public SendPage(IServiceProvider serviceProvider, ProtocolSettings protocolSettings, IWalletProvider walletProvider, RpcClient rpcClient, TokenManager tokenManager, ApplicationDbContext dbContext)
    {
        this.serviceProvider = serviceProvider;
        this.protocolSettings = protocolSettings;
        this.wallet = walletProvider.GetWallet()!;
        this.rpcClient = rpcClient;
        this.tokenManager = tokenManager;
        this.dbContext = dbContext;
        InitializeComponent();
    }

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("address", out var obj_address))
        {
            ToAddress = (string)obj_address;
        }
        if (query.TryGetValue("amount", out var obj_amount))
        {
            if (Amount == 0) Amount = obj_amount switch
            {
                string s => decimal.Parse(s),
                decimal d => d,
                _ => 0
            };
        }
        if (SelectedAsset is not null) return;
        if (query.TryGetValue("asset", out var asset) && asset is AssetInfo info)
        {
            SelectedAsset = info;
            return;
        }
        if (assetLoadStarted) return;
        assetLoadStarted = true;

        try
        {
            if (asset is string hash) asset = UInt160.Parse(hash);
            if (asset is UInt160 assetId)
            {
                var loaded = await tokenManager.LoadAssetAsync(assetId);
                SelectedAsset ??= loaded;
                return;
            }

            Assets = query.TryGetValue("assets", out var value) && value is IReadOnlyList<AssetInfo> assets
                ? assets
                : await tokenManager.LoadAssetsAsync();
            SelectedAsset ??= Assets.FirstOrDefault(p => p.Token.Hash == NativeContract.NEO.Hash) ?? Assets[0];
        }
        catch (Exception ex)
        {
            // Payment links can supply the query before the window is attached.
            if (IsLoaded) await LeaveWithoutAssetAsync(ex.Message);
            else Loaded += OnLoaded;

            async void OnLoaded(object? sender, EventArgs e)
            {
                Loaded -= OnLoaded;
                await LeaveWithoutAssetAsync(ex.Message);
            }
        }
    }

    async Task LeaveWithoutAssetAsync(string message)
    {
        bool ShouldLeave() => SelectedAsset is null && Window?.Page is IPageContainer<Page> container && container.CurrentPage == this;

        if (!ShouldLeave()) return;
        await Toast.Show(message);
        if (ShouldLeave()) await this.GoBackOrCloseAsync();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        contacts = null;
        await RefreshAddressInsightsAsync();
    }

    async Task EnsureContactsLoadedAsync()
    {
        contacts ??= await dbContext.Contacts.AsNoTracking().ToArrayAsync();
    }

    async Task RefreshAddressInsightsAsync()
    {
        int version = ++addressInsightVersion;
        try
        {
            await EnsureContactsLoadedAsync();
        }
        catch
        {
            contacts = [];
        }
        if (version != addressInsightVersion) return;

        Contact? matchedContact = null;
        bool isOwnWalletAddress = false;
        bool isUnknownValidAddress = false;
        if (TryReadAddress(ToAddress, out string address))
        {
            UInt160 scriptHash = address.ToScriptHash(protocolSettings.AddressVersion);
            matchedContact = contacts!.FirstOrDefault(p => p.Address == address);
            isOwnWalletAddress = wallet.Contains(scriptHash);
            isUnknownValidAddress = matchedContact is null && !isOwnWalletAddress;
        }
        MatchedContact = matchedContact;
        IsOwnWalletAddress = isOwnWalletAddress;
        IsUnknownValidAddress = isUnknownValidAddress;
    }

    bool TryReadAddress(string? value, out string address)
    {
        address = value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(address)) return false;
        try
        {
            address.ToScriptHash(protocolSettings.AddressVersion);
            return true;
        }
        catch
        {
            return false;
        }
    }

    async void OnSelectAsset(object? sender, TappedEventArgs e)
    {
        if (Assets is null || SelectedAsset is null) return;
        var popup = serviceProvider.GetServiceOrCreateInstance<SelectAssetPopup>();
        popup.Assets = Assets;
        popup.SelectedHash = SelectedAsset.Token.Hash;
        var result = await this.ShowPopupAsync<AssetInfo?>(popup);
        if (result.Result is not null) SelectedAsset = result.Result;
    }

    async void OnSelectContact(object? sender, EventArgs e)
    {
        var popup = serviceProvider.GetServiceOrCreateInstance<SelectContactPopup>();
        var result = await this.ShowPopupAsync<Contact?>(popup);
        if (result.Result is not null) ToAddress = result.Result.Address;
    }

    void OnValidateAddress(object? sender, CustomValidationEventArgs e)
    {
        e.IsValid = e.Value is string address && TryReadAddress(address, out _);
    }

    void OnSelectAllBalance(object? sender, EventArgs e)
    {
        if (SelectedAsset is null) return;
        Amount = decimal.Parse(SelectedAsset.DecimalBalance.ToString());
    }

    void OnValidateAmount(object? sender, CustomValidationEventArgs e)
    {
        string text = (string)e.Value!;
        e.IsValid = SelectedAsset is not null && BigDecimal.TryParse(text, SelectedAsset.Token.Decimals, out _);
    }

    async void OnSubmitted(object? sender, EventArgs e)
    {
        if (SelectedAsset is null || submitted || sender is not Submit { IsBusy: false } submit) return;
        using (submit.EnterBusyState())
        {
            WalletAccount account = wallet.GetDefaultAccount()!;
            UInt160 from = account.ScriptHash;
            if (!TryReadAddress(ToAddress, out string toAddress)) return;
            UInt160 to = toAddress.ToScriptHash(protocolSettings.AddressVersion);
            BigInteger amount = BigDecimal.Parse(entryAmount.Text, SelectedAsset.Token.Decimals).Value;
            TransactionIntent[] intents = [new TransferIntent
            {
                Asset = SelectedAsset.Token,
                From = from,
                To = to,
                Amount = amount
            }];
            Transaction tx;
            try
            {
                tx = await rpcClient.MakeTransactionAsync(SelectedAsset.Token.Hash, from, to, amount, null);
            }
            catch (Exception ex)
            {
                await Toast.Show(ex.Message);
                return;
            }
            if (SelectedAsset.Token.Hash == NativeContract.GAS.Hash && tx.NetworkFee + tx.SystemFee + amount > SelectedAsset.Balance)
            {
                BigDecimal max = new(SelectedAsset.Balance - tx.NetworkFee - tx.SystemFee, SelectedAsset.Token.Decimals);
                validationAmount.SetError(string.Format(Strings.InsufficientBalanceForAmountAndFees, max));
                return;
            }
            var popup = serviceProvider.GetServiceOrCreateInstance<SendTransactionPopup>();
            popup.Message = Strings.SendTransactionByUserText;
            popup.Transaction = tx;
            popup.Intents = intents;
            var result = await this.ShowPopupAsync<bool>(popup);
            if (!result.Result) return;
            var context = new ContractParametersContext(null!, tx, protocolSettings.Network);
            if (!wallet.Sign(context) || !context.Completed)
            {
                await Toast.Show(Strings.SignTransactionFailed);
                return;
            }
            tx.Witnesses = context.GetWitnesses();
            try
            {
                await rpcClient.SendRawTransaction(tx);
            }
            catch (Exception ex)
            {
                await Toast.Show(ex.Message);
                return;
            }
            submitted = true;
            GlobalStates.Invalidate<WalletPage>();
            await ShowSubmittedTransactionAsync(tx, intents);
        }
    }

    async Task ShowSubmittedTransactionAsync(Transaction tx, TransactionIntent[] intents)
    {
        var window = Window;
        if (window is null) return;
        try
        {
            if (window.Page is Shell shell && shell.CurrentPage == this)
            {
                await shell.GoToAsync("//wallet/sending", new Dictionary<string, object>
                {
                    ["tx"] = tx,
                    ["intents"] = intents
                });
                // Shell can cancel navigation without throwing.
                if (shell.CurrentPage is SendingPage) return;
            }
            else if (window.Page is NavigationPage navigation && navigation.RootPage == this && navigation.CurrentPage == this)
            {
                var status = new SendingPage(rpcClient) { Transaction = tx, Intents = intents };
                window.Page = new NavigationPage(status);
                return;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }

        if (Window != window) return;
        Title = Strings.TransactionDetails;
        var retry = new Button { Text = Strings.ViewTransactionStatus };
        retry.Clicked += async (_, _) =>
        {
            retry.IsEnabled = false;
            await ShowSubmittedTransactionAsync(tx, intents);
        };
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 20,
                Spacing = 16,
                Children =
                {
                    new Label { Text = Strings.TransactionStatusUnavailable },
                    new Label { Text = Strings.TxID },
                    new Label { Text = tx.Hash.ToString(), LineBreakMode = LineBreakMode.CharacterWrap },
                    retry
                }
            }
        };
    }
}
