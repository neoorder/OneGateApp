using Neo;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract.Native;
using Neo.VM;
using NeoOrder.OneGate.Models.Intents;
using NeoOrder.OneGate.Services.RPC;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Nodes;

namespace NeoOrder.OneGate.Pages;

public partial class SendingPage : ContentPage, IQueryAttributable
{
    CancellationTokenSource? pollingCancellation;
    readonly RpcClient rpcClient;

    public required Transaction Transaction { get; set { field = value; OnPropertyChanged(null); } }
    public required TransactionIntent[] Intents { get; set { field = value; OnPropertyChanged(); } }
    public ulong? BlockTime { get; set { field = value; OnPropertyChanged(); } }
    public bool? Succeeded
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsConfirming));
            OnPropertyChanged(nameof(IsSucceeded));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(IsTimedOut));
        }
    }
    public bool TimedOut
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsConfirming));
            OnPropertyChanged(nameof(IsTimedOut));
        }
    }
    public bool IsConfirming => Succeeded is null && !TimedOut;
    public bool IsSucceeded => Succeeded == true;
    public bool IsFailed => Succeeded == false;
    public bool IsTimedOut => Succeeded is null && TimedOut;

    public long Fee => (Transaction?.SystemFee + Transaction?.NetworkFee) ?? 0;
    public BigDecimal DecimalFee => new((BigInteger)Fee, NativeContract.GAS.Decimals);
    public string DisplayFee => $"{DecimalFee} {NativeContract.GAS.Symbol}";
    public BigDecimal DecimalSystemFee => new((BigInteger)(Transaction?.SystemFee ?? 0), NativeContract.GAS.Decimals);
    public BigDecimal DecimalNetworkFee => new((BigInteger)(Transaction?.NetworkFee ?? 0), NativeContract.GAS.Decimals);
    public string FeeDetails => $"{DecimalSystemFee} (sys) + {DecimalNetworkFee} (net)";

    public SendingPage(RpcClient rpcClient)
    {
        this.rpcClient = rpcClient;
        InitializeComponent();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        Transaction = (Transaction)query["tx"];
        Intents = (TransactionIntent[])query["intents"];
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = QueryTransactionStatusAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        CancellationTokenSource? cancellation = pollingCancellation;
        pollingCancellation = null;
        cancellation?.Cancel();
    }

    async Task QueryTransactionStatusAsync()
    {
        if (pollingCancellation is not null || Succeeded.HasValue) return;

        using var cancellation = new CancellationTokenSource();
        pollingCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        try
        {
            TimedOut = false;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), token);
                bool? succeeded = await QueryExecutionSucceededAsync(token);
                token.ThrowIfCancellationRequested();
                if (!succeeded.HasValue) continue;
                Succeeded = succeeded;
                return;
            }
            TimedOut = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(pollingCancellation, cancellation))
                pollingCancellation = null;
        }
    }

    void OnRetry(object? sender, EventArgs e)
    {
        _ = QueryTransactionStatusAsync();
    }

    async Task<bool?> QueryExecutionSucceededAsync(CancellationToken token)
    {
        try
        {
            if (BlockTime is null)
            {
                JsonObject? tx = await rpcClient.RpcSendAsync<JsonObject>("getrawtransaction", [Transaction.Hash, true], token);
                token.ThrowIfCancellationRequested();
                if (tx?["blocktime"]?.GetValue<ulong>() is not { } time
                    || time > (ulong)DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) return null;
                BlockTime = time;
            }

            // Block inclusion alone does not tell us whether execution succeeded.
            JsonObject? log = await rpcClient.RpcSendAsync<JsonObject>("getapplicationlog", [Transaction.Hash], token);
            if (log?["executions"] is not JsonArray { Count: > 0 } executions) return null;
            return executions[0]?["vmstate"]?.GetValue<string>() switch
            {
                nameof(VMState.HALT) => true,
                nameof(VMState.FAULT) => false,
                _ => null
            };
        }
        catch (Exception ex)
        {
            // A failed status read leaves the broadcast transaction pending.
            token.ThrowIfCancellationRequested();
            Debug.WriteLine(ex);
            return null;
        }
    }
}
