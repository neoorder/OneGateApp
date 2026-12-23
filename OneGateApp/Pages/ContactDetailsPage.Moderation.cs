using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Pages;

public partial class ContactDetailsPage
{
    bool CanReportContact => isPageVisible && Contact is { } contact
        && contact.Address != walletProvider.GetWallet()?.GetDefaultAccount()?.Address;

    void UpdateModerationMenu()
    {
        bool canReport = CanReportContact;
        SetVisible(reportAccountItem, canReport);

        void SetVisible(ToolbarItem item, bool visible)
        {
            if (!visible) ToolbarItems.Remove(item);
            else if (!ToolbarItems.Contains(item)) ToolbarItems.Add(item);
        }
    }

    async void OnReportContactClicked(object? sender, EventArgs e)
    {
        if (!CanNavigate || !CanReportContact || Contact is not { } contact) return;
        try
        {
            await NavigateAsync(contact, "account-report", new ShellNavigationQueryParameters
            {
                ["report"] = messagingService.GetContactAccountId(contact.Address)
            });
        }
        catch (ArgumentException ex) { if (isPageVisible) await DisplayAlertAsync(Strings.OperationFailed, ex.Message, Strings.OK); }
    }
}
