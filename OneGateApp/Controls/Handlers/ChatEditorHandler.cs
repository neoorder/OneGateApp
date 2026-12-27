#if ANDROID || IOS || MACCATALYST
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using NeoOrder.OneGate.Models;
#endif
#if IOS || MACCATALYST
using Foundation;
using UIKit;
#endif

namespace NeoOrder.OneGate.Controls.Handlers;

#if ANDROID
internal sealed class ChatEditorHandler : EditorHandler
{
    protected override MauiAppCompatEditText CreatePlatformView()
    {
        NativeChatEditor editor = new(Context)
        {
            ImeOptions = Android.Views.InputMethods.ImeAction.Done,
            Gravity = Android.Views.GravityFlags.Top,
            TextAlignment = Android.Views.TextAlignment.ViewStart
        };
        editor.SetSingleLine(false);
        editor.SetHorizontallyScrolling(false);
        return editor;
    }

    sealed class NativeChatEditor(Android.Content.Context context) : MauiAppCompatEditText(context)
    {
        public override void SetSelection(int start, int stop)
        {
            // MAUI restores the previous selection when switching to read-only, even when Android reported none.
            if (start < 0 || stop < 0) return;
            base.SetSelection(start, stop);
        }

        public override bool OnTextContextMenuItem(int id)
        {
            bool cutting = id == Android.Resource.Id.Cut;
            if ((id != Android.Resource.Id.Copy && !cutting) || (cutting && KeyListener is null) || Text is not { } text)
                return base.OnTextContextMenuItem(id);
            int start = Math.Min(SelectionStart, SelectionEnd);
            int end = Math.Max(SelectionStart, SelectionEnd);
            if (start < 0 || end > text.Length || start == end) return base.OnTextContextMenuItem(id);
            string selected = text[start..end];
            if (!ChatStickerPack.ContainsGlyph(selected)
                || Context?.GetSystemService(Android.Content.Context.ClipboardService) is not Android.Content.ClipboardManager clipboard)
                return base.OnTextContextMenuItem(id);

            using var clip = Android.Content.ClipData.NewPlainText(null, ChatMessageContent.FromEditor(selected).Text);
            clipboard.PrimaryClip = clip;
            if (cutting) EditableText?.Delete(start, end);
            return true;
        }
    }
}
#elif IOS || MACCATALYST
internal sealed class ChatEditorHandler : EditorHandler
{
    protected override MauiTextView CreatePlatformView()
    {
        NativeChatEditor editor = new();
#if IOS
        UIToolbar toolbar = new();
        var target = new WeakReference<NativeChatEditor>(editor);
        toolbar.SetItems([new(UIBarButtonSystemItem.FlexibleSpace),
            new(UIBarButtonSystemItem.Done, (_, _) =>
            {
                if (target.TryGetTarget(out var view)) view.ResignFirstResponder();
            })], animated: false);
        toolbar.SizeToFit();
        editor.InputAccessoryView = toolbar;
#endif
        return editor;
    }

    sealed class NativeChatEditor : MauiTextView
    {
        public override void Copy(NSObject? sender)
        {
            if (!CopyEmojiSelection()) base.Copy(sender);
        }

        public override void Cut(NSObject? sender)
        {
            if (Editable && CopyEmojiSelection()) DeleteBackward();
            else base.Cut(sender);
        }

        bool CopyEmojiSelection()
        {
            int start = (int)SelectedRange.Location;
            int length = (int)SelectedRange.Length;
            if (Text is not { } text || start < 0 || length <= 0 || start > text.Length - length) return false;
            string selected = text.Substring(start, length);
            if (!ChatStickerPack.ContainsGlyph(selected)) return false;
            UIPasteboard.General.String = ChatMessageContent.FromEditor(selected).Text;
            return true;
        }
    }
}
#endif
