using NeoOrder.OneGate.Models;
using System.ComponentModel;

namespace NeoOrder.OneGate.Pages;

public partial class ChatPage
{
    public ChatMessageViewModel? SendFailureMessage { get; private set; }
    public bool ShowSendFailureDetails => SendFailureMessage is not null;

    void OnSendFailureClicked(object? sender, EventArgs e)
    {
        if (IsChatContentCovered || switchingConversation
            || GetMessageActionParameter(sender) is not { HasSendError: true } message
            || !Messages.Contains(message) || !IsCurrentMessageContext(walletProvider.GetWallet(), localAccountId, Address)) return;

        EnsureChatView(sendFailureDetailsView);
        HideMessageKeyboard();
        SendFailureMessage = message;
        message.PropertyChanged += OnSendFailureMessageChanged;
        NotifySendFailureDetails();
#if WINDOWS
        Dispatcher.Dispatch(() =>
        {
            if (ReferenceEquals(SendFailureMessage, message))
                sendFailureDetailsView.Content?.FindByName<Button>("closeSendFailureDetailsButton")?.Focus();
        });
#endif
    }

    void OnSendFailureMessageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(sender, SendFailureMessage) && SendFailureMessage is { HasSendError: false })
            CloseSendFailureDetails();
    }

    void OnCloseSendFailureDetailsClicked(object? sender, EventArgs e) => CloseSendFailureDetails();

    bool CloseSendFailureDetails(bool resumeChat = true)
    {
        if (SendFailureMessage is not { } message) return false;
        message.PropertyChanged -= OnSendFailureMessageChanged;
        SendFailureMessage = null;
        NotifySendFailureDetails();
        if (resumeChat) QueueLatestMessageScroll();
        return true;
    }

    void NotifySendFailureDetails()
    {
        UpdateStickerContext();
        OnPropertyChanged(nameof(SendFailureMessage));
        OnPropertyChanged(nameof(ShowSendFailureDetails));
        OnPropertyChanged(nameof(IsChatContentCovered));
        OnPropertyChanged(nameof(CanOpenMessageSearch));
        OnPropertyChanged(nameof(CanOpenContactDetails));
    }

    ChatMessageViewModel? TakeSendFailureForAction()
    {
        var message = SendFailureMessage;
        CloseSendFailureDetails(resumeChat: false);
        return message is { HasSendError: true } && CanCompose && !switchingConversation && !IsChatContentCovered
            && Messages.Contains(message) && IsCurrentMessageContext(walletProvider.GetWallet(), localAccountId, Address)
            ? message : null;
    }

    void OnRetrySendClicked(object? sender, EventArgs e)
    {
        if (TakeSendFailureForAction() is not { CanRetry: true, PendingId: { } id }) return;
        try
        {
            messagingService.RetryPendingMessage(id);
            SendErrorText = null;
            RefreshPendingMessages();
        }
        catch (Exception ex) { SendErrorText = ex.Message; }
        QueueLatestMessageScroll();
    }

    void OnResendSendFailureClicked(object? sender, EventArgs e)
    {
        if (TakeSendFailureForAction() is { CanResend: true } message)
            QueueChatContent(message.Content, message.ReplyTo);
    }
}
