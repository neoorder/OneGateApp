using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Controls;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services.Reporting;
using System.Diagnostics;

namespace NeoOrder.OneGate.Pages;

public partial class AccountReportPage : ContentPage, IQueryAttributable
{
    readonly AccountReportClient reports;
    string? reportedAccount;
    AccountReportReason? reason;
    CancellationTokenSource? lifetime;
    bool submitted;

    public AccountReportPage(AccountReportClient reports)
    {
        this.reports = reports;
        InitializeComponent();
        BindingContext = this;
    }

    public string? Address => reportedAccount is { } account ? account[(account.LastIndexOf(':') + 1)..] : null;
    public string[] Reasons { get; } = [Strings.ReportReasonSpam, Strings.ReportReasonHarassment, Strings.ReportReasonScam, Strings.ReportReasonOther];
    public bool IsReportBusy { get; private set; }
    public bool CanEdit => reportedAccount is not null && !IsReportBusy && !submitted;
    public bool CanSubmit => CanEdit && reason.HasValue;
    public string? ErrorText { get; private set; }
    public bool HasError => ErrorText is not null;

    void IQueryAttributable.ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("report", out object? value) || value is not string account || account == reportedAccount) return;
        reportedAccount = account;
        OnPropertyChanged(nameof(Address));
        NotifyFormState();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (lifetime is not null) return;
        lifetime = new();
        SetState(false);
    }

    protected override void OnDisappearing()
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        base.OnDisappearing();
    }

    void OnReasonChanged(object? sender, EventArgs e)
    {
        reason = sender is Picker { SelectedIndex: >= 0 } picker && picker.SelectedIndex < Reasons.Length
            ? (AccountReportReason)picker.SelectedIndex : null;
        OnPropertyChanged(nameof(CanSubmit));
    }

    async void OnSubmitClicked(object? sender, EventArgs e)
    {
        if (!CanSubmit || lifetime is not { } pageLifetime || reportedAccount is not { } account || reason is not { } selectedReason
            || !emailValidation.Validate()) return;
        string email = emailEntry.Text!.Trim();
        var token = pageLifetime.Token;
        ErrorText = null;
        SetState(true);
        try
        {
            await reports.SubmitAsync(account, selectedReason, email, messageEditor.Text, token);
            submitted = true;
            if (token.IsCancellationRequested || Shell.Current is not { } shell || shell.CurrentPage != this) return;
            try { await shell.GoToAsync(".."); }
            finally { await Toast.Show(Strings.ReportSubmitted); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (submitted)
                Debug.WriteLine($"[Report] Could not finish the report page: {ex.GetType().Name}.");
            else if (!token.IsCancellationRequested)
                ErrorText = Strings.ReportAccountFailed;
        }
        finally { if (!token.IsCancellationRequested) SetState(false); }
    }

    void SetState(bool busy)
    {
        IsReportBusy = busy;
        OnPropertyChanged(nameof(IsReportBusy));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        NotifyFormState();
    }

    void NotifyFormState()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanSubmit));
    }
}
