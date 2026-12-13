using System.Text.Json;
using System.Text.Json.Serialization;

namespace Commute.Core.Contracts;

public static class ContractJson
{
    /// <summary>
    /// For every type in this namespace. Missing values are left out instead of written as null, because most
    /// optional fields in web/lib/schema.ts don't accept null.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
    };
}

/// <summary>Enums as text only: the default converter also accepts numbers, even ones without a name.</summary>
internal sealed class ContractEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(namingPolicy: null, allowIntegerValues: false)
    where TEnum : struct, Enum;
