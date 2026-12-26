using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MessageValidation.Mcp;

/// <summary>Configures MCP tool argument, response, and schema validation.</summary>
public static class McpServerBuilderExtensions
{
    /// <summary>
    /// Adds tools/list and tools/call filters. Unmapped tools pass through; mapped tools require a registered validator.
    /// </summary>
    public static IMcpServerBuilder WithMessageValidation(
        this IMcpServerBuilder builder, Action<McpValidationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new McpValidationOptions();
        configure(options);
        var mappings = options.Mappings.ToDictionary(
            item => item.Key,
            item => (item.Value.Validate, ToolOptions: Copy(item.Value.ToolOptions)),
            StringComparer.Ordinal);
        var responseMappings = options.ResponseMappings.ToDictionary(
            item => item.Key,
            item => (item.Value.Validate, ToolOptions: Copy(item.Value.ToolOptions)),
            StringComparer.Ordinal);
        var schemaMappings = new Dictionary<string, (Type ArgumentType, JsonSerializerOptions SerializerOptions, bool AllowAdditionalProperties)>(
            options.SchemaMappings, StringComparer.Ordinal);
        var maxErrorCount = options.MaxErrorCount;
        var mode = options.Mode;

        return builder.WithRequestFilters(filters =>
        {
            filters.AddListToolsFilter(next => async (request, ct) =>
            {
                var response = await next(request, ct).ConfigureAwait(false);
                foreach (var tool in response.Tools)
                {
                    if (schemaMappings.TryGetValue(tool.Name, out var mapping))
                    {
                        tool.InputSchema = McpInputSchemaEnricher.Enrich(
                            tool.InputSchema,
                            mapping.ArgumentType,
                            mapping.SerializerOptions,
                            mapping.AllowAdditionalProperties);
                    }
                }

                return response;
            });

            filters.AddCallToolFilter(next => async (request, ct) =>
            {
                if (!mappings.TryGetValue(request.Params.Name, out var mapping))
                    return await ValidateResponseAsync(request, next, responseMappings, maxErrorCount, mode, ct).ConfigureAwait(false);

                var services = request.Services ?? throw new InvalidOperationException("Request services are required for tool validation.");
                using var document = JsonSerializer.SerializeToDocument(request.Params.Arguments ?? new Dictionary<string, JsonElement>());
                var result = await mapping.Validate(services, document, ct).ConfigureAwait(false);

                if (!result.IsValid)
                {
                    if ((mapping.ToolOptions.Mode ?? mode) == ValidationMode.Audit)
                    {
                        LogAuditFailure(services, request.Params.Name, result);
                        return await ValidateResponseAsync(request, next, responseMappings, maxErrorCount, mode, ct).ConfigureAwait(false);
                    }

                    return Error(result, mapping.ToolOptions.MaxErrorCount ?? maxErrorCount);
                }

                return await ValidateResponseAsync(request, next, responseMappings, maxErrorCount, mode, ct).ConfigureAwait(false);
            });
        });
    }

    private static async ValueTask<CallToolResult> ValidateResponseAsync(
        RequestContext<CallToolRequestParams> request,
        McpRequestHandler<CallToolRequestParams, CallToolResult> next,
        IReadOnlyDictionary<string, (Func<IServiceProvider, CallToolResult, CancellationToken, Task<MessageValidationResult>> Validate, McpToolValidationOptions ToolOptions)> mappings,
        int maxErrorCount,
        ValidationMode mode,
        CancellationToken ct)
    {
        var response = await next(request, ct).ConfigureAwait(false);
        if (!mappings.TryGetValue(request.Params.Name, out var mapping))
            return response;

        var services = request.Services ?? throw new InvalidOperationException("Request services are required for tool validation.");
        var result = await mapping.Validate(services, response, ct).ConfigureAwait(false);
        if (result.IsValid)
            return response;

        if ((mapping.ToolOptions.Mode ?? mode) == ValidationMode.Audit)
        {
            LogAuditFailure(services, request.Params.Name, result);
            return response;
        }

        return Error(result, mapping.ToolOptions.MaxErrorCount ?? maxErrorCount);
    }

    private static McpToolValidationOptions Copy(McpToolValidationOptions options) => new()
    {
        Mode = options.Mode,
        MaxErrorCount = options.MaxErrorCount,
        AllowAdditionalProperties = options.AllowAdditionalProperties
    };

    private static void LogAuditFailure(IServiceProvider services, string toolName, MessageValidationResult result)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("MessageValidation.Mcp");
        var failedRules = result.Errors
            .Select(error => string.IsNullOrEmpty(error.PropertyName) ? "message" : error.PropertyName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        logger.LogWarning("MCP tool {ToolName} failed validation rules {FailedRules}.", toolName, failedRules);
    }

    private static CallToolResult Error(MessageValidationResult result, int maxErrorCount) => new()
    {
        IsError = true,
        Content =
        [
            new TextContentBlock
            {
                Text = JsonSerializer.Serialize(new
                {
                    errors = result.Errors.Take(maxErrorCount).Select(error => new
                    {
                        path = error.PropertyName,
                        message = error.ErrorMessage
                    }),
                    truncated = result.Errors.Count > maxErrorCount
                })
            }
        ]
    };
}
