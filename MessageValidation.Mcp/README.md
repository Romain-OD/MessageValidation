# MessageValidation.Mcp

Validate MCP tool arguments before handlers execute, optionally validate tool
responses, and advertise supported argument constraints in `tools/list`.

## Quick start

Install the package:

```bash
dotnet add package MessageValidation.Mcp
```

Register validators, map tool names to their argument types, then configure the
MCP tools and transport:

```csharp
using MessageValidation;
using MessageValidation.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

var services = new ServiceCollection();
services.AddSingleton<IMessageValidator<GreetingArguments>, GreetingValidator>();

services.AddMessageValidationMcp(options =>
    options.MapTool<GreetingArguments>("greet"))
    .WithTools([
        McpServerTool.Create((string name) => $"Hello, {name}!", new() { Name = "greet" })
    ])
    .WithStdioServerTransport();

await using var provider = services.BuildServiceProvider();
await provider.GetRequiredService<McpServer>().RunAsync();

public sealed class GreetingArguments
{
    [System.ComponentModel.DataAnnotations.Required]
    public string Name { get; set; } = "";
}

public sealed class GreetingValidator : IMessageValidator<GreetingArguments>
{
    public Task<MessageValidationResult> ValidateAsync(
        GreetingArguments message, CancellationToken ct = default) =>
        Task.FromResult(string.IsNullOrWhiteSpace(message.Name)
            ? MessageValidationResult.Failure([new(nameof(message.Name), "Name is required.")])
            : MessageValidationResult.Success());
}
```

`AddMessageValidationMcp` on `IServiceCollection` creates the MCP server builder;
the overload on `IMcpServerBuilder` adds validation to an existing builder.
`WithMessageValidation` remains available for direct filter registration.

## Inbound validation

Tool names match exactly and case-sensitively. Mapped tools require an
`IMessageValidator<T>` in dependency injection; missing registrations fail
closed. Unmapped tools pass through. Omitted arguments are treated as an empty
object. `JsonDocument` can be mapped to validate raw JSON, and remains valid only
for the duration of `ValidateAsync`.

`ValidationMode.Strict` is the default: invalid calls do not reach the handler
and return `isError: true` with a deterministic JSON payload:

```json
{
  "errors": [
    { "path": "quantity", "message": "Must be between 1 and 100." }
  ],
  "truncated": false
}
```

The payload contains validation messages only; exceptions and stack traces are
not serialized. Keep validator messages safe for clients. The global error
limit defaults to 5; set `McpValidationOptions.MaxErrorCount` or
`McpToolValidationOptions.MaxErrorCount` to adjust it.

`ValidationMode.Audit` emits a structured warning with the tool name and failed
field/rule identifiers, then executes the handler. Configure a global mode or
override it for an individual tool:

```csharp
services.AddMessageValidationMcp(options =>
{
    options.Mode = ValidationMode.Strict;
    options.MapTool<CreateOrderArguments>("create_order");
    options.MapTool<SearchArguments>(
        "search_catalog",
        configureTool: tool => tool.Mode = ValidationMode.Audit);
});
```

Audit logging uses the request service provider's `ILoggerFactory`. Enable MCP
request scopes when validators or their dependencies are scoped:

```csharp
services.Configure<McpServerOptions>(options => options.ScopeRequests = true);
```

Argument objects use `JsonSerializerDefaults.Web` by default; pass
`JsonSerializerOptions` to `MapTool` to customize serialization. Additional JSON
properties are rejected by default so runtime behavior matches
`additionalProperties: false`. Set `AllowAdditionalProperties = true` on the
tool options to permit them.

## Output validation

Register an optional response validator per tool:

```csharp
using ModelContextProtocol.Protocol;

services.AddSingleton<IMessageValidator<CallToolResult>, OrderResponseValidator>();

services.AddMessageValidationMcp(options =>
    options.MapToolResponse<CallToolResult>("create_order"));
```

The MCP response is serialized, deserialized as the configured response type,
then validated. With no response validator, tool results pass through
unchanged. Output failures use the same global/per-tool Strict or Audit mode and
error limit as inbound failures.

## `tools/list` schema

For mapped CLR argument objects, the list-tools filter enriches the existing
`inputSchema` using serializer property names and supported attributes:

| CLR metadata | JSON Schema |
|---|---|
| `[Required]`, `[JsonRequired]`, C# `required` | root `required` |
| `[MinLength]`, `[MaxLength]`, `[StringLength]` | `minLength`, `maxLength` (or `minItems`, `maxItems` for collections) |
| `[Range]` | `minimum`, `maximum` |
| `[RegularExpression]` | `pattern` |
| enum properties and `[EnumDataType]` | `enum` |
| mapped object arguments | `additionalProperties: false` by default |

Nested object schemas are enriched recursively. These attributes also need to
be enforced at runtime by the registered validator (for example,
`DataAnnotationsMessageValidator<T>` from `MessageValidation.DataAnnotations`).
Cross-field rules, tenant checks, idempotency, and other rules that cannot be
expressed in JSON Schema remain enforced during `tools/call`.

## Sample

Run the stdio server with two tools demonstrating strict and audit behavior:

```bash
dotnet run --project examples/MessageValidation.Mcp.Sample
```
