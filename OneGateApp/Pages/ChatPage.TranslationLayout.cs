using NeoOrder.OneGate.Models;
#if ANDROID
using RecyclerView = AndroidX.RecyclerView.Widget.RecyclerView;
#endif

namespace NeoOrder.OneGate.Pages;

public partial class ChatPage
{
    bool translationLayoutPending;
    int translationStableFrames;
    Func<bool>? restoreTranslationOffset;
#if ANDROID
    RecyclerView? translationLayoutView;
    Android.Views.ViewTreeObserver? translationLayoutObserver;
    bool translationViewportSyncRequested;
#elif IOS || MACCATALYST
    CoreAnimation.CADisplayLink? translationLayoutDisplayLink;
#endif

    void ChangeTranslationLayout(Action change) => ChangeMessageLayout(change, null);

    void ChangeMessageLayout(Action change, Func<bool>? restoreOffset)
    {
        bool explicitScrollQueued = explicitScrollRevision == scrollRevision;
        if (!translationLayoutPending)
        {
#if ANDROID
            if (!TryObserveAndroidTranslationLayout())
            {
                change();
                messageList.InvalidateMeasure();
                return;
            }
#endif
            if (!explicitScrollQueued) restoreOffset ??= CaptureTranslationOffset();
#if WINDOWS
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnTranslationRendering;
#elif IOS || MACCATALYST
            translationLayoutDisplayLink = CoreAnimation.CADisplayLink.Create(CompleteTranslationLayout);
            translationLayoutDisplayLink.AddToRunLoop(Foundation.NSRunLoop.Main, Foundation.NSRunLoopMode.Common);
#endif
            translationLayoutPending = true;
        }
        translationStableFrames = 0;
        // Hold the reading position until the new row heights and viewport have settled.
        if (!explicitScrollQueued)
        {
            if (restoreOffset is not null) restoreTranslationOffset = restoreOffset;
            followLatest = false;
            scrollRevision++;
            latestScrollRevision = null;
        }
        change();
        NotifyScrollState();
        messageList.InvalidateMeasure();
    }

    void CompleteTranslationLayout()
    {
        if (!translationLayoutPending) return;
        if (!isVisible || !HasLoaded || !messageList.IsLoaded) { StopTranslationLayout(); return; }
#if ANDROID
        if (!IsAndroidTranslationViewportReady()) { translationStableFrames = 0; return; }
#endif
        // Native measurements must settle before normal scroll and read tracking resumes.
        if (restoreTranslationOffset?.Invoke() == false) translationStableFrames = 0;
        else if (++translationStableFrames >= 2) StopTranslationLayout(synchronizeViewport: true);
    }

    void StopTranslationLayout(bool synchronizeViewport = false)
    {
#if ANDROID
        translationViewportSyncRequested = false;
#endif
        if (!translationLayoutPending) return;
#if WINDOWS
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnTranslationRendering;
#elif ANDROID
        messageList.HandlerChanging -= OnTranslationHandlerChanging;
        if (translationLayoutView is { } view) view.ViewDetachedFromWindow -= OnTranslationViewDetached;
        translationLayoutView = null;
        if (translationLayoutObserver is { IsAlive: true } observer) observer.PreDraw -= OnTranslationPreDraw;
        translationLayoutObserver = null;
#elif IOS || MACCATALYST
        translationLayoutDisplayLink?.Invalidate();
        translationLayoutDisplayLink?.Dispose();
        translationLayoutDisplayLink = null;
#endif
        restoreTranslationOffset = null;
        translationLayoutPending = false;
        if (synchronizeViewport) UpdateTranslationScrollState();
        else NotifyScrollState();
    }

    void UpdateTranslationScrollState()
    {
        if (!isVisible || !HasLoaded || !IsMessageListPresented) return;
        var (first, last) = GetVisibleMessageRange();
        if (last >= 0)
        {
            firstVisibleIndex = Math.Max(0, first);
            followLatest = IsAtLatestMessage(last);
            if (followLatest) { ConfirmLatestMessagesDisplayed(firstVisibleIndex); return; }
        }
        NotifyScrollState();
    }

#if WINDOWS
    void OnTranslationRendering(object? sender, object e) => CompleteTranslationLayout();
#elif ANDROID
    bool TryObserveAndroidTranslationLayout()
    {
        if (messageList.Handler?.PlatformView is not RecyclerView { IsAttachedToWindow: true } list
            || list.ViewTreeObserver is not { IsAlive: true } observer) return false;

        translationLayoutView = list;
        translationLayoutObserver = observer;
        messageList.HandlerChanging += OnTranslationHandlerChanging;
        list.ViewDetachedFromWindow += OnTranslationViewDetached;
        observer.PreDraw += OnTranslationPreDraw;
        list.PostInvalidateOnAnimation();
        return true;
    }

    bool IsAndroidTranslationViewportReady()
    {
        if (translationLayoutView is not { IsLaidOut: true, Height: > 0, IsLayoutRequested: false, HasPendingAdapterUpdates: false } list)
            return false;
        return Messages.Count == 0 || list.GetAdapter()?.ItemCount == AndroidItemCount;
    }

    void OnTranslationHandlerChanging(object? sender, HandlerChangingEventArgs e) => InterruptAndroidTranslationLayout();

    void OnTranslationHandlerChanged(object? sender, EventArgs e)
    {
        if (translationViewportSyncRequested) OnMessagesLayoutChanged(sender, e);
    }

    void OnTranslationViewDetached(object? sender, Android.Views.View.ViewDetachedFromWindowEventArgs e) => InterruptAndroidTranslationLayout();

    void InterruptAndroidTranslationLayout()
    {
        StopTranslationLayout();
        translationViewportSyncRequested = isVisible && HasLoaded && IsMessageListPresented;
    }

    void OnTranslationPreDraw(object? sender, Android.Views.ViewTreeObserver.PreDrawEventArgs e)
    {
        e.Handled = true;
        CompleteTranslationLayout();
        translationLayoutView?.PostInvalidateOnAnimation();
    }
#endif

    Func<bool>? CaptureTranslationOffset()
    {
#if ANDROID
        if (IsAndroidTranslationViewportReady() && translationLayoutView is { } list
            && list.GetLayoutManager() is AndroidX.RecyclerView.Widget.LinearLayoutManager layout)
        {
            int headerCount = AndroidHeaderCount;
            int first = layout.FindFirstVisibleItemPosition();
            var anchor = Messages.ElementAtOrDefault(first - headerCount);
            bool anchoredToHeader = first == 0 && headerCount == 1;
            if ((!anchoredToHeader && anchor is null) || layout.FindViewByPosition(first) is not { } row) return null;

            int top = row.Top;
            (int Target, int First, int? Top)? attempted = null;
            return () =>
            {
                if (list.ScrollState != AndroidX.RecyclerView.Widget.RecyclerView.ScrollStateIdle) { StopTranslationLayout(synchronizeViewport: true); return true; }
                if (AndroidHeaderCount != headerCount) return true;
                int position = 0;
                if (anchor is not null)
                {
                    int index = FindMessageIndex(anchor);
                    if (index < 0) return true;
                    position = index + headerCount;
                }
                var current = (position, layout.FindFirstVisibleItemPosition(), layout.FindViewByPosition(position)?.Top);
                // A collapse can clamp the old offset at the content boundary.
                if (current == (position, position, top) || attempted == current) return true;
                attempted = current;
                layout.ScrollToPositionWithOffset(position, top - list.PaddingTop);
                return false;
            };
        }
#elif IOS || MACCATALYST
        if (messageList.NativeList is not null) return CaptureAppleOffset(GetVisibleMessageRange().First);
#elif WINDOWS
        if (messageList.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ListViewBase list
            && FindNativeScrollViewer(list) is { } scroll)
        {
            double offset = scroll.VerticalOffset;
            double? attempted = null;
            return () =>
            {
                list.UpdateLayout();
                double target = Math.Min(offset, scroll.ScrollableHeight);
                if (Math.Abs(scroll.VerticalOffset - target) < 1 || attempted == scroll.VerticalOffset) return true;
                attempted = scroll.VerticalOffset;
                scroll.ChangeView(null, target, null, true);
                return false;
            };
        }
#endif
        return null;
    }

    int FindMessageIndex(ChatMessageViewModel anchor)
    {
        // History insertion and pending-message replacement can both move the anchor.
        for (int i = 0; i < Messages.Count; i++)
            if (IsSameMessage(Messages[i], anchor)) return i;
        return -1;
    }

    static bool IsSameMessage(ChatMessageViewModel message, ChatMessageViewModel anchor) =>
        ReferenceEquals(message, anchor)
        || (anchor.PendingId is { } pendingId && message.PendingId == pendingId)
        || (anchor.MessageId is { } messageId && message.MessageId == messageId && message.SenderAccountId == anchor.SenderAccountId);
}
