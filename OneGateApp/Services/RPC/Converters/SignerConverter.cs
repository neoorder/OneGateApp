using Neo.Json;
using Neo.Network.P2P.Payloads;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeoOrder.OneGate.Services.RPC.Converters;

class SignerConverter : JsonConverter<Signer>
{
    public override Signer? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        using var doc = JsonDocument.ParseValue(ref reader);
        if (JToken.Parse(doc.RootElement.GetRawText()) is not JObject json || json["account"] is null || json["scopes"] is null)
            throw new JsonException("Expected a signer with account and scopes.");
        // NEP-21 uses camel case, while Neo RPC and Signer.FromJson use lowercase.
        if (json["allowedContracts"] is { } contracts)
            json.Properties.Add("allowedcontracts", contracts);
        if (json["allowedGroups"] is { } groups)
            json.Properties.Add("allowedgroups", groups);
        return Signer.FromJson(json);
    }

    public override void Write(Utf8JsonWriter writer, Signer value, JsonSerializerOptions options)
    {
        writer.WriteRawValue(value.ToJson().ToString());
    }
}
