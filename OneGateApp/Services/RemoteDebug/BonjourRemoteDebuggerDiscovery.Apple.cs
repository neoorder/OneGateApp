#if IOS || MACCATALYST
using CoreFoundation;
using Foundation;
using Network;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using UIKit;

namespace NeoOrder.OneGate.Services.RemoteDebug;

sealed class BonjourRemoteDebuggerDiscovery(Func<bool> needsEndpoint) : IAsyncDisposable
{
    const string ServiceType = "_onegate-debug._tcp";
    // DNS-SD symbols are available through libSystem.
    const string DnsServiceLibrary = "__Internal";
    static readonly TimeSpan ResolveInterval = TimeSpan.FromSeconds(3);
    static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(2);

    readonly CancellationTokenSource cancellation = new();
    readonly Dictionary<Service, string> debuggerIds = [];
    NWBrowser? browser;
    NSObject? activationObserver;
    Task? resolveLoop;
    bool browserReady;

    public event Action<string, string, int>? RemoteDebuggerDiscovered;

    public Task StartAsync() => MainThread.InvokeOnMainThreadAsync(() =>
    {
        if (resolveLoop is not null) return;
        activationObserver = NSNotificationCenter.DefaultCenter.AddObserver(
            UIScene.DidActivateNotification, _ => StartBrowser());
        if (UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active)
            StartBrowser();
        resolveLoop = ResolveLoopAsync(cancellation.Token);
    });

    void StartBrowser()
    {
        if (browser is not null || cancellation.IsCancellationRequested) return;
        using NWBrowserDescriptor descriptor = NWBrowserDescriptor.CreateBonjourService(ServiceType, "local.");
        descriptor.IncludeTxtRecord = true;
        NWBrowser candidate = new(descriptor);
        browser = candidate;
        candidate.SetDispatchQueue(DispatchQueue.MainQueue);
        candidate.IndividualChangesDelegate = OnBrowseChanged;
        candidate.SetStateChangesHandler((state, _) =>
        {
            if (!ReferenceEquals(browser, candidate)) return;
            browserReady = state == NWBrowserState.Ready;
            if (state == NWBrowserState.Failed) StopBrowser();
        });
        candidate.Start();
    }

    void OnBrowseChanged(NWBrowseResult? previous, NWBrowseResult? current)
    {
        if (GetService(previous) is Service previousService)
            debuggerIds.Remove(previousService);
        if (current is null || GetService(current) is not Service service) return;
        using NWTxtRecord? record = current.TxtRecord;
        string? debuggerId = null;
        record?.GetValue("debuggerId", (_, _, value) => debuggerId = Encoding.UTF8.GetString(value));
        if (!string.IsNullOrWhiteSpace(debuggerId))
            debuggerIds[service] = debuggerId;
    }

    static Service? GetService(NWBrowseResult? result)
    {
        if (result is null) return null;
        using NWEndpoint endpoint = result.EndPoint;
        if (endpoint.Type != NWEndpointType.BonjourService ||
            endpoint.BonjourServiceName is not string name ||
            endpoint.BonjourServiceType is not string type ||
            endpoint.BonjourServiceDomain is not string domain)
            return null;
        return new(name, type, domain);
    }

    async Task ResolveLoopAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(ResolveInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                await MainThread.InvokeOnMainThreadAsync(() => ResolveAvailableAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    async Task ResolveAvailableAsync(CancellationToken cancellationToken)
    {
        if (!browserReady || !needsEndpoint()) return;
        foreach (var (service, debuggerId) in debuggerIds.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!browserReady || !needsEndpoint()) return;
            if (await ResolveAsync(service, cancellationToken) is (string host, int port) &&
                browserReady && needsEndpoint() && debuggerIds.GetValueOrDefault(service) == debuggerId)
                RemoteDebuggerDiscovered?.Invoke(debuggerId, host, port);
        }
    }

    static async Task<(string Host, int Port)?> ResolveAsync(Service service, CancellationToken cancellationToken)
    {
        TaskCompletionSource<(string Host, int Port)?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GCHandle context = GCHandle.Alloc(completion);
        IntPtr resolver = IntPtr.Zero;
        try
        {
            if (BeginResolve(service, GCHandle.ToIntPtr(context), out resolver) != 0)
            {
                resolver = IntPtr.Zero;
                return null;
            }
            if (DNSServiceSetDispatchQueue(resolver, DispatchQueue.MainQueue.Handle) != 0) return null;
            return await completion.Task.WaitAsync(ResolveTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            if (resolver != IntPtr.Zero)
                await MainThread.InvokeOnMainThreadAsync(() => DNSServiceRefDeallocate(resolver));
            context.Free();
        }
    }

    static unsafe int BeginResolve(Service service, IntPtr context, out IntPtr resolver) =>
        DNSServiceResolve(out resolver, 0, 0, service.Name, service.Type, service.Domain, &OnResolved, context);

    [UnmanagedCallersOnly]
    static void OnResolved(IntPtr resolver, uint flags, uint interfaceIndex, int error, IntPtr fullName,
        IntPtr hostTarget, ushort networkPort, ushort txtLength, IntPtr txtRecord, IntPtr context)
    {
        var completion = (TaskCompletionSource<(string Host, int Port)?>)GCHandle.FromIntPtr(context).Target!;
        string? host = error == 0 ? Marshal.PtrToStringUTF8(hostTarget) : null;
        int port = (ushort)IPAddress.NetworkToHostOrder((short)networkPort);
        completion.TrySetResult(string.IsNullOrWhiteSpace(host) || port == 0 ? null : (host, port));
    }

    void StopBrowser()
    {
        NWBrowser? previous = browser;
        browser = null;
        browserReady = false;
        debuggerIds.Clear();
        if (previous is null) return;
        previous.IndividualChangesDelegate = null;
        previous.Cancel();
        previous.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            cancellation.Cancel();
            if (activationObserver is not null)
            {
                NSNotificationCenter.DefaultCenter.RemoveObserver(activationObserver);
                activationObserver.Dispose();
                activationObserver = null;
            }
            StopBrowser();
        });
        if (resolveLoop is not null) await resolveLoop;
        cancellation.Dispose();
    }

    readonly record struct Service(string Name, string Type, string Domain);

    [DllImport(DnsServiceLibrary)]
    static extern unsafe int DNSServiceResolve(out IntPtr resolver, uint flags, uint interfaceIndex,
        string name, string type, string domain,
        delegate* unmanaged<IntPtr, uint, uint, int, IntPtr, IntPtr, ushort, ushort, IntPtr, IntPtr, void> callback,
        IntPtr context);

    [DllImport(DnsServiceLibrary)]
    static extern int DNSServiceSetDispatchQueue(IntPtr resolver, IntPtr queue);

    [DllImport(DnsServiceLibrary)]
    static extern void DNSServiceRefDeallocate(IntPtr resolver);
}
#endif
