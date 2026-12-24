using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;

namespace NeoOrder.OneGate.Pages;

public partial class DisableBiometricPage : ContentPage
{
    readonly WalletAuthorizationService walletAuthorizationService;

    public DisableBiometricPage(WalletAuthorizationService walletAuthorizationService)
    {
        this.walletAuthorizationService = walletAuthorizationService;
        InitializeComponent();
    }

    async void OnDisableClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { IsEnabled: true } button) return;
        button.IsEnabled = false;
        try
        {
            if (!await walletAuthorizationService.RequestAuthorizationAsync(this, Strings.DisableBiometric, Strings.DisableBiometricText)) return;
            if (!ReferenceEquals(Shell.Current.CurrentPage, this)) return;
            await walletAuthorizationService.ClearBiometricCredentialAsync();
            GlobalStates.Invalidate<SettingsPage>();
            if (ReferenceEquals(Shell.Current.CurrentPage, this))
                await Shell.Current.GoToAsync("..");
            await Toast.Show(Strings.BiometricDisabledText);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            await Toast.Show(Strings.OperationFailed);
        }
        finally { button.IsEnabled = true; }
    }
}
