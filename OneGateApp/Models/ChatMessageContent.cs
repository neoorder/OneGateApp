using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace NeoOrder.OneGate.Models;

internal sealed record ChatEmoji(char Glyph, string Fallback);

internal sealed record ChatGifSticker(string Name, string? Action, string Fallback, string NameResource)
{
    public string Asset => $"onegate.panda.{Name}";
    public string Cover => $"chat_sticker_panda_{Name}_cover.png";
    public string Poster => $"chat_sticker_panda_{Name}_poster.png";
    public string Animation => $"chat_sticker_panda_{Name}.webp";
}

internal static class ChatStickerPack
{
    public const string FontFamily = "OneGateChat";
    internal const char FirstGlyph = ChatEmojiCatalog.FirstGlyph;
    public static IReadOnlyList<ChatEmoji> Emoji => ChatEmojiCatalog.Emoji;

    public static IReadOnlyList<ChatGifSticker> Gifs { get; } = Array.AsReadOnly<ChatGifSticker>(
    [
        new("wave", "wave", "👋", "ChatEmojiWave"),
        new("ok", "ok", "👌", "ChatStickerOk"),
        new("thanks", "thanks", "🫡", "ChatStickerThanks"),
        new("laugh", "laugh", "😆", "ChatEmojiLaugh"),
        new("laugh_cry", "laugh_cry", "😂", "ChatStickerLaughCry"),
        new("surprised", "surprised", "😮", "ChatEmojiShock"),
        new("sad", "sad", "😟", "ChatStickerSad"),
        new("hug", "hug", "🤗", "ChatStickerHug"),
        new("clap", "clap", "👏", "ChatStickerClap"),
        new("cheer", "cheer", "💪", "ChatStickerCheer"),
        new("celebrate", "celebrate", "🎉", "ChatEmojiParty"),
        new("chigua", "gossip", "😏", "ChatStickerChigua")
    ]);

    static readonly Dictionary<string, ChatGifSticker> GifsByAsset =
        Gifs.ToDictionary(item => item.Asset, StringComparer.Ordinal);

    public static ChatGifSticker? FindGif(string asset, string? action)
    {
        if (GifsByAsset.TryGetValue(asset, out var sticker)) return sticker;
        return action is null ? null : Gifs.FirstOrDefault(item => item.Action == action);
    }

    public static bool ContainsGlyph(string text) =>
        text.AsSpan().IndexOfAnyInRange(FirstGlyph, (char)(FirstGlyph + Emoji.Count - 1)) >= 0;
}

internal readonly record struct ChatEmojiPosition(int Offset, int Length, ChatEmoji Emoji)
{
    public int End => Offset + Length;
}

// Standard Unicode text is both the wire representation and the input to the local renderer.
internal readonly record struct ChatMessageContent(string Text, string ContentType = ChatMessageContent.PlainText)
{
    public const string PlainText = "text/plain";
    const string StickerMediaType = "text/vnd.meshline.sticker";
    static readonly Dictionary<string, ChatEmoji> UnicodeEmoji =
        ChatEmojiCatalog.Emoji.ToDictionary(item => item.Fallback, StringComparer.Ordinal);

    public ChatGifSticker? Sticker
    {
        get
        {
            if (IsText || !MediaTypeHeaderValue.TryParse(ContentType, out var mediaType)
                || !string.Equals(mediaType.MediaType, StickerMediaType, StringComparison.OrdinalIgnoreCase))
                return null;

            string? asset = null;
            string? action = null;
            foreach (var parameter in mediaType.Parameters)
            {
                string? value = parameter.Value?.Trim('"');
                switch (parameter.Name.ToLowerInvariant())
                {
                    case "asset" when asset is null && !string.IsNullOrEmpty(value):
                        asset = value;
                        break;
                    case "action" when action is null && !string.IsNullOrEmpty(value):
                        action = value;
                        break;
                    case "asset":
                    case "action":
                    case "v":
                        return null;
                }
            }

            return asset?.Split('.') is [{ Length: > 0 }, { Length: > 0 }, { Length: > 0 }]
                ? ChatStickerPack.FindGif(asset, action)
                : null;
        }
    }

    public bool IsText => IsPlainText(ContentType);

    internal static bool IsPlainText(string contentType)
    {
        // Meshline already validates the body parameters, including any charset.
        var type = contentType.AsSpan();
        int separator = type.IndexOf(';');
        if (separator >= 0) type = type[..separator].TrimEnd();
        return type.Equals(PlainText, StringComparison.OrdinalIgnoreCase);
    }

    public static ChatMessageContent FromSticker(ChatGifSticker sticker)
    {
        string text = sticker.Fallback.Length == 0 ? "[GIF]" : $"[GIF] {sticker.Fallback}";
        string contentType = $"{StickerMediaType}; asset={sticker.Asset}";
        if (sticker.Action is { } action) contentType += $"; action={action}";
        return new(text, contentType);
    }

    public static ChatMessageContent FromEditor(string value)
    {
        if (!ChatStickerPack.ContainsGlyph(value)) return new(value);
        StringBuilder text = new(value.Length);
        foreach (char character in value)
        {
            int index = character - ChatStickerPack.FirstGlyph;
            if (index < 0 || index >= ChatStickerPack.Emoji.Count)
            {
                text.Append(character);
                continue;
            }

            text.Append(ChatStickerPack.Emoji[index].Fallback);
        }
        return new(text.ToString());
    }

    public ChatEmojiPosition[] GetEmojiPositions() => IsText ? FindUnicodeEmoji() : [];

    ChatEmojiPosition[] FindUnicodeEmoji()
    {
        var lookup = UnicodeEmoji.GetAlternateLookup<ReadOnlySpan<char>>();
        List<ChatEmojiPosition>? result = null;
        for (int offset = 0; offset < Text.Length;)
        {
            var remaining = Text.AsSpan(offset);
            int length = StringInfo.GetNextTextElementLength(remaining);
            if (lookup.TryGetValue(remaining[..length], out var emoji))
                (result ??= []).Add(new(offset, length, emoji));
            offset += length;
        }
        return result?.ToArray() ?? [];
    }

    public string ToEditorText() => RenderRange(Text, 0, Text.Length, GetEmojiPositions());

    public static string MaskEmojiForLinks(string text, ChatEmojiPosition[] positions)
    {
        if (positions.Length == 0) return text;
        // Preserve UTF-16 offsets while keeping an inline emoji outside an adjacent URL or address.
        char[] masked = text.ToCharArray();
        foreach (var position in positions)
            masked.AsSpan(position.Offset, position.End - position.Offset).Fill(' ');
        return new(masked);
    }

    public static string RenderRange(string text, int start, int end, ChatEmojiPosition[] positions)
    {
        StringBuilder? result = null;
        int offset = start;
        foreach (var position in positions)
        {
            if (position.Offset < start) continue;
            if (position.End > end) break;
            result ??= new(end - start);
            result.Append(text.AsSpan(offset, position.Offset - offset)).Append(position.Emoji.Glyph);
            offset = position.End;
        }
        return result is null ? text[start..end] : result.Append(text.AsSpan(offset, end - offset)).ToString();
    }
}
