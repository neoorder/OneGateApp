#if IOS || MACCATALYST
using Microsoft.Maui.Platform;
#endif

namespace NeoOrder.OneGate.Controls.Views;

public sealed class ChatMessageList : CollectionView
{
#if ANDROID
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        // A reply can resize the list while an insert animation is running. Its completion
        // can then recycle a temporarily detached row and crash RecyclerView.
        if (Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView list)
            list.SetItemAnimator(null);
    }
#elif IOS || MACCATALYST
    // The MAUI handler exposes the controller's root view, which can wrap the collection.
    internal UIKit.UICollectionView? NativeList =>
        (Handler?.PlatformView as UIKit.UIView)?.FindDescendantView<UIKit.UICollectionView>();
#endif
}
