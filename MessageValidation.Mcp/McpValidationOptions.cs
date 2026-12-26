using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace MessageValidation.Mcp;

/// <summary>Maps MCP tool names to argument types and their registered validators.</summary>
public sealed class McpValidationOptions
{
    private ValidationMode _mode = ValidationMode.Strict;
    private int _maxErrorCount = 5;

    internal Dictionary<string, (Func<IServiceProvider, JsonDocument, CancellationToken, Task<MessageValidationResult>> Validate, McpToolValidationOptions ToolOptions)> Mappings { get; } =
        new(StringComparer.Ordinal);

    internal Dictionary<string, (Type ArgumentType, JsonSerializerOptions SerializerOptions, bool AllowAdditionalProperties)> SchemaMappings { get; } =
        new(StringComparer.Ordinal);

    internal Dictionary<string, (Func<IServiceProvider, CallToolResult, CancellationToken, Task<MessageValidationResult>> Validate, McpToolValidationOptions ToolOptions)> ResponseMappings { get; } =
        new(StringComparer.Ordinal);

    private Dictionary<string, McpToolValidationOptions> ToolOptions { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the behavior for validation failures. Defaults to <see cref="ValidationMode.Strict"/>.
    /// </summary>
    public ValidationMode Mode
    {
        get => _mode;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Unsupported validation mode.");
            _mode = value;
        }
    }

    /// <summary>
    /// Gets or sets the maximum number of validation errors returned to the caller.
    /// Tool-specific values configured with <see cref="McpToolValidationOptions.MaxErrorCount"/>
    /// override this value. Defaults to 5.
    /// </summary>
    public int MaxErrorCount
    {
        get => _maxErrorCount;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxErrorCount = value;
        }
    }

    /// <summary>
    /// Maps a tool to an <see cref="IMessageValidator{TMessage}"/> registered in dependency injection.
    /// Use <see cref="JsonDocument"/> to validate the raw argument object.
    /// </summary>
    public McpValidationOptions MapTool<TArguments>(
        string toolName,
        JsonSerializerOptions? serializerOptions = null,
        Action<McpToolValidationOptions>? configureTool = null)
        where TArguments : class
    {
        ArgumentException.ThrowIfNullOrEmpty(toolName);
        var toolOptions = ConfigureTool(toolName, configureTool);
        var options = serializerOptions is null
            ? new JsonSerializerOptions(JsonSerializerDefaults.Web)
            : new JsonSerializerOptions(serializerOptions);
        if (typeof(TArguments) != typeof(JsonDocument))
            options.UnmappedMemberHandling = toolOptions.AllowAdditionalProperties
                ? JsonUnmappedMemberHandling.Skip
                : JsonUnmappedMemberHandling.Disallow;

        Mappings.Add(toolName, (async (services, document, ct) =>
        {
            var validator = services.GetRequiredService<IMessageValidator<TArguments>>();
            TArguments arguments;
            try
            {
                arguments = typeof(TArguments) == typeof(JsonDocument)
                    ? (TArguments)(object)document
                    : document.RootElement.Deserialize<TArguments>(options)
                        ?? throw new JsonException("Tool arguments cannot be null.");
            }
            catch (JsonException)
            {
                return MessageValidationResult.Failure([new("", "Invalid tool arguments.")]);
            }

            return await validator.ValidateAsync(arguments, ct).ConfigureAwait(false);
        }, toolOptions));
        if (typeof(TArguments) != typeof(JsonDocument))
            SchemaMappings.Add(toolName, (typeof(TArguments), options, toolOptions.AllowAdditionalProperties));
        return this;
    }

    /// <summary>
    /// Maps a tool response to an <see cref="IMessageValidator{TMessage}"/> registered in dependency injection.
    /// The validator receives the response after it has been serialized and deserialized as
    /// <typeparamref name="TResponse"/>.
    /// </summary>
    public McpValidationOptions MapToolResponse<TResponse>(
        string toolName,
        JsonSerializerOptions? serializerOptions = null,
        Action<McpToolValidationOptions>? configureTool = null)
        where TResponse : class
    {
        ArgumentException.ThrowIfNullOrEmpty(toolName);
        var toolOptions = ConfigureTool(toolName, configureTool);
        var options = serializerOptions is null
            ? new JsonSerializerOptions(JsonSerializerDefaults.Web)
            : new JsonSerializerOptions(serializerOptions);

        ResponseMappings.Add(toolName, (async (services, response, ct) =>
        {
            var validator = services.GetRequiredService<IMessageValidator<TResponse>>();
            using var document = JsonSerializer.SerializeToDocument(response, options);
            TResponse value;
            try
            {
                value = typeof(TResponse) == typeof(JsonDocument)
                    ? (TResponse)(object)document
                    : document.RootElement.Deserialize<TResponse>(options)
                        ?? throw new JsonException("Tool response cannot be null.");
            }
            catch (JsonException)
            {
                return MessageValidationResult.Failure([new("", "Invalid tool response.")]);
            }

            return await validator.ValidateAsync(value, ct).ConfigureAwait(false);
        }, toolOptions));
        return this;
    }

    private McpToolValidationOptions ConfigureTool(
        string toolName,
        Action<McpToolValidationOptions>? configureTool)
    {
        if (!ToolOptions.TryGetValue(toolName, out var toolOptions))
        {
            toolOptions = new McpToolValidationOptions();
            ToolOptions.Add(toolName, toolOptions);
        }

        configureTool?.Invoke(toolOptions);
        if (SchemaMappings.TryGetValue(toolName, out var schemaMapping))
        {
            schemaMapping.SerializerOptions.UnmappedMemberHandling = toolOptions.AllowAdditionalProperties
                ? JsonUnmappedMemberHandling.Skip
                : JsonUnmappedMemberHandling.Disallow;
            SchemaMappings[toolName] = (
                schemaMapping.ArgumentType,
                schemaMapping.SerializerOptions,
                toolOptions.AllowAdditionalProperties);
        }

        return toolOptions;
    }
}

/// <summary>Configures validation behavior for one mapped MCP tool.</summary>
public sealed class McpToolValidationOptions
{
    private int? _maxErrorCount;
    private ValidationMode? _mode;

    /// <summary>
    /// Gets or sets the behavior for this tool. When unset, <see cref="McpValidationOptions.Mode"/> is used.
    /// </summary>
    public ValidationMode? Mode
    {
        get => _mode;
        set
        {
            if (value is { } mode)
            {
                if (!Enum.IsDefined(mode))
                    throw new ArgumentOutOfRangeException(nameof(value), "Unsupported validation mode.");
            }
            _mode = value;
        }
    }

    /// <summary>
    /// Gets or sets the maximum number of validation errors returned for this tool.
    /// When unset, <see cref="McpValidationOptions.MaxErrorCount"/> is used.
    /// </summary>
    public int? MaxErrorCount
    {
        get => _maxErrorCount;
        set
        {
            if (value is <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "The error count must be greater than zero.");
            _maxErrorCount = value;
        }
    }

    /// <summary>
    /// Gets or sets whether JSON properties not declared by the argument type are accepted.
    /// Defaults to <see langword="false"/> so runtime validation matches the advertised schema.
    /// </summary>
    public bool AllowAdditionalProperties { get; set; }
}
