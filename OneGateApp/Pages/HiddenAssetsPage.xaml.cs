using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Collections.ObjectModel;

namespace NeoOrder.OneGate.Pages;

public partial class HiddenAssetsPage : ContentPage
{
    readonly TokenManager tokenManager;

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
        if (sender is not Button { IsEnabled: true, CommandParameter: ITokenInfo token } button) return;
        button.IsEnabled = false;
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
            button.IsEnabled = true;
        }

        HiddenAssets?.Remove(token);
        GlobalStates.Invalidate<SettingsPage>();
        GlobalStates.Invalidate<GlobalSearchPage>();
        GlobalStates.Invalidate<WalletPage>();
    }
}
