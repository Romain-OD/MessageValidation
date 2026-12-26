# MessageValidation.Mcp sample

Run the MCP server over stdio:

```bash
dotnet run --project examples/MessageValidation.Mcp.Sample
```

The `create_order` tool uses strict validation and returns a structured `isError: true`
response when its arguments are invalid. The `search_catalog` tool runs in audit mode:
invalid queries are logged to stderr and the tool still executes. The tool schemas include
the supported DataAnnotations constraints; unknown argument properties are rejected by
default.
