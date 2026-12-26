using NeoOrder.OneGate.Services;
using Plugin.Maui.ScreenSecurity;

namespace NeoOrder.OneGate.Pages;

public partial class VerifyMnemonicPage : ContentPage
{
    readonly IServiceProvider serviceProvider;
    readonly IScreenSecurity screenSecurity;
    readonly List<Button> selectedWords = [];

    public bool ShowSkip { get; set { field = value; OnPropertyChanged(); } }

    public VerifyMnemonicPage(IServiceProvider serviceProvider, IScreenSecurity screenSecurity)
    {
        this.serviceProvider = serviceProvider;
        this.screenSecurity = screenSecurity;
        InitializeComponent();
    }

#if !MACCATALYST
    protected override void OnAppearing()
    {
        base.OnAppearing();
        ScreenSecurityCoordinator.Enter(screenSecurity);
    }

    protected override void OnDisappearing()
    {
        ScreenSecurityCoordinator.Exit(screenSecurity);
        base.OnDisappearing();
    }
#endif

    void Word_Clicked(object? sender, EventArgs e)
    {
        if (sender is not Button button) return;
        if (selectedWords.Remove(button))
        {
            button.Opacity = 1.0;
        }
        else
        {
            selectedWords.Add(button);
            button.Opacity = 0.1;
        }
        editorMnemonic.Text = string.Join(" ", selectedWords.Select(word => word.Text));
    }

    void OnKonamiCodeEntered(object? sender, EventArgs e)
    {
        ShowSkip = true;
    }

    async void OnSubmitted(object? sender, EventArgs e)
    {
        Page page = serviceProvider.GetServiceOrCreateInstance<CreatePasswordPage>();
        page.BindingContext = BindingContext;
        await Navigation.PushAsync(page);
    }
}
