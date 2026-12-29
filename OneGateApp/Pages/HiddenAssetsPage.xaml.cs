using CommunityToolkit.Maui.Alerts;
using Neo;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Collections.ObjectModel;

namespace NeoOrder.OneGate.Pages;

public partial class HiddenAssetsPage : ContentPage
{
    readonly TokenManager tokenManager;
    readonly HashSet<UInt160> pendingRemovals = [];

    public LoadingService LoadingService { get; set { field = value; OnPropertyChanged(); } }
    public ObservableCollection<ITokenInfo>? HiddenAssets { get; set { field = value; OnPropertyChanged(); } }

    public HiddenAssetsPage(TokenManager tokenManager)
    {
        this.LoadingService = new(LoadAssetsAsync);
        this.tokenManager = tokenManager;
        InitializeComponent();
        LoadingService.BeginLoad();
    }

    async Task LoadAssetsAsync()
    {
        var hiddens = await tokenManager.LoadHiddenTokens();
        HiddenAssets = new ObservableCollection<ITokenInfo>(hiddens);
    }

    async void OnUnhideClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ITokenInfo token } || !pendingRemovals.Add(token.Hash)) return;
        try
        {
            await tokenManager.UnhideTokenAsync(token.Hash);
        }
        catch
        {
            await Toast.Show(Strings.OperationFailed);
            return;
        }
        finally
        {
            pendingRemovals.Remove(token.Hash);
        }

        // A reload may have replaced the bound token while the write was pending.
        if (HiddenAssets?.FirstOrDefault(p => p.Hash == token.Hash) is { } current)
            HiddenAssets.Remove(current);
        GlobalStates.Invalidate<SettingsPage>();
        GlobalStates.Invalidate<WalletPage>();
    }
}
