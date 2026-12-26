using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MessageValidation.Mcp;

internal static class McpInputSchemaEnricher
{
    public static JsonElement Enrich(
        JsonElement inputSchema,
        Type argumentType,
        JsonSerializerOptions serializerOptions,
        bool allowAdditionalProperties)
    {
        var schema = JsonNode.Parse(inputSchema.GetRawText())?.AsObject()
            ?? throw new InvalidOperationException("The MCP tool input schema must be a JSON object.");
        EnrichObject(schema, argumentType, serializerOptions, allowAdditionalProperties);
        return JsonSerializer.SerializeToElement(schema);
    }

    private static bool EnrichObject(
        JsonObject schema,
        Type type,
        JsonSerializerOptions serializerOptions,
        bool allowAdditionalProperties)
    {
        var properties = schema["properties"] as JsonObject;
        if (properties is null)
            return false;

        var members = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetIndexParameters().Length == 0)
            .Where(property => property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always)
            .Select(property => (Property: property, Name: GetJsonName(property, serializerOptions)))
            .ToArray();
        var matchingMembers = members.Where(member => properties.ContainsKey(member.Name)).ToArray();

        if (matchingMembers.Length == 0)
        {
            foreach (var nestedSchema in properties.Select(property => property.Value).OfType<JsonObject>())
            {
                if (EnrichObject(nestedSchema, type, serializerOptions, allowAdditionalProperties))
                    return true;
            }

            return false;
        }

        schema["additionalProperties"] = allowAdditionalProperties;
        var required = (schema["required"] as JsonArray)?.Select(value => value?.GetValue<string>())
            .Where(value => value is not null)
            .Cast<string>()
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

        foreach (var (property, name) in matchingMembers)
        {
            if (IsRequired(property))
                required.Add(name);

            if (properties[name] is not JsonObject propertySchema)
                continue;

            EnrichProperty(propertySchema, property, serializerOptions, allowAdditionalProperties);
        }

        if (required.Count > 0)
            schema["required"] = new JsonArray(required.Order(StringComparer.Ordinal)
                .Select(value => (JsonNode?)JsonValue.Create(value))
                .ToArray());

        return true;
    }

    private static void EnrichProperty(
        JsonObject schema,
        PropertyInfo property,
        JsonSerializerOptions serializerOptions,
        bool allowAdditionalProperties)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

        if (type.IsEnum)
            AddEnum(schema, type, serializerOptions);

        var enumDataType = property.GetCustomAttribute<EnumDataTypeAttribute>();
        if (enumDataType is not null)
            AddEnum(schema, enumDataType.EnumType, serializerOptions);

        if (property.GetCustomAttribute<MinLengthAttribute>() is { } minLength)
        {
            if (type == typeof(string))
                schema["minLength"] = minLength.Length;
            else
                schema["minItems"] = minLength.Length;
        }

        if (property.GetCustomAttribute<MaxLengthAttribute>() is { } maxLength)
        {
            if (type == typeof(string))
                schema["maxLength"] = maxLength.Length;
            else
                schema["maxItems"] = maxLength.Length;
        }

        if (property.GetCustomAttribute<StringLengthAttribute>() is { } stringLength)
        {
            schema["maxLength"] = stringLength.MaximumLength;
            if (stringLength.MinimumLength > 0)
                schema["minLength"] = stringLength.MinimumLength;
        }

        if (property.GetCustomAttribute<RangeAttribute>() is { } range)
        {
            if (TryNumber(range.Minimum, out var minimum))
                schema["minimum"] = minimum;
            if (TryNumber(range.Maximum, out var maximum))
                schema["maximum"] = maximum;
        }

        if (property.GetCustomAttribute<RegularExpressionAttribute>() is { } pattern)
            schema["pattern"] = pattern.Pattern;

        if (type.IsArray && schema["items"] is JsonObject arrayItemSchema)
        {
            EnrichValueType(arrayItemSchema, type.GetElementType()!, serializerOptions, allowAdditionalProperties);
        }
        else if (type != typeof(string) && type.GetInterfaces()
                     .Append(type)
                     .FirstOrDefault(candidate => candidate.IsGenericType &&
                         candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>)) is { } enumerable)
        {
            if (schema["items"] is JsonObject itemSchema)
                EnrichValueType(itemSchema, enumerable.GetGenericArguments()[0], serializerOptions, allowAdditionalProperties);
        }
        else if (IsObject(type))
        {
            EnrichObject(schema, type, serializerOptions, allowAdditionalProperties);
        }
    }

    private static void EnrichValueType(
        JsonObject schema,
        Type type,
        JsonSerializerOptions serializerOptions,
        bool allowAdditionalProperties)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum)
            AddEnum(schema, type, serializerOptions);
        else if (IsObject(type))
            EnrichObject(schema, type, serializerOptions, allowAdditionalProperties);
    }

    private static void AddEnum(JsonObject schema, Type enumType, JsonSerializerOptions serializerOptions)
    {
        var values = Enum.GetValues(enumType).Cast<object>()
            .Select(value => JsonSerializer.SerializeToNode(value, enumType, serializerOptions))
            .ToArray();
        if (values.Length == 0)
            return;

        schema["type"] = values[0]?.GetValueKind() == JsonValueKind.String ? "string" : "integer";
        schema["enum"] = new JsonArray(values);
    }

    private static bool IsRequired(PropertyInfo property) =>
        property.IsDefined(typeof(RequiredAttribute)) ||
        property.IsDefined(typeof(JsonRequiredAttribute)) ||
        property.IsDefined(typeof(RequiredMemberAttribute));

    private static string GetJsonName(PropertyInfo property, JsonSerializerOptions serializerOptions) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ??
        serializerOptions.PropertyNamingPolicy?.ConvertName(property.Name) ??
        property.Name;

    private static bool IsObject(Type type) =>
        type.IsClass &&
        type != typeof(string) &&
        type != typeof(JsonDocument) &&
        !typeof(System.Collections.IDictionary).IsAssignableFrom(type) &&
        !typeof(System.Collections.IEnumerable).IsAssignableFrom(type);

    private static bool TryNumber(object value, out decimal number) =>
        decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Number,
            CultureInfo.InvariantCulture, out number);
}
