using System.ComponentModel.DataAnnotations;
using MessageValidation;
using MessageValidation.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

var services = new ServiceCollection();
services.AddLogging(logging => logging.AddProvider(new SampleConsoleLoggerProvider()));
services.AddSingleton<IMessageValidator<CreateOrderArguments>, CreateOrderValidator>();
services.AddSingleton<IMessageValidator<SearchArguments>, SearchValidator>();

services.AddMessageValidationMcp(options =>
{
    options.MapTool<CreateOrderArguments>("create_order");
    options.MapTool<SearchArguments>(
        "search_catalog",
        configureTool: tool => tool.Mode = ValidationMode.Audit);
})
.WithTools(
[
    McpServerTool.Create(
        (string productId, int quantity) => $"Created order for {quantity} x {productId}.",
        new() { Name = "create_order", Description = "Create an order. Quantity must be between 1 and 100." }),
    McpServerTool.Create(
        (string query) => $"Search results for '{query}'.",
        new() { Name = "search_catalog", Description = "Search the catalog; invalid queries are logged in audit mode." })
])
.WithStdioServerTransport();

await using var provider = services.BuildServiceProvider();
await using var server = provider.GetRequiredService<McpServer>();
Console.Error.WriteLine("MessageValidation MCP sample is ready on stdio.");
await server.RunAsync();

public sealed class CreateOrderArguments
{
    [Required]
    [MinLength(1)]
    public string ProductId { get; set; } = "";

    [Range(1, 100)]
    public int Quantity { get; set; }
}

public sealed class SearchArguments
{
    [Required]
    [StringLength(50, MinimumLength = 3)]
    public string Query { get; set; } = "";
}

public sealed class CreateOrderValidator : IMessageValidator<CreateOrderArguments>
{
    public Task<MessageValidationResult> ValidateAsync(CreateOrderArguments message, CancellationToken ct = default) =>
        Task.FromResult(SampleValidation.Validate(message));
}

public sealed class SearchValidator : IMessageValidator<SearchArguments>
{
    public Task<MessageValidationResult> ValidateAsync(SearchArguments message, CancellationToken ct = default) =>
        Task.FromResult(SampleValidation.Validate(message));
}

internal static class SampleValidation
{
    public static MessageValidationResult Validate(object message)
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(message, new ValidationContext(message), results, validateAllProperties: true))
            return MessageValidationResult.Success();

        return MessageValidationResult.Failure(results.Select(result =>
            new MessageValidationError(result.MemberNames.FirstOrDefault() ?? "",
                result.ErrorMessage ?? "Validation failed.")));
    }
}

internal sealed class SampleConsoleLoggerProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new SampleConsoleLogger();

    public void Dispose()
    {
    }

    private sealed class SampleConsoleLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
            {
                var structuredValues = values
                    .Where(value => value.Key != "{OriginalFormat}")
                    .Select(value => $"{value.Key}={Format(value.Value)}");
                Console.Error.WriteLine($"[{logLevel}] {string.Join(" ", structuredValues)}");
            }
        }

        private static string Format(object? value) =>
            value is IEnumerable<string> values ? string.Join(",", values) : value?.ToString() ?? "";
    }
}
