using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Controls.Views.Validation;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Properties;
using System.Text.RegularExpressions;

namespace NeoOrder.OneGate.Controls.Popups;

public partial class DAppFeedbackPopup : MyPopup<bool>
{
    readonly HttpClient httpClient;

    public required DApp DApp { get; set { field = value; OnPropertyChanged(); } }
    public DAppFeedbackTypeOption[] Types { get; } =
    [
        new("Suggestion", Strings.FeedbackTypeSuggestion),
        new("Problem", Strings.FeedbackTypeProblem),
        new("Other", Strings.FeedbackTypeOther)
    ];
    public DAppFeedbackTypeOption? SelectedType { get; set { field = value; OnPropertyChanged(); } }
    public string? Message { get; set { field = value; OnPropertyChanged(); } }
    public string? Email { get; set { field = value; OnPropertyChanged(); } }

    public DAppFeedbackPopup(HttpClient httpClient)
    {
        this.httpClient = httpClient;
        InitializeComponent();
    }

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailAddressRegex();

    void OnValidateEmail(object? sender, CustomValidationEventArgs e)
    {
        string? email = (e.Value as string)?.Trim();
        if (!string.IsNullOrEmpty(email) && !EmailAddressRegex().IsMatch(email))
        {
            e.IsValid = false;
            e.ErrorMessage = Strings.InvalidEmailAddress;
        }
    }

    async void OnSubmit(object? sender, EventArgs e)
    {
        if (sender is not SpinnerButton button) return;
        using (button.EnterBusyState())
        {
            string? email = Email?.Trim();
            DAppFeedbackRequest request = new(
                SelectedType!.Type,
                Message!.Trim(),
                string.IsNullOrEmpty(email) ? null : email);
            if (await DAppSubmission.SubmitAsync(httpClient, $"/api/dapp/{DApp.Id}/feedback", request,
                Strings.FeedbackSubmitted, Strings.FeedbackFailed))
                await CloseAsync(true);
        }
    }

    async void OnCancel(object? sender, EventArgs e)
    {
        await CloseAsync(false);
    }
}

public sealed record DAppFeedbackTypeOption(string Type, string Text);

sealed record DAppFeedbackRequest(string Type, string Message, string? Email);
