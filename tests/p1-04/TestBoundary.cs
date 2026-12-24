// Standalone service tests retain the actual protocol and service. Only the
// platform storage, discovery, UI dispatch and navigation edges are fake.
namespace NeoOrder.OneGate.Services.RemoteDebug
{
    sealed class MdnsRemoteDebuggerDiscovery : IAsyncDisposable
    {
        public event Action<string, string, int>? RemoteDebuggerDiscovered { add { } remove { } }
        public Task StartAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

namespace NeoOrder.OneGate.Pages
{
    static class Commands
    {
        public static Task LaunchDAppUrlAsync(Uri url) => BoundaryHooks.Launch!(url);
    }
    public class LaunchDAppPage : Services.RemoteDebug.IRemoteDebugSessionHost
    {
        public Task<System.Text.Json.Nodes.JsonObject> GetRemoteStatusAsync() => Task.FromResult(new System.Text.Json.Nodes.JsonObject());
        public Task<System.Text.Json.Nodes.JsonNode?> EvaluateRemoteAsync(string expression) => Task.FromResult<System.Text.Json.Nodes.JsonNode?>(null);
        public Task<byte[]> CaptureRemoteScreenshotAsync() => Task.FromResult(Array.Empty<byte>());
        public Task ReloadRemoteAsync(bool ignoreCache) => Task.CompletedTask;
        public Task StopRemoteAsync() { BoundaryHooks.OnHostStopped?.Invoke(); return Task.CompletedTask; }
    }
}

namespace NeoOrder.OneGate
{
    static class BoundaryHooks
    {
        public static Func<Uri, Task>? Launch;
        public static Action? OnHostStopped;
    }
    static class MainThread
    {
        public static Task InvokeOnMainThreadAsync(Func<Task> action) => action();
    }
    sealed class SecureStorage
    {
        public static SecureStorage Default { get; } = new();
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public AsyncLocal<bool> FailWrites { get; } = new();
        public Task SetAsync(string key, string value) => FailWrites.Value
            ? Task.FromException(new IOException("Storage unavailable")) : Task.CompletedTask;
    }
    static class DeviceInfo
    {
        public static string Name => "Regression harness";
        public static string Platform => "Test";
    }
}
