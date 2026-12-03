# Roadmap

**MediatR without the license, plus everything a compiler can see.**

Relevox keeps MediatR 12's handler signatures and behaviour, so moving over is a package swap and one code fix.
What it adds comes from writing the dispatch at build time: the compiler sees every request, handler and
behaviour, and every notification type the code names, and the versions below turn that into features. A
notification type that exists only at run time, such as `EntityCreated<T>` closed inside a generic base class,
is the exception: it is dispatched at run time ([ADR 0009](adr/0009-open-notification-handlers-at-run-time.md)),
and the message map and analyzers cannot list it.

The plan lives on GitHub. Each minor version is a [milestone](https://github.com/tunahanaliozturk/relevox/milestones),
and the pinned [Roadmap issue](https://github.com/tunahanaliozturk/relevox/issues/64) explains how it works,
links every issue and lists what is not planned. Dates are estimates, and a problem reported by someone using
Relevox comes before the plan. Shipped versions are in [CHANGELOG.md](../CHANGELOG.md).

| Version | Theme |
| --- | --- |
| 1.2 | **OpenTelemetry.** Spans and metrics for `Send`, `Publish` and `CreateStream`, off by default, with names fixed at build time and no reflection. |
| 1.3 | **Message map.** A JSON and Markdown file listing each message's handler, pipeline and senders, to read and to review in pull requests. |
| 1.4 | **Architecture analyzers.** Opt-in rules for nested sends, blocking on tasks, unused cancellation tokens, requests nobody sends and layer boundaries. |
| 1.5 | **Pipeline control and validation.** Explicit behaviour order, and a FluentValidation package that adds nothing to requests without a validator. |
| 1.6 | **One feature at a time.** MediatR and Relevox run side by side through `Relevox.MediatRBridge`, so a large solution moves in small pull requests. |
| 1.7 | **Moving from Mediator.** A code fix for projects on the Mediator library, tried on a real one. Handlers stay on `Task`: a `ValueTask` handler behind `ISender` measured slower, not faster ([ADR 0023](adr/0023-no-valuetask-handlers.md)). |
| 1.8 | **Performance and scale.** Singleton handlers held once per container, less generator work per edit, and a scale benchmark up to 5,000 messages. Released as part of 1.9; the published run waits for the benchmark machine of 1.14. |
| 1.9 | **Developer experience.** Code fixes that write handlers, `dotnet new` templates and a documentation site. |
| 1.10 | **From MediatR 9, 10 and 11.** Code fixes for what MediatR 12 changed, so older applications move in one step. |
| 1.11 | **Publish strategies.** One after another, in parallel or continuing on error, chosen per notification at build time, with handler order. |
| 1.12 | **Ready-made behaviours.** Logging, slow request, exception and transaction behaviours, attached only to the requests that need them. |
| 1.13 | **Compile-time checks, round two.** Captive dependencies, notifications nobody handles, CQRS rules and behaviours that never call `next`. |
| 1.14 | **Performance.** Every addition since 1.9 measured on a repeatable benchmark machine, the full run the README tables wait for, and NativeAOT size reduced. |
| 1.15 | **ASP.NET Core endpoints.** `MapRequest<T>` generates NativeAOT-ready endpoints from request types. |
| 1.16 | **Dispatch through interceptors.** Each `Send`, `Publish` and `CreateStream` rewritten at build time into a direct call to its handler. |
| 1.17 | **IDE support.** From a send to its handler and from a request to its senders, in Visual Studio and VS Code. |
| 1.18 | **From other mediators.** Code fixes for moving from other in-process mediators, picked by what users ask for. |
| 1.19 | **Testing, round two.** A test host per handler with the real pipeline, and contract tests from the message map. |
| 2.0 | **The first major version, when a break is accepted.** Not on the calendar. An open question that could make one: `ValueTask` and the typed mediator by default, MediatR's shape kept as an option. |

Moving off MediatR is what Relevox is for, so the work that makes that easier comes first: endpoint
generation moved from 1.6 to 1.15 for it. Outbox, retries and other distributed messaging are not planned;
MassTransit, Wolverine and NServiceBus do that, and Relevox stays in-process. Everything up to 1.19 is
planned for mid-2027.

There is no major version on the calendar. Until December 2026 this page had 2.0 in January 2027 to clear what
built up during 1.x, and the versions above were numbered 2.1 to 3.4. Reading the code after 1.9 found almost
nothing to clear: no old entry points, nothing obsolete, and an API that is MediatR's on purpose. A major version
is made when a breaking change is accepted, and is as small as that change
([ADR 0032](adr/0032-majors-follow-accepted-breaks.md)). It keeps the frameworks already supported, and a new
.NET target comes in a minor version ([ADR 0025](adr/0025-net11-alongside-net10.md)).

Within 1.x there are no breaking changes: package validation checks every build against the released API
([ADR 0011](adr/0011-internal-api-is-a-contract.md)), and new behaviour is opt-in.
