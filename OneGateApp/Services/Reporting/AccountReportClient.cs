using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace NeoOrder.OneGate.Services.Reporting;

internal enum AccountReportReason { Spam, Harassment, Scam, Other }
internal sealed record AccountReportRequest(string Reason, string Email, string? Message);

public sealed class AccountReportClient(HttpClient httpClient)
{
    internal async Task SubmitAsync(string reportedAccount, AccountReportReason reason, string email, string? message,
        CancellationToken cancellationToken)
    {
        var request = new AccountReportRequest(reason.ToString(), email, string.IsNullOrWhiteSpace(message) ? null : message.Trim());
        using var response = await httpClient.PostAsJsonAsync($"api/account/{reportedAccount}/report", request,
            AccountReportJsonContext.Default.AccountReportRequest, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Metadata, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AccountReportRequest))]
internal partial class AccountReportJsonContext : JsonSerializerContext;
