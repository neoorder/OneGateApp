using CommunityToolkit.Maui;
using Meshline.Interactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Neo;
using Neo.Wallets;
using NeoOrder.OneGate.Controls.Handlers;
using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Resources;
using NeoOrder.OneGate.Services;
using NeoOrder.OneGate.Services.Messaging;
using NeoOrder.OneGate.Services.Notifications;
using NeoOrder.OneGate.Services.RemoteDebug;
using NeoOrder.OneGate.Services.RPC;
using Plugin.Maui.ScreenSecurity;
using SkiaSharp.Views.Maui.Controls.Hosting;
using ZXing.Net.Maui.Controls;

[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Controls.Behaviors")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Controls.Converters")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Controls.Handlers")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Controls.Popups")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Controls.Views")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Controls.Views.Validation")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Data")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Models")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Models.Intents")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Pages")]
[assembly: XmlnsDefinition("http://schemas.neoorder.org/onegate/controls", "NeoOrder.OneGate.Properties")]

namespace NeoOrder.OneGate;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
#if MACCATALYST
        Platforms.MacCatalyst.DAppWindow.ConfigureHandler();
#endif

        var builder = MauiApp.CreateBuilder()
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit(ConfigureMauiCommunityToolkit)
            .UseSkiaSharp()
            .UseScreenSecurity()
            .UseBarcodeReader()
            .RegisterServices()
            .ConfigureMauiHandlers(handlers =>
            {
                Controls.Handlers.Border.ConfigureHandlers();
                handlers.AddHandler<BridgeWebView, BridgeWebViewHandler>();
#if WINDOWS
                // Chat positions messages and tracks visible rows through WinUI's ListViewBase.
                handlers.AddHandler<ChatMessageList, Microsoft.Maui.Controls.Handlers.Items.CollectionViewHandler>();
#elif ANDROID || IOS || MACCATALYST
                handlers.AddHandler<AppShell, OneGateShellRenderer>();
                handlers.AddHandler<ChatEditor, ChatEditorHandler>();
#endif
#if ANDROID
                // Android keeps the native radio tint when the app theme changes.
                Microsoft.Maui.Handlers.RadioButtonHandler.Mapper.AppendToMapping(nameof(RadioButton.TextColor), static (handler, _) =>
                {
                    if (handler.PlatformView is global::Android.Widget.RadioButton button)
                        button.ButtonTintList = button.TextColors;
                });
                handlers.AddHandler<DatePicker, OneGateDatePickerHandler>();
#endif
            })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                fonts.AddFont("iconfont.ttf", "Icons");
#if IOS || MACCATALYST
                fonts.AddFont("OneGateChatApple.ttf", "OneGateChat");
#elif WINDOWS
                fonts.AddFont("OneGateChatWindows.ttf", "OneGateChat");
#endif
            });

#if ANDROID
        builder.Services.AddSingleton<IFontManager, Platforms.Android.ChatFontManager>();
#endif

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    static void ConfigureMauiCommunityToolkit(Options options)
    {
        if (DeviceInfo.Idiom != DeviceIdiom.Desktop && DeviceInfo.Idiom != DeviceIdiom.Tablet && DeviceInfo.Idiom != DeviceIdiom.TV)
        {
            options.SetPopupDefaults(new DefaultPopupSettings
            {
                Margin = new(0),
                HorizontalOptions = LayoutOptions.Fill,
#if !IOS
                VerticalOptions = LayoutOptions.End
#endif
            });
            options.SetPopupOptionsDefaults(new DefaultPopupOptionsSettings
            {
                Shape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                {
#if IOS
                    CornerRadius = new(10)
#else
                    CornerRadius = new(10, 10, 0, 0)
#endif
                }
            });
        }
        options.SetShouldEnableSnackbarOnWindows(true);
    }

    static MauiAppBuilder RegisterServices(this MauiAppBuilder builder)
    {
        builder.Services.AddSingleton(new HttpClient
        {
            BaseAddress = new($"https://{SharedOptions.OneGateDomain}/")
        });
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseSqlite($"Filename={SharedOptions.DbPath}");
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        });
        builder.Services.AddDbContextFactory<CacheDbContext>(options =>
        {
            options.UseSqlite($"Filename={SharedOptions.CacheDbPath};Pooling=False");
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        });
        builder.Services.AddSingleton<CachedCollection<DApp>>();
        builder.Services.AddSingleton(sp =>
        {
            using var stream = EmbeddedResource.Open("protocol.json");
            return ProtocolSettings.Load(stream);
        });
        builder.Services.AddSingleton<IRelayRegistry>(sp => new CachedRelayRegistry(new RpcRelayRegistry(sp.GetRequiredService<HttpClient>(), new RpcRelayRegistryOptions
        {
            Context = new()
            {
                Reference = sp.GetRequiredService<ProtocolSettings>().Network,
                Registry = SharedOptions.MeshlineRegistryHash
            },
            RpcUrl = SharedOptions.RpcServerUri
        })));
        builder.Services.AddSingleton<IWalletProvider, WalletProvider>();
        builder.Services.AddTransient<WalletAuthorizationService>();
        builder.Services.AddTransient<AddressBookService>();
        builder.Services.AddSingleton<DAppUsageService>();
        builder.Services.AddSingleton<MessagingService>();
        builder.Services.AddTransient<Services.Reporting.AccountReportClient>();
        builder.Services.AddSingleton<Services.Translation.IChatTranslationService, Services.Translation.ChatTranslationService>();
        builder.Services.AddSingleton<Services.Translation.TranslationScheduler>();
        builder.Services.AddSingleton<Services.Translation.TranslationPreferences>();
        builder.Services.AddSingleton<ChatAvatarService>();
        builder.Services.AddSingleton<Services.Files.FileUploadClient>();
        builder.Services.AddSingleton<PushRegistrationService>();
        builder.Services.AddSingleton<IPushGatewayStore, SecurePushGatewayStore>();
        builder.Services.AddSingleton(_ => PushGatewayConfiguration.Load());
        builder.Services.AddSingleton(sp => new PushGatewayClient(
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) },
            sp.GetRequiredService<PushGatewayOptions>(), sp.GetRequiredService<IPushGatewayStore>(), System.TimeProvider.System));
        builder.Services.AddSingleton<PushGatewayService>();
        builder.Services.AddSingleton<PushNavigationService>();
        builder.Services.AddSingleton<TokenManager>();
        builder.Services.AddSingleton<ActivityLogService>();
        builder.Services.AddSingleton<RpcClient>();
        builder.Services.AddSingleton(System.TimeProvider.System);
        builder.Services.AddSingleton<UpdateService>();
        builder.Services.AddSingleton<RemoteDebugService>();
        builder.Services.AddSingleton<IHomeShortcutService, HomeShortcutService>();
        return builder;
    }
}
