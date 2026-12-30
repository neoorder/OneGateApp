using Meshline.Models.Client;
using NeoOrder.OneGate.Models;

namespace NeoOrder.OneGate.Services.Messaging;

public sealed record PendingChatMessage(Guid Id, string LocalAccountId, string Address, string Text, DateTimeOffset CreatedAt)
{
    public required string ContentType { get; init; }
    internal ChatMessageContent Content => new(Text, ContentType);
    public MessageRef? ReplyTo { get; init; }
    public MessageSendStatus? SendStatus { get; init; }
    public string? ErrorMessage { get; init; }
    public bool HasSubmissionStarted { get; init; }
    public bool IsSubmitting => SendStatus is null && ErrorMessage is null;
    public bool CanStartSubmission => IsSubmitting && !HasSubmissionStarted;
    internal bool CanRetry => SendStatus is null && ErrorMessage is not null;
    internal MessageSendState? SendErrorState => GetSendErrorState(SendStatus?.State, CanRetry);

    internal static MessageSendState? GetSendErrorState(MessageSendState? state, bool canRetry) =>
        canRetry ? MessageSendState.Failed : state is MessageSendState.Failed or MessageSendState.Canceled ? state : null;
}
