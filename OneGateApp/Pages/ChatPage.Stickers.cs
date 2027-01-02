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

    enum InputPanel { None, Stickers, More }

    InputPanel ActivePanel
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            OnPropertyChanged(nameof(IsStickerPickerOpen));
            OnPropertyChanged(nameof(IsMorePanelOpen));
        }
    }

    public bool IsStickerPickerOpen => ActivePanel == InputPanel.Stickers;
    public bool IsMorePanelOpen => ActivePanel == InputPanel.More;

    bool CanUseInputPanel => CanCompose && !switchingConversation && !IsChatContentCovered
        && IsCurrentMessageContext(walletProvider.GetWallet(), localAccountId, Address);

    void OnToggleStickerPicker(object? sender, EventArgs e) => ToggleInputPanel(InputPanel.Stickers);
    void OnToggleMorePanel(object? sender, EventArgs e) => ToggleInputPanel(InputPanel.More);

    void ToggleInputPanel(InputPanel panel)
    {
        if (ActivePanel == panel)
        {
            CloseInputPanel();
            if (panel != InputPanel.Stickers || !CanUseInputPanel || !messageEditor.Focus()) return;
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
        if (!CanUseInputPanel) return;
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
        if (ActivePanel == InputPanel.None)
        {
            ReadStickerSelection();
            HideMessageKeyboard();
        }
        if (panel == InputPanel.Stickers) ShowStickerTab(pickerShowsGifs);
        ActivePanel = panel;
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

    bool CloseInputPanel()
    {
        if (ActivePanel == InputPanel.None) return false;
        ActivePanel = InputPanel.None;
        return true;
    }

    void OnMessageEditorFocused(object? sender, FocusEventArgs e) => CloseInputPanel();

    void OnEmojiTabClicked(object? sender, EventArgs e) => ShowStickerTab(gifs: false);
    void OnGifTabClicked(object? sender, EventArgs e) => ShowStickerTab(gifs: true);

    static void ApplyStickerTabStyle(Button tab, Style style)
    {
        // Theme changes can leave local colors that override the next style.
        tab.ClearValue(Button.BackgroundColorProperty);
        tab.ClearValue(Button.TextColorProperty);
        tab.Style = style;
    }

    void ShowStickerTab(bool gifs)
    {
        if (pickerShowsGifs == gifs && stickerChoicesScroll.Content is not null) return;
        pickerShowsGifs = gifs;
        var selectedStyle = (Style)Resources["SelectedStickerPickerTab"];
        var unselectedStyle = (Style)Resources["UnselectedStickerPickerTab"];
        ApplyStickerTabStyle(emojiTab, gifs ? unselectedStyle : selectedStyle);
        ApplyStickerTabStyle(gifTab, gifs ? selectedStyle : unselectedStyle);
        stickerChoicesScroll.Content = gifs ? BuildGifChoices() : BuildEmojiChoices();
        _ = stickerChoicesScroll.ScrollToAsync(0, 0, animated: false);
    }

    Grid BuildGifChoices()
    {
        const int gifColumns = 5;
        Grid choices = new() { ColumnSpacing = 4, RowSpacing = 4 };
        for (int column = 0; column < gifColumns; column++)
            choices.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        foreach (var item in ChatStickerPack.Gifs)
        {
            ImageButton sticker = new() { Source = item.Cover, Aspect = Aspect.AspectFit, Padding = 5,
                HeightRequest = 60, MinimumWidthRequest = 0 };
            sticker.Clicked += (_, _) => SendStickerFromPicker(item);
            SetStickerChoiceLabel(sticker, Strings.ResourceManager.GetString(item.NameResource) ?? item.Fallback);
            int index = choices.Children.Count;
            int column = index % gifColumns;
            if (column == 0) choices.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(sticker, index / gifColumns);
            Grid.SetColumn(sticker, column);
            choices.Children.Add(sticker);
        }
        return choices;
    }

    Grid BuildEmojiChoices()
    {
        const int emojiColumns = 8;
        Grid choices = new() { ColumnSpacing = 2, RowSpacing = 4 };
        for (int column = 0; column < emojiColumns; column++)
            choices.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        foreach (var item in ChatStickerPack.Emoji)
        {
            Button emoji = new() { FontFamily = ChatStickerPack.FontFamily, FontSize = 26, FontAttributes = FontAttributes.None,
                FontAutoScalingEnabled = false, Text = item.Glyph.ToString(), StyleClass = ["Secondary"], Padding = 0,
                MinimumWidthRequest = 0 };
            emoji.Clicked += (_, _) => InsertEmoji(item);
            int index = choices.Children.Count;
            int column = index % emojiColumns;
            if (column == 0) choices.RowDefinitions.Add(new RowDefinition(new GridLength(48)));
            Grid.SetRow(emoji, index / emojiColumns);
            Grid.SetColumn(emoji, column);
            SetStickerChoiceLabel(emoji, item.Fallback);
            choices.Children.Add(emoji);
        }
        return choices;
    }

    static void SetStickerChoiceLabel(View button, string description)
    {
        SemanticProperties.SetDescription(button, description);
        ToolTipProperties.SetText(button, description);
    }

    void InsertEmoji(ChatEmoji item)
    {
        if (!IsStickerPickerOpen || !CanUseInputPanel) return;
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
        if (IsStickerPickerOpen && CanUseInputPanel)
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
            && row.Sticker is { } sticker && Messages.Contains(row) && IsInMessageViewport(grid))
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
        if (IsChatContentCovered || !CanCompose) CloseInputPanel();
        if (IsChatContentCovered) StopChatAnimation();
        else ScheduleAnimationRefresh();
    }

    void RefreshChatAnimation()
    {
        if (playingBubble is { } current && !IsInMessageViewport(current)) StopChatAnimation();
        if (playingBubble is not null || newAnimations.Count == 0) return;
        foreach (var grid in animationBubbles)
        {
            if (grid.BindingContext is not ChatMessageViewModel { Sticker: { } sticker } row
                || !newAnimations.Contains(row) || !IsInMessageViewport(grid)) continue;
            newAnimations.Remove(row);
            PlayChatAnimation(grid, sticker);
            break;
        }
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
                if (!IsInMessageViewport(grid)) StopChatAnimation();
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
