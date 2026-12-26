using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace MessageValidation.Mcp;

/// <summary>Configures inbound MCP tool argument validation.</summary>
public static class McpServerBuilderExtensions
{
    /// <summary>
    /// Adds a tools/call filter. Unmapped tools pass through; mapped tools require a registered validator.
    /// </summary>
    public static IMcpServerBuilder WithMessageValidation(
        this IMcpServerBuilder builder, Action<McpValidationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new McpValidationOptions();
        configure(options);
        var mappings = new Dictionary<string, Func<IServiceProvider, JsonDocument, CancellationToken, Task<MessageValidationResult>>>(
            options.Mappings, StringComparer.Ordinal);

        return builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, ct) =>
        {
            if (!mappings.TryGetValue(request.Params.Name, out var validate))
                return await next(request, ct).ConfigureAwait(false);

            var services = request.Services ?? throw new InvalidOperationException("Request services are required for tool validation.");
            using var document = JsonSerializer.SerializeToDocument(request.Params.Arguments ?? new Dictionary<string, JsonElement>());
            MessageValidationResult result;
            try
            {
                result = await validate(services, document, ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Error("Invalid tool arguments.");
            }

            if (!result.IsValid)
                return Error(string.Join("\n", result.Errors.Select(error =>
                    string.IsNullOrEmpty(error.PropertyName) ? error.ErrorMessage : $"{error.PropertyName}: {error.ErrorMessage}")));

            return await next(request, ct).ConfigureAwait(false);
        }));
    }

    private static CallToolResult Error(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }]
    };
}
