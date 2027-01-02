namespace NeoOrder.OneGate;

static class Workarounds
{
#if WINDOWS
    // WinUI can keep text wrapped at an intermediate width while the Shell flyout changes layout.
    public static void FixEditorWrapping()
    {
        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping(nameof(FixEditorWrapping), static (handler, _) =>
        {
            handler.PlatformView.SizeChanged += static (sender, args) =>
            {
                if (args.PreviousSize.Width == args.NewSize.Width || args.NewSize.Width <= 0) return;
                var editor = (Microsoft.UI.Xaml.Controls.TextBox)sender;
                if (editor.TextWrapping != Microsoft.UI.Xaml.TextWrapping.Wrap) return;
                editor.TextWrapping = Microsoft.UI.Xaml.TextWrapping.NoWrap;
                editor.TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap;
            };
        });
    }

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
#endif
}
