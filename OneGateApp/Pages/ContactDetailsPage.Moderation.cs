using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Pages;

public partial class ContactDetailsPage
{
    bool changingChatBlock;

    public string ChatBlockActionText => Contact is { } contact && messagingService.IsChatBlocked(contact.Address)
        ? Strings.ChatUnblockPeer : Strings.ChatBlockPeer;
    bool CanReportContact => isPageVisible && Contact is { } contact
        && contact.Address != walletProvider.GetWallet()?.GetDefaultAccount()?.Address;

    void UpdateModerationMenu()
    {
        bool canReport = CanReportContact;
        SetVisible(chatBlockItem, canReport && IsChatEnabled);
        SetVisible(reportAccountItem, canReport);

        void SetVisible(ToolbarItem item, bool visible)
        {
            if (!visible) ToolbarItems.Remove(item);
            else if (!ToolbarItems.Contains(item)) ToolbarItems.Add(item);
        }
    }

    async void OnToggleChatBlockClicked(object? sender, EventArgs e)
    {
        if (!CanNavigate || !CanReportContact || !IsChatEnabled || Contact is not { } contact
            || messagingService.AccountId is not { } local) return;
        var shell = Shell.Current;
        var wallet = walletProvider.GetWallet();
        bool IsCurrent() => isPageVisible && shell?.CurrentPage == this && Contact?.Address == contact.Address
            && local == messagingService.AccountId && ReferenceEquals(wallet, walletProvider.GetWallet());
        if (!IsCurrent()) return;

        changingChatBlock = true;
        NotifyNavigationState();
        try
        {
            bool block = !messagingService.IsChatBlocked(contact.Address);
            if (block && !await DisplayAlertAsync(Strings.ChatBlockPeer, Strings.ChatBlockDetails, Strings.ChatBlockPeer, Strings.Cancel)) return;
            if (IsCurrent()) await messagingService.SetChatBlockedAsync(contact.Address, block, local);
        }
        catch (Exception) { if (IsCurrent()) await DisplayAlertAsync(Strings.OperationFailed, Strings.UnknownError, Strings.OK); }
        finally
        {
            changingChatBlock = false;
            NotifyNavigationState();
            OnPropertyChanged(nameof(ChatBlockActionText));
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
