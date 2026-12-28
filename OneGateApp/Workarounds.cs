namespace NeoOrder.OneGate;

static class Workarounds
{
#if WINDOWS
    // This fixed the issue where the Picker's Title would not be shown as a placeholder on Windows.
    // By setting the PlaceholderText of the native control to the Title of the Picker, we ensure that it behaves as expected on Windows.
    // We can remove this workaround once the issue is resolved in .NET MAUI.
    // See https://github.com/dotnet/maui/pull/33007
    public static void FixPickerHandler()
    {
        Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping(nameof(Picker.Title), (handler, view) =>
        {
            if (handler.PlatformView is not null && view is Picker picker && !string.IsNullOrWhiteSpace(picker.Title))
            {
                handler.PlatformView.PlaceholderText = picker.Title;
                picker.Title = null;
            }
        });
    }

    // MAUI applies the inactive title opacity to both the label and its wrapper on Windows.
    public static void FixTitleBarOpacity()
    {
        Microsoft.Maui.Handlers.LabelHandler.Mapper.ModifyMapping(nameof(Label.Opacity), (handler, label, update) =>
        {
            if (label is Label { Parent.Parent: TitleBar })
                Microsoft.Maui.Handlers.ViewHandler.MapOpacity(handler, label);
            else
                update?.Invoke(handler, label);
        });
    }

    public static void FixToolbar()
    {
        // Keep the names for assistive technology without displacing the page title in a narrow window.
        Microsoft.Maui.Handlers.ToolbarHandler.Mapper.AppendToMapping(nameof(Toolbar.ToolbarItems), (handler, _) =>
        {
            if (handler.PlatformView is not Microsoft.UI.Xaml.Controls.CommandBar bar) return;
            foreach (var button in bar.PrimaryCommands.OfType<Microsoft.UI.Xaml.Controls.AppBarButton>())
            {
                if (button.DataContext is not ToolbarItem { IconImageSource: not null, Parent: Pages.DAppDetailsPage or Pages.LaunchDAppPage }) continue;
                button.LabelPosition = Microsoft.UI.Xaml.Controls.CommandBarLabelPosition.Collapsed;
                button.Width = 44;
            }
        });

        // MAUI sets the text color of primary toolbar buttons only when it creates them.
        Microsoft.Maui.Handlers.ToolbarHandler.Mapper.AppendToMapping(nameof(Toolbar.BarTextColor), (handler, view) =>
        {
            if (view is Toolbar toolbar && toolbar.ToolbarItems?.Any(item =>
                item.Order != ToolbarItemOrder.Secondary && !string.IsNullOrEmpty(item.Text)) == true)
                handler.UpdateValue(nameof(Toolbar.ToolbarItems));
        });
    }
#endif
}
