using System.ComponentModel.DataAnnotations;
using System.IO.Pipelines;
using System.Text.Json;
using MessageValidation.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NSubstitute;

namespace MessageValidation.Mcp.Tests;

public class McpValidationTests
{
    [Fact]
    public async Task McpServerRejectsInvalidCallsBeforeExecutingTool()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        var calls = 0;
        var services = new ServiceCollection();
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.Configure<McpServerOptions>(options => options.ScopeRequests = true);
        services.AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithTools([McpServerTool.Create((int quantity) => { Interlocked.Increment(ref calls); return quantity; }, new() { Name = "order" })])
            .WithMessageValidation(o => o.MapTool<Arguments>("order"));
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = provider.GetRequiredService<McpServer>().RunAsync(cts.Token);
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
                cancellationToken: cts.Token);
            var listedTool = Assert.Single(await client.ListToolsAsync(cancellationToken: cts.Token));
            using (var schema = JsonDocument.Parse(listedTool.ProtocolTool.InputSchema.GetRawText()))
            {
                var quantity = schema.RootElement.GetProperty("properties").GetProperty("quantity");
                Assert.Equal(1, quantity.GetProperty("minimum").GetInt32());
                Assert.Equal(100, quantity.GetProperty("maximum").GetInt32());
            }

            var invalid = await client.CallToolAsync("order", new Dictionary<string, object?> { ["quantity"] = 0 }, cancellationToken: cts.Token);
            Assert.True(invalid.IsError);
            Assert.Equal(0, calls);
            var valid = await client.CallToolAsync("order", new Dictionary<string, object?> { ["quantity"] = 1 }, cancellationToken: cts.Token);
            Assert.NotEqual(true, valid.IsError);
            Assert.Equal(1, calls);
        }
        finally
        {
            cts.Cancel();
            await serverTask;
        }
    }

    [Fact]
    public async Task InvalidArgumentsReturnErrorsWithoutInvokingHandler()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        var result = await handler(Request(scope.ServiceProvider, "order", """{"quantity":0}"""), default);

        Assert.True(result.IsError);
        using var payload = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        var error = Assert.Single(payload.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("quantity", error.GetProperty("path").GetString());
        Assert.Equal("Must be between 1 and 100.", error.GetProperty("message").GetString());
        Assert.False(payload.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task StructuredErrorsRespectGlobalAndPerToolLimits()
    {
        var validator = ErrorValidator(
            new("customer.address.street", "Street is required."),
            new("customer.address.postalCode", "Postal code is invalid."),
            new("items[0].quantity", "Quantity must be positive."));
        var services = new ServiceCollection();
        services.AddSingleton(validator);
        services.AddMcpServer().WithMessageValidation(options =>
        {
            options.MaxErrorCount = 2;
            options.MapTool<Arguments>("global");
            options.MapTool<Arguments>("overridden", configureTool: tool => tool.MaxErrorCount = 1);
        });
        using var provider = services.BuildServiceProvider();
        var handler = CreateHandler(provider, () => { });

        var global = await handler(Request(provider, "global", """{"quantity":1}"""), default);
        using var globalPayload = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(global.Content)).Text);
        var globalErrors = globalPayload.RootElement.GetProperty("errors").EnumerateArray().ToArray();
        Assert.Equal(2, globalErrors.Length);
        Assert.Equal("customer.address.street", globalErrors[0].GetProperty("path").GetString());
        Assert.Equal("customer.address.postalCode", globalErrors[1].GetProperty("path").GetString());
        Assert.True(globalPayload.RootElement.GetProperty("truncated").GetBoolean());

        var overridden = await handler(Request(provider, "overridden", """{"quantity":1}"""), default);
        using var overriddenPayload = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(overridden.Content)).Text);
        var overriddenError = Assert.Single(overriddenPayload.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("customer.address.street", overriddenError.GetProperty("path").GetString());
        Assert.True(overriddenPayload.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task DefaultErrorLimitIsFive()
    {
        var validator = ErrorValidator(Enumerable.Range(1, 6)
            .Select(index => new MessageValidationError($"field{index}", $"Failure {index}."))
            .ToArray());
        var services = new ServiceCollection();
        services.AddSingleton(validator);
        services.AddMcpServer().WithMessageValidation(options => options.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        var handler = CreateHandler(provider, () => { });

        var result = await handler(Request(provider, "order", """{"quantity":1}"""), default);

        using var payload = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(5, payload.RootElement.GetProperty("errors").GetArrayLength());
        Assert.True(payload.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task AuditModeLogsFailedRulesAndExecutesInvalidCalls()
    {
        var loggerProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(loggerProvider));
        services.AddSingleton(ErrorValidator(new MessageValidationError("quantity", "Must be positive.")));
        services.AddMcpServer().WithMessageValidation(options =>
        {
            options.Mode = ValidationMode.Audit;
            options.MapTool<Arguments>("global");
            options.MapTool<Arguments>("strict", configureTool: tool => tool.Mode = ValidationMode.Strict);
        });
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        var audited = await handler(Request(provider, "global", """{"quantity":0}"""), default);
        Assert.NotEqual(true, audited.IsError);
        Assert.Equal(1, calls);
        var entry = Assert.Single(loggerProvider.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("global", entry.State.Single(item => item.Key == "ToolName").Value);
        var failedRules = Assert.IsType<string[]>(entry.State.Single(item => item.Key == "FailedRules").Value);
        Assert.Equal("quantity", Assert.Single(failedRules));

        var strict = await handler(Request(provider, "strict", """{"quantity":0}"""), default);
        Assert.True(strict.IsError);
        Assert.Equal(1, calls);
        Assert.Single(loggerProvider.Entries);
    }

    [Fact]
    public async Task PerToolAuditModeOverridesGlobalStrictMode()
    {
        var loggerProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(loggerProvider));
        services.AddSingleton(ErrorValidator(new MessageValidationError("quantity", "Must be positive.")));
        services.AddMcpServer().WithMessageValidation(options =>
        {
            options.MapTool<Arguments>("audit", configureTool: tool => tool.Mode = ValidationMode.Audit);
            options.MapTool<Arguments>("strict");
        });
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        var audited = await handler(Request(provider, "audit", """{"quantity":0}"""), default);
        Assert.NotEqual(true, audited.IsError);
        Assert.Equal(1, calls);
        Assert.Single(loggerProvider.Entries);

        var strict = await handler(Request(provider, "strict", """{"quantity":0}"""), default);
        Assert.True(strict.IsError);
        Assert.Equal(1, calls);
        Assert.Single(loggerProvider.Entries);
    }

    [Fact]
    public async Task InvalidToolResponsesAreValidatedAfterExecution()
    {
        var validator = ToolResponseValidator();
        var services = new ServiceCollection();
        services.AddSingleton(validator);
        services.AddMcpServer().WithMessageValidation(options => options.MapToolResponse<CallToolResult>("order"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () =>
        {
            Interlocked.Increment(ref calls);
            return new CallToolResult { Content = [new TextContentBlock { Text = "invalid response" }] };
        });

        var result = await handler(Request(provider, "order", null), default);

        Assert.True(result.IsError);
        Assert.Equal(1, calls);
        using var payload = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        var error = Assert.Single(payload.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("response", error.GetProperty("path").GetString());
        Assert.Equal("Response did not satisfy its contract.", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ToolsListSchemaIncludesMappedValidationConstraints()
    {
        var services = new ServiceCollection();
        services.AddMcpServer().WithMessageValidation(options => options.MapTool<SchemaArguments>("order"));
        using var provider = services.BuildServiceProvider();
        var filter = Assert.Single(provider.GetRequiredService<IOptions<McpServerOptions>>().Value.Filters.Request.ListToolsFilters);
        var tool = new Tool
        {
            Name = "order",
            InputSchema = JsonSerializer.SerializeToElement(new
            {
                type = "object",
                properties = new
                {
                    name = new { type = "string" },
                    quantity = new { type = "integer" },
                    code = new { type = "string" },
                    status = new { type = "integer" }
                }
            })
        };
        var handler = filter((_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [tool] }));
        var request = new RequestContext<ListToolsRequestParams>(
            Substitute.For<McpServer>(),
            new JsonRpcRequest { Method = "tools/list" },
            new ListToolsRequestParams()) { Services = provider };

        var result = await handler(request, default);

        using var schema = JsonDocument.Parse(result.Tools.Single().InputSchema.GetRawText());
        var root = schema.RootElement;
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.Contains("name", root.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
        var name = root.GetProperty("properties").GetProperty("name");
        Assert.Equal(3, name.GetProperty("minLength").GetInt32());
        Assert.Equal(30, name.GetProperty("maxLength").GetInt32());
        var quantity = root.GetProperty("properties").GetProperty("quantity");
        Assert.Equal(1, quantity.GetProperty("minimum").GetInt32());
        Assert.Equal(100, quantity.GetProperty("maximum").GetInt32());
        Assert.Equal("^[A-Z]+$", root.GetProperty("properties").GetProperty("code").GetProperty("pattern").GetString());
        Assert.Equal(new[] { 0, 1 }, root.GetProperty("properties").GetProperty("status").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetInt32()).ToArray());
    }

    [Fact]
    public async Task AdditionalPropertiesAreRejectedAtRuntimeByDefault()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.AddMcpServer().WithMessageValidation(options => options.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        var result = await handler(Request(provider, "order", """{"quantity":1,"unexpected":true}"""), default);

        Assert.True(result.IsError);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task AuditModeLogsInvalidResponsesAndReturnsOriginalResult()
    {
        var loggerProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(loggerProvider));
        services.AddSingleton(ToolResponseValidator());
        services.AddMcpServer().WithMessageValidation(options =>
        {
            options.Mode = ValidationMode.Audit;
            options.MapToolResponse<CallToolResult>("order");
        });
        using var provider = services.BuildServiceProvider();
        var original = new CallToolResult { Content = [new TextContentBlock { Text = "invalid response" }] };
        var handler = CreateHandler(provider, () => original);

        var result = await handler(Request(provider, "order", null), default);

        Assert.Same(original, result);
        Assert.NotEqual(true, result.IsError);
        var entry = Assert.Single(loggerProvider.Entries);
        Assert.Equal("order", entry.State.Single(item => item.Key == "ToolName").Value);
        Assert.Equal("response", Assert.Single(Assert.IsType<string[]>(entry.State.Single(item => item.Key == "FailedRules").Value)));
    }

    [Fact]
    public void ErrorLimitsMustBePositive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpValidationOptions().MaxErrorCount = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpToolValidationOptions().MaxErrorCount = -1);
    }

    [Fact]
    public async Task ValidAndUnmappedToolsPassThrough()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        Assert.NotEqual(true, (await handler(Request(scope.ServiceProvider, "order", """{"quantity":2}"""), default)).IsError);
        Assert.NotEqual(true, (await handler(Request(scope.ServiceProvider, "Order", """{"quantity":0}"""), default)).IsError);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task InvalidJsonShapeAndMissingValidatorNeverInvokeHandler()
    {
        var services = new ServiceCollection();
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await handler(Request(provider, "order", """{"quantity":2}"""), default));
        Assert.Equal(0, calls);

        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        using var providerWithValidator = services.BuildServiceProvider();
        handler = CreateHandler(providerWithValidator, () => Interlocked.Increment(ref calls));
        var result = await handler(Request(providerWithValidator, "order", """{"quantity":{}}"""), default);
        Assert.True(result.IsError);
        using var payload = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        var error = Assert.Single(payload.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("Invalid tool arguments.", error.GetProperty("message").GetString());
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task RawDocumentsReceiveEmptyAndNestedArgumentsAndCancellationToken()
    {
        var validator = Substitute.For<IMessageValidator<JsonDocument>>();
        using var cts = new CancellationTokenSource();
        validator.ValidateAsync(Arg.Any<JsonDocument>(), cts.Token).Returns(call =>
        {
            var root = call.Arg<JsonDocument>().RootElement;
            Assert.Equal(JsonValueKind.Object, root.ValueKind);
            if (root.TryGetProperty("nested", out var nested))
                Assert.Equal("value", nested.GetProperty("field").GetString());
            return Task.FromResult(MessageValidationResult.Success());
        });
        var services = new ServiceCollection();
        services.AddSingleton(validator);
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<JsonDocument>("raw"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        await handler(Request(provider, "raw", null), cts.Token);
        await handler(Request(provider, "raw", """{"nested":{"field":"value"}}"""), cts.Token);

        await validator.Received(2).ValidateAsync(Arg.Any<JsonDocument>(), cts.Token);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task EachMappedToolResolvesItsOwnValidator()
    {
        var raw = Substitute.For<IMessageValidator<JsonDocument>>();
        raw.ValidateAsync(Arg.Any<JsonDocument>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MessageValidationResult.Success()));
        var services = new ServiceCollection();
        services.AddSingleton(raw);
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.AddMcpServer().WithMessageValidation(o =>
            o.MapTool<Arguments>("order").MapTool<JsonDocument>("raw"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        Assert.True((await handler(Request(provider, "order", """{"quantity":0}"""), default)).IsError);
        Assert.NotEqual(true, (await handler(Request(provider, "raw", """{"quantity":0}"""), default)).IsError);
        await raw.Received(1).ValidateAsync(Arg.Any<JsonDocument>(), Arg.Any<CancellationToken>());
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancellationPreventsHandlerExecution()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await handler(Request(provider, "order", """{"quantity":1}"""), cts.Token));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task ValidatorExceptionsPropagateWithoutExecutingHandler()
    {
        var validator = Substitute.For<IMessageValidator<Arguments>>();
        validator.ValidateAsync(Arg.Any<Arguments>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MessageValidationResult>(new JsonException("Validator failed.")));
        var services = new ServiceCollection();
        services.AddSingleton(validator);
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        var error = await Assert.ThrowsAsync<JsonException>(async () =>
            await handler(Request(provider, "order", """{"quantity":1}"""), default));
        Assert.Equal("Validator failed.", error.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task ConcurrentCallsKeepArgumentsAndScopesSeparate()
    {
        var services = new ServiceCollection();
        services.AddScoped<IMessageValidator<Arguments>, ArgumentsValidator>();
        services.AddMcpServer().WithMessageValidation(o => o.MapTool<Arguments>("order"));
        using var provider = services.BuildServiceProvider();
        var calls = 0;
        var handler = CreateHandler(provider, () => Interlocked.Increment(ref calls));

        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(async i =>
        {
            using var scope = provider.CreateScope();
            return await handler(Request(scope.ServiceProvider, "order", $$"""{"quantity":{{i % 2}}}"""), default);
        }));

        Assert.Equal(50, results.Count(result => result.IsError == true));
        Assert.Equal(50, calls);
    }

    [Fact]
    public void DuplicateToolMappingsAreRejected()
    {
        var options = new McpValidationOptions().MapTool<Arguments>("order");
        Assert.Throws<ArgumentException>(() => options.MapTool<Arguments>("order"));
    }

    private static McpRequestHandler<CallToolRequestParams, CallToolResult> CreateHandler(IServiceProvider provider, Action onCall)
        => CreateHandler(provider, () =>
        {
            onCall();
            return new CallToolResult();
        });

    private static McpRequestHandler<CallToolRequestParams, CallToolResult> CreateHandler(
        IServiceProvider provider,
        Func<CallToolResult> createResponse)
    {
        var filter = Assert.Single(provider.GetRequiredService<IOptions<McpServerOptions>>().Value.Filters.Request.CallToolFilters);
        return filter((_, _) =>
        {
            return ValueTask.FromResult(createResponse());
        });
    }

    private static RequestContext<CallToolRequestParams> Request(IServiceProvider services, string name, string? json)
    {
        var arguments = json is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        return new RequestContext<CallToolRequestParams>(
            Substitute.For<McpServer>(),
            new JsonRpcRequest { Method = "tools/call" },
            new CallToolRequestParams { Name = name, Arguments = arguments }) { Services = services };
    }

    private static IMessageValidator<Arguments> ErrorValidator(params MessageValidationError[] errors)
    {
        var validator = Substitute.For<IMessageValidator<Arguments>>();
        validator.ValidateAsync(Arg.Any<Arguments>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(MessageValidationResult.Failure(errors)));
        return validator;
    }

    private static IMessageValidator<CallToolResult> ToolResponseValidator()
    {
        var validator = Substitute.For<IMessageValidator<CallToolResult>>();
        validator.ValidateAsync(Arg.Any<CallToolResult>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var response = call.Arg<CallToolResult>();
                var text = Assert.IsType<TextContentBlock>(Assert.Single(response.Content)).Text;
                return Task.FromResult(text == "invalid response"
                    ? MessageValidationResult.Failure([new("response", "Response did not satisfy its contract.")])
                    : MessageValidationResult.Success());
            });
        return validator;
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, IReadOnlyList<KeyValuePair<string, object?>> State)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (state is IReadOnlyList<KeyValuePair<string, object?>> values)
                    owner.Entries.Add((logLevel, values));
            }
        }
    }

    public sealed class Arguments
    {
        [Range(1, 100)]
        public int Quantity { get; set; }
    }

    public sealed class SchemaArguments
    {
        [Required]
        [StringLength(30, MinimumLength = 3)]
        public string Name { get; set; } = "";

        [Range(1, 100)]
        public int Quantity { get; set; }

        [RegularExpression("^[A-Z]+$")]
        public string Code { get; set; } = "";

        public OrderStatus Status { get; set; }
    }

    public enum OrderStatus
    {
        New,
        Complete
    }

    public sealed class ArgumentsValidator : IMessageValidator<Arguments>
    {
        public async Task<MessageValidationResult> ValidateAsync(Arguments message, CancellationToken ct = default)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            return message.Quantity is >= 1 and <= 100
                ? MessageValidationResult.Success()
                : MessageValidationResult.Failure([new("quantity", "Must be between 1 and 100.")]);
        }
    }
}
