namespace NeoOrder.OneGate.Services.Messaging;

// Exercise the draft partial without opening a chat session or dispatching to a UI.
public sealed partial class MessagingService(IServiceScopeFactory scopeFactory)
{
    readonly bool isForeground = true;
    readonly bool disposed = false;
    void NotifyChanged() { }

    public Task RestoreAsync(string accountId) => LoadChatDraftsAsync(accountId, default);
}

static class MainThread
{
    public static void BeginInvokeOnMainThread(Action action) => action();
}
