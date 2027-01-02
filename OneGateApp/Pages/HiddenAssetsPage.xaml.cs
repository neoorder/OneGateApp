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
        // A retained desktop tab can be loaded without another Appearing.
        Appearing += (_, _) => RefreshIfNeeded();
        Loaded += (_, _) => RefreshIfNeeded();
        LoadingService.LoadFinished += () =>
        {
            if (IsLoaded) RefreshIfNeeded();
        };
        RefreshIfNeeded(initial: true);
    }

    void RefreshIfNeeded(bool initial = false)
    {
        if (!LoadingService.IsLoading && (this.ShouldRefresh() || initial))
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
        GlobalStates.Invalidate<WalletPage>();
    }
}
