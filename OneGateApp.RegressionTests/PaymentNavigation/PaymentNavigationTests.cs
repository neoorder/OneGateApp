using Microsoft.Maui.Controls;
using Neo.Network.P2P.Payloads;
using NeoOrder.OneGate.Models.Intents;
using NeoOrder.OneGate.Pages;
using Xunit;

namespace OneGateApp.RegressionTests
{
    public class PaymentNavigationTests
    {
        static Transaction TestTransaction() => new()
        {
            Script = new byte[] { 1 }, Signers = [], Attributes = [], Witnesses = []
        };

        [Fact]
        public async Task PaymentReplacesOnlyItsOwnWindowRoot()
        {
            var otherPage = new ContentPage();
            var other = new Window(otherPage);
            var form = new SendPage();
            var window = new Window(new NavigationPage(form));
            var tx = TestTransaction();
            TransactionIntent[] intents = [];

            await form.ShowStatusAsync(tx, intents);

            var navigation = Assert.IsType<NavigationPage>(window.Page);
            var status = Assert.IsType<SendingPage>(navigation.CurrentPage);
            Assert.Same(status, navigation.RootPage);
            Assert.Single(navigation.Navigation.NavigationStack);
            Assert.Same(form.Client, status.Client);
            Assert.Same(tx, status.Transaction);
            Assert.Same(intents, status.Intents);
            Assert.Same(otherPage, other.Page);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task NoOwnerOrFailedNavigationShowsPendingStatusAndAllowsOnlyStatusRetry(bool attached)
        {
            var form = new SendPage { FailNavigation = true, Content = new Entry() };
            var window = attached ? new Window(new NavigationPage(form)) : null;
            var tx = TestTransaction();
            await form.ShowStatusAsync(tx, []);

            var fallback = Assert.IsType<VerticalStackLayout>(form.Content);
            Assert.Contains(fallback.Children.OfType<Label>(), label => label.Text == tx.Hash.ToString());
            var retry = Assert.Single(fallback.Children.OfType<Button>());
            Assert.Empty(fallback.Children.OfType<Entry>());
            form.FailNavigation = false;
            window ??= new Window(new NavigationPage(form));
            ((IButtonController)retry).SendClicked();

            var root = Assert.IsType<NavigationPage>(window.Page);
            Assert.Same(tx, Assert.IsType<SendingPage>(root.RootPage).Transaction);
        }
    }
}

namespace NeoOrder.OneGate.Pages
{
    public partial class SendPage : ContentPage
    {
        public bool FailNavigation { get; set; }
        internal object Client { get; } = new();
        object rpcClient => FailNavigation ? throw new InvalidOperationException() : Client;
        public Task ShowStatusAsync(Transaction tx, TransactionIntent[] intents) =>
            ShowSubmittedTransactionAsync(tx, intents);
    }

    class SendingPage(object client) : ContentPage
    {
        public object Client { get; } = client;
        public required Transaction Transaction { get; init; }
        public required TransactionIntent[] Intents { get; init; }
    }
}

namespace NeoOrder.OneGate.Models.Intents
{
    public abstract class TransactionIntent;
}
