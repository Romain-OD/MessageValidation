# MessageValidation

[![NuGet](https://img.shields.io/nuget/v/MessageValidation.svg)](https://www.nuget.org/packages/MessageValidation/)
[![Downloads](https://img.shields.io/nuget/dt/MessageValidation.svg)](https://www.nuget.org/packages/MessageValidation/)
[![Build](https://github.com/Romain-OD/MessageValidation/actions/workflows/build.yml/badge.svg)](https://github.com/Romain-OD/MessageValidation/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](https://github.com/Romain-OD/MessageValidation/blob/main/LICENSE)

**Validate every incoming message before your code touches it, whatever the broker.**
MessageValidation is a protocol-agnostic pipeline for .NET that turns raw bytes into typed,
validated messages and dispatches them to your handlers: **deserialize â†’ validate â†’ handle**,
with configurable failure handling (log, dead-letter, skip, throw, custom). Plug in RabbitMQ,
Kafka, MQTT, Azure Service Bus, Event Hubs or NATS on one side, and FluentValidation,
DataAnnotations, Immediate.Validations or an ONNX model on the other. It runs everywhere from
.NET Framework 4.6.2 to .NET 10, including Native AOT on edge devices.

## Why?

Every consumer does the same thing: bytes arrive, you deserialize them, you check them, then you
process them or reject them. That code gets copied into every project and every transport, and
each copy handles bad messages a little differently.

MessageValidation puts it in one reusable pipeline:

```
Transport â”€â”€raw bytesâ”€â”€â–¶ IMessageDeserializer â”€â”€typed messageâ”€â”€â–¶ IMessageValidator<T>
                                                                    â”‚
                                    valid â—€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”´â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â–¶ invalid
                                      â”‚                                             â”‚
                              IMessageHandler<T>                Log / DeadLetter / Skip / Throw / Custom
```

- **Transport-agnostic:** the same validators and handlers work on any broker.
- **Validator-agnostic:** bring FluentValidation, DataAnnotations, Immediate.Validations, ONNX, or hand-written rules.
- **Built on `Microsoft.Extensions.DependencyInjection`:** handlers, validators and middleware come from DI.
- **Extensible:** an ASP.NET Core-style middleware pipeline (`Use`, `UseMiddleware<T>`, `Map`).
- **Observable:** `System.Diagnostics.Metrics` counters out of the box.
- **Small and portable:** trim/Native AOT-compatible core; runs on .NET Framework, .NET Core, Mono, Xamarin and Unity.

## Features

- Source mapping with MQTT-style wildcards (`+`, `#`) from topics, queues, subjects or routing keys to CLR types
- Five failure behaviors: `Log`, `DeadLetter`, `Skip`, `ThrowException`, `Custom`
- Dead-letter routing via `IDeadLetterHandler` with a computed destination
- Composable middleware with branching (`Map`)
- Transport metadata (partition, offset, delivery count, QoSâ€¦) exposed on `MessageContext.Metadata`
- Passwordless (`TokenCredential`) auth for the Azure adapters
- Edge AI: reject anomalous readings on-device with a local ONNX model
- Industrial IoT: Eclipse Sparkplug B topic, payload and sequence validation

## Supported platforms


Packages ship `netstandard2.0`, `net8.0` and `net10.0` assets, so they run on:

| Platform | Versions |
|---|---|
| .NET | 5, 6, 7, 8, 9, 10, 11 (optimized `net8.0` / `net10.0` builds) |
| .NET Core | 2.0+ |
| .NET Framework | 4.6.2+ |
| Mono / Xamarin / Unity | any version implementing .NET Standard 2.0 |

Some adapters follow their dependency and require **.NET 8+**: `MessageValidation.FluentValidation`
(FluentValidation 12), `MessageValidation.ImmediateValidations`, `MessageValidation.MqttNet`
and `MessageValidation.Mcp`.
See the [packages table](#packages) for each package.

Native AOT and trimming apply to .NET 8+. The samples below use modern C# syntax; on .NET Framework
or `netstandard2.0` projects, set `<LangVersion>latest</LangVersion>`.

## Packages

Install the core plus **one transport** and **one validator**. Each adapter pulls in the core automatically.

| Package | NuGet | Purpose | Targets |
|---|---|---|---|
| [MessageValidation](https://www.nuget.org/packages/MessageValidation/) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.svg)](https://www.nuget.org/packages/MessageValidation/) | Core pipeline and abstractions | netstandard2.0, .NET 8+ |
| [MessageValidation.RabbitMQ](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.RabbitMQ/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.RabbitMQ.svg)](https://www.nuget.org/packages/MessageValidation.RabbitMQ/) | RabbitMQ consumers (`RabbitMQ.Client` 7) | netstandard2.0, .NET 8+ |
| [MessageValidation.Kafka](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.Kafka/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.Kafka.svg)](https://www.nuget.org/packages/MessageValidation.Kafka/) | Kafka consumers (`Confluent.Kafka`) | netstandard2.0, .NET 8+ |
| [MessageValidation.MqttNet](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.MqttNet/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.MqttNet.svg)](https://www.nuget.org/packages/MessageValidation.MqttNet/) | MQTT clients and brokers (MQTTnet 5) | .NET 8+ |
| [MessageValidation.Mcp](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.Mcp/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.Mcp.svg)](https://www.nuget.org/packages/MessageValidation.Mcp/) | MCP tool argument validation | .NET 8+ |
| [MessageValidation.NatsNet](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.NatsNet/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.NatsNet.svg)](https://www.nuget.org/packages/MessageValidation.NatsNet/) | NATS subscribers (`NATS.Net` 2) | netstandard2.0, .NET 8+ |
| [MessageValidation.AzureServiceBus](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.AzureServiceBus/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.AzureServiceBus.svg)](https://www.nuget.org/packages/MessageValidation.AzureServiceBus/) | Service Bus processors, incl. sessions | netstandard2.0, .NET 8+ |
| [MessageValidation.AzureEventHubs](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.AzureEventHubs/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.AzureEventHubs.svg)](https://www.nuget.org/packages/MessageValidation.AzureEventHubs/) | Event Hubs processors and consumers | netstandard2.0, .NET 8+ |
| [MessageValidation.FluentValidation](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.FluentValidation/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.FluentValidation.svg)](https://www.nuget.org/packages/MessageValidation.FluentValidation/) | Validate with FluentValidation 12 | .NET 8+ |
| [MessageValidation.DataAnnotations](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.DataAnnotations/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.DataAnnotations.svg)](https://www.nuget.org/packages/MessageValidation.DataAnnotations/) | Validate with `System.ComponentModel.DataAnnotations` | netstandard2.0, .NET 8+ |
| [MessageValidation.ImmediateValidations](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.ImmediateValidations/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.ImmediateValidations.svg)](https://www.nuget.org/packages/MessageValidation.ImmediateValidations/) | Source-generated, reflection-free validators | .NET 8+ |
| [MessageValidation.OnnxRuntime](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.OnnxRuntime/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.OnnxRuntime.svg)](https://www.nuget.org/packages/MessageValidation.OnnxRuntime/) | Edge-AI anomaly scoring with a local ONNX model | netstandard2.0, .NET 8+ |
| [MessageValidation.SparkplugB](https://github.com/Romain-OD/MessageValidation/blob/main/MessageValidation.SparkplugB/README.md) | [![NuGet](https://img.shields.io/nuget/v/MessageValidation.SparkplugB.svg)](https://www.nuget.org/packages/MessageValidation.SparkplugB/) | Eclipse Sparkplug B (IIoT) topic, payload and `seq` validation | netstandard2.0, .NET 8+ |

## MCP tool validation

Install `MessageValidation.Mcp` and register validators for the tools you want
to protect:

```bash
dotnet add package MessageValidation.Mcp
```

```csharp
using MessageValidation;
using MessageValidation.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

var services = new ServiceCollection();
services.AddSingleton<IMessageValidator<CreateOrderArguments>, CreateOrderValidator>();

services.AddMessageValidationMcp(options =>
    options.MapTool<CreateOrderArguments>("create_order"))
    .WithTools<CreateOrderTools>()
    .WithStdioServerTransport();

await using var provider = services.BuildServiceProvider();
await provider.GetRequiredService<McpServer>().RunAsync();
```

Mapped tools reject invalid arguments by default with a compact, structured
`isError: true` response. Set a global or per-tool `ValidationMode.Audit` to log
rule identifiers and continue execution. Tool schemas include supported
DataAnnotations constraints; unknown properties are rejected unless explicitly
allowed for that tool. See the [MCP sample](examples/MessageValidation.Mcp.Sample)
and [package guide](MessageValidation.Mcp/README.md).

```text
MCP client
    |
    +-- tools/list --> JSON Schema enriched from mapped argument constraints
    |
    +-- tools/call --> deserialize --> IMessageValidator<T>
                               |             |
                               |        Strict: structured error
                               |        Audit: log, then continue
                               v
                            tool handler --> optional response validator --> MCP result
```

## Quick start

```bash
dotnet add package MessageValidation
```

Or, for example, Kafka with FluentValidation:

```bash
dotnet add package MessageValidation.Kafka
dotnet add package MessageValidation.FluentValidation
```

### 1. Define a message, a validator and a handler

```csharp
public class TemperatureReading
{
    public string SensorId { get; set; } = "";
    public double Value { get; set; }
    public DateTime Timestamp { get; set; }
}

public class TemperatureReadingValidator : IMessageValidator<TemperatureReading>
{
    public Task<MessageValidationResult> ValidateAsync(
        TemperatureReading message, CancellationToken ct = default)
    {
        var errors = new List<MessageValidationError>();

        if (string.IsNullOrWhiteSpace(message.SensorId))
            errors.Add(new("SensorId", "SensorId is required."));

        if (message.Value is < -50 or > 150)
            errors.Add(new("Value", "Value must be between -50 and 150."));

        return Task.FromResult(errors.Count == 0
            ? MessageValidationResult.Success()
            : MessageValidationResult.Failure(errors));
    }
}

public class TemperatureHandler : IMessageHandler<TemperatureReading>
{
    public Task HandleAsync(
        TemperatureReading message, MessageContext context, CancellationToken ct = default)
    {
        // Only reached if validation passed
        Console.WriteLine($"[{context.Source}] Sensor {message.SensorId}: {message.Value}Â°C");
        return Task.CompletedTask;
    }
}
```

### 2. Provide a deserializer

```csharp
using System.Text.Json;

public class JsonMessageDeserializer : IMessageDeserializer
{
    public object Deserialize(byte[] payload, Type targetType) =>
        JsonSerializer.Deserialize(payload, targetType)
        ?? throw new InvalidOperationException($"Failed to deserialize to {targetType.Name}");
}
```

### 3. Register services

```csharp
builder.Services.AddMessageValidation(options =>
{
    options.MapSource<TemperatureReading>("sensors/+/temperature");
    options.DefaultFailureBehavior = FailureBehavior.Log;
});

builder.Services.AddMessageDeserializer<JsonMessageDeserializer>();
builder.Services.AddScoped<IMessageValidator<TemperatureReading>, TemperatureReadingValidator>();
builder.Services.AddMessageHandler<TemperatureReading, TemperatureHandler>();
```

### 4. Feed messages in

A transport adapter does this for you (for example `channel.UseMessageValidation(pipeline, queue)` for
RabbitMQ). Without one, call the pipeline directly:

```csharp
var pipeline = serviceProvider.GetRequiredService<IMessageValidationPipeline>();

await pipeline.ProcessAsync(new MessageContext
{
    Source = "sensors/living-room/temperature",
    RawPayload = payloadBytes
});
```

## Examples

The [`examples/`](https://github.com/Romain-OD/MessageValidation/tree/main/examples) folder has one
runnable project per package. Each sends valid and invalid messages and exits 0/1, so it doubles as
a smoke test. `pwsh examples/run-all.ps1` runs all of them against real brokers and the Azure
emulators in podman or docker. See the
[examples README](https://github.com/Romain-OD/MessageValidation/blob/main/examples/README.md).

## Core concepts

### Source mapping

Map sources (topics, queues, subjects, routing keys) to message types. MQTT-style wildcards are supported:

| Pattern | Matches |
|---|---|
| `sensors/living-room/temperature` | Exact match only |
| `sensors/+/temperature` | `sensors/kitchen/temperature`, `sensors/bedroom/temperature`, â€¦ |
| `devices/#` | `devices/abc`, `devices/abc/status`, `devices/abc/status/battery`, â€¦ |

```csharp
options.MapSource<TemperatureReading>("sensors/+/temperature");
options.MapSource<DeviceHeartbeat>("devices/#");
```

### Failure behaviors

| Behavior | Description |
|---|---|
| `Log` | Log the errors and drop the message (default) |
| `DeadLetter` | Route to a dead-letter destination via `IDeadLetterHandler` |
| `Skip` | Silently drop the message |
| `ThrowException` | Throw a `MessageValidationException` |
| `Custom` | Delegate to your `IValidationFailureHandler` |

```csharp
options.DefaultFailureBehavior = FailureBehavior.Custom;
builder.Services.AddValidationFailureHandler<MyFailureHandler>();
```

### Dead-letter queue

With `FailureBehavior.DeadLetter`, the pipeline computes the destination as `DeadLetterPrefix + Source`
and hands it to your `IDeadLetterHandler`:

```csharp
options.DefaultFailureBehavior = FailureBehavior.DeadLetter;
options.DeadLetterPrefix = "$dead-letter/"; // default

builder.Services.AddDeadLetterHandler<MyDeadLetterHandler>();
```

```csharp
public class MyDeadLetterHandler : IDeadLetterHandler
{
    public Task HandleAsync(DeadLetterContext context, CancellationToken ct = default)
    {
        // context.Destination      â†’ "$dead-letter/sensors/room1/temperature"
        // context.OriginalContext  â†’ the original MessageContext (source, payload, metadata)
        // context.ValidationResult â†’ the validation errors
        // context.Timestamp        â†’ UTC time of the dead-letter decision
        Console.WriteLine($"Dead-lettering to {context.Destination}");
        return Task.CompletedTask;
    }
}
```

Handler resolution order: `IDeadLetterHandler`, then `IValidationFailureHandler` (backward-compatible
fallback), then a logged warning if neither is registered.

### Abstractions

| Interface | Purpose |
|---|---|
| `IMessageValidationPipeline` | Pipeline entry point (mockable) |
| `IMessageValidator<T>` | Validates a deserialized message |
| `IMessageHandler<T>` | Handles a valid message |
| `IMessageDeserializer` | Converts raw bytes to a typed object |
| `IValidationFailureHandler` | Custom logic when validation fails |
| `IDeadLetterHandler` | Handles dead-lettered messages (`DeadLetterContext`) |
| `IMessageMiddleware` | Composable pipeline stage |

## Middleware pipeline

The pipeline is a chain of middleware, shaped like ASP.NET Core's `IApplicationBuilder`. The default
stack (metrics â†’ type resolution â†’ deserialization â†’ validation â†’ failure handling â†’ handler
dispatch) is added by `MessageValidationPipeline.ConfigureDefaults`. Add your own stages around it
with `Use`, `UseMiddleware<T>` or `Map`.

```csharp
services.AddMessageValidation(
    options => options.MapSource<TemperatureReading>("sensors/+/temperature"),
    pipeline =>
    {
        // Inline middleware
        pipeline.Use(next => async (ctx, ct) =>
        {
            Console.WriteLine($"[in] {ctx.Source} ({ctx.RawPayload.Length} bytes)");
            await next(ctx, ct);
        });

        // Strongly-typed middleware, resolved from DI
        pipeline.UseMiddleware<CorrelationIdMiddleware>();

        MessageValidationPipeline.ConfigureDefaults(pipeline);
    });
```

```csharp
public sealed class CorrelationIdMiddleware(ILogger<CorrelationIdMiddleware> logger)
    : IMessageMiddleware
{
    public async Task InvokeAsync(MessageContext ctx, MessageDelegate next, CancellationToken ct)
    {
        ctx.Items["CorrelationId"] = Guid.NewGuid().ToString("N");
        using (logger.BeginScope("CID:{Cid}", ctx.Items["CorrelationId"]))
            await next(ctx, ct);
    }
}
```

`Map` runs a branch and **skips the rest of the outer pipeline** when the predicate matches, like
`IApplicationBuilder.Map`:

```csharp
pipeline.Map(
    ctx => ctx.Source.StartsWith("audit/"),
    auditBranch =>
    {
        auditBranch.UseMiddleware<AuditLoggingMiddleware>();
        MessageValidationPipeline.ConfigureDefaults(auditBranch);
    });

// Other messages fall through to the outer pipeline
MessageValidationPipeline.ConfigureDefaults(pipeline);
```

## Edge AI and Native AOT

On .NET 8+, the core package is trim- and Native AOT-compatible, so it fits small, fast-starting
binaries on ARM64 edge devices (Raspberry Pi, Jetson, IoT Edge modules). Types registered with
`MapSource<T>` are dispatched without reflection. Use a source-generated JSON deserializer:

```csharp
[JsonSerializable(typeof(TemperatureReading))]
public partial class AppJson : JsonSerializerContext;

public sealed class SourceGenDeserializer : IMessageDeserializer
{
    public object Deserialize(byte[] payload, Type targetType) =>
        JsonSerializer.Deserialize(payload, targetType, AppJson.Default)!;
}
```

```bash
dotnet publish -c Release -r linux-arm64 -p:PublishAot=true
```

Add `MessageValidation.OnnxRuntime` to reject anomalous sensor readings on the device:

```csharp
services.AddMessageOnnxValidation<TemperatureReading>(
    "models/temperature-anomaly.onnx", r => [(float)r.Value], threshold: 0.8f);
```

## Building and testing

```bash
dotnet test MessageValidation.slnx --filter "Category!=Integration"
```

The transport integration suite needs a Docker engine. It starts RabbitMQ, Kafka, Mosquitto, NATS,
Azure Service Bus and Azure Event Hubs with Testcontainers:

```bash
dotnet test MessageValidation.IntegrationTests/MessageValidation.IntegrationTests.csproj --filter "Category=Integration"
```

The Azure emulator tests set `ACCEPT_EULA=Y` on the Service Bus, Event Hubs and SQL Server
containers; running them accepts the applicable Microsoft container license terms.

## Release history

All packages are versioned and released together. See the
[CHANGELOG](https://github.com/Romain-OD/MessageValidation/blob/main/CHANGELOG.md) for details.

- **2.3** â€” `netstandard2.0` target: .NET Framework 4.6.2+, .NET Core 2.0+, Mono, Xamarin, Unity
- **2.2** â€” Native AOT / trim-safe core, ONNX Runtime edge-AI validator, Sparkplug B validator
- **2.1** â€” Immediate.Validations adapter
- **2.0** â€” Middleware pipeline (`Use`, `Map`, `IMessageMiddleware`), NATS adapter
- **1.x** â€” RabbitMQ, Kafka, Azure Service Bus and Azure Event Hubs adapters
- **0.x** â€” Core pipeline, wildcards, FluentValidation, DataAnnotations, MQTTnet, metrics, dead-letter support

## Contributing

Issues and pull requests are welcome on
[GitHub](https://github.com/Romain-OD/MessageValidation). Please run the unit tests before opening
a PR, and add a line under `[Unreleased]` in the CHANGELOG for user-visible changes.

## Author

Romain OD Â· [LinkedIn](https://www.linkedin.com/in/romain-od) Â· [GitHub](https://github.com/Romain-OD) Â· [devskillsunlock.com](https://www.devskillsunlock.com)

## License

[MIT](https://github.com/Romain-OD/MessageValidation/blob/main/LICENSE)
