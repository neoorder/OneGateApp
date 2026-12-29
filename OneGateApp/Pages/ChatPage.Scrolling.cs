using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using System.Globalization;
#if ANDROID
using Microsoft.Maui.Controls.Handlers.Items;
#elif WINDOWS
using Microsoft.UI.Xaml.Media;
using NativeListView = Microsoft.UI.Xaml.Controls.ListViewBase;
using NativeScrollMode = Microsoft.UI.Xaml.Controls.ItemsUpdatingScrollMode;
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
    (double ExtentHeight, double ViewportHeight, double VerticalOffset)? lastScrollLayout;
    NativeScrollViewer? observedScrollViewer;
    long scrollExtentToken;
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

    bool CanPresentInitialMessages()
    {
        if (!HasLoaded) return false;
#if ANDROID
        // Local history can be positioned before send states and reply previews finish loading.
        // Keep the full layout pass for a restored position or an explicit quote.
        if (Messages.Count > 0 && followLatest && initialScrollAnchor is null
            && requestedQuote is null && quoteNavigation is null) return true;
#endif
        return !IsLoading;
    }

    void EnsureInitialMessagePresentation()
    {
        if (!IsMessageListPresented && !initialPresentationQueued && isVisible && CanPresentInitialMessages()
            && messageList.IsLoaded && messageList.Width > 0 && messageList.Height > 0)
            StartInitialMessagePresentation();
    }

    bool ShouldFollowLayout()
    {
#if WINDOWS
        // Back to latest remains active until the last row is actually visible.
        if (explicitBottomScrollRevision == scrollRevision) return true;
#endif
        return followLatest;
    }

    void QueueLatestMessageScroll()
    {
        bool CanScroll() => IsMessageListPresented && isVisible && HasLoaded && ShouldFollowLayout()
            && messageList.IsLoaded && messageList.Width > 0 && messageList.Height > 0 && Messages.Count > 0;

        if (translationLayoutPending || explicitScrollRevision == scrollRevision
            || latestScrollRevision == scrollRevision || !CanScroll()) return;
        int revision = scrollRevision;
        latestScrollRevision = revision;
        Dispatcher.Dispatch(() =>
        {
            if (latestScrollRevision != revision) return;
            latestScrollRevision = null;
            if (revision != scrollRevision || !CanScroll()) return;
#if WINDOWS
            // The native offset can move up before MAUI reports the scroll that cancels following.
            if (HasScrolledUp())
            {
                CancelQuoteNavigation();
                StopFollowingLatest();
                NotifyScrollState();
                return;
            }
#endif
            ScrollMessageIntoView(Messages[^1], scrollToEnd: true);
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
        // Opening the IME can report a different visible range at zero height without a user scroll.
        if (messageList.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView { Height: > 0 }) return;
#endif
        bool atEnd = IsAtLatestMessage(e.LastVisibleItemIndex);
        bool scrollingUp = e.VerticalDelta < 0;
        bool layoutChanged = false;
#if WINDOWS
        if (explicitScrollRevision == scrollRevision && explicitBottomScrollRevision != scrollRevision) return;
        // A remeasurement can hide the upward movement behind a small positive delta.
        scrollingUp |= HasScrolledUp();
        layoutChanged = UpdateScrollLayout(scrollingUp);
        // Resizing or remeasuring rows changes the extent without a user scroll.
        if (layoutChanged && ShouldFollowLayout() && !atEnd)
        {
            QueueLatestMessageScroll();
            return;
        }
#endif
        if (scrollingUp && !layoutChanged)
        {
            CancelQuoteNavigation();
            if (!atEnd) StopFollowingLatest();
        }
        if (!atEnd && latestScrollRevision == scrollRevision) return;
        if (atEnd)
        {
#if ANDROID
            // An IME resize can report the end before the bubble is laid out. Keep the pending pre-draw check.
            if (latestScrollRevision == scrollRevision && !IsLastMessageVisible(requireBubble: true)) return;
#endif
            latestScrollRevision = null;
            explicitBottomScrollRevision = null;
        }
        UpdateVisibleMessages(e.FirstVisibleItemIndex, e.LastVisibleItemIndex, atEnd);
        // Only an upward movement near the start loads another local page. Errors require explicit retry.
        if (e.VerticalDelta < 0 && e.FirstVisibleItemIndex is >= 0 and <= 2 && !followLatest && EarlierMessagesError is null)
            await LoadEarlierAsync();
    }

    void UpdateVisibleMessages(int first, int last, bool atEnd)
    {
        firstVisibleIndex = Math.Max(0, first);
        followLatest = atEnd;
        if (followLatest) ClearNewMessageHint();
        else if (!IsChatContentCovered && first >= 0 && firstNewMessageSequence is { } sequence)
        {
            var firstNew = Messages.FirstOrDefault(message => !message.IsPending && message.LocalSequence == sequence);
            int index = firstNew is null ? -1 : Messages.IndexOf(firstNew);
            // This hint points to the start of new arrivals; seeing it does not mark the whole chat read.
            if (index >= first && index <= last) ClearNewMessageHint();
        }
        NotifyScrollState();
        MarkDisplayedMessagesRead(atLatest: atEnd);
    }

    void StopFollowingLatest()
    {
        // Browsing upward cancels queued layout following and message-refresh scrolling.
        scrollRevision++;
        latestScrollRevision = null;
        followLatest = false;
#if WINDOWS
        // Preserve the offset as WinUI remeasures a variable-height list while browsing.
        SetScrollMode(NativeScrollMode.KeepScrollOffset);
#endif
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
    void SetScrollMode(NativeScrollMode mode)
    {
        if (messageList.Handler?.PlatformView is NativeListView { ItemsPanelRoot: Microsoft.UI.Xaml.Controls.ItemsStackPanel panel })
            panel.ItemsUpdatingScrollMode = mode;
    }

    // A virtualized jump can report the end while the destination rows still have estimated heights.
    void ScrollToReadingAnchor(NativeListView list, ChatMessageViewModel target)
    {
        SetScrollMode(NativeScrollMode.KeepItemsInView);
        int revision = scrollRevision;
        explicitScrollRevision = revision;
        // Stop if an unloaded or continuously changing layout never settles.
        const int maxFrames = 12;
        int frames = 0;
        double? alignedExtent = null;
        CompositionTarget.Rendering += Align;

        void Align(object? sender, object args)
        {
            int index = Messages.IndexOf(target);
            if (revision == scrollRevision && isVisible && IsMessageListPresented && !IsChatContentCovered
                && !translationLayoutPending && list.IsLoaded && ReferenceEquals(messageList.Handler?.PlatformView, list)
                && index >= 0 && list.Items.Count == Messages.Count
                && FindNativeScrollViewer(list) is { ViewportHeight: > 0 } scroll)
            {
                var (first, last) = GetVisibleMessageRange();
                bool atEnd = IsAtLatestMessage(last);
                var row = list.ContainerFromIndex(index) as Microsoft.UI.Xaml.FrameworkElement;
                double y = row?.TransformToVisual(scroll).TransformPoint(new()).Y ?? double.NaN;
                bool inPlace = first >= 0 && first <= index && index <= last && row?.ActualHeight > 0
                    && (Math.Abs(y) <= 1 || (atEnd && y >= 0 && y < scroll.ViewportHeight));
                // A single frame can still include rows of estimated height.
                if (inPlace && alignedExtent == scroll.ExtentHeight)
                {
                    UpdateScrollLayout();
                    UpdateVisibleMessages(first, last, atEnd);
                }
                else if (++frames < maxFrames)
                {
                    alignedExtent = inPlace ? scroll.ExtentHeight : null;
                    if (!inPlace) list.ScrollIntoView(list.Items[index], Microsoft.UI.Xaml.Controls.ScrollIntoViewAlignment.Leading);
                    return;
                }
            }
            CompositionTarget.Rendering -= Align;
            if (explicitScrollRevision == revision) explicitScrollRevision = null;
        }
    }
#endif

    void ScrollMessageIntoView(ChatMessageViewModel target, bool scrollToEnd)
    {
#if WINDOWS
        SetScrollMode(NativeScrollMode.KeepItemsInView);
        if (scrollToEnd)
        {
            if (messageList.Handler?.PlatformView is not NativeListView { IsLoaded: true } list || list.Items.Count == 0) return;
            // MAUI's End alignment applies an extra upward adjustment after ScrollIntoView has already
            // been clamped at the bottom. Realize the last row, then use the actual scroll extent instead.
            list.UpdateLayout();
            list.ScrollIntoView(list.Items[list.Items.Count - 1]);
            list.UpdateLayout();
            if (FindNativeScrollViewer(list) is { ViewportHeight: > 0 } scroll)
                scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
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
        int headerCount = messageList.Header is null ? 0 : 1;
        int itemCount = Messages.Count + headerCount + (messageList.Footer is null ? 0 : 1);
        if (Messages.Count == 0 || !list.IsLaidOut || list.Height <= 0 || list.GetAdapter()?.ItemCount != itemCount
            || list.GetLayoutManager() is not AndroidX.RecyclerView.Widget.LinearLayoutManager layout)
        {
            StopLatestMessageScrollConfirmation();
            return;
        }
        if (!PositionLatestMessage(list, layout, itemCount, layout.FindLastVisibleItemPosition() - headerCount)) return;
        // A short list may never scroll again after inserting a fully transparent row.
        if (list.IsAnimating && !IsLastMessageVisible(requireBubble: true))
        {
            list.PostInvalidateOnAnimation();
            return;
        }
        StopLatestMessageScrollConfirmation();
        ConfirmLatestMessagesDisplayed(layout.FindFirstVisibleItemPosition() - headerCount);
    }

    bool PositionLatestMessage(AndroidX.RecyclerView.Widget.RecyclerView list,
        AndroidX.RecyclerView.Widget.LinearLayoutManager layout, int itemCount, int last)
    {
        if (IsAtLatestMessage(last)) return true;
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
        latestScrollRevision = null;
        explicitBottomScrollRevision = null;
        firstVisibleIndex = Math.Max(0, firstVisibleItemIndex);
        followLatest = true;
#if WINDOWS
        UpdateScrollLayout();
#endif
        ClearNewMessageHint();
        NotifyScrollState();
        MarkDisplayedMessagesRead(atLatest: true);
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
            int headerCount = messageList.Header is null ? 0 : 1;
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
        return messageList.NativeList is { } list && list.Bounds.Height > 0
            && GetLatestMessageOffset(list) - (double)list.ContentOffset.Y <= 1;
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
            var anchor = initialScrollAnchor ?? (followLatest ? null : Messages.ElementAtOrDefault(firstVisibleIndex));
            int index = anchor is null ? Messages.Count - 1 : Messages.IndexOf(anchor);
            // Request the initial anchor for the next layout, before its rows are drawn.
            layout.ScrollToPositionWithOffset(index + (messageList.Header is null ? 0 : 1), 0);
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
        var anchor = initialScrollAnchor ?? (followLatest ? null : Messages.ElementAtOrDefault(firstVisibleIndex));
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
            int headerCount = messageList.Header is null ? 0 : 1;
            int itemCount = Messages.Count + headerCount + (messageList.Footer is null ? 0 : 1);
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
            var visible = list.IndexPathsForVisibleItems.Where(path => path.Section == 0).Select(path => (int)path.Item).ToArray();
            if (visible.Length == 0 || list.HasUncommittedUpdates) return;
            first = visible.Min();
            last = visible.Max();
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
        else
        {
            NotifyScrollState();
            // Revealing the list can request another layout before the viewport is confirmed.
            if (anchor is null && followLatest) QueueLatestMessageScroll();
        }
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

    void ObserveScrollExtent(NativeScrollViewer? scroll)
    {
        if (ReferenceEquals(observedScrollViewer, scroll)) return;
        observedScrollViewer?.UnregisterPropertyChangedCallback(NativeScrollViewer.ExtentHeightProperty, scrollExtentToken);
        observedScrollViewer = scroll;
        if (scroll is null) return;
        // A realized row can grow without raising MAUI SizeChanged or changing the scroll offset.
        scrollExtentToken = scroll.RegisterPropertyChangedCallback(NativeScrollViewer.ExtentHeightProperty, (_, _) =>
        {
            if (!IsAtScrollEnd(scroll)) QueueLatestMessageScroll();
        });
    }

    bool HasScrolledUp()
        => observedScrollViewer is { } scroll && lastScrollLayout is { } layout
            && Math.Abs(layout.ViewportHeight - scroll.ViewportHeight) <= 1
            && scroll.VerticalOffset < layout.VerticalOffset - 1 && !IsAtScrollEnd(scroll);

    bool UpdateScrollLayout(bool scrollingUp = false)
    {
        if (messageList.Handler?.PlatformView is not NativeListView list
            || FindNativeScrollViewer(list) is not { ViewportHeight: > 0 } scroll) return false;
        ObserveScrollExtent(scroll);
        var previous = lastScrollLayout;
        lastScrollLayout = (scroll.ExtentHeight, scroll.ViewportHeight, scroll.VerticalOffset);
        if (previous is not { } layout) return false;
        if (Math.Abs(layout.ViewportHeight - scroll.ViewportHeight) > 1) return true;
        // An upward scroll can remeasure virtualized rows in the same event.
        return Math.Abs(layout.ExtentHeight - scroll.ExtentHeight) > 1
            && (!scrollingUp || IsAtScrollEnd(scroll));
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
