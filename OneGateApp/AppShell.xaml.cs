using Neo.Wallets;
using NeoOrder.OneGate.Pages;
using NeoOrder.OneGate.Services.Messaging;

namespace NeoOrder.OneGate;

public partial class AppShell : Shell
{
    public AppShell(MessagingService messagingService, IWalletProvider walletProvider)
    {
        this.messagingService = messagingService;
        this.walletProvider = walletProvider;
        InitializeComponent();
        // The shell can keep its initial flyout brush after the header changes theme.
        FlyoutBackgroundColor = brandHeader.BackgroundColor;
        brandHeader.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == BackgroundColorProperty.PropertyName)
                FlyoutBackgroundColor = brandHeader.BackgroundColor;
        };

        if (DeviceInfo.Idiom == DeviceIdiom.Desktop || DeviceInfo.Idiom == DeviceIdiom.Tablet)
            SetTabBarIsVisible(mainNavigation, false);
        Loaded += OnUnreadLoaded;
        Unloaded += OnUnreadUnloaded;
    }

    internal static string SettingsRoute { get; } = DeviceInfo.Idiom == DeviceIdiom.Desktop ? "settings" : "home/settings";

    static void RegisterWalletDetails(string route)
    {
        Routing.RegisterRoute(route, typeof(WalletDetailsPage));
        Routing.RegisterRoute($"{route}/delete", typeof(DeleteWalletPage));
        Routing.RegisterRoute($"{route}/export", typeof(ExportWalletPage));
        Routing.RegisterRoute($"{route}/export/wif", typeof(ShowWifPage));
        Routing.RegisterRoute($"{route}/export/nep2", typeof(ShowNep2Page));
        Routing.RegisterRoute($"{route}/name", typeof(ChangeWalletNamePage));
        Routing.RegisterRoute($"{route}/password", typeof(ChangePasswordPage));
    }

    static AppShell()
    {
        Routing.RegisterRoute("authenticate", typeof(AuthenticatePage));
        Routing.RegisterRoute("full", typeof(FullScreenImagePage));
        Routing.RegisterRoute("scan", typeof(ScanPage));
        Routing.RegisterRoute("home/add-contact", typeof(NewContactPage));
        Routing.RegisterRoute("home/edit-contact", typeof(EditContactPage));
        Routing.RegisterRoute("home/contact-details", typeof(ContactDetailsPage));
        Routing.RegisterRoute("home/chat-request", typeof(ChatRequestPage));
        Routing.RegisterRoute("home/chat-requests", typeof(ChatRequestsPage));
        Routing.RegisterRoute("account-report", typeof(AccountReportPage));
        Routing.RegisterRoute("home/chat", typeof(ChatPage));
        Routing.RegisterRoute("home/chat-invitation", typeof(ChatInvitationPage));
        Routing.RegisterRoute("home/search", typeof(GlobalSearchPage));
        Routing.RegisterRoute("home/news/details", typeof(NewsDetailsPage));
        if (DeviceInfo.Idiom != DeviceIdiom.Desktop)
            Routing.RegisterRoute(SettingsRoute, typeof(SettingsPage));
        Routing.RegisterRoute($"{SettingsRoute}/chat-settings", typeof(ChatSettingsPage));
        Routing.RegisterRoute($"{SettingsRoute}/chat-settings/chat-translation", typeof(ChatTranslationSettingsPage));
        Routing.RegisterRoute($"{SettingsRoute}/chat-settings/blocked-contacts", typeof(ChatBlockedContactsPage));
        Routing.RegisterRoute($"{SettingsRoute}/notifications", typeof(NotificationSettingsPage));
        Routing.RegisterRoute($"{SettingsRoute}/about", typeof(AboutPage));
        Routing.RegisterRoute($"{SettingsRoute}/activity", typeof(ActivityCenterPage));
        Routing.RegisterRoute($"{SettingsRoute}/assets/hidden", typeof(HiddenAssetsPage));
        Routing.RegisterRoute($"{SettingsRoute}/biometric/create", typeof(CreateBiometricPage));
        Routing.RegisterRoute($"{SettingsRoute}/biometric/disable", typeof(DisableBiometricPage));
        Routing.RegisterRoute($"{SettingsRoute}/content", typeof(ContentSettingsPage));
        Routing.RegisterRoute($"{SettingsRoute}/developer", typeof(DeveloperToolsPage));
        Routing.RegisterRoute($"{SettingsRoute}/language", typeof(LanguagePage));
        Routing.RegisterRoute($"{SettingsRoute}/news", typeof(NewsSettingsPage));
        Routing.RegisterRoute($"{SettingsRoute}/security", typeof(SecurityCenterPage));
        RegisterWalletDetails($"{SettingsRoute}/wallet-details");
        Routing.RegisterRoute("dapps/details", typeof(DAppDetailsPage));
        Routing.RegisterRoute("gaming/details", typeof(DAppDetailsPage));
        Routing.RegisterRoute("launch", typeof(LaunchDAppPage));
        Routing.RegisterRoute("wallet/asset/details", typeof(AssetDetailsPage));
        Routing.RegisterRoute("wallet/asset/details/receive", typeof(ReceivePage));
        Routing.RegisterRoute("wallet/asset/details/send", typeof(SendPage));
        RegisterWalletDetails("wallet/details");
        Routing.RegisterRoute("wallet/nft/details", typeof(NFTDetailsPage));
        Routing.RegisterRoute("wallet/nft/details/send", typeof(SendNFTPage));
        Routing.RegisterRoute("wallet/receive", typeof(ReceivePage));
        Routing.RegisterRoute("wallet/send", typeof(SendPage));
        Routing.RegisterRoute("wallet/sending", typeof(SendingPage));
    }
}
