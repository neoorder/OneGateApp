using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;

namespace NeoOrder.OneGate.Controls.Handlers;

public static class ConversationFilter
{
    // The first binding must also apply the colors for an unfiltered list.
    public static readonly BindableProperty IsActiveProperty = BindableProperty.CreateAttached(
        "IsActive", typeof(bool?), typeof(ConversationFilter), null, propertyChanged: OnIsActiveChanged);

    public static bool? GetIsActive(Button button) => (bool?)button.GetValue(IsActiveProperty);
    public static void SetIsActive(Button button, bool? value) => button.SetValue(IsActiveProperty, value);

    static void OnIsActiveChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        if (bindable is not Button button) return;
        bool active = newValue is true;
        var panel = OperatingSystem.IsWindows() ? "ConversationFilterPanel" : "Panel";
        var stroke = OperatingSystem.IsWindows() ? "ConversationFilterStroke" : "Stroke";
        AppThemeColor ThemeColor(string name) => (AppThemeColor)Application.Current!.Resources[name];

        button.SetAppThemeColor(Button.TextColorProperty, ThemeColor(active ? "Brand" : "Primary"));
        button.SetAppThemeColor(Button.BackgroundColorProperty, ThemeColor(active ? "BrandMuted" : panel));
        button.SetAppThemeColor(Button.BorderColorProperty, ThemeColor(active ? "Brand" : stroke));
    }
}
