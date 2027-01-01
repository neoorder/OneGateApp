using NeoOrder.OneGate.Controls.Views;
using NeoOrder.OneGate.Controls.Views.Validation;
using NeoOrder.OneGate.Data;
using NeoOrder.OneGate.Properties;

namespace NeoOrder.OneGate.Controls.Popups;

public partial class DAppReportPopup : MyPopup<bool>
{
    readonly HttpClient httpClient;

    public required DApp DApp { get; set { field = value; OnPropertyChanged(); } }
    public DAppReportReasonOption[] Reasons { get; } =
    [
        new("Scam", Strings.ReportReasonScam),
        new("Malware", Strings.ReportReasonMalware),
        new("IllegalContent", Strings.ReportReasonIllegalContent),
        new("InappropriateContent", Strings.ReportReasonInappropriateContent),
        new("Copyright", Strings.ReportReasonCopyright),
        new("Other", Strings.ReportReasonOther)
    ];
    public DAppReportReasonOption? SelectedReason { get; set { field = value; OnPropertyChanged(); } }
    public string? Email { get; set { field = value; OnPropertyChanged(); } }
    public string? Message { get; set { field = value; OnPropertyChanged(); } }

    public DAppReportPopup(HttpClient httpClient)
    {
        this.httpClient = httpClient;
        InitializeComponent();
    }

    void OnValidateMessage(object? sender, CustomValidationEventArgs e)
    {
        if (e.Value is string message && message.Length > 512)
            e.IsValid = false;
    }

    async void OnSubmit(object? sender, EventArgs e)
    {
        if (sender is not SpinnerButton button) return;
        using (button.EnterBusyState())
        {
            DAppReportRequest request = new(
                SelectedReason!.Reason,
                Email!.Trim(),
                string.IsNullOrWhiteSpace(Message) ? null : Message.Trim());
            if (await DAppSubmission.SubmitAsync(httpClient, $"/api/dapp/{DApp.Id}/report", request,
                Strings.ReportSubmitted, Strings.ReportFailed))
                await CloseAsync(true);
        }
    }

    async void OnCancel(object? sender, EventArgs e)
    {
        await CloseAsync(false);
    }
}

public sealed record DAppReportReasonOption(string Reason, string Text);

sealed record DAppReportRequest(string Reason, string Email, string? Message);
