using Neo.Wallets;
using NeoOrder.OneGate.Models;

namespace NeoOrder.OneGate.Pages;

public partial class ChatPage
{
    ChatHistorySnapshot? chatHistorySnapshot;

    sealed record ChatHistorySnapshot(Wallet Wallet, WalletAccount Account, string AccountId, string Address,
        ChatMessageViewModel[] Messages, int FirstVisibleIndex, bool FollowLatest, bool HasMore,
        int NewMessageCount, long? FirstNewMessageSequence);

    ChatHistorySnapshot? CaptureChatHistory()
    {
        var wallet = walletProvider.GetWallet();
        if (!HasLoaded || localAccountId is null
            || wallet?.GetDefaultAccount() is not { } account
            || !IsCurrentMessageContext(wallet, localAccountId, Address)) return null;
        // Pending bubbles are rebuilt from the current queue when returning.
        var saved = Messages.Where(message => !message.IsPending).ToArray();
        if (saved.Length == 0) return null;
        var anchor = Messages.Take(firstVisibleIndex + 1).LastOrDefault(message => !message.IsPending);
        int index = Math.Max(0, Array.IndexOf(saved, anchor));
        return new(wallet, account, localAccountId, Address, saved, index, followLatest, HasMore, newMessageCount, firstNewMessageSequence);
    }

    void RestoreChatHistory()
    {
        var history = chatHistorySnapshot;
        chatHistorySnapshot = null;
        if (history is null || !IsCurrentMessageContext(history.Wallet, history.AccountId, history.Address)
            || !ReferenceEquals(history.Account, history.Wallet.GetDefaultAccount())) return;
        followLatest = history.FollowLatest;
        firstVisibleIndex = history.FirstVisibleIndex;
        HasLoaded = true;
        HasMore = history.HasMore;
        newMessageCount = history.NewMessageCount;
        firstNewMessageSequence = history.FirstNewMessageSequence;
        ResetMessagePresentation();
        initialScrollAnchor = followLatest ? null : history.Messages[firstVisibleIndex];
        SetMessages(history.Messages);
    }

    public ContactViewModel? ChatContact { get; private set; }

    void OnMessageAvatarTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject { BindingContext: ChatMessageViewModel { IsOutgoing: false } })
            OnContactDetailsClicked(sender, e);
    }

    async void OnContactDetailsClicked(object? sender, EventArgs e)
    {
        if (CanOpenContactDetails && ChatContact is { } contact)
            await NavigateAsync("contact-details", new() { ["contact"] = contact });
    }

    async void OnTransferClicked(object? sender, EventArgs e)
    {
        if (!IsMorePanelOpen || !CanCompose || CanSend || IsChatContentCovered) return;
        CloseInputPanel();
        await NavigateAsync("chat-transfer", new() { ["address"] = Address });
    }

    async void OnRequestChatClicked(object? sender, EventArgs e)
    {
        if (!ShowContactRequired || ChatContact is not { } contact
            || !IsCurrentMessageContext(walletProvider.GetWallet(), localAccountId, Address)) return;
        await NavigateAsync("chat-request", new() { ["address"] = contact.Address },
            () => isVisible && Address == contact.Address);
    }

    Task NavigateAsync(string route, ShellNavigationQueryParameters parameters)
    {
        string address = Address;
        string? accountId = localAccountId;
        var wallet = walletProvider.GetWallet();
        bool IsCurrent() => !switchingConversation && ChatContact?.Address == address
            && IsCurrentMessageContext(wallet, accountId, address);
        return IsCurrent() ? NavigateAsync(route, parameters, IsCurrent) : Task.CompletedTask;
    }

    async Task NavigateAsync(string route, ShellNavigationQueryParameters parameters, Func<bool> canReportError)
    {
        if (isNavigating) return;
        isNavigating = true;
        try
        {
            chatHistorySnapshot = CaptureChatHistory();
            await Shell.Current.GoToAsync(route, parameters);
        }
        catch (Exception ex) { if (canReportError()) ErrorText = ex.Message; }
        finally
        {
            if (isVisible) chatHistorySnapshot = null;
            isNavigating = false;
        }
    }
}
