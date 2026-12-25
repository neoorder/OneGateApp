using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;
using NeoOrder.OneGate.Controls.Views.Validation;
using NeoOrder.OneGate.Properties;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace NeoOrder.OneGate.Controls.Views;

[ContentProperty(nameof(Validators))]
public partial class ValidationMessage : Label
{
    public static readonly BindableProperty TargetProperty = BindableProperty.Create(nameof(Target), typeof(object), typeof(ValidationMessage), null, propertyChanged: OnTargetChanged);

    Func<object?>? GetValidatableValue;
    Required? requiredError;

    public string? Title { get; set; }
    public object? Target { get => (object?)GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
    public ObservableCollection<Validator> Validators { get; } = [];

    public ValidationMessage()
    {
        IsVisible = false;
        FontSize = 12;
        this.SetAppThemeColor(TextColorProperty, (AppThemeColor)Application.Current!.Resources["Danger"]);
        Validators.CollectionChanged += Validators_CollectionChanged;
    }

    static void OnTargetChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ValidationMessage _this = (ValidationMessage)bindable;
        if (oldValue is Entry oldEntry)
        {
            oldEntry.Completed -= _this.OnCompleted;
            oldEntry.TextChanged -= _this.OnTextChanged;
        }
        if (oldValue is Editor oldEditor)
        {
            oldEditor.Completed -= _this.OnCompleted;
            oldEditor.TextChanged -= _this.OnTextChanged;
        }
        if (_this.requiredError is not null) _this.ClearError();

        switch (_this.Target)
        {
            case CheckBox checkBox:
                _this.GetValidatableValue = () => checkBox.IsChecked;
                checkBox.CheckedChanged += (_, _) => _this.Validate();
                break;
            case CheckBoxWithLabel checkBox:
                _this.GetValidatableValue = () => checkBox.IsChecked;
                checkBox.CheckedChanged += (_, _) => _this.Validate();
                break;
            case Editor editor:
                _this.GetValidatableValue = () => editor.Text;
                editor.Completed += _this.OnCompleted;
                editor.TextChanged += _this.OnTextChanged;
                break;
            case Entry entry:
                _this.GetValidatableValue = () => entry.Text;
                entry.Completed += _this.OnCompleted;
                entry.TextChanged += _this.OnTextChanged;
                break;
            case Picker picker:
                _this.GetValidatableValue = () => picker.SelectedItem;
                picker.SelectedIndexChanged += (_, _) => _this.Validate();
                break;
            default:
                _this.GetValidatableValue = () => _this.Target;
                if (_this.IsVisible) _this.Validate();
                break;
        }
    }

    void OnCompleted(object? sender, EventArgs e) => Validate();

    void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        // Leave custom rules and manually set errors alone while the user types.
        if (requiredError?.Check(e.NewTextValue) == true) ClearError();
    }

    void ClearError()
    {
        requiredError = null;
        IsVisible = false;
    }

    void Validators_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (var item in e.OldItems)
                RemoveLogicalChild((Validator)item);
        if (e.NewItems != null)
            foreach (var item in e.NewItems)
                AddLogicalChild((Validator)item);
    }

    public bool Validate()
    {
        if (IsEnabled)
        {
            object? value = GetValidatableValue?.Invoke();
            foreach (var validator in Validators)
            {
                if (validator.IsEnabled && !validator.Check(value))
                {
                    SetError(validator.GetErrorMessage(Title));
                    if (Target is Entry or Editor) requiredError = validator as Required;
                    return false;
                }
            }
        }
        ClearError();
        return true;
    }

    public void SetError(string? message)
    {
        requiredError = null;
        Text = message ?? Strings.UnknownError;
        IsVisible = true;
    }
}
