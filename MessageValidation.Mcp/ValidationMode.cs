namespace MessageValidation.Mcp;

/// <summary>Controls whether MCP validation failures block tool execution.</summary>
public enum ValidationMode
{
    /// <summary>Reject invalid calls. This is the default.</summary>
    Strict,

    /// <summary>Log invalid calls and continue executing the tool.</summary>
    Audit
}
