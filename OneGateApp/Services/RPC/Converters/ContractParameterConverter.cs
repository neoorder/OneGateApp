using Neo.Json;
using Neo.SmartContract;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeoOrder.OneGate.Services.RPC.Converters;

class ContractParameterConverter : JsonConverter<ContractParameter>
{
    public override ContractParameter? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        using var doc = JsonDocument.ParseValue(ref reader);
        if (JToken.Parse(doc.RootElement.GetRawText()) is not JObject input || input["type"] is null)
            throw new JsonException("Expected a contract parameter with a type.");
        return ContractParameter.FromJson(input);
    }

    public override void Write(Utf8JsonWriter writer, ContractParameter value, JsonSerializerOptions options)
    {
        writer.WriteRawValue(value.ToJson().ToString());
    }
}
