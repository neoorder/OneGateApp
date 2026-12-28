using System.Diagnostics;
using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Pages;

public partial class ChatPage
{
    readonly HashSet<Grid> animationBubbles = [];
    readonly HashSet<ChatMessageViewModel> newAnimations = [];
    Grid? playingBubble;
    CancellationTokenSource? animationCancellation;
    bool animationRefreshQueued;
    bool pickerShowsGifs;
    int stickerSelectionStart;
    int stickerSelectionLength;

    public bool IsStickerPickerOpen
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
#if ANDROID
            UpdateComposerLayout();
#endif
            OnPropertyChanged();
        }
    }

    bool CanUseStickerPicker => CanCompose && !switchingConversation && !IsChatContentCovered
        && IsCurrentMessageContext(walletProvider.GetWallet(), localAccountId, Address);

    void OnToggleStickerPicker(object? sender, EventArgs e)
    {
        if (CloseStickerPicker())
        {
            if (!CanUseStickerPicker || !messageEditor.Focus()) return;
            messageEditor.SelectionLength = 0;
            messageEditor.CursorPosition = Math.Clamp(stickerSelectionStart, 0, Draft.Length);
            messageEditor.SelectionLength = Math.Clamp(stickerSelectionLength, 0, Draft.Length - messageEditor.CursorPosition);
#if ANDROID
            if (messageEditor.Handler?.PlatformView is Android.Widget.EditText input
                && input.Context?.GetSystemService(Android.Content.Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager ime)
                ime.ShowSoftInput(input, Android.Views.InputMethods.ShowFlags.Implicit);
#endif
            return;
        }
        if (!CanUseStickerPicker) return;
#if WINDOWS
        if (isComposingMessage) return;
#elif ANDROID
        var editor = messageEditor.Handler?.PlatformView as Android.Widget.EditText;
        if (editor?.EditableText is { } text
            && Android.Views.InputMethods.BaseInputConnection.GetComposingSpanStart(text) >= 0) return;
#endif
#if IOS || MACCATALYST
        if (messageEditor.Handler?.PlatformView is UIKit.UITextView { MarkedTextRange: not null }) return;
#endif
        ReadStickerSelection();
        HideMessageKeyboard();
        ShowStickerTab(pickerShowsGifs);
        IsStickerPickerOpen = true;
    }

    void ReadStickerSelection()
    {
#if ANDROID
        if (messageEditor.Handler?.PlatformView is Android.Widget.EditText { SelectionStart: >= 0, SelectionEnd: >= 0 } android)
        {
            stickerSelectionStart = Math.Min(android.SelectionStart, android.SelectionEnd);
            stickerSelectionLength = Math.Abs(android.SelectionStart - android.SelectionEnd);
            return;
        }
#elif IOS || MACCATALYST
        if (messageEditor.Handler?.PlatformView is UIKit.UITextView apple)
        {
            stickerSelectionStart = (int)apple.SelectedRange.Location;
            stickerSelectionLength = (int)apple.SelectedRange.Length;
            return;
        }
#elif WINDOWS
        if (messageEditor.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox windows)
        {
            stickerSelectionStart = windows.SelectionStart;
            stickerSelectionLength = windows.SelectionLength;
            return;
        }
#endif
        stickerSelectionStart = messageEditor.CursorPosition;
        stickerSelectionLength = messageEditor.SelectionLength;
    }

    bool CloseStickerPicker()
    {
        if (!IsStickerPickerOpen) return false;
        IsStickerPickerOpen = false;
        return true;
    }

    void OnStickerEditorFocused(object? sender, FocusEventArgs e)
    {
        CloseStickerPicker();
    }

    void OnEmojiTabClicked(object? sender, EventArgs e) => ShowStickerTab(gifs: false);
    void OnGifTabClicked(object? sender, EventArgs e) => ShowStickerTab(gifs: true);

    void ShowStickerTab(bool gifs)
    {
        if (pickerShowsGifs == gifs && stickerChoicesScroll.Content is not null) return;
        pickerShowsGifs = gifs;
        var selectedStyle = (Style)Resources["SelectedStickerPickerTab"];
        var unselectedStyle = (Style)Resources["UnselectedStickerPickerTab"];
        emojiTab.Style = gifs ? unselectedStyle : selectedStyle;
        gifTab.Style = gifs ? selectedStyle : unselectedStyle;
        stickerChoicesScroll.Content = gifs ? BuildGifChoices() : BuildEmojiChoices();
        _ = stickerChoicesScroll.ScrollToAsync(0, 0, animated: false);
    }

    Grid BuildGifChoices()
    {
        Grid choices = new() { ColumnSpacing = 4, RowSpacing = 4 };
        foreach (var item in ChatStickerPack.Gifs)
        {
            ImageButton sticker = new() { Source = item.Cover, Aspect = Aspect.AspectFit, Padding = 5,
                HeightRequest = 60, MinimumWidthRequest = 0 };
            sticker.Clicked += (_, _) => SendStickerFromPicker(item);
            SetStickerChoiceLabel(sticker, Strings.ResourceManager.GetString(item.NameResource) ?? item.Fallback);
            choices.Children.Add(sticker);
        }
        ArrangeStickerChoices(choices, 5, GridLength.Auto);
        return choices;
    }

    Grid BuildEmojiChoices()
    {
        Grid choices = new() { ColumnSpacing = 2, RowSpacing = 4 };
        foreach (var item in ChatStickerPack.Emoji)
        {
            Button emoji = new() { FontFamily = ChatStickerPack.FontFamily, FontSize = 26, FontAttributes = FontAttributes.None,
                FontAutoScalingEnabled = false, Text = item.Glyph.ToString(), StyleClass = ["Secondary"], Padding = 0,
                MinimumWidthRequest = 0 };
            emoji.Clicked += (_, _) => InsertEmoji(item);
            SetStickerChoiceLabel(emoji, item.Fallback);
            choices.Children.Add(emoji);
        }
        ArrangeStickerChoices(choices, 8, new GridLength(48));
        return choices;
    }

    static void ArrangeStickerChoices(Grid choices, int maxColumns, GridLength rowHeight)
    {
        Arrange(maxColumns);
#if ANDROID
        // The picker can be narrower than the page when the tabs move alongside it.
        choices.SizeChanged += (_, _) =>
        {
            if (choices.Width <= 0) return;
            double spacing = choices.ColumnSpacing;
            int columns = (int)((choices.Width + spacing) / (44 + spacing));
            Arrange(Math.Clamp(columns, 1, maxColumns));
        };
#endif

        void Arrange(int columns)
        {
            if (columns == choices.ColumnDefinitions.Count) return;
            choices.ColumnDefinitions.Clear();
            choices.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++)
                choices.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            for (int i = 0; i < choices.Children.Count; i++)
            {
                if (i % columns == 0) choices.RowDefinitions.Add(new RowDefinition(rowHeight));
                var button = (View)choices.Children[i];
                Grid.SetRow(button, i / columns);
                Grid.SetColumn(button, i % columns);
            }
        }
    }

    static void SetStickerChoiceLabel(View button, string description)
    {
        SemanticProperties.SetDescription(button, description);
        ToolTipProperties.SetText(button, description);
    }

    void InsertEmoji(ChatEmoji item)
    {
        if (!IsStickerPickerOpen || !CanUseStickerPicker) return;
        int start = Math.Clamp(stickerSelectionStart, 0, Draft.Length);
        int end = start + Math.Clamp(stickerSelectionLength, 0, Draft.Length - start);
        // Treat a native selection as UTF-16, and keep existing surrogate pairs intact.
        if (start > 0 && start < Draft.Length && char.IsLowSurrogate(Draft[start]) && char.IsHighSurrogate(Draft[start - 1])) start--;
        if (end > 0 && end < Draft.Length && char.IsLowSurrogate(Draft[end]) && char.IsHighSurrogate(Draft[end - 1])) end++;
        Draft = string.Concat(Draft.AsSpan(0, start), item.Glyph.ToString(), Draft.AsSpan(end));
        stickerSelectionStart = start + 1;
        stickerSelectionLength = 0;
        messageEditor.SelectionLength = 0;
        messageEditor.CursorPosition = stickerSelectionStart;
    }

    void SendStickerFromPicker(ChatGifSticker item)
    {
        if (IsStickerPickerOpen && CanUseStickerPicker)
            QueueChatContent(ChatMessageContent.FromSticker(item), replyTo, fromStickerPicker: true);
    }

    void MarkPendingAnimation(Guid id)
    {
        if (Messages.FirstOrDefault(message => message.PendingId == id) is not { HasSticker: true } pending) return;
        newAnimations.Add(pending);
        ScheduleAnimationRefresh();
    }

    void MarkNewAnimations(IEnumerable<ChatMessageViewModel> rows)
    {
        foreach (var row in rows)
            if (row.HasSticker) newAnimations.Add(row);
        if (newAnimations.Count > 0) ScheduleAnimationRefresh();
    }

    void OnAnimationBubbleLoaded(object? sender, EventArgs e)
    {
        if (sender is Grid grid) TrackAnimationBubble(grid);
    }

    void OnAnimationBubbleUnloaded(object? sender, EventArgs e)
    {
        if (sender is not Grid grid) return;
        if (ReferenceEquals(grid, playingBubble)) StopChatAnimation();
        animationBubbles.Remove(grid);
    }

    void OnAnimationBubbleContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Grid grid) return;
        if (ReferenceEquals(grid, playingBubble)) StopChatAnimation();
        TrackAnimationBubble(grid);
    }

    void TrackAnimationBubble(Grid grid)
    {
        if (grid.IsLoaded && grid.BindingContext is ChatMessageViewModel { HasSticker: true })
            animationBubbles.Add(grid);
        else
            animationBubbles.Remove(grid);
        ScheduleAnimationRefresh();
    }

    void OnReplayStickerClicked(object? sender, EventArgs e)
    {
        if (sender is Button { Parent: Grid grid, BindingContext: ChatMessageViewModel row }
            && row.Sticker is { } sticker && Messages.Contains(row) && IsAnimationInViewport(grid))
        {
            newAnimations.Remove(row);
            PlayChatAnimation(grid, sticker);
        }
    }

    void ScheduleAnimationRefresh()
    {
        if (animationRefreshQueued || !isVisible || (newAnimations.Count == 0 && playingBubble is null)) return;
        animationRefreshQueued = Dispatcher.Dispatch(() =>
        {
            animationRefreshQueued = false;
            RefreshChatAnimation();
        });
    }

    void UpdateStickerContext()
    {
        if (IsChatContentCovered || !CanCompose) CloseStickerPicker();
        if (IsChatContentCovered) StopChatAnimation();
        else ScheduleAnimationRefresh();
    }

    void RefreshChatAnimation()
    {
        if (playingBubble is { } current && !IsAnimationInViewport(current)) StopChatAnimation();
        if (playingBubble is not null || newAnimations.Count == 0) return;
        foreach (var grid in animationBubbles)
        {
            if (grid.BindingContext is not ChatMessageViewModel { Sticker: { } sticker } row
                || !newAnimations.Contains(row) || !IsAnimationInViewport(grid)) continue;
            newAnimations.Remove(row);
            PlayChatAnimation(grid, sticker);
            break;
        }
    }

    bool IsAnimationInViewport(Grid grid)
    {
        if (!isVisible || !IsMessageListPresented || IsChatContentCovered || !grid.IsLoaded || !grid.IsVisible
            || grid.Width <= 0 || grid.Height <= 0) return false;
#if ANDROID
        if (grid.Handler?.PlatformView is not Android.Views.View row || messageList.Handler?.PlatformView is not Android.Views.View list)
            return false;
        using Android.Graphics.Rect bounds = new();
        using Android.Graphics.Rect item = new();
        return list.GetGlobalVisibleRect(bounds) && row.GetGlobalVisibleRect(item)
            && item.Top < bounds.Bottom && item.Bottom > bounds.Top && item.Left < bounds.Right && item.Right > bounds.Left;
#elif IOS || MACCATALYST
        return grid.Handler?.PlatformView is UIKit.UIView row && messageList.Handler?.PlatformView is UIKit.UIView list
            && row.Window is not null && ReferenceEquals(row.Window, list.Window)
            && row.ConvertRectToView(row.Bounds, list).IntersectsWith(list.Bounds);
#elif WINDOWS
        if (grid.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement row
            || messageList.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement list
            || row.XamlRoot is null || !ReferenceEquals(row.XamlRoot, list.XamlRoot)) return false;
        var bounds = row.TransformToVisual(list).TransformBounds(new(0, 0, row.ActualWidth, row.ActualHeight));
        return bounds.Top < list.ActualHeight && bounds.Bottom > 0 && bounds.Left < list.ActualWidth && bounds.Right > 0;
#else
        return false;
#endif
    }

    void PlayChatAnimation(Grid grid, ChatGifSticker sticker)
    {
        StopChatAnimation();
        playingBubble = grid;
        animationCancellation = new();
        _ = PlayChatAnimationAsync(grid, sticker, animationCancellation);
    }

    async Task PlayChatAnimationAsync(Grid grid, ChatGifSticker sticker, CancellationTokenSource cancellation)
    {
        try
        {
            var animation = (ChatStickerAnimationView)grid.Children[1];
            await animation.PlayAsync(sticker.Animation, () =>
            {
                if (!IsAnimationInViewport(grid)) StopChatAnimation();
                else ((Image)grid.Children[0]).IsVisible = false;
            }, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            if (ReferenceEquals(cancellation, animationCancellation))
            {
                StopChatAnimation();
                ScheduleAnimationRefresh();
            }
            cancellation.Dispose();
        }
    }

    void StopChatAnimation()
    {
        if (playingBubble is not { } grid || animationCancellation is not { } cancellation) return;
        playingBubble = null;
        animationCancellation = null;
        cancellation.Cancel();
        ((ChatStickerAnimationView)grid.Children[1]).ResetFrame();
        ((Image)grid.Children[0]).IsVisible = true;
    }
}
