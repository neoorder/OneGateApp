using System.Globalization;

namespace NeoOrder.OneGate.Controls.Views;

public sealed partial class Badge : Border
{
    // Shell tabs use the same count property as the visual badge control.
    public static readonly BindableProperty CountProperty = BindableProperty.CreateAttached(
        nameof(Count), typeof(long), typeof(Badge), 0L, propertyChanged: OnCountChanged);

    // Runtime XAML paths cannot read attached properties; this binding also observes Count changes.
    public static BindingBase AttachedCountBinding => new Microsoft.Maui.Controls.Internals.TypedBinding<BindableObject, long>(
        source => (GetCount(source), true), null,
        [new Tuple<Func<BindableObject, object>, string>(source => source, CountProperty.PropertyName)]);

    // Reapplying a style class can keep reloading the Shell flyout row on Mac Catalyst.
    readonly Label label = new() { Style = (Style)Application.Current!.Resources["BadgeLabelStyle"] };

    public long Count
    {
        get => GetCount(this);
        set => SetCount(this, value);
    }

    public Badge()
    {
        Content = label;
        UpdateCount();
    }

    public static long GetCount(BindableObject target) => (long)target.GetValue(CountProperty);
    public static void SetCount(BindableObject target, long value) => target.SetValue(CountProperty, value);

    internal static string? FormatCount(long count) => count <= 0 ? null
        : count > 99 ? "99+" : count.ToString(CultureInfo.CurrentCulture);

    static void OnCountChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is Badge badge) badge.UpdateCount();
    }

    void UpdateCount()
    {
#if IOS || MACCATALYST
        string? previous = label.Text;
#endif
        label.Text = FormatCount(Count);
        IsVisible = Count > 0;
#if IOS || MACCATALYST
        // The Shell flyout can measure the row before UIKit receives the new text.
        if (BindingContext is BaseShellItem && previous is not null
            && label.Text is { } current && previous.Length != current.Length)
            InvalidateMeasure();
#endif
    }
}
