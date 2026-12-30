using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using System.Globalization;
#if ANDROID
using Microsoft.Maui.Controls.Handlers.Items;
#elif WINDOWS
using Microsoft.UI.Xaml.Media;
using NativeListView = Microsoft.UI.Xaml.Controls.ListViewBase;
using NativeScrollViewer = Microsoft.UI.Xaml.Controls.ScrollViewer;
#endif

namespace NeoOrder.OneGate.Pages;

public partial class ChatPage
{
    int newMessageCount;
    long? firstNewMessageSequence;
    int? latestScrollRevision;
    int? explicitScrollRevision;
    int? explicitBottomScrollRevision;
    ChatMessageViewModel? initialScrollAnchor;
    int scrollRevision;
#if WINDOWS
    (double ExtentHeight, double ViewportHeight)? lastScrollLayout;
    NativeScrollViewer? observedScrollViewer;
    long scrollExtentToken;
    Func<bool>? tryQueueReadingAnchor;
#elif ANDROID
    Android.Views.ViewTreeObserver? initialPresentationObserver;
    Android.Views.ViewTreeObserver? latestMessageScrollObserver;
    AndroidX.RecyclerView.Widget.RecyclerView? latestMessageScrollList;
    int latestMessageScrollRevision;
#elif IOS || MACCATALYST
    CoreAnimation.CADisplayLink? initialPresentationDisplayLink;
#endif
    bool initialPresentationQueued;

    public bool IsMessageListPresented
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowLoading));
        }
    }

    void OnMessagesLayoutChanged(object? sender, EventArgs e)
    {
        ScheduleAnimationRefresh();
        if (translationLayoutPending) { translationStableFrames = 0; return; }
#if ANDROID
        if (translationViewportSyncRequested && isVisible && HasLoaded && IsMessageListPresented && TryObserveAndroidTranslationLayout())
        {
            translationViewportSyncRequested = false;
            translationLayoutPending = true;
            translationStableFrames = 0;
            return;
        }
#endif
        if (!IsMessageListPresented) EnsureInitialMessagePresentation();
        // Row remeasurement can move the bottom without resizing the outer list.
        else QueueLatestMessageScroll();
    }

    bool ShouldOpenAtLatest => followLatest && requestedQuote is null && quoteNavigation is null;
    ChatMessageViewModel? InitialMessageAnchor => initialScrollAnchor ?? (followLatest ? null : Messages.ElementAtOrDefault(firstVisibleIndex));

    bool CanPresentInitialMessages() =>
        HasLoaded && (!IsLoading || Messages.Count > 0 && ShouldOpenAtLatest);

    void EnsureInitialMessagePresentation()
    {
        if (!IsMessageListPresented && !initialPresentationQueued && isVisible && CanPresentInitialMessages()
            && messageList.IsLoaded && messageList.Width > 0 && messageList.Height > 0)
            StartInitialMessagePresentation();
    }

    void QueueLatestMessageScroll()
    {
#if WINDOWS
        // A temporary end position during layout must not override an explicit jump.
        if (tryQueueReadingAnchor?.Invoke() == true) return;
#endif
        if (translationLayoutPending || explicitScrollRevision == scrollRevision) return;
        if (!IsMessageListPresented || !isVisible || !HasLoaded || !followLatest || Messages.Count == 0
            || !messageList.IsLoaded || messageList.Width <= 0 || messageList.Height <= 0
            || latestScrollRevision == scrollRevision) return;
        int revision = scrollRevision;
        latestScrollRevision = revision;
        Dispatcher.Dispatch(() =>
        {
            if (latestScrollRevision != revision) return;
            latestScrollRevision = null;
            if (revision == scrollRevision && IsMessageListPresented && isVisible && HasLoaded && followLatest
                && messageList.IsLoaded && messageList.Width > 0 && messageList.Height > 0
                && Messages.LastOrDefault() is { } target)
                ScrollMessageIntoView(target, scrollToEnd: true);
        });
    }

    void ResetMessagePresentation()
    {
        scrollRevision++;
        latestScrollRevision = null;
        initialScrollAnchor = null;
        StopInitialMessagePresentation();
#if ANDROID
        StopLatestMessageScrollConfirmation();
#endif
        IsMessageListPresented = false;
#if WINDOWS
        tryQueueReadingAnchor = null;
        ObserveScrollExtent(null);
        lastScrollLayout = null;
#endif
    }

    public bool ShowLatestMessages => IsMessageListPresented && isVisible && IsChatEnabled && HasLoaded && Messages.Count > 0
        && !translationLayoutPending && !followLatest;
    public string LatestMessagesText => newMessageCount > 0
        ? string.Format(Strings.ChatNewMessages, newMessageCount > 99 ? "99+" : newMessageCount.ToString(CultureInfo.CurrentCulture))
        : Strings.ChatBackToLatest;

    async void OnMessagesScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        RefreshChatAnimation();
        if (translationLayoutPending) return;
        if (!IsMessageListPresented || !isVisible || !HasLoaded || Messages.Count == 0 || e.LastVisibleItemIndex < 0) return;
#if ANDROID
        // A zero-height viewport during an IME resize is not a scroll away from the bottom.
        if (messageList.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView { Height: > 0 }) return;
#elif WINDOWS
        if (tryQueueReadingAnchor?.Invoke() == true) return;
#endif
#if ANDROID || WINDOWS
        // A scroll event from the old viewport can resume auto-follow before the jump runs.
        if (explicitScrollRevision == scrollRevision && explicitBottomScrollRevision != scrollRevision) return;
#endif
        bool atEnd = IsAtLatestMessage(e.LastVisibleItemIndex);
        bool layoutChanged = false;
#if WINDOWS
        layoutChanged = UpdateScrollLayout(e.VerticalDelta < 0);
        // Resizing or remeasuring rows changes the extent without a user scroll.
        if (layoutChanged && followLatest && !atEnd)
        {
            QueueLatestMessageScroll();
            return;
        }
#endif
        if (e.VerticalDelta < 0 && !layoutChanged)
        {
            CancelQuoteNavigation();
            if (!atEnd)
            {
                // Browsing upward cancels queued layout following and message-refresh scrolling.
                scrollRevision++;
                latestScrollRevision = null;
            }
        }
#if ANDROID
        // The queued pre-draw check will confirm the bubble after the viewport settles.
        if (latestScrollRevision == scrollRevision) return;
#else
        if (!atEnd && latestScrollRevision == scrollRevision) return;
#endif
        UpdateVisibleMessages(e.FirstVisibleItemIndex, e.LastVisibleItemIndex, atEnd);
        // Only an upward movement near the start loads another local page. Errors require explicit retry.
        if (e.VerticalDelta < 0 && e.FirstVisibleItemIndex is >= 0 and <= 2 && !followLatest && EarlierMessagesError is null)
            await LoadEarlierAsync();
    }

    void UpdateVisibleMessages(int first, int last, bool atEnd)
    {
        firstVisibleIndex = Math.Max(0, first);
        followLatest = atEnd;
        if (atEnd)
        {
            latestScrollRevision = null;
            explicitBottomScrollRevision = null;
            ClearNewMessageHint();
        }
        else if (!IsChatContentCovered && first >= 0 && firstNewMessageSequence is { } sequence)
        {
            var firstNew = Messages.FirstOrDefault(message => !message.IsPending && message.LocalSequence == sequence);
            int index = firstNew is null ? -1 : Messages.IndexOf(firstNew);
            // This hint points to the start of new arrivals; seeing it does not mark the whole chat read.
            if (index >= first && index <= last) ClearNewMessageHint();
        }
        NotifyScrollState();
        if (atEnd) MarkDisplayedMessagesRead(atLatest: true);
    }

    void RecordNewMessages(IEnumerable<ChatMessageViewModel> messages)
    {
        if (!HasLoaded || followLatest) return;
        foreach (var message in messages.Where(message => !message.IsOutgoing && !message.IsPending))
        {
            firstNewMessageSequence ??= message.LocalSequence;
            newMessageCount = Math.Min(100, newMessageCount + 1);
        }
    }

    void ClearNewMessageHint()
    {
        newMessageCount = 0;
        firstNewMessageSequence = null;
    }

    void OnLatestMessagesClicked(object? sender, EventArgs e)
    {
        if (!ShowLatestMessages || IsChatContentCovered || Messages.LastOrDefault() is not { } target) return;
        CancelQuoteNavigation();
        ClearQuoteHighlight();
        ClearQuoteReturnPosition();
        if (firstNewMessageSequence is { } sequence
            && Messages.FirstOrDefault(message => !message.IsPending && message.LocalSequence == sequence) is { } firstNew)
        {
            FocusQuotedMessage(firstNew);
            return;
        }
        // Wait for the viewport to reach the end before clearing the hint or marking messages read.
        RequestBottomScroll(target);
    }

    void RequestBottomScroll(ChatMessageViewModel target)
    {
        restoreTranslationOffset = null;
        explicitBottomScrollRevision = ++scrollRevision;
        latestScrollRevision = null;
        DispatchMessageScroll(target, scrollToEnd: true, explicitScroll: true);
    }

    void PrependHistory(Action update)
    {
        // Capture after the read: the user may have scrolled or requested a jump in the meantime.
        bool scrollToEnd = followLatest || explicitBottomScrollRevision == scrollRevision;
        if (IsMessageListPresented && !scrollToEnd && explicitScrollRevision != scrollRevision)
        {
            var (first, last) = GetVisibleMessageRange();
            // The first row can lose its date separator when older messages arrive.
            int index = first == 0 && last > 0 ? 1 : first;
            if (Messages.ElementAtOrDefault(index) is { } anchor && TryPrependHistory(index, anchor, update)) return;
        }

        var target = Messages.ElementAtOrDefault(firstVisibleIndex);
        update();
        if (!IsMessageListPresented || explicitScrollRevision == scrollRevision) return;
        if (scrollToEnd) target = Messages.LastOrDefault();
        if (target is not null) DispatchMessageScroll(target, scrollToEnd);
    }

    bool TryPrependHistory(int index, ChatMessageViewModel anchor, Action update)
    {
#if ANDROID
        if (messageList.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView list
            || list.GetLayoutManager() is not AndroidX.RecyclerView.Widget.LinearLayoutManager layout) return false;
        int header = AndroidHeaderCount;
        if (layout.FindViewByPosition(index + header) is not { } row) return false;
        // A tall first row may fill the viewport. Its bottom is the next row's top.
        bool useNext = index == 0 && Messages.Count > 1;
        int offset = (useNext ? row.Bottom : row.Top) - list.PaddingTop;
        if (useNext) anchor = Messages[1];
        // KeepScrollOffset can pin a prepend to the top and trigger another page load.
        messageList.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepItemsInView;
        try { update(); }
        finally { messageList.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepScrollOffset; }
        int position = Messages.IndexOf(anchor);
        if (position >= 0) layout.ScrollToPositionWithOffset(position + header, offset);
        return true;
#elif WINDOWS
        if (messageList.Handler?.PlatformView is not NativeListView list || FindNativeScrollViewer(list) is not { } scroll
            || list.ContainerFromIndex(index) is not Microsoft.UI.Xaml.FrameworkElement row) return false;
        double bottom = row.TransformToVisual(scroll).TransformPoint(default).Y + row.ActualHeight;
        update();
        ScrollToReadingAnchor(list, anchor, bottom);
        return true;
#elif IOS || MACCATALYST
        if (CaptureAppleOffset(index, keepBottom: true) is not { } restore) return false;
        ChangeMessageLayout(update, restore);
        return true;
#else
        return false;
#endif
    }

#if IOS || MACCATALYST
    Func<bool>? CaptureAppleOffset(int messageIndex, bool keepBottom = false)
    {
        if (messageList.NativeList is not { } list || !IsMessageCollectionReady(list)
            || Messages.ElementAtOrDefault(messageIndex) is not { } anchor) return null;
        using var first = Foundation.NSIndexPath.FromItemSection(messageIndex, 0);
        if (list.CellForItem(first) is not { } cell) return null;
        double Position(CoreGraphics.CGRect frame) => (double)frame.Y + (keepBottom ? (double)frame.Height : 0);
        double viewportOffset = Position(cell.Frame) - (double)list.ContentOffset.Y;
        return () =>
        {
            if (list.Window is null || !ReferenceEquals(messageList.NativeList, list)) return true;
            if (list.Dragging || list.Decelerating) { StopTranslationLayout(synchronizeViewport: true); return true; }
            list.LayoutIfNeeded();
            if (!IsMessageCollectionReady(list)) return false;
            int index = FindMessageIndex(anchor);
            if (index < 0) return true;
            using var path = Foundation.NSIndexPath.FromItemSection(index, 0);
            if (list.GetLayoutAttributesForItem(path) is not { } attributes) return true;
            var target = new CoreGraphics.CGPoint(list.ContentOffset.X, Math.Clamp(Position(attributes.Frame) - viewportOffset,
                -(double)list.AdjustedContentInset.Top, GetLatestMessageOffset(list)));
            if (Math.Abs((double)(list.ContentOffset.Y - target.Y)) < 1) return true;
            list.SetContentOffset(target, false);
            return false;
        };
    }
#endif

    void DispatchMessageScroll(ChatMessageViewModel target, bool scrollToEnd, bool explicitScroll = false)
    {
        int revision = scrollRevision;
        if (explicitScroll) explicitScrollRevision = revision;
        bool dispatched = Dispatcher.Dispatch(() =>
        {
            if (explicitScroll && explicitScrollRevision == revision) explicitScrollRevision = null;
            if (!IsMessageListPresented || !isVisible || revision != scrollRevision) return;
            if (explicitScroll && scrollToEnd)
            {
                // Resolve the latest bubble after any updates that arrived while the scroll was queued.
                if (Messages.LastOrDefault() is not { } latest) return;
                StopTranslationLayout();
                ScrollMessageIntoView(latest, scrollToEnd: true);
            }
#if WINDOWS
            else if (explicitScroll && messageList.Handler?.PlatformView is NativeListView { IsLoaded: true } list)
                ScrollToReadingAnchor(list, target);
#endif
            else if (Messages.Contains(target)) ScrollMessageIntoView(target, scrollToEnd);
        });
        if (!dispatched && explicitScroll) explicitScrollRevision = null;
    }

#if WINDOWS
    void ScrollToReadingAnchor(NativeListView list, ChatMessageViewModel target, double? bottom = null)
    {
        bool isQuote = bottom is null;
        if (isQuote && (quoteHighlight is null || IsChatContentCovered)) return;
        if (FindNativeScrollViewer(list) is not { } scroll) return;
        StopTranslationLayout();
        ObserveScrollExtent(scroll);
        int revision = scrollRevision;
        double viewportHeight = scroll.ViewportHeight;
        bool queued = false;
        if (isQuote) quoteHighlight!.Token.Register(() =>
        {
            if (tryQueueReadingAnchor == Queue) tryQueueReadingAnchor = null;
        });

        tryQueueReadingAnchor = Queue;
        Position();
        Queue(); // WinUI may finish layout without raising Scrolled.

        bool Queue()
        {
            if (revision != scrollRevision) return false;
            if (!queued) queued = list.DispatcherQueue.TryEnqueue(Position);
            return queued;
        }

        void Position()
        {
            queued = false;
            if (revision != scrollRevision || tryQueueReadingAnchor != Queue || !isVisible || !IsMessageListPresented
                || isQuote && IsChatContentCovered || translationLayoutPending || !list.IsLoaded
                || !ReferenceEquals(messageList.Handler?.PlatformView, list) || list.Items.Count != Messages.Count) return;
            int index = Messages.IndexOf(target);
            if (index < 0 || !isQuote && Math.Abs(scroll.ViewportHeight - viewportHeight) > 1)
            {
                tryQueueReadingAnchor = null;
                return;
            }

            // Keep correcting a quote while placeholders settle. A prepend only restores the original offset once.
            var (first, last) = GetVisibleMessageRange();
            if (first >= 0 && first <= index && index <= last
                && list.ContainerFromIndex(index) is Microsoft.UI.Xaml.FrameworkElement { IsLoaded: true } row)
            {
                double top = row.TransformToVisual(scroll).TransformPoint(default).Y;
                if (bottom is double offset)
                {
                    double y = Math.Clamp(scroll.VerticalOffset + top + row.ActualHeight - offset, 0, scroll.ScrollableHeight);
                    if (Math.Abs(scroll.VerticalOffset - y) >= 1)
                    {
                        scroll.ChangeView(null, y, null, true);
                        return;
                    }
                    tryQueueReadingAnchor = null;
                }
                if (!isQuote || top >= -1 && top < scroll.ViewportHeight && (top <= 1 || IsAtScrollEnd(scroll)))
                {
                    UpdateScrollLayout();
                    UpdateVisibleMessages(first, last, IsAtLatestMessage(last));
                    return;
                }
            }
            followLatest = false;
            list.ScrollIntoView(list.Items[index], Microsoft.UI.Xaml.Controls.ScrollIntoViewAlignment.Leading);
            list.UpdateLayout();
        }
    }
#endif

    void ScrollMessageIntoView(ChatMessageViewModel target, bool scrollToEnd)
    {
#if WINDOWS
        if (scrollToEnd)
        {
            tryQueueReadingAnchor = null;
            if (messageList.Handler?.PlatformView is not NativeListView { IsLoaded: true } list || list.Items.Count == 0) return;
            // Bringing a visible, oversized row into view again can pull it away from the bottom.
            list.UpdateLayout();
            int last = list.Items.Count - 1;
            if (GetVisibleMessageRange().Last < last)
            {
                list.ScrollIntoView(list.Items[last]);
                list.UpdateLayout();
            }
            if (FindNativeScrollViewer(list) is { ViewportHeight: > 0 } scroll)
            {
                scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
                list.UpdateLayout();
            }
            // A short list can already fit without producing a scroll event.
            if (isVisible && HasLoaded && list.Items.Count == Messages.Count
                && list.ItemsPanelRoot is Microsoft.UI.Xaml.Controls.ItemsStackPanel panel && IsAtLatestMessage(panel.LastVisibleIndex))
                ConfirmLatestMessagesDisplayed(panel.FirstVisibleIndex);
            return;
        }
#elif ANDROID
        if (scrollToEnd && messageList.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView list
            && list.ViewTreeObserver is { IsAlive: true } observer)
        {
            // End alignment can scroll a mixed-height list up while its rows are being remeasured.
            StopLatestMessageScrollConfirmation();
            latestMessageScrollList = list;
            latestMessageScrollObserver = observer;
            latestMessageScrollRevision = scrollRevision;
            observer.PreDraw += OnLatestMessageScrollPreDraw;
            list.PostInvalidateOnAnimation();
            return;
        }
#endif
        messageList.ScrollTo(target, position: scrollToEnd ? ScrollToPosition.End : ScrollToPosition.Start, animate: false);
#if IOS || MACCATALYST
        // UIKit may skip Scrolled when a new bubble already fits in the viewport.
        if (scrollToEnd && messageList.NativeList is { } list && IsMessageCollectionReady(list))
        {
            list.LayoutIfNeeded();
            var (first, last) = GetVisibleMessageRange();
            if (IsAtLatestMessage(last)) ConfirmLatestMessagesDisplayed(first);
        }
#endif
    }

#if ANDROID
    int AndroidHeaderCount => messageList.Header is null ? 0 : 1;
    int AndroidItemCount => Messages.Count + AndroidHeaderCount + (messageList.Footer is null ? 0 : 1);

    void OnLatestMessageScrollPreDraw(object? sender, Android.Views.ViewTreeObserver.PreDrawEventArgs e)
    {
        e.Handled = true;
        var list = latestMessageScrollList;
        if (list is null || latestMessageScrollRevision != scrollRevision || translationLayoutPending
            || !isVisible || !HasLoaded || !IsMessageListPresented || IsChatContentCovered
            || !ReferenceEquals(messageList.Handler?.PlatformView, list))
        {
            StopLatestMessageScrollConfirmation();
            return;
        }
        if (list.IsLayoutRequested || list.HasPendingAdapterUpdates) { list.PostInvalidateOnAnimation(); return; }
        int headerCount = AndroidHeaderCount;
        int itemCount = AndroidItemCount;
        if (Messages.Count == 0 || !list.IsLaidOut || list.Height <= 0 || list.GetAdapter()?.ItemCount != itemCount
            || list.GetLayoutManager() is not AndroidX.RecyclerView.Widget.LinearLayoutManager layout)
        {
            StopLatestMessageScrollConfirmation();
            return;
        }
        if (!PositionLatestMessage(list, layout, itemCount, layout.FindLastVisibleItemPosition() - headerCount)) return;
        StopLatestMessageScrollConfirmation();
        ConfirmLatestMessagesDisplayed(layout.FindFirstVisibleItemPosition() - headerCount);
    }

    bool PositionLatestMessage(AndroidX.RecyclerView.Widget.RecyclerView list,
        AndroidX.RecyclerView.Widget.LinearLayoutManager layout, int itemCount, int last)
    {
        if (IsAtLatestMessage(last))
        {
            // An inserted row can still be transparent, with no further scroll event to confirm the read.
            if (!list.IsAnimating || IsLastMessageVisible(requireBubble: true)) return true;
            list.PostInvalidateOnAnimation();
            return false;
        }
        if (layout.FindViewByPosition(itemCount - 1) is not { } end)
            layout.ScrollToPositionWithOffset(itemCount - 1, 0);
        else
            list.ScrollBy(0, layout.GetDecoratedBottom(end) - (list.Height - list.PaddingBottom));
        return false; // Confirm the position on the next pre-draw.
    }

    void StopLatestMessageScrollConfirmation()
    {
        if (latestMessageScrollObserver is { IsAlive: true } observer) observer.PreDraw -= OnLatestMessageScrollPreDraw;
        latestMessageScrollObserver = null;
        latestMessageScrollList = null;
    }
#endif

    void ConfirmLatestMessagesDisplayed(int firstVisibleItemIndex)
    {
        if (!IsMessageListPresented) return;
#if WINDOWS
        UpdateScrollLayout();
#endif
        UpdateVisibleMessages(firstVisibleItemIndex, Messages.Count - 1, atEnd: true);
    }

    bool IsInMessageViewport(VisualElement view)
    {
        if (!isVisible || !IsMessageListPresented || IsChatContentCovered || !view.IsLoaded || !view.IsVisible
            || view.Width <= 0 || view.Height <= 0) return false;
#if ANDROID
        if (view.Handler?.PlatformView is not Android.Views.View row || messageList.Handler?.PlatformView is not Android.Views.View list)
            return false;
        using Android.Graphics.Rect bounds = new();
        using Android.Graphics.Rect item = new();
        return list.GetGlobalVisibleRect(bounds) && row.GetGlobalVisibleRect(item)
            && Android.Graphics.Rect.Intersects(bounds, item);
#elif IOS || MACCATALYST
        return view.Handler?.PlatformView is UIKit.UIView row && messageList.NativeList is { } list
            && row.Window is not null && ReferenceEquals(row.Window, list.Window)
            && row.ConvertRectToView(row.Bounds, list).IntersectsWith(list.Bounds);
#elif WINDOWS
        // The scroll viewport can resize before the outer ListView reports its new height.
        if (view.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement row
            || messageList.Handler?.PlatformView is not NativeListView list
            || FindNativeScrollViewer(list) is not { ViewportHeight: > 0 } scroll
            || row.XamlRoot is null || !ReferenceEquals(row.XamlRoot, scroll.XamlRoot)) return false;
        var bounds = row.TransformToVisual(scroll).TransformBounds(new(0, 0, row.ActualWidth, row.ActualHeight));
        return bounds.Top < scroll.ViewportHeight && bounds.Bottom > 0 && bounds.Left < scroll.ViewportWidth && bounds.Right > 0;
#else
        return false;
#endif
    }

    bool IsLastMessageVisible(bool requireBubble = false)
    {
        if (!IsMessageListPresented || !messageList.IsLoaded || Messages.Count == 0) return false;
#if ANDROID
        if (messageList.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView { IsAttachedToWindow: true } list)
            return false;

        var latest = Messages[^1];
        using var viewport = new Android.Graphics.Rect();
        using var bounds = new Android.Graphics.Rect();
        if (!list.GetGlobalVisibleRect(viewport)) return false;
        // A prepend can change the adapter indexes before the visible rows are laid out again.
        for (int i = 0; i < list.ChildCount; i++)
        {
            if (list.GetChildAt(i) is not { IsShown: true, Alpha: > 0 } row
                || list.GetChildViewHolder(row) is not TemplatedItemViewHolder { View: { BindingContext: ChatMessageViewModel message } item }
                || !IsSameMessage(message, latest)) continue;
            var view = requireBubble ? item.FindByName<Border>("MessageBubble")?.Handler?.PlatformView as Android.Views.View : row;
            if (view?.GetGlobalVisibleRect(bounds) == true && Android.Graphics.Rect.Intersects(viewport, bounds)) return true;
        }
        return false;
#else
        if (requireBubble)
        {
            foreach (var child in ((IVisualTreeElement)messageList).GetVisualChildren())
            {
                if (child is View item && ReferenceEquals(item.BindingContext, Messages[^1])
                    && item.FindByName<Border>("MessageBubble") is { } bubble && IsInMessageViewport(bubble))
                    return true;
            }
            return false;
        }
        var (first, last) = GetVisibleMessageRange();
        int latest = Messages.Count - 1;
        return first >= 0 && first <= latest && latest <= last;
#endif
    }

    (int First, int Last) GetVisibleMessageRange()
    {
#if ANDROID
        if (messageList.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView list
            && list.GetLayoutManager() is AndroidX.RecyclerView.Widget.LinearLayoutManager layout)
        {
            int headerCount = AndroidHeaderCount;
            return (Math.Max(0, layout.FindFirstVisibleItemPosition() - headerCount), layout.FindLastVisibleItemPosition() - headerCount);
        }
#elif IOS || MACCATALYST
        if (messageList.NativeList is { } list)
        {
            var visible = list.IndexPathsForVisibleItems.Where(path => path.Section == 0).Select(path => (int)path.Item).ToArray();
            if (visible.Length > 0) return (visible.Min(), visible.Max());
        }
#elif WINDOWS
        if (messageList.Handler?.PlatformView is NativeListView list
            && list.ItemsPanelRoot is Microsoft.UI.Xaml.Controls.ItemsStackPanel panel)
            return (panel.FirstVisibleIndex, panel.LastVisibleIndex);
#endif
        return (-1, -1);
    }

    bool IsAtLatestMessage(int lastVisibleItemIndex)
    {
        if (lastVisibleItemIndex < Messages.Count - 1) return false;
#if WINDOWS
        // A partly visible final bubble does not mean the scrollbar is at the bottom.
        return messageList.Handler?.PlatformView is NativeListView list
            && FindNativeScrollViewer(list) is { ViewportHeight: > 0 } scroll
            && IsAtScrollEnd(scroll);
#elif ANDROID
        // The final row may be taller than the viewport; seeing its top is not reaching its end.
        return messageList.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView { IsLaidOut: true, Height: > 0 } list
            && !list.CanScrollVertically(1);
#elif IOS || MACCATALYST
        // Fractional UIKit offsets can round a one-point gap slightly above 1.
        return messageList.NativeList is { } list && list.Bounds.Height > 0
            && GetLatestMessageOffset(list) - (double)list.ContentOffset.Y <= 1 + 1e-6;
#else
        return true;
#endif
    }

    void StartInitialMessagePresentation()
    {
#if WINDOWS
        CompositionTarget.Rendering += OnInitialMessagesRendering;
#elif ANDROID
        if (messageList.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView list
            || list.ViewTreeObserver is not { IsAlive: true } observer
            || list.GetLayoutManager() is not AndroidX.RecyclerView.Widget.LinearLayoutManager layout) return;
        initialPresentationObserver = observer;
        observer.PreDraw += OnInitialMessagesPreDraw;
        if (Messages.Count > 0)
        {
            var anchor = InitialMessageAnchor;
            int index = anchor is null ? Messages.Count - 1 : Messages.IndexOf(anchor);
            // Request the initial anchor for the next layout, before its rows are drawn.
            layout.ScrollToPositionWithOffset(index + AndroidHeaderCount, 0);
        }
        list.Invalidate();
#elif IOS || MACCATALYST
        initialPresentationDisplayLink = CoreAnimation.CADisplayLink.Create(PresentInitialMessages);
        initialPresentationDisplayLink.AddToRunLoop(Foundation.NSRunLoop.Main, Foundation.NSRunLoopMode.Common);
#endif
        initialPresentationQueued = true;
    }

#if WINDOWS
    void OnInitialMessagesRendering(object? sender, object e) => PresentInitialMessages();
#elif ANDROID
    void OnInitialMessagesPreDraw(object? sender, Android.Views.ViewTreeObserver.PreDrawEventArgs e)
    {
        // Let the rest of the page draw while the transparent list finishes positioning.
        e.Handled = true;
        PresentInitialMessages();
        if (initialPresentationQueued && messageList.Handler?.PlatformView is Android.Views.View view)
            view.PostInvalidateOnAnimation();
    }
#endif

    void PresentInitialMessages()
    {
        if (!isVisible || IsMessageListPresented)
        {
            StopInitialMessagePresentation();
            return;
        }
        if (!CanPresentInitialMessages()) return;
        if (!messageList.IsLoaded || messageList.Width <= 0 || messageList.Height <= 0)
        {
            StopInitialMessagePresentation();
            return;
        }
        // Details and explicit quote jumps restore their reading position instead of the bottom.
        var anchor = InitialMessageAnchor;
        int anchorIndex = anchor is null ? -1 : Messages.IndexOf(anchor);
        int first = 0, last = -1;
#if WINDOWS
        if (messageList.Handler?.PlatformView is not NativeListView { IsLoaded: true } list) return;
        list.UpdateLayout();
        if (list.Items.Count != Messages.Count) return;
        if (Messages.Count > 0)
        {
            if (anchor is null)
                ScrollMessageIntoView(Messages[^1], scrollToEnd: true);
            else
            {
                if (anchorIndex < 0) return;
                list.ScrollIntoView(list.Items[anchorIndex], Microsoft.UI.Xaml.Controls.ScrollIntoViewAlignment.Leading);
                list.UpdateLayout();
            }
            if (list.ItemsPanelRoot is not Microsoft.UI.Xaml.Controls.ItemsStackPanel panel) return;
            first = panel.FirstVisibleIndex;
            last = panel.LastVisibleIndex;
        }
#elif ANDROID
        if (messageList.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView
                { IsLaidOut: true, Height: > 0, IsLayoutRequested: false, HasPendingAdapterUpdates: false } list
            || list.GetLayoutManager() is not AndroidX.RecyclerView.Widget.LinearLayoutManager layout) return;
        if (Messages.Count > 0)
        {
            int headerCount = AndroidHeaderCount;
            int itemCount = AndroidItemCount;
            if (list.GetAdapter()?.ItemCount != itemCount) return;
            first = layout.FindFirstVisibleItemPosition() - headerCount;
            last = layout.FindLastVisibleItemPosition() - headerCount;
            if (anchor is null && !PositionLatestMessage(list, layout, itemCount, last)) return;
            if (anchor is not null && anchorIndex >= 0 && (anchorIndex < first || anchorIndex > last))
            {
                layout.ScrollToPositionWithOffset(anchorIndex + headerCount, 0);
                return;
            }
        }
#elif IOS || MACCATALYST
        if (messageList.NativeList is not { } list
            || list.Window is null || list.Bounds.Height <= 0 || list.HasUncommittedUpdates) return;
        list.LayoutIfNeeded();
        if (Messages.Count > 0)
        {
            // This ungrouped list has one section; UIKit headers are supplementary views, not rows.
            if (!IsMessageCollectionReady(list)) return;
            int targetIndex = anchor is null ? Messages.Count - 1 : anchorIndex;
            if (targetIndex < 0) return;
            using var target = Foundation.NSIndexPath.FromItemSection(targetIndex, 0);
            list.ScrollToItem(target, anchor is null ? UIKit.UICollectionViewScrollPosition.Bottom
                : UIKit.UICollectionViewScrollPosition.Top, animated: false);
            list.LayoutIfNeeded();
            if (anchor is null)
            {
                list.SetContentOffset(new CoreGraphics.CGPoint(list.ContentOffset.X, GetLatestMessageOffset(list)), animated: false);
                list.LayoutIfNeeded();
            }
            (first, last) = GetVisibleMessageRange();
            if (last < 0 || list.HasUncommittedUpdates) return;
        }
#endif
        if (Messages.Count > 0)
        {
            bool positioned = anchor is null ? IsAtLatestMessage(last)
                : anchorIndex >= first && anchorIndex <= last;
            if (!positioned) return;
        }
        StopInitialMessagePresentation();
        initialScrollAnchor = null;
        firstVisibleIndex = Math.Max(0, first);
        IsMessageListPresented = true;
        ScheduleAnimationRefresh();
        if (Messages.Count > 0 && IsAtLatestMessage(last)) ConfirmLatestMessagesDisplayed(first);
        else NotifyScrollState();
    }

    void StopInitialMessagePresentation()
    {
        if (!initialPresentationQueued) return;
#if WINDOWS
        CompositionTarget.Rendering -= OnInitialMessagesRendering;
#elif ANDROID
        if (initialPresentationObserver is { IsAlive: true } observer) observer.PreDraw -= OnInitialMessagesPreDraw;
        initialPresentationObserver = null;
#elif IOS || MACCATALYST
        initialPresentationDisplayLink?.Invalidate();
        initialPresentationDisplayLink?.Dispose();
        initialPresentationDisplayLink = null;
#endif
        initialPresentationQueued = false;
    }

#if IOS || MACCATALYST
    bool IsMessageCollectionReady(UIKit.UICollectionView list) => list.Window is not null && !list.HasUncommittedUpdates
        && list.NumberOfSections() == 1 && list.NumberOfItemsInSection(0) == Messages.Count;

    static double GetLatestMessageOffset(UIKit.UICollectionView list) => Math.Max(-(double)list.AdjustedContentInset.Top,
        (double)list.ContentSize.Height - (double)list.Bounds.Height + (double)list.AdjustedContentInset.Bottom);
#endif

#if WINDOWS
    static bool IsAtScrollEnd(NativeScrollViewer scroll)
        => scroll.ScrollableHeight - scroll.VerticalOffset <= 1;

    // A new gesture supersedes both a quote jump and a pending history correction.
    void CancelReadingAnchor(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => tryQueueReadingAnchor = null;

    void ObserveScrollExtent(NativeScrollViewer? scroll)
    {
        if (ReferenceEquals(observedScrollViewer, scroll)) return;
        Microsoft.UI.Xaml.Input.PointerEventHandler cancel = CancelReadingAnchor;
        if (observedScrollViewer is { } old)
        {
            old.UnregisterPropertyChangedCallback(NativeScrollViewer.ExtentHeightProperty, scrollExtentToken);
            old.RemoveHandler(NativeScrollViewer.PointerWheelChangedEvent, cancel);
            old.RemoveHandler(NativeScrollViewer.PointerPressedEvent, cancel);
            old.PreviewKeyDown -= CancelReadingAnchor;
        }
        observedScrollViewer = scroll;
        if (scroll is null) return;
        scroll.AddHandler(NativeScrollViewer.PointerWheelChangedEvent, cancel, true);
        scroll.AddHandler(NativeScrollViewer.PointerPressedEvent, cancel, true);
        scroll.PreviewKeyDown += CancelReadingAnchor;
        // A realized row can grow without raising MAUI SizeChanged or changing the scroll offset.
        scrollExtentToken = scroll.RegisterPropertyChangedCallback(NativeScrollViewer.ExtentHeightProperty, (_, _) =>
        {
            if (tryQueueReadingAnchor?.Invoke() == true) return;
            if (!IsAtScrollEnd(scroll)) QueueLatestMessageScroll();
        });
    }

    bool UpdateScrollLayout(bool scrollingUp = false)
    {
        if (messageList.Handler?.PlatformView is not NativeListView list
            || FindNativeScrollViewer(list) is not { ViewportHeight: > 0 } scroll) return false;
        ObserveScrollExtent(scroll);
        // Virtualized rows can change height during a real upward scroll.
        bool changed = lastScrollLayout is { } previous
            && (Math.Abs(previous.ViewportHeight - scroll.ViewportHeight) > 1
                || !scrollingUp && Math.Abs(previous.ExtentHeight - scroll.ExtentHeight) > 1);
        lastScrollLayout = (scroll.ExtentHeight, scroll.ViewportHeight);
        return changed;
    }

    static NativeScrollViewer? FindNativeScrollViewer(Microsoft.UI.Xaml.DependencyObject parent)
    {
        if (parent is NativeScrollViewer scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindNativeScrollViewer(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        return null;
    }
#endif

    void NotifyScrollState()
    {
        OnPropertyChanged(nameof(ShowQuoteReturn));
        OnPropertyChanged(nameof(ShowLatestMessages));
        OnPropertyChanged(nameof(LatestMessagesText));
    }
}
