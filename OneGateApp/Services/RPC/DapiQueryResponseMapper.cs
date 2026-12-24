using Neo.Wallets;
using System.Text.Json.Nodes;

namespace NeoOrder.OneGate.Services.RPC;

/// <summary>
/// Adapts verbose Neo node responses to the NEP-21 query types without changing
/// the original response or the atomic units used by transaction fees.
/// </summary>
static class DapiQueryResponseMapper
{
    public static JsonObject MapBlock(JsonObject response, byte addressVersion)
    {
        JsonObject result = response?.DeepClone().AsObject() ?? throw new FormatException("Missing RPC result.");
        Rename(result, "previousblockhash", "previousBlockHash");
        Rename(result, "merkleroot", "merkleRoot");
        Rename(result, "nextblockhash", "nextBlockHash", optional: true);
        Rename(result, "nextconsensus", "nextConsensus");
        result["nextConsensus"] = result["nextConsensus"]!.GetValue<string>().ToScriptHash(addressVersion).ToString();

        JsonNode hash = Required(result, "hash");
        JsonNode time = Required(result, "time");
        JsonNode confirmations = Required(result, "confirmations");
        foreach (JsonNode? node in Required(result, "tx").AsArray())
        {
            JsonObject transaction = node?.AsObject() ?? throw new FormatException("Missing transaction.");
            MapTransactionInPlace(transaction, addressVersion);
            // Verbose getblock omits this metadata from its nested transactions.
            transaction["blockHash"] = hash.DeepClone();
            transaction["blockTime"] = time.DeepClone();
            transaction["confirmations"] = confirmations.DeepClone();
        }
        return result;
    }

    public static JsonObject MapTransaction(JsonObject response, byte addressVersion)
    {
        JsonObject result = response?.DeepClone().AsObject() ?? throw new FormatException("Missing RPC result.");
        MapTransactionInPlace(result, addressVersion);
        return result;
    }

    static void MapTransactionInPlace(JsonObject transaction, byte addressVersion)
    {
        // Neo RPC serializes these as atomic-unit integer strings, not GAS decimals.
        Rename(transaction, "sysfee", "systemFee");
        Rename(transaction, "netfee", "networkFee");
        Rename(transaction, "validuntilblock", "validUntilBlock");
        Rename(transaction, "blockhash", "blockHash", optional: true);
        Rename(transaction, "blocktime", "blockTime", optional: true);
        transaction["sender"] = Required(transaction, "sender").GetValue<string>().ToScriptHash(addressVersion).ToString();

        foreach (JsonNode? node in Required(transaction, "signers").AsArray())
        {
            JsonObject signer = node?.AsObject() ?? throw new FormatException("Missing signer.");
            Rename(signer, "allowedcontracts", "allowedContracts", optional: true);
            Rename(signer, "allowedgroups", "allowedGroups", optional: true);
        }
    }

    static JsonNode Required(JsonObject value, string name) =>
        value[name] ?? throw new FormatException($"Missing RPC field '{name}'.");

    static void Rename(JsonObject value, string oldName, string newName, bool optional = false)
    {
        if (!value.Remove(oldName, out JsonNode? node) || node is null)
        {
            if (optional) return;
            throw new FormatException($"Missing RPC field '{oldName}'.");
        }
        value[newName] = node;
    }
}
