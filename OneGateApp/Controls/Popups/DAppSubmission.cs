using CommunityToolkit.Maui.Alerts;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Net;
using System.Net.Http.Headers;

namespace NeoOrder.OneGate.Controls.Popups;

static class DAppSubmission
{
    public static async Task<bool> SubmitAsync<T>(HttpClient client, string path, T request, string submitted, string failed)
    {
        HttpStatusCode status;
        string message;
        try
        {
            using var response = await client.PostAsJsonAsync(path, request, SharedOptions.JsonSerializerOptions);
            status = response.StatusCode;
            message = status switch
            {
                HttpStatusCode.NoContent => submitted,
                HttpStatusCode.TooManyRequests => RetryMessage(response.Headers.RetryAfter),
                _ => failed
            };
        }
        catch
        {
            await Toast.Show(failed);
            return false;
        }

        await Toast.Show(message);
        return status == HttpStatusCode.NoContent;
    }

    static string RetryMessage(RetryConditionHeaderValue? retry)
    {
        var delay = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow;
        if (delay is not { TotalSeconds: > 0 }) return Strings.SubmissionRetryLater;
        long seconds = (long)Math.Ceiling(delay.Value.TotalSeconds);
        string duration = $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
        return string.Format(Strings.SubmissionRetryAfter, duration);
    }
}
