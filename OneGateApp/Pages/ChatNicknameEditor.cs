using Meshline.Models;
using Meshline.Models.Client;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services.Messaging;

namespace NeoOrder.OneGate.Pages;

static class ChatNicknameEditor
{
    public static async Task EditAsync(Page page, MessagingService messaging, string accountId, CancellationToken cancellationToken)
    {
        bool IsCurrent() => !cancellationToken.IsCancellationRequested && messaging.IsEnabled
            && messaging.AccountId == accountId && ReferenceEquals(Shell.Current?.CurrentPage, page);

        try
        {
            var state = await messaging.GetChatProfileUpdateStateAsync(accountId, cancellationToken);
            if (!IsCurrent()) return;
            var pending = state.PendingUpdate?.Nickname ?? default;
            string initial = (pending.IsDeleted ? "" : pending.IsSpecified ? pending.Value : messaging.ChatNickname) ?? "";
            string? value = await page.DisplayPromptAsync(Strings.ChatMyNickname, Strings.ChatNicknameHint,
                Strings.OK, Strings.Cancel, initialValue: initial);
            if (value is null || !IsCurrent()) return;
            value = value.Trim();
            if (value == initial)
            {
                if ((pending.IsDeleted || pending.IsSpecified) && state.Status is ProfileUpdateStatus.Failed or ProfileUpdateStatus.WaitingToRetry)
                    await messaging.RetryChatProfileUpdateAsync(accountId, cancellationToken);
                return;
            }

            await messaging.UpdateChatProfileAsync(accountId, new ProfileUpdate
            {
                Nickname = value.Length == 0 ? FieldUpdate<string>.Delete : value
            }, cancellationToken);
        }
        catch (Exception) when (!IsCurrent()) { }
        catch (ArgumentException ex)
        {
            string error = ex.ParamName == nameof(ProfileUpdate.Nickname) ? Strings.ChatNicknameTooLong : Strings.ChatProfileInvalid;
            await page.DisplayAlertAsync(Strings.ChatMyNickname, error, Strings.OK);
        }
        catch (Exception)
        {
            await page.DisplayAlertAsync(Strings.ChatMyNickname, Strings.ChatSettingsSaveFailed, Strings.OK);
        }
    }
}
