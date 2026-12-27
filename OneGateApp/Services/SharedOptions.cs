using Neo.Persistence;
using Neo.Persistence.Providers;
using NeoOrder.OneGate.Services.RPC.Converters;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeoOrder.OneGate.Services;

static class SharedOptions
{
    public const string OneGateDomain = "onegate.space";
    public const string ContactEmail = "contact@neoorder.org";
    public const string MeshlineRegistryHash = "0x5979ba79431672a38a18a32cdc48fd7317818b70";
    public static readonly Uri DAppSubmissionUri = new("https://github.com/neoorder/OneGateApp/issues/new?template=dapp_submission.yml");
    public static readonly string DbPath = Path.Combine(FileSystem.AppDataDirectory, "settings.db3");
    public static readonly string CacheDbPath = Path.Combine(FileSystem.CacheDirectory, "cache.db3");
    public static readonly string WalletPath = Path.Combine(FileSystem.AppDataDirectory, "wallet.json");
    public static readonly Uri RpcServerUri = new("https://n3seed1.ngd.network:10332");
    // Neo 3.11.3 looks up missing signers as deployed contracts in Wallet.Sign.
    public static readonly StoreCache SigningSnapshot = new(new MemoryStore());
    public static readonly JsonSerializerOptions JsonSerializerOptions = new(JsonSerializerOptions.Web)
    {
        Converters =
        {
            new BigIntegerConverter(),
            new ContractParameterConverter(),
            new ContractParametersContextConverter(),
            new ContractStateConverter(),
            new ECPointConverter(),
            new JsonStringEnumConverter(),
            new LongConverter(),
            new MethodTokenConverter(),
            new NefFileConverter(),
            new SignerConverter(),
            new StackItemConverter(),
            new TransactionAttributeConverter(),
            new UInt160Converter(),
            new UInt256Converter(),
            new UlongConverter()
        },
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };
}
