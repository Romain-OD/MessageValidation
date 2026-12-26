using System.Text.Json;
using MessageValidation.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NSubstitute;

namespace MessageValidation.Mcp.Tests;

public class McpValidationTests
{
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
        Assert.Equal("quantity: Must be positive.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(0, calls);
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
        Assert.Equal("Invalid tool arguments.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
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
    {
        var filter = Assert.Single(provider.GetRequiredService<IOptions<McpServerOptions>>().Value.Filters.Request.CallToolFilters);
        return filter((_, _) =>
        {
            onCall();
            return ValueTask.FromResult(new CallToolResult());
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

    public sealed class Arguments
    {
        public int Quantity { get; set; }
    }

    public sealed class ArgumentsValidator : IMessageValidator<Arguments>
    {
        public Task<MessageValidationResult> ValidateAsync(Arguments message, CancellationToken ct = default) =>
            Task.FromResult(message.Quantity > 0
                ? MessageValidationResult.Success()
                : MessageValidationResult.Failure([new("quantity", "Must be positive.")]));
    }
}
