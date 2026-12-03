<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/relevox-mark-dark.svg">
    <img src="docs/brand/relevox-mark.svg" alt="Relevox" width="120">
  </picture>
</p>

# Relevox

[![NuGet](https://img.shields.io/nuget/v/Relevox?label=NuGet&logo=nuget)](https://www.nuget.org/packages/Relevox)
[![Downloads](https://img.shields.io/nuget/dt/Relevox?label=downloads&logo=nuget)](https://www.nuget.org/packages/Relevox)
[![CI](https://github.com/tunahanaliozturk/relevox/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/tunahanaliozturk/relevox/actions/workflows/ci.yml)
[![CodeQL](https://github.com/tunahanaliozturk/relevox/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/tunahanaliozturk/relevox/actions/workflows/codeql.yml)
[![Licence: MIT](https://img.shields.io/github/license/tunahanaliozturk/relevox)](LICENSE)
[![.NET 10 and 11](https://img.shields.io/badge/.NET-10%20%7C%2011-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet)

A mediator for .NET whose dispatch is written by a source generator at build time, with the same handler
signatures as MediatR 12. MIT licensed, no licence key, no telemetry.

The name joins *relevo*, the relay race in Spanish and Portuguese, and *vox*, Latin for voice: the message
handed from runner to runner. A request goes the same way, through each behaviour to its handler.

The guides, and a page for each diagnostic, are on the
[documentation site](https://tunahanaliozturk.github.io/relevox/), built from this README and [docs/](docs).

```bash
dotnet add package Relevox             # the application, which calls AddRelevox
dotnet add package Relevox.Contracts   # libraries that only declare requests and handlers
dotnet add package Relevox.Testing     # test projects: a fake mediator and a notification recorder
dotnet add package Relevox.FluentValidation   # a validation behaviour, only for requests with a validator
dotnet add package Relevox.MediatRBridge      # MediatR and Relevox side by side while a solution moves
dotnet new install Relevox.Templates          # dotnet new relevox-webapi and relevox-feature
```

| Package | Version | Downloads | Reference it from |
|---|---|---|---|
| [Relevox](https://www.nuget.org/packages/Relevox) | [![Relevox](https://img.shields.io/nuget/v/Relevox?label=)](https://www.nuget.org/packages/Relevox) | [![Relevox downloads](https://img.shields.io/nuget/dt/Relevox?label=)](https://www.nuget.org/packages/Relevox) | The application, the project that calls `AddRelevox`. It brings the source generator. |
| [Relevox.Contracts](https://www.nuget.org/packages/Relevox.Contracts) | [![Relevox.Contracts](https://img.shields.io/nuget/v/Relevox.Contracts?label=)](https://www.nuget.org/packages/Relevox.Contracts) | [![Relevox.Contracts downloads](https://img.shields.io/nuget/dt/Relevox.Contracts?label=)](https://www.nuget.org/packages/Relevox.Contracts) | Libraries that only declare requests and handlers. No dependencies. |
| [Relevox.Testing](https://www.nuget.org/packages/Relevox.Testing) | [![Relevox.Testing](https://img.shields.io/nuget/v/Relevox.Testing?label=)](https://www.nuget.org/packages/Relevox.Testing) | [![Relevox.Testing downloads](https://img.shields.io/nuget/dt/Relevox.Testing?label=)](https://www.nuget.org/packages/Relevox.Testing) | Test projects ([testing.md](docs/testing.md)). |
| [Relevox.FluentValidation](https://www.nuget.org/packages/Relevox.FluentValidation) | [![Relevox.FluentValidation](https://img.shields.io/nuget/v/Relevox.FluentValidation?label=)](https://www.nuget.org/packages/Relevox.FluentValidation) | [![Relevox.FluentValidation downloads](https://img.shields.io/nuget/dt/Relevox.FluentValidation?label=)](https://www.nuget.org/packages/Relevox.FluentValidation) | The application, for FluentValidation validators ([validation.md](docs/validation.md)). |
| [Relevox.MediatRBridge](https://www.nuget.org/packages/Relevox.MediatRBridge) | [![Relevox.MediatRBridge](https://img.shields.io/nuget/v/Relevox.MediatRBridge?label=)](https://www.nuget.org/packages/Relevox.MediatRBridge) | [![Relevox.MediatRBridge downloads](https://img.shields.io/nuget/dt/Relevox.MediatRBridge?label=)](https://www.nuget.org/packages/Relevox.MediatRBridge) | The application, while it moves from MediatR one feature at a time ([migration.md](docs/migration.md#one-feature-at-a-time)). |

Releases and their notes are on the [releases page](https://github.com/tunahanaliozturk/relevox/releases) and in
[CHANGELOG.md](CHANGELOG.md).

## Why

MediatR 13 and later are licensed under RPL-1.5 or a commercial agreement and check a licence key at run
time. 12.5.0 is the last Apache-2.0 release and is frozen. Relevox is a place to move to without rewriting
anything:

- **Same signatures.** `IRequestHandler<TRequest, TResponse>.Handle(request, cancellationToken)` returning
  `Task<TResponse>`, the same pipeline behaviours, pre and post processors, exception handlers and actions,
  streams and notifications. Migrating changes packages, `using` directives and one registration call.
- **Same behaviour.** Every scenario in the [differential tests](tests/Relevox.DifferentialTests) runs on
  MediatR 12.5.0 and on Relevox, and the two must agree on results, handler order and exceptions, down to
  which processors run. [compatibility.md](docs/compatibility.md) lists what they pinned down.
- **Mistakes found by the compiler.** No assembly scanning. A request with no handler, or two, or a handler
  the application cannot call, is reported while building, with a [page per rule](docs/diagnostics.md).
- **Architecture rules.** Handlers that send other requests or each other in a cycle, pipeline code that blocks
  on a task, and notifications published from the wrong layer are pointed out at build time. They are
  suggestions until a project raises them in `.editorconfig`, so an upgrade adds no warning to any build
  ([architecture rules](docs/diagnostics.md#architecture-rules)).
- **Trimming and NativeAOT** without annotations. A sample is published with NativeAOT and run in CI.

## How fast

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/benchmarks-dark.png">
  <img src="docs/images/benchmarks-light.png" alt="Relevox's time as a share of MediatR 12.5's, from 0.04 for registering and sending once to 0.49 for a stream of 100 items" width="760">
</picture>

Measured with BenchmarkDotNet 0.15.8 on an Intel Core Ultra 7 255H, .NET 10.0.13, Windows 11. Full tables,
and what each number does and does not show, are in
[docs/benchmark-results/2026-10-21-1.2.0.md](docs/benchmark-results/2026-10-21-1.2.0.md), measured for 1.2.0 with
telemetry off. The machine's own noise moves MediatR's send between 32 and 42 ns across runs, so compare the
ratios rather than the times. 1.3.0 did not change the dispatch code; its run, on a machine short of memory, is in
[docs/benchmark-results/2026-10-23-1.3.0.md](docs/benchmark-results/2026-10-23-1.3.0.md).
1.4.0 changed none of the paths below either; what it made faster is in the [changelog](CHANGELOG.md#140---2026-10-25).
1.5.0 works out a pipeline's `[PipelineOrder]` on its first send and leaves the rest of each send as it was; its
numbers wait for the quiet-machine run in [#85](https://github.com/tunahanaliozturk/relevox/issues/85).
1.6.0 adds the bridge in a package of its own and changes none of the paths below.
1.7.0 adds a `net11.0` build of each package and the move from Mediator, and changes none of them either.
1.9.0 holds singleton handlers once per container, so a mediator resolved per scope allocates the same whatever
the number of handlers; the rows below hold one mediator and are unchanged, and the scope rows are in
[docs/benchmark-results/2026-11-18-held-handlers.md](docs/benchmark-results/2026-11-18-held-handlers.md).
With allocations:

| | MediatR 12.5 | Relevox | Relevox as a share of MediatR |
|---|---:|---:|---:|
| Send, through `ISender` | 37.0 ns, 128 B | 13.6 ns, 24 B | 0.37 |
| Send, through the generated mediator | 37.0 ns, 128 B | 9.5 ns, 24 B | 0.26 |
| Send with three behaviours | 100 ns, 656 B | 45.3 ns, 392 B | 0.45 |
| Publish to five handlers | 112 ns, 896 B | 44.5 ns, 120 B | 0.40 |
| Stream of 100 items | 2.80 µs, 592 B | 1.37 µs, 328 B | 0.49 |
| Register and send once | 92.5 µs | 3.8 µs | 0.04 |
| Eight request types in turn, of 500 | 64.4 ns | 22.3 ns | 0.35 |

Mediator 3.0, the other source-generated library, holds handlers as singletons by default, which Relevox does
on request; a typed send then takes about 1 ns in both. Mediator stays ahead on behaviours and publishing,
which it composes at build time. With transient handlers in both, Relevox's typed send is 8.8 ns against
Mediator's 29.6 ns. Mediator's handlers return `ValueTask`, so moving to it means rewriting them;
that is the trade [ADR 0002](docs/adr/0002-task-not-valuetask.md) explains.

## Quick start

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/project-layout-dark.png">
  <img src="docs/images/project-layout-light.png" alt="The API and test projects reference the application, which references Relevox and calls AddRelevox; libraries below it reference only Relevox.Contracts" width="800">
</picture>

The project that calls `AddRelevox` references `Relevox` and gets the one mediator. Libraries reference only
`Relevox.Contracts`, which has no dependencies. Projects above the application use its mediator.

```csharp
using Relevox;

builder.Services.AddRelevox();

public sealed record GetOrder(int Id) : IRequest<Order>;

public sealed class GetOrderHandler(OrderStore store) : IRequestHandler<GetOrder, Order>
{
    public Task<Order> Handle(GetOrder request, CancellationToken cancellationToken) =>
        store.FindAsync(request.Id, cancellationToken);
}

// Wherever ISender, IPublisher or IMediator is injected:
Order order = await sender.Send(new GetOrder(42), cancellationToken);
```

A new solution can start from a template instead. `relevox-webapi` writes a minimal API with Relevox registered,
one endpoint that sends a request, and a test project; `relevox-feature` adds a request, its handler and a test to
it. `--response none` writes a request with no response, and `--app-dir` and `--tests-dir` point it at a solution
under `src/` and `tests/`. The projects reference the Relevox version the templates were released with
([ADR 0030](docs/adr/0030-dotnet-new-templates.md)).

```bash
dotnet new install Relevox.Templates
dotnet new relevox-webapi -n Shop            # --framework net11.0 for .NET 11
cd Shop
dotnet new relevox-feature -n PlaceOrder --app Shop --response int
dotnet test
```

Behaviours, processors and lifetimes are configured as in MediatR:

```csharp
builder.Services.AddRelevox(options =>
{
    options.AddOpenBehavior(typeof(Validation<,>));
    options.AddOpenRequestPreProcessor(typeof(Stamp<>));
    options.HandlerLifetime = ServiceLifetime.Singleton;
});
```

## Moving from MediatR

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/migration-dark.png">
  <img src="docs/images/migration-light.png" alt="Swap the packages, run dotnet format analyzers with RVX0007, build. Tried on Clean Architecture and eShop with every test passing" width="880">
</picture>

The command rewrites `using MediatR`, `AddMediatR` and the scanning settings. In an IDE the same fix is
**Move from MediatR to Relevox**, applied to the whole solution. Both trials are written up in
[migration-trial.md](docs/migration-trial.md).

[docs/migration.md](docs/migration.md) has the details and the few deliberate differences.
Projects on Mediator (martinothamar/Mediator) have their own code fix, **Move from Mediator to Relevox**, and
their own guide, [docs/migration-from-mediator.md](docs/migration-from-mediator.md), tried on the Blazor Clean
Architecture template with its tests passing before and after.
In a solution too large to move in one pull request, `Relevox.MediatRBridge` runs MediatR and Relevox side by
side, so a team moves one feature at a time ([one feature at a time](docs/migration.md#one-feature-at-a-time)).
[samples/Migration](samples/Migration) holds the same order service on both libraries; CI runs the two and
fails if their output differs. [samples/Relevox.Samples.Web](samples/Relevox.Samples.Web) is an ASP.NET Core
minimal API on Relevox, with its [`.http` file](samples/Relevox.Samples.Web/Relevox.Samples.Web.http) and tests that
drive it over HTTP.

## Testing

`Relevox.Testing` has a `FakeMediator` that answers what the test set up and records what was sent and
published, in place of a mocked `IMediator`, and a recorder for the notifications the real mediator publishes
in an integration test. [docs/testing.md](docs/testing.md) shows both, next to the Moq version.

## Validation

`Relevox.FluentValidation` has the validation behaviour most MediatR applications copy from a template.
`options.AddValidation()` puts it in the pipeline, and the build gives it only to the requests that have a
FluentValidation validator, so the others pay nothing for it. An application with its own validation exception
derives from the behaviour. [docs/validation.md](docs/validation.md) shows both.

## Union types

On `net11.0` with C# 15, a handler can return a union, `public union FindResult(Order, NotFound);`, where it
would otherwise return a result library's type, and a union can be a request or a notification. A published union
runs the union's handlers, not those of the case it holds. [docs/unions.md](docs/unions.md) has what is tested.

## Telemetry

`options.Telemetry.Enabled = true` gives every send, publish and stream a span on the `Relevox` activity
source, named after the message, such as `send PlaceOrder`, and a `relevox.operation.duration` measurement on
the `Relevox` meter. [docs/telemetry.md](docs/telemetry.md) shows how to turn it on and what it emits. Off, it
costs a send nothing measurable; on with nothing listening, about 0.9 ns
([results](docs/benchmark-results/2026-10-21-telemetry.md)). The
[web sample](samples/Relevox.Samples.Web#seeing-the-telemetry) exports both over OTLP and shows how to watch them
in the standalone Aspire dashboard.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/telemetry-dashboard-dark.png">
  <img src="docs/images/telemetry-dashboard-light.png" alt="The Aspire dashboard showing one trace from the web sample: POST /orders/{id:int}/cancel, with send CancelOrder under it and publish OrderCancelled under that" width="900">
</picture>

## Message map

`<RelevoxMessageMap>true</RelevoxMessageMap>` makes the build write down what the project's mediator does: for
each request its handler and the behaviours and processors around it in the order they run, for each
notification its handlers, and where each message is sent from. It comes as JSON for tools and as Markdown that
GitHub renders, so a committed map shows a new handler or a reordered pipeline in the pull request, and a CI step
can fail when it is stale. [docs/message-map.md](docs/message-map.md) has the setup, every field, and what the
build cannot see.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/message-map-dark.png">
  <img src="docs/images/message-map-light.png" alt="Part of the web sample's message map as GitHub renders it: PlaceOrder, sent from Program.cs line 48, with a table of its pre-processor, behaviour and handler, and OrderCancelled, published from Orders.cs line 89, drawn as a diagram with its two handlers numbered in order" width="668">
</picture>

## How it works

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/how-it-works-dark.png">
  <img src="docs/images/how-it-works-light.png" alt="At build time the generator reads the handlers and writes RelevoxMediator, AddRelevox and diagnostics. At send time a typed overload or ISender goes to the handler, through behaviours when there are any" width="760">
</picture>

Nothing is scanned at run time. `ISender.Send` costs one frozen-dictionary lookup, however many requests there
are, and a request with no behaviours skips the pipeline entirely.

## Decisions

- [1. Source-generated dispatch](docs/adr/0001-source-generated-dispatch.md)
- [2. Handlers return Task, not ValueTask](docs/adr/0002-task-not-valuetask.md)
- [3. Target net10.0 only](docs/adr/0003-net10-only.md), extended by [25](docs/adr/0025-net11-alongside-net10.md)
- [4. Resolve handlers per call, by concrete type](docs/adr/0004-resolve-per-call.md), amended by [26](docs/adr/0026-singletons-held-per-container.md)
- [5. No `namespace MediatR` shim](docs/adr/0005-no-mediatr-namespace-shim.md)
- [6. Clean-room rule, and MediatR 12.5.0 as the test oracle](docs/adr/0006-clean-room.md)
- [7. `AddRelevox` lives in `Microsoft.Extensions.DependencyInjection`](docs/adr/0007-addrelevox-namespace.md)
- [8. Generic handlers are closed at build time](docs/adr/0008-generic-handlers.md)
- [9. Generic notification handlers also close at run time](docs/adr/0009-open-notification-handlers-at-run-time.md)
- [10. The name: Relevox](docs/adr/0010-name-relevox.md)
- [11. `Relevox.Internal` is a contract between generated code and the runtime](docs/adr/0011-internal-api-is-a-contract.md)
- [12. A testing package with a fake mediator and a notification recorder](docs/adr/0012-testing-package.md)
- [13. Telemetry names, and telemetry off by default](docs/adr/0013-telemetry-names.md)
- [14. The message map leaves the build inside the assembly](docs/adr/0014-message-map-output.md)
- [15. What the message map says, and how the build learns about behaviours](docs/adr/0015-message-map-content.md)
- [16. The Markdown view of the message map is written by the generator](docs/adr/0016-message-map-markdown.md)
- [17. The message map records where each message is sent from](docs/adr/0017-message-map-call-sites.md)
- [18. Architecture rules are Info by default and ship with the contracts](docs/adr/0018-architecture-rule-defaults.md)
- [19. Behaviours can be ordered by number, worked out on the first send](docs/adr/0019-pipeline-order.md)
- [20. The validation behaviour is closed at build time over the requests with a validator](docs/adr/0020-validation-package.md)
- [21. Projects using another project's mediator write their calls, and a jq recipe combines the maps](docs/adr/0021-solution-call-sites.md)
- [22. MediatR and Relevox side by side, routed by the message's interface](docs/adr/0022-mediatr-bridge.md)
- [23. No ValueTask handlers in 1.7](docs/adr/0023-no-valuetask-handlers.md)
- [24. Moving from the Mediator library](docs/adr/0024-moving-from-mediator.md)
- [25. net11.0 alongside net10.0, and two packages that stay pinned](docs/adr/0025-net11-alongside-net10.md)
- [26. Singleton handlers are held per container, scoped ones per mediator on first use](docs/adr/0026-singletons-held-per-container.md)
- [27. The documentation site is built by a script with one markdown library](docs/adr/0027-documentation-site-script.md)
- [28. Writing a missing handler or request](docs/adr/0028-writing-handlers-and-requests.md)
- [29. An options object passed to AddMediatR becomes a lambda](docs/adr/0029-options-object-to-lambda.md)
- [30. The dotnet new templates](docs/adr/0030-dotnet-new-templates.md)
- [31. RVX0003 keeps its id for a handler in another project, and gets a location and a fix](docs/adr/0031-rvx0003-across-projects.md)
- [32. A major version follows an accepted breaking change, not a date](docs/adr/0032-majors-follow-accepted-breaks.md)

## Roadmap

What comes next, version by version, is in [docs/roadmap.md](docs/roadmap.md).

## Building

The .NET 11 SDK builds everything, and the .NET 10 runtime is needed to run the `net10.0` half of the tests.
The packages target `net10.0` and `net11.0`; the test projects do too, so `dotnet run` needs `--framework`.

```bash
dotnet build Relevox.slnx
dotnet run --project tests/Relevox.SourceGenerator.Tests -f net11.0   # generator: output, diagnostics, incrementality
dotnet run --project tests/Relevox.DifferentialTests -f net11.0       # every scenario on MediatR 12.5.0 and on Relevox
bash eng/package-smoke.sh                                # pack, install into a new app on each framework, run it; test the templates' output
dotnet run --project tools/Relevox.LicenseAudit -- .       # every dependency permissively licensed
```

The diagrams in this file are drawn by `tools/diagrams.py`; `CHROME=<path to Chrome or Edge> python tools/diagrams.py`
renders them again after a change.

[CONTRIBUTING.md](CONTRIBUTING.md) has the ground rules, including the clean-room rule: no code from
MediatR 13 or later.

## Licence

MIT.
