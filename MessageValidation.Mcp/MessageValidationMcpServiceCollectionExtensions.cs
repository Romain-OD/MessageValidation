using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace MessageValidation.Mcp;

/// <summary>Registers MCP server validation with dependency injection.</summary>
public static class MessageValidationMcpServiceCollectionExtensions
{
    /// <summary>
    /// Adds an MCP server configured with MessageValidation.
    /// Continue configuring tools and transport on the returned builder.
    /// </summary>
    public static IMcpServerBuilder AddMessageValidationMcp(
        this IServiceCollection services,
        Action<McpValidationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        return services.AddMcpServer().WithMessageValidation(configure);
    }

    /// <summary>Adds MessageValidation to an MCP server builder that is already configured.</summary>
    public static IMcpServerBuilder AddMessageValidationMcp(
        this IMcpServerBuilder builder,
        Action<McpValidationOptions> configure) =>
        builder.WithMessageValidation(configure);
}
