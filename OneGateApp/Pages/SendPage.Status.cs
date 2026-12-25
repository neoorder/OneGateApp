using Neo.Network.P2P.Payloads;
using NeoOrder.OneGate.Models.Intents;
using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Pages;

public partial class SendPage
{
    async Task ShowSubmittedTransactionAsync(Transaction tx, TransactionIntent[] intents)
    {
        try
        {
            if (Window?.Page is Shell shell && shell.CurrentPage == this)
            {
                await shell.GoToAsync("//wallet/sending", new Dictionary<string, object>
                {
                    ["tx"] = tx,
                    ["intents"] = intents
                });
                // Shell can cancel navigation without throwing.
                if (shell.CurrentPage is SendingPage) return;
            }
            else if (Window is { Page: NavigationPage navigation } window &&
                navigation.RootPage == this && navigation.CurrentPage == this)
            {
                var status = new SendingPage(rpcClient) { Transaction = tx, Intents = intents };
                window.Page = new NavigationPage(status);
                return;
            }
        }
        catch
        {
            // The transaction was accepted. A navigation failure must never reopen the payment form.
        }

        Title = Strings.SendingTransaction;
        var retry = new Button { Text = Strings.Retry };
        retry.Clicked += async (_, _) =>
        {
            retry.IsEnabled = false;
            await ShowSubmittedTransactionAsync(tx, intents);
        };
        Content = new VerticalStackLayout
        {
            Padding = 20,
            Spacing = 16,
            Children =
            {
                new Label { Text = Strings.TransactionConfirming },
                new Label { Text = Strings.TxID },
                new Label { Text = tx.Hash.ToString(), LineBreakMode = LineBreakMode.CharacterWrap },
                retry
            }
        };
    }
}
