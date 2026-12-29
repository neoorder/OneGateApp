using CommunityToolkit.Maui.Alerts;
using Neo.Wallets;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;

namespace NeoOrder.OneGate.Pages;

public partial class ChangeWalletNamePage : ContentPage
{
    readonly Wallet wallet;

    public ChangeWalletNamePage(IWalletProvider walletProvider)
    {
        wallet = walletProvider.GetWallet()!;
        InitializeComponent();
        entryWalletName.Text = wallet.Name;
    }

    async void OnSubmitted(object? sender, EventArgs e)
    {
        if (sender is not Submit submit) return;
        using var busy = submit.EnterBusyState();
        string previousName = wallet.Name;
        try
        {
            wallet.Name = entryWalletName.Text;
            wallet.Save();
        }
        catch
        {
            wallet.Name = previousName;
            await Toast.Show(Strings.OperationFailed);
            return;
        }

        GlobalStates.Invalidate<WalletPage>();
        GlobalStates.Invalidate<WalletDetailsPage>();
        await Shell.Current.GoToAsync("..");
    }
}
