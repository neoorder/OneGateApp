using Android.Graphics;
using Android.Graphics.Fonts;
using Microsoft.Maui;
using NeoOrder.OneGate.Models;

namespace NeoOrder.OneGate.Platforms.Android;

internal sealed class ChatFontManager(IFontRegistrar registrar, IServiceProvider services)
    : FontManager(registrar, services), IFontManager
{
    static readonly Lazy<Typeface> ChatTypeface = new(CreateChatTypeface);

    Typeface? IFontManager.GetTypeface(Microsoft.Maui.Font font) =>
        font.Family == ChatStickerPack.FontFamily ? ChatTypeface.Value : GetTypeface(font);

    static Typeface CreateChatTypeface()
    {
        using var text = LoadFamily("OpenSans-Regular.ttf");
        using var emoji = LoadFamily("OneGateChatEmoji.ttf");
        using var builder = new Typeface.CustomFallbackBuilder(text);
        return builder.AddCustomFallback(emoji).Build();
    }

    static FontFamily LoadFamily(string fileName)
    {
        var assets = global::Android.App.Application.Context.Assets
            ?? throw new InvalidOperationException("Android asset manager is unavailable.");
        using var fontBuilder = new global::Android.Graphics.Fonts.Font.Builder(assets, fileName);
        using var font = fontBuilder.Build();
        using var family = new FontFamily.Builder(font);
        return family.Build();
    }
}
