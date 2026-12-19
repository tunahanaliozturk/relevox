# Changelog

All notable changes to this project are written down here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Code that earlier releases generated is run against the current runtime in CI: a small library that uses Relevox
  privately is built with the generators of 1.0.1, 1.2.0, 1.5.0, 1.7.0 and 1.9.0 and exercised against the
  `Relevox.dll` of this repository, which is what [ADR 0011](docs/adr/0011-internal-api-is-a-contract.md) promises
  works (#197). Every combination passes. `docs/compatibility.md` now says that such a library keeps its mediator
  in a container of its own: a second `AddRelevox` on one collection throws, as it always has.

### Changed

- There is no major version on the calendar. What the roadmap numbered 2.1 to 3.4 ships as 1.10 to 1.19, and a
  major version is made when a breaking change is accepted
  ([ADR 0032](docs/adr/0032-majors-follow-accepted-breaks.md), #59). Reading the code after 1.9.0 found almost
  nothing for a 2.0 to clear.

## [1.9.0] - 2026-12-03

The first ten minutes, and the performance work that was planned as 1.8. A missing handler is one code fix away
(RVX0001), a handler another project cannot reach is another (RVX0003), and `dotnet new relevox-webapi` and
`relevox-feature` write a project and a feature that build and pass their tests. The documentation is a site,
https://tunahanaliozturk.github.io/relevox/, with a page per rule that each rule's help link opens. The MediatR
and Mediator migrations leave less to a person: documentation `cref`s and an options object passed to
`AddMediatR` are moved, and a third real migration, a modular monolith with three mediators, is written up. A
mediator resolved per scope no longer grows with the number of handlers
([ADR 0026](docs/adr/0026-singletons-held-per-container.md)), and the generator does less on each edit. There is
no 1.8.0: its work is here. The benchmark tables in the README are still those of 1.3.0; the full run on a quiet
machine is tracked in [#85](https://github.com/tunahanaliozturk/relevox/issues/85).

### Added

- RVX0003 has a code fix, **Make the handler reachable from 'App'**, for a handler in another project of the
  solution: it makes a private or protected handler, request or response `internal` and adds
  `InternalsVisibleTo` for the calling project to the declaring one, in its `AssemblyInfo.cs` or beside the
  handler, never in a new file ([ADR 0031](docs/adr/0031-rvx0003-across-projects.md), #189). With its fix-all,
  `dotnet format analyzers --diagnostics RVX0003` makes every such handler reachable from the command line. A
  generic handler is fixed too, by changing its open definition. A handler nested in a private type, a file-local
  type and a handler from a package get no fix.
- `relevox-feature --response none` writes a request implementing `IRequest` with a `Task`-returning
  `IRequestHandler<TRequest>` handler and a test. `--app-dir` and `--tests-dir` set the application and test
  folders (default `<app>` and `<app>.Tests`), so solutions under `src/` and `tests/` work. The smoke script now
  fails when a package version written in a template differs from `Directory.Packages.props` (#181).
- The RVX0007 code fix turns an options object passed to `AddMediatR` into the lambda `AddRelevox` takes, when
  the object is made in the call or in a local filled in by plain statements and used nowhere else
  ([ADR 0029](docs/adr/0029-options-object-to-lambda.md), #62). It moves those statements past others only when
  neither can affect the other. Shapes it cannot move without risk keep their compiler error; the MediatR names
  inside them are still moved.
- `Relevox.Templates`, a `dotnet new` template package released with the other packages
  ([ADR 0030](docs/adr/0030-dotnet-new-templates.md), #174). `relevox-webapi` writes a minimal API with Relevox
  registered, one endpoint that sends a request, and an xUnit test project, for `net10.0` (default) or `net11.0`.
  `relevox-feature` adds a request, its handler and a test to that layout:
  `dotnet new relevox-feature -n PlaceOrder --app Shop --response int`. The generated projects reference the
  Relevox version the templates were released with.
- RVX0001 has a code fix, **Add handler 'PingHandler'**, that writes the missing handler in a new file next to the
  request: the matching interface and `Handle` signature, the request's namespace, only the usings the project
  lacks (global usings count), and a body that throws `NotImplementedException`. It has no *Fix all* on purpose
  ([ADR 0028](docs/adr/0028-writing-handlers-and-requests.md), #173).
- Refactorings on a type's declaration: **Make 'Ping' a request**, with or without its handler; **Add handler** on
  a request with no handler, available as you type; and **Add request 'Ping'** on a handler whose request, stream
  request or notification does not exist yet (#173).
- A documentation site at https://tunahanaliozturk.github.io/relevox/, built from the README and `docs/` by
  `tools/site.py` with one pinned markdown library ([ADR 0027](docs/adr/0027-documentation-site-script.md)). Each
  RVX rule has its own page under `rules/`. Every pull request builds the site and fails on a link or anchor that
  leads nowhere; main publishes it with GitHub Pages (#175).
- C# 15 union types on `net11.0`, as responses, stream items, requests and notifications, are tested and
  documented in `docs/unions.md` (#159). They already worked, as any other type does; now a change that broke
  them would fail CI. A published union runs the union's handlers, not those of its case. The NativeAOT sample
  checks a union response and a union notification on `net11.0`. Nothing in the packages changes.

### Changed

- RVX0003 for a handler in another project is reported at the project's first `AddRelevox` call, where it had
  no location, and names the handler and its project (#189). It says what is true of the handler and of the
  request, response and exception types it handles: private, nested in a private type, or internal. It used to
  say "is internal to" for all of them, which sent people to `InternalsVisibleTo` for handlers it cannot help
  (#188). A handler in the project itself gets the specific reason too, where it said "is not accessible from the
  rest of this assembly". Its id and severity do not change.
- RVX0017 moves Mediator names in documentation `cref`s, so a project that builds its documentation with warnings
  as errors still builds after the fix (#183). A `cref` is moved as a whole, by ADR 0024's table
  (`ICommandHandler{TCommand}` becomes `IRequestHandler{TCommand, Unit}`), and only when the result resolves into
  Relevox; inside a handler or message that is moved, it moves with the type, and one through an alias of
  `Mediator` keeps the alias. One with no Relevox counterpart, one that would name a type of your own, and one
  that does not parse are left for the compiler.
- A third migration trial is written up: a modular monolith on MediatR 12.4.1 with handlers in seven projects and
  three mediators, moved with the command-line fix; its tests pass before and after
  ([docs/migration-trial.md](docs/migration-trial.md), #176). The MediatR guide now covers several projects calling
  `AddMediatR`, references that come through another project, the scan's assembly list not being kept, private
  nested handlers and RVX0003, and handler classes registered by hand keeping their own lifetime.
- The migration guide has a section for solutions that use central package management: the
  `Directory.Packages.props` and `Directory.Build.props` changes, that the code fix does not edit MSBuild files,
  and a search for what is left (#60).
- RVX0007 and its code fix move `MediatR` names in documentation `cref`s, in `<see>`, `<seealso>`, `<exception>`
  and `<inheritdoc>` alike, so a build with documentation generation and warnings as errors no longer breaks on
  them after the migration (#61). A `cref` whose counterpart is not a Relevox type or member, such as
  `MediatR.Mediator`, is left for the compiler's CS1574.
- RVX0001 names the handler, its file and each reason it is left out when the request's only handler is in
  generated code, and **Add handler** is not offered for it, since that would write a duplicate (#63). Its id,
  severity and which handlers count do not change.
- The repository compiles as C# 14 (`LangVersion` 14.0) instead of `preview`, which under the .NET 11 SDK had
  started to mean C# 15 with its preview features. Nothing in the packages' API or behaviour changes.
- The generator no longer binds every `Send`, `Publish` and `CreateStream` call on each edit when the message map
  is off, which is the default. In a project of 2,500 handlers, a file each, sending each request once, an edit
  went from 854 to 1,366 ms of generator time to 549 to 600 ms. With the map on the cost is unchanged. The
  generated code is the same byte for byte
  ([docs/benchmark-results/2026-11-17-edit-cost.md](docs/benchmark-results/2026-11-17-edit-cost.md), #166).
- A singleton handler is held once per container instead of once per mediator, and a scoped one by its mediator
  in storage created on first use, so the generated mediator no longer has a field per handler in the assembly
  ([ADR 0026](docs/adr/0026-singletons-held-per-container.md), #165). Resolving `ISender` from a new scope and
  sending once allocated 1,096, 4,696 and 22,696 bytes at 100, 500 and 2,500 request types, and now allocates 216
  at each, and at 2,500 the send took 105 to 125 ns where it took 1,781 to 2,536. With singleton handlers in the
  main benchmarks, 264 bytes became 192, and a new mediator sending to a singleton the container already holds
  asks it for one thing, the held handlers, where it asked for the pipeline state and the handler. Rows that hold
  one mediator allocate what they did
  ([docs/benchmark-results/2026-11-18-held-handlers.md](docs/benchmark-results/2026-11-18-held-handlers.md)).
  Lifetimes are now read once per container, when it builds its first mediator, rather than once per
  `AddRelevox` call.

### Fixed

- RVX0007 no longer reports or moves a documentation `cref` that does not parse. It moved the part that parsed and
  left the compiler's CS1584 on a `cref` the fix had touched (#192).
- Every RVX rule's help link points at its page on the documentation site,
  `https://tunahanaliozturk.github.io/relevox/rules/rvxNNNN.html`, instead of `docs/diagnostics.md` on GitHub.
  Links in earlier versions keep working. A test checks that every rule has a section, so a new rule cannot ship
  with a dead link (#178).
- ADR 0004 said singleton behaviours were resolved once and held. They are resolved on every send, as in MediatR,
  and that stays: for all-singleton behaviours the container returns one cached array, so holding them would save
  a lookup of about 8 ns and no bytes. The ADR now says so.

## [1.7.0] - 2026-11-17

Moving from Mediator, and .NET 11. RVX0017 and its code fix move a project off martinothamar/Mediator 3.x the way
RVX0007 does for MediatR, and `docs/migration-from-mediator.md` has the steps, what the fix leaves and what
behaves differently, from moving a real Blazor application with its 53 tests passing before and after. The
packages now ship `net11.0` next to `net10.0`. `ValueTask` handlers were measured and left out
([ADR 0023](docs/adr/0023-no-valuetask-handlers.md)).

### Added

- `net11.0` as a second target framework of `Relevox`, `Relevox.Contracts`, `Relevox.Testing`,
  `Relevox.FluentValidation` and `Relevox.MediatRBridge`. `net10.0` stays. The tests, the web sample and the
  NativeAOT sample build and run on both, and the package smoke test installs the packages into an application
  on each ([ADR 0025](docs/adr/0025-net11-alongside-net10.md)).
- RVX0017, an Info diagnostic for Mediator code left once the Mediator package (martinothamar/Mediator 3.0.2) is
  removed, and the code fix **Move from Mediator to Relevox**, so one *Fix all in: Solution* moves a project that
  uses it, as RVX0007 does for MediatR (#145). It renames the namespace, rewrites each command, query, handler and
  behaviour as a whole (commands and queries to requests, `ValueTask` to `Task`, `next(message, cancellationToken)`
  to `next(cancellationToken)`) and turns `AddMediator(...)` into `AddRelevox(...)` with Mediator's lifetime
  written out. What it leaves for a person is listed with the diagnostic and in
  [ADR 0024](docs/adr/0024-moving-from-mediator.md).
- [docs/migration-from-mediator.md](docs/migration-from-mediator.md): the steps, what maps to what, what the fix
  leaves and what to write instead, and what behaves differently afterwards. It comes from moving the Blazor
  Clean Architecture template off Mediator 3.0.2 with its 53 tests passing before and after, written up in
  [docs/migration-trial.md](docs/migration-trial.md#blazor-clean-architecture-on-mediator) (#146). The trial
  changed the fix: a returned `ValueTask` of the project's own gets `.AsTask()`, `next(...).AsTask()` in a
  behaviour loses the `.AsTask()`, a notification publisher of the project's own no longer stops the registration
  from moving, and `MessageExceptionHandler` subclasses are left out of the behaviours, since Relevox finds
  exception handlers at build time.

### Fixed

- RVX0007 and RVX0017 are reported in files with an `<auto-generated>` header, which scaffolding tools write on
  code that is then kept by hand, and still not in files a tool wrote, such as a source generator's `*.g.cs`.
  *Fix all* still skips header files; the migration guides say how to include them.

### Changed

- Dependency versions in the repository, none of which changes what a package asks of an application:
  FluentValidation 12.2.0, OpenTelemetry 1.21.0 (the web sample), Microsoft.Extensions 10.0.15 for `net10.0` and
  11.0.0 for `net11.0`, NJsonSchema 11.6.2, xunit.v3 4.0.3, Microsoft.Build.Utilities.Core 18.12.2 and
  Microsoft.CodeAnalysis.Analyzers 5.12.0. Roslyn stays at 5.0.0 and System.Reflection.Metadata at 9.0.0 on
  purpose, and Dependabot is told to leave them ([ADR 0025](docs/adr/0025-net11-alongside-net10.md)).
- The repository builds with the .NET 11 SDK (`global.json`). The packages' own minimum versions of
  Microsoft.Extensions.DependencyInjection.Abstractions, FluentValidation and MediatR are unchanged.

## [1.6.0] - 2026-10-30

One feature at a time: the new `Relevox.MediatRBridge` package runs MediatR and Relevox side by side, so a
solution too large to move in one pull request can move a feature per pull request. RVX0014 and RVX0016 say what
is left and when the bridge can go, and the message map lists each message not moved yet. The shared differential
scenarios also run half moved through the bridge, and the 14 of 116 that differ from MediatR alone are listed in
`docs/compatibility.md`. RVX0015 is the only new warning, and it fires only in a build that uses the bridge.

### Added

- The message map of a project that sees MediatR has `notMoved`, each message still handled on MediatR in the
  project and the projects it references, and its Markdown view a "Not moved yet" table. A map without MediatR
  is unchanged (#132).
- `Relevox.MediatRBridge`, a new package, runs MediatR and Relevox side by side so a solution can move one
  feature at a time. `services.AddMediatRBridge()` takes MediatR's `IMediator`, `ISender` and `IPublisher`: a
  message whose type implements Relevox's interface goes to Relevox, anything else to MediatR's own mediator. A
  notification with handlers on both sides runs MediatR's, then Relevox's. Works with MediatR 12.0 and later
  (ADR 0022, #130).
- RVX0014 (Info) counts the handlers, behaviours and processors still on MediatR at the `AddMediatRBridge` call,
  RVX0016 (Info) says when no handler is left so the bridge can go, and RVX0015 (Warning) points at a MediatR
  behaviour or processor without Relevox's interface, which requests moved to Relevox skip. RVX0015 fires only
  where the bridge is in use, so no build without it gets a new warning (#132).
- `docs/migration-trial.md` has Clean Architecture moved off MediatR 14.2.0 a second time, through the bridge in
  six steps with all 33 tests passing after each, and `docs/migration.md` how to move a behaviour that has to
  serve both libraries (#133).

## [1.5.1] - 2026-10-26

Documentation only; the code is that of 1.5.0.

### Changed

- The `Relevox` package README, the one nuget.org shows, lists `Relevox.FluentValidation` with the other packages
  and has a diagram of the send, publish and stream flows.

## [1.5.0] - 2026-10-26

Pipeline order and validation: `[PipelineOrder]` places behaviours by number, the new `Relevox.FluentValidation`
package validates only the requests that have a validator, and a project that uses another project's mediator now
writes its calls to the message map, so a solution can check that every request is sent from somewhere.
Constrained exception handlers also run at every class the solution declares below their constraint, as
MediatR's do. RVX0013 is Info, so moving to 1.5.0 adds no warning to any build.

### Fixed

- An open exception handler or action constrained to an exception class, such as `where TException :
  DomainException`, now also runs at each class below it that the solution declares, abstract ones included, as
  MediatR's does: a thrown `NotFoundException : DomainException` reaches it at both classes, where 1.4 reached it
  once (#101). Classes declared only in packages are still not looked up.

### Added

- `[PipelineOrder(n)]` on a pipeline or stream behaviour places it by number instead of by registration order:
  lower runs further out, a behaviour without it counts as 0, built-ins included, and equal numbers keep
  registration order, so nothing moves where it is not used (#97, ADR 0019). The order is worked out on the
  first send of each request type; one whose behaviours it moves gets one new array per send. The message map
  lists behaviours in that order and gives each ordered one an `order` field, a compatible schema change.
- `Relevox.FluentValidation`, a new package (#100, ADR 0020): `options.AddValidation()` adds a behaviour that runs
  a request's FluentValidation validators one after another and throws their failures together, as
  FluentValidation's `ValidationException`. The generated `AddRelevox` registers it only for the requests a
  validator was found for in the project and its references, so a request without one gets no behaviour. A
  class derived from the behaviour, passed to `AddValidation`, throws an exception of the application's own
  ([docs/validation.md](docs/validation.md)). The message map lists it under those requests.
- With `RelevoxMessageMap` on, a project that uses another project's mediator, such as a web project above the
  application layer, writes a map of the calls it makes, in a new `calls` field, where it wrote nothing before;
  one that makes no calls still gets no files (#89, ADR 0021). [docs/message-map-combine.jq](docs/message-map-combine.jq)
  combines a solution's maps into one view with every project's calls, and
  [docs/message-map.md](docs/message-map.md#requests-nothing-sends) shows a CI step on top of it that fails on a
  request no project sends. Both are compatible schema changes.
- RVX0013, Info: two pipeline or stream behaviours that could run for the same request with the same
  `PipelineOrder`, which then run in registration order (#98).
- [docs/compatibility.md](docs/compatibility.md#the-pipeline) shows how an open behaviour with generic
  constraints, on the request or on the response, runs only for the requests they allow, and a differential
  scenario pins both against MediatR (#99).

## [1.4.1] - 2026-10-26

Dependency updates only; the API and generated code are those of 1.4.0.

### Changed

- `Relevox.Build`, the message map task, now compiles against `Microsoft.Build.Utilities.Core` 18.11.0 instead of
  17.14.28. The package ships none of MSBuild's assemblies and their version stays 15.1.0.0, so the task loads
  in the same hosts as before. `System.Reflection.Metadata` stays at 9.0.0: 10.x would make the generator and
  analyzers reference `System.Collections.Immutable` 10.0.0.0, which a host with 9.x cannot load.
- CI uses `github/codeql-action` 4.39.1.

## [1.4.0] - 2026-10-25

Architecture rules: the analyzers point out handlers that send other requests or each other in a cycle,
pipeline code that blocks on a task, and notifications published from a layer that should not publish them.
Every one is a suggestion until a project raises it in `.editorconfig`, so moving to 1.4.0 adds no warning to
any build; ADR 0018 records why. The pre- and post-processor behaviours also got faster.

### Added

- Architecture rules, Info by default so an upgrade adds no warning to any build, shipped in `Relevox.Contracts`
  so they run where the handlers are (ADR 0018). Raise any of them in `.editorconfig` to enforce it
  ([docs/diagnostics.md](docs/diagnostics.md#architecture-rules)).
- RVX0008: a handler that sends another request or creates a stream, which runs a second pipeline inside the
  first.
- RVX0009: handlers in the project that send each other in a cycle, reported at each send with the way back,
  such as `A -> B -> C -> A`.
- RVX0010: `.Result`, `.Wait()` or `.GetAwaiter().GetResult()` on a task inside a handler, behaviour or
  processor. A task that is plainly finished, such as `Task.FromResult(x)`, is not reported.
- RVX0011: a notification published from a layer its kind may not be published from, with layers and rules in
  `.editorconfig` (`relevox.layer.domain = MyApp.Domain`, `relevox.publish_from.infrastructure =
  MyApp.Domain.Common.BaseEvent`). Nothing is checked until a project defines them.
- RVX0012, a warning: a layer setting RVX0011 cannot use, such as a `publish_from` for a layer no setting defines.
- [docs/diagnostics.md](docs/diagnostics.md#a-handler-that-does-not-pass-its-token-on) recommends raising .NET's
  CA2016 for handlers that do not pass their `CancellationToken` on, instead of a Relevox rule (#50).

### Performance

- `Send(object)` for a request without a response boxes `Unit` once instead of on every send, 24 bytes less.
- The pre- and post-processor behaviours build no state machine while their processors and the rest of the
  pipeline finish synchronously, and return the pipeline's own task instead of a new one: a request whose pre- and
  post-processor run went from 121.9 ns and 552 bytes to 94.1 ns and 408 bytes, in a new `BuiltInBenchmarks` row.
  They still behave as MediatR's `async` behaviours: anything thrown ends up in the returned task, faulted or
  canceled, and changes the handler makes to the execution context, such as an `AsyncLocal<T>`, are put back.

## [1.3.0] - 2026-10-23

The message map, off by default: a project that turns it on gets a JSON and a Markdown file listing what its
mediator dispatches, each pipeline in the order it runs, and where each message is sent from, to commit and
check in CI. [docs/message-map.md](docs/message-map.md) shows how; ADRs 0014 to 0017 record the decisions.

### Added

- The message map switch: `<RelevoxMessageMap>true</RelevoxMessageMap>` in a project writes a JSON map of what
  its mediator dispatches to `obj/<configuration>/<framework>/relevox-message-map.json`, or to
  `RelevoxMessageMapPath` ([docs/message-map.md](docs/message-map.md), ADR 0014). The generator compiles the
  map into the assembly and an MSBuild task in the package copies it out, only when it changed. Off by default;
  with it off, the generated code is unchanged.
- Message map schema version 1 ([docs/message-map.md](docs/message-map.md), ADR 0015): for each request its
  handler, response, behaviours, pre- and post-processors, exception actions and handlers in the order they run,
  and the project of each; streams the same way; each notification with its handlers in order. Behaviours are
  read from the `AddRelevox` options lambda, open ones checked against each request's constraints; registrations
  the build cannot read are listed under `unread`. The JSON schema is
  [docs/message-map.schema.json](docs/message-map.schema.json). Within 1.x fields are only added.
- A Markdown view of the message map next to the JSON, `relevox-message-map.md` (ADR 0016): a table per request
  and stream with its pipeline in order, and a Mermaid diagram per notification with its handlers, both rendered
  by GitHub.
- Call sites in the message map (ADR 0017): each request, stream and notification lists the `Send`,
  `Publish` and `CreateStream` calls in the project that pass it, by file relative to the project and line.
- [docs/message-map.md](docs/message-map.md) shows how to commit the map and fail a GitHub Actions build when it
  is stale; this repository's CI runs that step on the package smoke application. The map was checked by hand
  on eShop ([docs/migration-trial.md](docs/migration-trial.md)).

### Performance

- No change to dispatch: the runtime and the code the generator writes for it are the same as in 1.2.0. Every
  benchmark was run again on this code, on a machine short of memory, so every library's times are higher than
  in the 1.2.0 run and the ratios agree within noise ([results](docs/benchmark-results/2026-10-23-1.3.0.md)).

## [1.2.0] - 2026-10-21

OpenTelemetry tracing and metrics, off by default. The names are fixed in
[ADR 0013](docs/adr/0013-telemetry-names.md) and do not change within 1.x; [docs/telemetry.md](docs/telemetry.md)
shows how to turn them on and what they emit.

### Added

- Spans for `Send`, `Publish` and `CreateStream` on the `Relevox` activity source, turned on with
  `options.Telemetry.Enabled = true` ([docs/telemetry.md](docs/telemetry.md), ADR 0013). Span names and
  attributes come from constants in the generated code. A failure sets the span status to `Error`, adds
  `error.type` and an exception event, and reaches the caller unchanged. A stream gets one span per
  enumeration, and a notification type known only at run time is named from its type. Off by default; with it
  off, each call reads one flag.
- The `relevox.operation.duration` histogram, in seconds, on the `Relevox` meter, under the same switch. Each
  measurement carries `relevox.operation` and `relevox.message.type`, and `error.type` when the operation
  failed, so errors per message type are a query rather than a second instrument.
- `options.Telemetry.NotificationHandlerSpans`, which gives each notification handler a span of its own,
  `handle OrderPlaced`, tagged with `relevox.handler.type`, under the publish span. A failing handler's span is
  marked `Error`. It works with `ForeachAwaitPublisher`, `TaskWhenAllPublisher` and a custom publisher, and for
  notification types known only at run time. Off by default even with telemetry on; with it off, a publish does
  no extra work per handler.
- `RelevoxTelemetry.SourceName`, for `AddSource` and `AddMeter`.
- The web sample exports its spans and metrics over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, and its
  README shows how to watch them in the standalone Aspire dashboard.

### Performance

- Telemetry off costs a send one flag read: 1.08 ns for a singleton handler's typed send, against 1.06 ns in the
  send benchmark. On with nothing listening, 2.0 ns; on with a listener, about 230 ns and 576 B, almost all of it
  the `Activity`. Every benchmark was run on this code
  ([results](docs/benchmark-results/2026-10-21-1.2.0.md), [telemetry](docs/benchmark-results/2026-10-21-telemetry.md)).

## [1.1.0] - 2026-10-20

### Added

- `Relevox.Testing`, a package for test projects ([docs/testing.md](docs/testing.md), [ADR 0012](docs/adr/0012-testing-package.md)):
  - `FakeMediator`, an `IMediator` for unit tests. It answers what the test set up with `Setup`, `SetupAsync`,
    `SetupStream` and `Throws`, records what was sent and published, and fails a request nobody set up with its
    type name instead of answering `default`.
  - `AddRelevoxNotificationRecorder` and `NotificationRecorder`, which record every notification the real
    mediator publishes while the application's handlers run as before.

### Changed

- A handler written as a `struct` is reported as RVX0003, an error, instead of being dropped without a word,
  which left only RVX0001 on its request. A project with one fails to build until it is made a class; under
  1.0 such a handler never ran.
- Packing compares each package's public API, `Relevox.Internal` included, with the last release and fails on a
  breaking change, as [ADR 0011](docs/adr/0011-internal-api-is-a-contract.md) promises.

### Fixed

- A generic exception handler or action constrained to one exception class, such as
  `where TException : DomainException`, runs instead of being reported as RVX0004. Only requests that meet its
  request type parameter's constraints look it up, which is new for every generic exception handler: one used
  to put every request on the exception path. [compatibility.md](docs/compatibility.md) states the remaining
  difference from MediatR.
- `IEnumerable<INotificationHandler<T>>` for an abstract or interface notification type holds the same handlers
  as MediatR's, base-type handlers included.
- Generated code compiles with handlers whose nullable annotations differ from their messages': a handler
  compiled with nullable annotations off for a request declared `IRequest<string?>` (CS8631), a generic
  notification handler closed over `Envelope<string?>` (CS8619), and handlers for `Envelope<string>` and
  `Envelope<string?>` side by side (CS8620).
- With `HandlerLifetime = Singleton`, a handler the application registered again as transient after
  `AddRelevox` was still held by the mediator, so one instance was shared where the container hands out a new
  one each time. Which handlers the mediator may hold is now read when the first mediator is built.

Every benchmark was run again on this code ([results](docs/benchmark-results/2026-10-20-1.1.0.md)). Nothing on the
send, publish or stream paths changed; registering allocates 2 KB more.

## [1.0.1] - 2026-10-20

### Fixed

- A request with no behaviours is sent straight to its handler again. Since the built-in behaviours became
  slots, before 1.0.0, such a request was remembered as having a pipeline after its first send, so every send
  asked the container for an empty list of behaviours: about 10 ns more per send, and a singleton handler's
  typed send went from under 1 ns to about 11 ns. The README showed numbers measured before that change.
  Every benchmark has been run again ([results](docs/benchmark-results/2026-10-20-1.0.1.md)), and the README
  shows the new numbers.
- `AddRelevox` registers every handler under its interface as well as its class, as MediatR does. Code that took
  a handler as `IRequestHandler<TRequest, TResponse>`, `IStreamRequestHandler<TRequest, TResponse>` or
  `IEnumerable<INotificationHandler<TNotification>>` compiled after moving from MediatR and then failed when the
  container was built or the class was first resolved. A real migration found it: one query handler called
  another through its interface. The interface registrations hand out the class registration, with its
  lifetime, so they return the instance the mediator uses; one the application made under the interface itself
  is kept. [compatibility.md](docs/compatibility.md) lists the two cases where the list of notification handlers
  is still shorter than MediatR's. Registering costs about 0.5 µs more for the benchmark's handlers; sending is
  unchanged.
- A keyed registration the application made before `AddRelevox` no longer stops the unkeyed handler being
  registered.

## [1.0.0] - 2026-10-19

The first release. Relevox is a mediator for .NET 10 whose dispatch is written by a source generator while the
project builds, with the same handler signatures as MediatR 12. Moving over changes packages, `using` directives
and one registration call; the [migration guide](docs/migration.md) covers it, and
[compatibility.md](docs/compatibility.md) lists what matches MediatR and what differs on purpose.

### Packages

- `Relevox`, for the application that calls `AddRelevox`. It brings the source generator.
- `Relevox.Contracts`, for every other project. It has no dependencies, and brings the analyzer and code fix that
  move code from MediatR.

### Added

- Requests, notifications and streams with MediatR 12's names and signatures: `IRequest`, `IRequestHandler`,
  `INotificationHandler` and its synchronous base `NotificationHandler`, `IStreamRequest`, `IStreamRequestHandler`,
  `ISender`, `IPublisher`, `IMediator` and `Unit`. A test checks every public type of MediatR 12.5 for a
  counterpart.
- Pipeline and stream behaviours, pre and post processors, exception handlers and exception actions, registered
  and ordered by MediatR 12's rules. `ForeachAwaitPublisher`, `TaskWhenAllPublisher` and custom
  `INotificationPublisher`s.
- A generated `RelevoxMediator` with a typed `Send`, `Publish` or `CreateStream` overload for each message, which
  calls the handler with nothing to look up. `ISender` and `IPublisher` find the message's runtime type with one
  dictionary lookup.
- `AddRelevox`, which registers every handler by its concrete type with no assembly scanning. `RelevoxOptions`
  has each MediatR configuration member that still means something without scanning, plus `HandlerLifetime`,
  and sits in `Microsoft.Extensions.DependencyInjection` as MediatR's configuration does. An `IMediator` the
  application registered first, such as a test double, is kept.
- Generic handlers, closed while the project builds over the types that satisfy their constraints. A generic
  notification handler is also closed at run time over a notification type the build never saw
  ([ADR 0009](docs/adr/0009-open-notification-handlers-at-run-time.md)).
- NativeAOT and trimming without annotations, checked by a sample published with NativeAOT in CI.
- Stack traces without the mediator's own frames between your handlers and behaviours, and a debugger that steps
  through dispatch into the handler.
- Diagnostics, each with a [help page](docs/diagnostics.md):
  - `RVX0001`: a request has no handler.
  - `RVX0002`: a request has more than one handler.
  - `RVX0003`: a handler that generated code cannot call.
  - `RVX0004`: a generic handler that cannot be registered, and why.
  - `RVX0005`: a referenced project has its own mediator.
  - `RVX0006`: an `AddRelevox` call that would register another project's mediator.
  - `RVX0007`: MediatR code left after the package swap, with the code fix **Move from MediatR to Relevox**. It
    runs as one "Fix all in solution" in an IDE, or as
    `dotnet format analyzers --diagnostics RVX0007 --severity info`.

### Performance

Measured against MediatR 12.5.0 and published with the hardware named in
[docs/benchmark-results](docs/benchmark-results/2026-10-17-m4.md). A send through the generated mediator takes about a quarter of
MediatR's time, through `ISender` under half, and registering and sending once about a thirtieth.

### Tried on real projects

Jason Taylor's Clean Architecture template on MediatR 14.2.0 and Microsoft's eShop on MediatR 13.1.0 were moved
over with the package swap and the one command, every test passing before and after
([migration-trial.md](docs/migration-trial.md)).
