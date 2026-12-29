using System.Collections;
using Microsoft.Maui.Layouts;

namespace NeoOrder.OneGate.Controls.Views;

public partial class SettingsView : ContentView
{
    public static readonly BindableProperty SettingsProperty = BindableProperty.Create(nameof(Settings), typeof(IEnumerable), typeof(SettingsView));

    public IEnumerable? Settings
    {
        get => (IEnumerable)GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    public bool IsGrouped { get; set { field = value; OnPropertyChanged(); } }

    public SettingsView()
    {
        InitializeComponent();
    }
}

// Keep short values at the trailing edge. Stack the pair when the translated
// text at the user's font size will not fit the available column.
sealed class SettingLabels : Layout, ILayoutManager
{
    const double ColumnSpacing = 10;
    const double RowSpacing = 2;

    protected override ILayoutManager CreateLayoutManager() => this;

    Size ILayoutManager.Measure(double widthConstraint, double heightConstraint)
    {
        var name = this[0].Measure(widthConstraint, double.PositiveInfinity);
        if (this[1].Visibility == Visibility.Collapsed) return name;
        var value = this[1].Measure(widthConstraint, double.PositiveInfinity);
        var width = name.Width + ColumnSpacing + value.Width;
        return width <= widthConstraint
            ? new Size(width, Math.Max(name.Height, value.Height))
            : new Size(Math.Max(name.Width, value.Width), name.Height + RowSpacing + value.Height);
    }

    Size ILayoutManager.ArrangeChildren(Rect bounds)
    {
        var name = this[0].DesiredSize;
        var value = this[1].DesiredSize;
        bool showValue = this[1].Visibility != Visibility.Collapsed;
        if (!showValue || name.Width + ColumnSpacing + value.Width <= bounds.Width)
        {
            this[0].Arrange(new Rect(bounds.Left, bounds.Top, name.Width, bounds.Height));
            if (showValue) this[1].Arrange(new Rect(bounds.Right - value.Width, bounds.Top, value.Width, bounds.Height));
        }
        else
        {
            this[0].Arrange(new Rect(bounds.Left, bounds.Top, name.Width, name.Height));
            this[1].Arrange(new Rect(bounds.Left, bounds.Top + name.Height + RowSpacing, value.Width, value.Height));
        }
        return bounds.Size;
    }
}
