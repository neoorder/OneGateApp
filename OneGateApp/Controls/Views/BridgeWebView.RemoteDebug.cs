using NeoOrder.OneGate.Services.RemoteDebug;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NeoOrder.OneGate.Controls.Views;

public partial class BridgeWebView
{
    const string RemoteEvaluationResultMethod = "remoteDebug.evaluationResult";
    static readonly TimeSpan RemoteEvaluationTimeout = TimeSpan.FromSeconds(45);
    readonly Dictionary<string, TaskCompletionSource<JsonObject>> remoteEvaluations = new(StringComparer.Ordinal);

    internal void EnableRemoteEvaluation()
    {
        RegisterSystemCallHandler(RemoteEvaluationResultMethod, ReceiveRemoteEvaluationResultAsync);
        Navigating += (_, e) =>
        {
            if (!e.Cancel) CancelRemoteEvaluations();
        };
    }

    internal Task<JsonNode?> EvaluateRemoteExpressionAsync(string expression)
        => MainThread.InvokeOnMainThreadAsync(async () =>
        {
            string id = Guid.NewGuid().ToString("N");
            TaskCompletionSource<JsonObject> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            remoteEvaluations.Add(id, completion);
            try
            {
                string script = $$"""
                    (() => {
                        const complete = result => window.{{SystemCallInvokeFunctionName}}("{{RemoteEvaluationResultMethod}}", ["{{id}}", result]);
                        (async () => {
                            try {
                                const value = await (
                    {{expression}}
                                );
                                await complete({ value: value ?? null });
                            } catch (error) {
                                await complete({ error: String(error) });
                            }
                        })().catch(() => {});
                        return true;
                    })()
                    """;
                if (await EvaluateJavaScriptAsync(script) != "true")
                    throw new RemoteDebugCommandException("EVALUATION_FAILED", "The WebView could not run the JavaScript expression.");

                JsonObject result = await completion.Task.WaitAsync(RemoteEvaluationTimeout);
                if (result["error"] is JsonValue error && error.TryGetValue(out string? message))
                    throw new RemoteDebugCommandException("EVALUATION_FAILED", message);
                return result["value"]?.DeepClone();
            }
            catch (TimeoutException)
            {
                throw new RemoteDebugCommandException("EVALUATION_TIMEOUT", "The JavaScript expression did not return a result.");
            }
            catch (OperationCanceledException)
            {
                throw new RemoteDebugCommandException("EVALUATION_CANCELLED", "The DApp navigated away or closed before the expression completed.");
            }
            finally
            {
                remoteEvaluations.Remove(id);
            }
        });

    Task<JsonNode?> ReceiveRemoteEvaluationResultAsync(JsonArray? args)
    {
        if (args is { Count: 2 } && args[0]?.GetValueKind() == JsonValueKind.String && args[1] is JsonObject result &&
            remoteEvaluations.TryGetValue(args[0]!.GetValue<string>(), out var completion))
            completion.TrySetResult(result);
        return Task.FromResult<JsonNode?>(null);
    }

    internal void CancelRemoteEvaluations()
    {
        foreach (var completion in remoteEvaluations.Values)
            completion.TrySetCanceled();
    }
}
