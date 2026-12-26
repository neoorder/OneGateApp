using Neo.Wallets;
using System.Text.Json.Nodes;

namespace NeoOrder.OneGate.Services.RPC;

/// <summary>
/// Maps verbose Neo RPC responses to NEP-21 query results in place.
/// </summary>
static class DapiQueryResponseMapper
{
    public static JsonObject MapBlock(JsonObject block, byte addressVersion)
    {
        if (block is null) throw new FormatException("Missing RPC result.");
        Rename(block, "previousblockhash", "previousBlockHash");
        Rename(block, "merkleroot", "merkleRoot");
        Rename(block, "nextblockhash", "nextBlockHash", optional: true);
        Rename(block, "nextconsensus", "nextConsensus");
        block["nextConsensus"] = block["nextConsensus"]!.GetValue<string>().ToScriptHash(addressVersion).ToString();

        string hash = Required(block, "hash").GetValue<string>();
        ulong time = Required(block, "time").GetValue<ulong>();
        uint confirmations = Required(block, "confirmations").GetValue<uint>();
        foreach (JsonNode? node in Required(block, "tx").AsArray())
        {
            JsonObject transaction = node?.AsObject() ?? throw new FormatException("Missing transaction.");
            MapTransaction(transaction, addressVersion);
            // Verbose getblock omits this metadata from its nested transactions.
            transaction["blockHash"] = hash;
            transaction["blockTime"] = time;
            transaction["confirmations"] = confirmations;
        }
        return block;
    }

    public static JsonObject MapTransaction(JsonObject transaction, byte addressVersion)
    {
        if (transaction is null) throw new FormatException("Missing RPC result.");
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
        return transaction;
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
