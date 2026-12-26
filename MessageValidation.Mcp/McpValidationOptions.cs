using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace MessageValidation.Mcp;

/// <summary>Maps MCP tool names to argument types and their registered validators.</summary>
public sealed class McpValidationOptions
{
    internal Dictionary<string, Func<IServiceProvider, JsonDocument, CancellationToken, Task<MessageValidationResult>>> Mappings { get; } =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Maps a tool to an <see cref="IMessageValidator{TMessage}"/> registered in dependency injection.
    /// Use <see cref="JsonDocument"/> to validate the raw argument object.
    /// </summary>
    public McpValidationOptions MapTool<TArguments>(string toolName, JsonSerializerOptions? serializerOptions = null)
        where TArguments : class
    {
        ArgumentException.ThrowIfNullOrEmpty(toolName);
        var options = serializerOptions is null
            ? new JsonSerializerOptions(JsonSerializerDefaults.Web)
            : new JsonSerializerOptions(serializerOptions);

        Mappings.Add(toolName, async (services, document, ct) =>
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
        });
        return this;
    }
}
