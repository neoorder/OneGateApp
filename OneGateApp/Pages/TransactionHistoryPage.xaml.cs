using Neo;
using Neo.SmartContract.Native;
using Neo.Wallets;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Properties;
using NeoOrder.OneGate.Services;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Windows.Input;

namespace NeoOrder.OneGate.Pages;

public partial class TransactionHistoryPage : ContentPage
{
    const int DisplayLimit = 50;
    readonly IWalletProvider walletProvider;
    readonly ProtocolSettings protocolSettings;
    readonly TransactionHistoryDataSource transactionHistoryDataSource;
    bool hasLoaded;

    public IReadOnlyList<TransactionHistoryItem> Transactions { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsEmpty)); } } = [];
    public bool IsLoading { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsEmpty)); } }
    public bool IsRefreshing { get; set { field = value; OnPropertyChanged(); } }
    public bool HasLoadError { get; set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsEmpty)); } }
    public bool IsEmpty => hasLoaded && !IsLoading && !HasLoadError && Transactions.Count == 0;
    public ICommand RefreshCommand { get; }

    public TransactionHistoryPage(IWalletProvider walletProvider, ProtocolSettings protocolSettings, TransactionHistoryDataSource transactionHistoryDataSource)
    {
        this.walletProvider = walletProvider;
        this.protocolSettings = protocolSettings;
        this.transactionHistoryDataSource = transactionHistoryDataSource;
        RefreshCommand = new Command(async () => await LoadTransactionsAsync(true), () => !IsLoading);
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!hasLoaded)
            _ = LoadTransactionsAsync(false);
    }

    async Task LoadTransactionsAsync(bool isRefresh)
    {
        if (IsLoading) return;
        IsLoading = true;
        IsRefreshing = isRefresh;
        HasLoadError = false;
        ((Command)RefreshCommand).ChangeCanExecute();
        try
        {
            WalletAccount account = walletProvider.GetWallet()!.GetDefaultAccount()!;
            string address = account.ScriptHash.ToAddress(protocolSettings.AddressVersion);
            IReadOnlyList<TransactionHistoryItem>? accountTransactions = await LoadAccountTransactionsAsync(
                account.ScriptHash,
                address,
                isRefresh,
                partialTransactions => Transactions = partialTransactions);
            if (accountTransactions is null)
            {
                HasLoadError = true;
                return;
            }
            Transactions = accountTransactions;
            hasLoaded = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            HasLoadError = true;
        }
        finally
        {
            IsLoading = false;
            IsRefreshing = false;
            ((Command)RefreshCommand).ChangeCanExecute();
        }
    }

    async Task<IReadOnlyList<TransactionHistoryItem>?> LoadAccountTransactionsAsync(
        UInt160 scriptHash,
        string address,
        bool forceRefresh,
        Action<IReadOnlyList<TransactionHistoryItem>> publishPartial)
    {
        TransactionHistoryDataSource.RequestSet requests = transactionHistoryDataSource.GetRequests(scriptHash.ToString(), address, forceRefresh);
        Task<IReadOnlyList<RawAccountTransaction>?> ParseTransfersAsync(Task<JsonArray?> source) =>
            ParseHistoryAsync(source, result => EnumerateAccountTransfers(result, scriptHash, address));

        var signed = ParseHistoryAsync(requests.OneGateSigned, EnumerateAccountTransactions);
        var nep17 = ParseTransfersAsync(requests.OneGateNep17);
        var nep11 = ParseTransfersAsync(requests.OneGateNep11);
        var transactions = ParseHistoryAsync(requests.N3IndexTransactions, EnumerateAccountTransactions);
        var transfers = ParseTransfersAsync(requests.N3IndexTransfers);
        var pendingTasks = new List<Task<IReadOnlyList<RawAccountTransaction>?>>
        {
            signed, nep17, nep11, transactions, transfers
        };
        var accumulatedTransactions = new List<RawAccountTransaction>();
        IReadOnlyList<TransactionHistoryItem>? items = null;

        while (pendingTasks.Count > 0)
        {
            Task<IReadOnlyList<RawAccountTransaction>?> completedTask = await Task.WhenAny(pendingTasks);
            pendingTasks.Remove(completedTask);
            IReadOnlyList<RawAccountTransaction>? completedTransactions = await completedTask;
            if (completedTransactions is not { Count: > 0 })
                continue;

            accumulatedTransactions.AddRange(completedTransactions);
            items = CreateTransactionItems(accumulatedTransactions);
            if (items.Count > 0) publishPartial(items);
        }

        if (items is { Count: > 0 }) return items;
        // An empty response for just one kind of activity cannot rule out the others.
        // Keep the previous rows and offer a retry when coverage is incomplete.
        bool checkedTransactions = await signed is not null || await transactions is not null;
        bool checkedTransfers = await transfers is not null || (await nep17 is not null && await nep11 is not null);
        return checkedTransactions && checkedTransfers ? [] : null;
    }

    static async Task<IReadOnlyList<RawAccountTransaction>?> ParseHistoryAsync(
        Task<JsonArray?> source,
        Func<JsonArray, IEnumerable<RawAccountTransaction>> parser)
    {
        JsonArray? transactions = await source;
        if (transactions is null) return null;
        var rows = parser(transactions).ToArray();
        return transactions.Count > 0 && rows.Length == 0 ? null : rows;
    }

    static IReadOnlyList<TransactionHistoryItem> CreateTransactionItems(IEnumerable<RawAccountTransaction> rawTransactions)
    {
        var transactions = new Dictionary<string, RawAccountTransaction>(StringComparer.OrdinalIgnoreCase);
        foreach (RawAccountTransaction transaction in rawTransactions)
        {
            if (IsZeroTransactionHash(transaction.Hash))
                continue;

            // Indexers can return the same transaction with or without the hex prefix.
            string key = transaction.Hash.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? transaction.Hash[2..] : transaction.Hash;
            transactions[key] = transactions.TryGetValue(key, out RawAccountTransaction? existing)
                ? MergeTransactions(existing, transaction)
                : transaction;
        }

        return transactions.Values
            .OrderByDescending(p => p.Timestamp)
            .ThenByDescending(p => p.BlockIndex ?? 0)
            .Take(DisplayLimit)
            .Select(CreateTransactionItem)
            .ToArray();
    }

    static IEnumerable<RawAccountTransaction> EnumerateAccountTransactions(JsonArray transactions)
    {
        foreach (JsonNode? node in transactions)
        {
            if (node is not JsonObject transaction)
                continue;

            string? hash = ReadString(transaction, "hash", "txid");
            if (string.IsNullOrWhiteSpace(hash))
                continue;

            yield return new RawAccountTransaction
            {
                Hash = hash,
                Timestamp = ReadTimestamp(transaction, "block_time_ms", "blocktime", "timestamp"),
                BlockIndex = ReadUInt32(transaction, "blockIndex", "block_index"),
                Counterparty = ReadString(transaction, "sender", "sender_address") ?? "",
                NetworkFee = ReadInt64(transaction, "netfee", "net_fee"),
                SystemFee = ReadInt64(transaction, "sysfee", "sys_fee"),
                VmState = ReadString(transaction, "vmstate", "vm_state") ?? "",
                HasTransferDetails = false
            };
        }
    }

    IEnumerable<RawAccountTransaction> EnumerateAccountTransfers(JsonArray transfers, UInt160 scriptHash, string address)
    {
        foreach (JsonNode? node in transfers)
        {
            if (node is not JsonObject transfer)
                continue;

            string? hash = ReadString(transfer, "txid", "hash");
            if (string.IsNullOrWhiteSpace(hash) || IsZeroTransactionHash(hash))
                continue;

            string from = ReadString(transfer, "from", "from_address") ?? "";
            string to = ReadString(transfer, "to", "to_address") ?? "";
            string counterparty = IsAccountIdentifier(from, scriptHash, address) ? to : from;

            yield return new RawAccountTransaction
            {
                Hash = hash,
                Timestamp = ReadTimestamp(transfer, "timestamp_ms", "block_time_ms", "timestamp", "blocktime"),
                BlockIndex = ReadUInt32(transfer, "blockIndex", "block_index"),
                Counterparty = NormalizeAddress(counterparty),
                NetworkFee = ReadInt64(transfer, "netfee", "net_fee"),
                SystemFee = ReadInt64(transfer, "sysfee", "sys_fee"),
                VmState = ReadString(transfer, "vmstate", "vm_state") ?? "",
                HasTransferDetails = true
            };
        }
    }

    static RawAccountTransaction MergeTransactions(RawAccountTransaction existing, RawAccountTransaction candidate)
    {
        string counterparty = existing.HasTransferDetails
            ? existing.Counterparty
            : candidate.HasTransferDetails
                ? candidate.Counterparty
                : string.IsNullOrWhiteSpace(existing.Counterparty) ? candidate.Counterparty : existing.Counterparty;

        return new RawAccountTransaction
        {
            Hash = existing.Hash,
            Timestamp = Math.Max(existing.Timestamp, candidate.Timestamp),
            BlockIndex = existing.BlockIndex ?? candidate.BlockIndex,
            Counterparty = counterparty,
            NetworkFee = Math.Max(existing.NetworkFee, candidate.NetworkFee),
            SystemFee = Math.Max(existing.SystemFee, candidate.SystemFee),
            VmState = IsKnownVmState(existing.VmState) ? existing.VmState : candidate.VmState,
            HasTransferDetails = existing.HasTransferDetails || candidate.HasTransferDetails
        };
    }

    static TransactionHistoryItem CreateTransactionItem(RawAccountTransaction transaction)
    {
        string timeText = transaction.Timestamp > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(transaction.Timestamp).LocalDateTime.ToString("g", CultureInfo.CurrentCulture)
            : Strings.Time;
        BigInteger fee = (BigInteger)Math.Max(0, transaction.NetworkFee) + Math.Max(0, transaction.SystemFee);
        string? feeText = fee > 0
            ? $"{new BigDecimal(fee, NativeContract.GAS.Decimals)} {NativeContract.GAS.Symbol}"
            : null;
        string? stateText = transaction.VmState.ToUpperInvariant() switch
        {
            "HALT" => Strings.Success,
            "FAULT" => Strings.Failed,
            _ => null
        };

        return new TransactionHistoryItem
        {
            Title = feeText is null ? Strings.TransactionDetails : Strings.Fee,
            AmountText = feeText,
            DirectionText = stateText,
            CounterpartyText = string.IsNullOrWhiteSpace(transaction.Counterparty) ? null : transaction.Counterparty,
            TimeText = timeText,
            BlockText = transaction.BlockIndex is null ? null : $"#{transaction.BlockIndex}",
            TransactionHash = ShortHash(transaction.Hash)
        };
    }

    static string ShortHash(string value)
    {
        return value.Length <= 14 ? value : $"{value[..6]}...{value[^6..]}";
    }

    static bool IsZeroTransactionHash(string value)
    {
        string hash = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value;
        return hash.Length > 0 && hash.All(p => p == '0');
    }

    static bool IsKnownVmState(string value)
    {
        return value.Equals("HALT", StringComparison.OrdinalIgnoreCase)
            || value.Equals("FAULT", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsAccountIdentifier(string value, UInt160 scriptHash, string address)
    {
        return string.Equals(value, address, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, scriptHash.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    string NormalizeAddress(string value)
    {
        if (UInt160.TryParse(value, out UInt160? hash))
            return hash.ToAddress(protocolSettings.AddressVersion);
        return value;
    }

    static string? ReadString(JsonObject obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (obj[key] is JsonValue value)
                return ReadJsonScalar(value);
        }
        return null;
    }

    static long ReadTimestamp(JsonObject obj, params string[] keys)
    {
        // Ignore an unusable date before sorting and merging results from other sources.
        foreach (string key in keys)
        {
            long timestamp = ReadInt64(obj, key);
            if (timestamp > 0 && timestamp <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
                return timestamp;
        }
        return 0;
    }

    static long ReadInt64(JsonObject obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (obj[key] is JsonValue value && long.TryParse(ReadJsonScalar(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out long result))
                return result;
        }
        return 0;
    }

    static uint? ReadUInt32(JsonObject obj, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (obj[key] is JsonValue value && uint.TryParse(ReadJsonScalar(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint result))
                return result;
        }
        return null;
    }

    static string ReadJsonScalar(JsonValue value)
    {
        return value.TryGetValue(out string? text)
            ? text ?? string.Empty
            : value.ToString();
    }

    sealed class RawAccountTransaction
    {
        public required string Hash { get; init; }
        public required long Timestamp { get; init; }
        public uint? BlockIndex { get; init; }
        public required string Counterparty { get; init; }
        public required long NetworkFee { get; init; }
        public required long SystemFee { get; init; }
        public required string VmState { get; init; }
        public required bool HasTransferDetails { get; init; }
    }
}
