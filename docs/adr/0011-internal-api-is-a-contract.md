# 11. Relevox.Internal is a contract between generated code and the runtime

Status: accepted
Date: 2026-10-19

## Context

The generated mediator calls public types in `Relevox.Internal`: `PipelineState`, `RequestPipeline`,
`ExceptionCatalog`, the built-in slots, `DeferredEnumerable`, `OpenNotificationHandlers`. They are public because
generated code in another assembly has to call them, and hidden with `EditorBrowsable(Never)` because nobody else
should.

Hiding them does not make them private. A library with a mediator of its own is compiled against the `Relevox`
version it referenced, and then runs inside an application that may bring a newer one. If a signature in
`Relevox.Internal` changed in between, the library's generated code would throw `MissingMethodException` the
first time it ran.

## Decision

Within a major version, `Relevox.Internal` only grows:

- types and members are added;
- none are removed;
- no signatures change;
- no behaviour that generated code relies on changes.

The same rule covers the public API. Once a version is on NuGet, the build checks it with package validation,
using the last release as the baseline. That compares every public member, `Relevox.Internal` included. A change that has to break it waits
for the next major version. In the meantime the generator emits calls to the new shape and keeps the old one
working.

## Consequences

- A library built against 1.0 keeps working in an application on any 1.x.
- `Relevox.Internal` costs as much care as the API users see, and the hidden types are not a free area for
  refactoring.

## Amendment, 2026-12-03: the behaviour is tested

Package validation compares signatures. A runtime that kept every signature and changed what generated code relies
on, such as what a member returns for an empty list, would pass it. So the behaviour is tested as well, by
[`tests/Relevox.CompatibilityTests`](../../tests/Relevox.CompatibilityTests).

**How.** [`tests/Relevox.CompatibilityTests.Library`](../../tests/Relevox.CompatibilityTests.Library) is a small
library that uses Relevox privately: internal requests and handlers, its own generated mediator, and a public
method that registers it. The test project restores and builds it once per release in its list, with a
`PackageReference` to that release on nuget.org, so the release's own generator, build task and buildTransitive
files write the library's mediator, exactly as for a user who built the library then. It then loads each build next
to the runtime built from this repository and runs, for every release: a send with a response, with and without an
open behaviour; a send with no response; a publish to three handlers, in order; a stream; an exception handler and
an exception action; pre and post processors added through the options; handlers held as singletons, per scope and
transient; and telemetry, from 1.2.0 on. The expected results are the same for every release. CI runs it in the
required `build` job on `net10.0` and `net11.0`. A library built with a release before 1.7.0, which shipped
`net10.0` only, is a `net10.0` assembly, and the `net11.0` run loads that, as an application on .NET 11 would.

The releases in the list are 1.0.1, the last 1.0; 1.2.0, which added the telemetry entry points; 1.5.0, from which
`PipelineState.Behaviors` returns null for an empty list; 1.7.0, the first with `net11.0`; and 1.9.0, which moved
where held handlers live ([ADR 0026](0026-singletons-held-per-container.md)). Each release from now on is added
([RELEASING.md](../../RELEASING.md)).

The library is built rather than compiled inside the test with Roslyn and the old generator's assembly. That would
be hermetic and faster, but it would skip the release's buildTransitive props and targets and its build task, and
pass whatever compiler options the test chose rather than the ones a build passes. A difference there is exactly
what the test exists to catch. The cost is that building the test project needs nuget.org, which the restore
already does.

The repository builds `Relevox.dll` as version 1.0.0.0, lower than the 1.9.0.0 a library built with 1.9.0
references, and .NET will not bind a reference to a lower version. Each build is therefore loaded in an assembly
load context of its own that hands it this repository's `Relevox` and `Relevox.Contracts` whatever version it asks
for. An application has the released assembly, never older than the library's, so that mapping stands in for the
version number and nothing else. A test checks that each build really references the release it names.

**What it does not cover.**

- Releases not in the list, such as 1.3.0, 1.4.x and 1.6.0. Their generated code is checked by package
  validation only.
- Features the library does not use: generic handlers, notification handlers closed at run time
  ([ADR 0009](0009-open-notification-handlers-at-run-time.md)), `[PipelineOrder]`, stream behaviours, custom
  publishers, the `object` overloads of `Send` and `Publish`, validation, and NativeAOT.
- Containers other than Microsoft's.
- A library and an application that both use Relevox in one container. Every generated `AddRelevox`, from 1.0.1
  on, throws when another project's has run on the same collection, in either order, because only one mediator can
  be `IMediator`. The tests pin that for every release. So the consequence below holds for a library that is the
  only mediator in its container, or that keeps its mediator in a container of its own, which the tests also show
  working next to an application's.
- A newer generator's code against an older runtime, which this ADR never promised.

## Alternatives considered

- **Version the entry points**, as in `PipelineStateV1` and `PipelineStateV2` side by side. The rule above
  needs this anyway, at the moment something has to break. Starting with it would put a version number on
  every type before there is a reason to.
- **Generate everything into each assembly**, with no shared runtime types. That would mean no binary contract
  at all, but every library would carry its own copy of the pipeline. Every copy would need fixing for a bug,
  and the singleton slots (`BuiltInSlot`) that one container shares would no longer be shared.
