#if IOS || MACCATALYST
using Microsoft.Maui.Platform;
#endif

namespace NeoOrder.OneGate.Controls.Views;

public sealed class ChatMessageList : CollectionView
{
#if IOS || MACCATALYST
    // The MAUI handler exposes the controller's root view, which can wrap the collection.
    internal UIKit.UICollectionView? NativeList =>
        (Handler?.PlatformView as UIKit.UIView)?.FindDescendantView<UIKit.UICollectionView>();
#endif
}
