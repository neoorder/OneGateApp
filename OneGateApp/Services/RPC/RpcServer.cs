using NeoOrder.OneGate.Models;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NeoOrder.OneGate.Services.RPC;

class RpcServer(object host)
{
    static readonly JsonSerializerOptions ParameterOptions = new(SharedOptions.JsonSerializerOptions)
    {
        RespectNullableAnnotations = true
    };

    readonly Dictionary<string, MethodInfo> handlers = host.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        .Select(p => (Method: p, Attribute: p.GetCustomAttribute<RpcMethodAttribute>()))
        .Where(p => p.Attribute != null)
        .Select(p => (p.Method, Name: p.Attribute!.Name ?? p.Method.Name))
        .ToDictionary(p => p.Name, p => p.Method, StringComparer.OrdinalIgnoreCase);

    public async Task<JsonObject> HandleRequestAsync(JsonObject request)
    {
        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0"
        };
        string method;
        JsonArray? args;
        try
        {
            response["id"] = request["id"]?.AsValue().DeepClone();
            method = request["method"]!.GetValue<string>();
            args = request["params"]?.AsArray();
        }
        catch
        {
            response.TryAdd("id", null);
            response["error"] = CreateError(10002, "Invalid request");
            return response;
        }
        try
        {
            response["result"] = await HandleRequestAsync(method, args);
        }
        catch (Exception ex)
        {
            response["error"] = CreateError(ex);
        }
        return response;
    }

    static JsonObject CreateError(int code, string message) => new()
    {
        ["code"] = code,
        ["message"] = message
    };

    static JsonObject CreateError(int code, string message, object? data)
    {
        var error = CreateError(code, message);
        error["data"] = JsonSerializer.SerializeToNode(data, SharedOptions.JsonSerializerOptions);
        return error;
    }

    static JsonObject CreateError(Exception exception) => exception switch
    {
        DapiException ex => CreateError(ex.Code, ex.Message, ex.Data),
        RpcException ex => CreateError(10008, ex.Message, new { ex.Code, ex.Message, ex.Data }),
        HttpRequestException ex => CreateError(10008, ex.Message),
        TimeoutException or OperationCanceledException { InnerException: TimeoutException } => CreateError(10005, "Operation timed out"),
        OperationCanceledException => CreateError(10006, "Operation cancelled"),
        _ => CreateError(10000, exception.Message)
    };

    private async Task<JsonNode?> HandleRequestAsync(string method, JsonArray? args)
    {
        if (!handlers.TryGetValue(method, out var handler))
            throw new DapiException(10001, "Method not found");
        ParameterInfo[] parameters = handler.GetParameters();
        if (args?.Count > parameters.Length)
            throw new DapiException(10002, "Invalid parameter count");

        object?[] arguments = new object?[parameters.Length];
        foreach (var parameter in parameters)
        {
            int index = parameter.Position;
            arguments[index] = ReadParameter(parameter, index < args?.Count ? args[index] : null);
        }
        object result = handler.Invoke(host, BindingFlags.DoNotWrapExceptions, null, arguments, null)!;
        if (result is Task task)
        {
            await task;
            result = ((dynamic)task).Result;
        }
        return JsonSerializer.SerializeToNode(result, result.GetType(), SharedOptions.JsonSerializerOptions)!;
    }

    static object? ReadParameter(ParameterInfo parameter, JsonNode? node)
    {
        object? value;
        try
        {
            value = node?.Deserialize(parameter.ParameterType, ParameterOptions);
        }
        // Neo's JSON readers can dereference missing fields inside nested parameters.
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or OverflowException
            or NotSupportedException or InvalidCastException or InvalidOperationException or NullReferenceException)
        {
            throw new DapiException(10002, $"Invalid parameter: {parameter.Name}");
        }
        if ((value is null && !parameter.IsOptional) || (value is object?[] items && Array.IndexOf(items, null) >= 0))
            throw new DapiException(10002, $"Invalid parameter: {parameter.Name}");
        return value;
    }
}
