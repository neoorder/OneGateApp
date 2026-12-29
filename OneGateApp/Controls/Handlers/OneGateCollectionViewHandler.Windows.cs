#if WINDOWS
using Microsoft.Maui.Controls.Handlers.Items;
using Microsoft.Maui.Controls.Platform;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Pages;
using NeoOrder.OneGate.Properties;
using Windows.System;
using NativeAutomation = Microsoft.UI.Xaml.Automation.AutomationProperties;
using NativeBinding = Microsoft.UI.Xaml.Data.Binding;

namespace NeoOrder.OneGate.Controls.Handlers;

static class OneGateCollectionViewHandler
{
    internal static void ConfigureHandlers(IMauiHandlersCollection handlers)
    {
        // MAUI 11.0.20 can dispose a queued keyboard focus request before it runs (dotnet/maui#40926).
        handlers.AddHandler<CollectionView, CollectionViewHandler>();
        CollectionViewHandler.Mapper.AppendToMapping(nameof(OneGateCollectionViewHandler), static (handler, _) =>
        {
            var list = handler.PlatformView;
            if (handler.VirtualView.BindingContext is ChatPage chat)
            {
                // Moving focus must not change the current conversation or preview a forward.
                list.SingleSelectionFollowsFocus = false;
                if (handler.VirtualView.ItemsSource == chat.Conversations)
                    list.Resources["ListViewItemSelectionIndicatorVisualEnabled"] = false;
            }

            list.ContainerContentChanging -= OnContainerContentChanging;
            list.ContainerContentChanging += OnContainerContentChanging;
            list.PreviewKeyDown -= OnPreviewKeyDown;
            list.PreviewKeyDown += OnPreviewKeyDown;
        });
    }

    static NativeBinding Bind(object source, string property, string? fallback = null) => new()
    {
        Source = source,
        Path = new Microsoft.UI.Xaml.PropertyPath(property),
        Mode = Microsoft.UI.Xaml.Data.BindingMode.OneWay,
        TargetNullValue = fallback
    };

    static void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.Item is not ItemTemplateContext row) return;
        var item = e.ItemContainer;
        if (e.InRecycleQueue)
        {
            if (row.Item is not (ContactViewModel or ChatMessageViewModel or ChatRequestViewModel or ChatForwardRecipient or BlockedChatContact)) return;
            item.ClearValue(NativeAutomation.NameProperty);
            item.ClearValue(NativeAutomation.HelpTextProperty);
            return;
        }

        // WinUI otherwise reads the template type for these rows. Names and send times can change in place.
        switch (row.Item)
        {
            case ContactViewModel contact:
                NativeAutomation.SetName(item, contact.DisplayName ?? Strings.ChatNoNickname);
                NativeAutomation.SetHelpText(item, contact.Address);
                break;
            case ChatRequestViewModel request:
                item.SetBinding(NativeAutomation.NameProperty, Bind(request, nameof(request.DisplayName), Strings.ChatNoNickname));
                NativeAutomation.SetHelpText(item, request.Address);
                break;
            case ChatForwardRecipient recipient:
                item.SetBinding(NativeAutomation.NameProperty, Bind(recipient, nameof(recipient.DisplayName), Strings.ChatNoNickname));
                NativeAutomation.SetHelpText(item, recipient.Address);
                break;
            case BlockedChatContact blocked:
                NativeAutomation.SetName(item, blocked.Title);
                NativeAutomation.SetHelpText(item, blocked.HasName ? blocked.Address : "");
                break;
            case ChatMessageViewModel message:
                NativeAutomation.SetName(item, message.StickerDescription ?? message.BubbleText);
                item.SetBinding(NativeAutomation.HelpTextProperty, Bind(message, nameof(message.CreatedAt)));
                break;
        }
    }

    static async void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Leave buttons inside a row, such as Copy, in charge of their own keys.
        if (e.Key is not (VirtualKey.Enter or VirtualKey.Space)
            || e.OriginalSource is not ListViewItem { Content: ItemTemplateContext { Container: CollectionView list } row }) return;

        switch (list.BindingContext, row.Item)
        {
            case (HomePage home, ChatConversationViewModel conversation) when list.ItemsSource == home.Conversations:
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) home.OpenConversationCommand.Execute(conversation);
                break;
            case (HomePage home, ContactViewModel contact) when list.ItemsSource == home.Contacts:
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) await home.OpenContactAsync(contact);
                break;
            case (ChatRequestsPage requests, ChatRequestViewModel request) when list.ItemsSource == requests.Requests:
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) await requests.OpenRequestAsync(request);
                break;
            case (ChatPage chat, ChatSearchResult result) when list.ItemsSource == chat.MessageSearchResults:
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) chat.OpenSearchResultCommand.Execute(result);
                break;
            case (ChatPage chat, ChatConversationViewModel conversation) when list.ItemsSource == chat.Conversations:
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) chat.OpenConversationCommand.Execute(conversation);
                break;
        }
    }
}
#endif
