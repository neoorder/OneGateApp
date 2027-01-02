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
    string savedName;

    public ChangeWalletNamePage(IWalletProvider walletProvider)
    {
        wallet = walletProvider.GetWallet()!;
        InitializeComponent();
        savedName = wallet.Name;
        entryWalletName.Text = savedName;
        Loaded += RefreshName;
        Appearing += RefreshName;
    }

    // Returning to a retained Windows tab raises Loaded without Appearing.
    void RefreshName(object? sender, EventArgs e)
    {
        if (wallet.Name == savedName) return;
        if (entryWalletName.Text == savedName)
            entryWalletName.Text = wallet.Name;
        savedName = wallet.Name;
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
        await Shell.Current.GoToAsync("..");
    }
}
