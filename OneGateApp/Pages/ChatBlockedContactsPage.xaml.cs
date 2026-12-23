using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using NeoOrder.OneGate.Services.Messaging;
using System.Diagnostics;

namespace NeoOrder.OneGate.Pages;

public partial class ChatBlockedContactsPage : ContentPage
{
    readonly MessagingService messaging;
    readonly AddressBookService addressBook;

    public BlockedChatContact[] Contacts { get; private set { field = value; OnPropertyChanged(); } } = [];
    public bool CanUnblock { get; private set { field = value; OnPropertyChanged(); } } = true;

    public ChatBlockedContactsPage(MessagingService messaging, AddressBookService addressBook)
    {
        this.messaging = messaging;
        this.addressBook = addressBook;
        InitializeComponent();
        BindingContext = this;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (CanUnblock) await UpdateAsync();
    }

    async void OnUnblockClicked(object? sender, EventArgs e)
    {
        if (!CanUnblock || Shell.Current?.CurrentPage != this || sender is not Button { CommandParameter: string address }) return;
        await UpdateAsync(address);
    }

    async Task UpdateAsync(string? unblockAddress = null)
    {
        CanUnblock = false;
        try
        {
            if (unblockAddress is not null) await messaging.SetChatBlockedAsync(unblockAddress, false);
            await RefreshAsync();
        }
        catch (Exception)
        {
            if (Shell.Current?.CurrentPage == this) await DisplayAlertAsync(Strings.OperationFailed, Strings.UnknownError, Strings.OK);
        }
        finally { CanUnblock = true; }
    }

    async Task RefreshAsync()
    {
        string[] addresses = messaging.GetBlockedChatAddresses();
        Dictionary<string, string>? labels = null;
        if (addresses.Length > 0)
        {
            try
            {
                labels = (await addressBook.GetEntriesAsync()).ToDictionary(contact => contact.Address, contact => contact.Label, StringComparer.Ordinal);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Chat] Could not read names for blocked contacts: {ex.GetType().Name}.");
            }
        }

        string? accountId = messaging.AccountId;
        Contacts = addresses.Select(address =>
        {
            string? nickname = accountId is not null ? messaging.GetChatDisplayProfile(accountId, address)?.Nickname : null;
            string? name = MessagingService.ResolveChatDisplayName(labels?.GetValueOrDefault(address), nickname);
            return new BlockedChatContact(address, name);
        }).ToArray();
    }
}

public sealed record BlockedChatContact(string Address, string? Name)
{
    public string Title => Name ?? Address;
    public bool HasName => Name is not null;
}
