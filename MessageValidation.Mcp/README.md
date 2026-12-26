# MessageValidation.Mcp

Validate MCP tool arguments before the tool executes:

```csharp
using MessageValidation;
using MessageValidation.Mcp;
using ModelContextProtocol.Server;

services.AddScoped<IMessageValidator<CreateOrderArguments>, CreateOrderValidator>();
services.Configure<McpServerOptions>(options => options.ScopeRequests = true);
services.AddMcpServer()
    .WithTools<OrderTools>()
    .WithMessageValidation(options => options.MapTool<CreateOrderArguments>("create_order"));
```

Tool names are matched exactly and case-sensitively. Mapped tools require an
`IMessageValidator<T>` in dependency injection; missing registrations fail
closed. Unmapped tools pass through unchanged. Invalid arguments produce an MCP
tool error and the tool handler is not called. Argument objects are deserialized
using `JsonSerializerDefaults.Web` by default; pass `JsonSerializerOptions` to
`MapTool` to customize this. Map `JsonDocument` to validate the raw JSON object
instead. The document is valid only for the duration of `ValidateAsync`.
Omitted arguments are treated as an empty object.

The filter uses the MCP request's service provider. Enable MCP request scopes
(`McpServerOptions.ScopeRequests`) when validators or their dependencies are
scoped. Validator implementations must be safe for their configured DI lifetime.
