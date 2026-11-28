# Diagnostics

Relevox decides dispatch while the project builds, so the mistakes a reflection-based mediator finds when a
request is first sent, usually in production, are reported by the compiler instead. Each rule below is
reported by an analyzer, at the code it is about, so `#pragma warning disable` and `.editorconfig` severities
work as they do for any other analyzer. RVX0001 to RVX0006 come with the generator in the `Relevox` package;
RVX0007 and the architecture rules from RVX0008 on come in `Relevox.Contracts`, so they also run in the libraries
that hold most handlers and reference only the contracts.

| Rule | Default | In short |
|---|---|---|
| [RVX0001](#rvx0001) | Warning | A request has no handler |
| [RVX0002](#rvx0002) | Error | A request has more than one handler |
| [RVX0003](#rvx0003) | Error | A handler cannot be called from the generated code |
| [RVX0004](#rvx0004) | Warning | A generic handler cannot be registered |
| [RVX0005](#rvx0005) | Warning | A referenced project has its own mediator |
| [RVX0006](#rvx0006) | Warning | An `AddRelevox` call registers another project's mediator |
| [RVX0007](#rvx0007) | Info | MediatR code to move to Relevox |
| [RVX0008](#rvx0008) | Info | A handler sends another request |
| [RVX0009](#rvx0009) | Info | Handlers send each other in a cycle |
| [RVX0010](#rvx0010) | Info | Pipeline code blocks on a task |
| [RVX0011](#rvx0011) | Info | Notification published from the wrong layer |
| [RVX0012](#rvx0012) | Warning | Layer setting cannot be used |
| [RVX0013](#rvx0013) | Info | Two behaviours have the same `PipelineOrder` |
| [RVX0014](#rvx0014) | Info | Code still on MediatR |
| [RVX0015](#rvx0015) | Warning | A MediatR behaviour does not run for requests moved to Relevox |
| [RVX0016](#rvx0016) | Info | Nothing is left on MediatR |
| [RVX0017](#rvx0017) | Info | Mediator code to move to Relevox |

## Architecture rules

From RVX0008 on, the rules are about how an application uses its mediator rather than about whether it can
dispatch. Each points at code that works and is often a mistake, so each is Info by default: an IDE shows it
as a suggestion, and a command-line build gets no new warning from a Relevox upgrade, so one with warnings as
errors keeps building ([ADR 0018](adr/0018-architecture-rule-defaults.md)). To make one fail the build, raise it in `.editorconfig`;
to silence one, lower it:

```ini
[*.cs]
# A send cycle fails the build.
dotnet_diagnostic.RVX0009.severity = error
# Handlers that send other requests are a pattern this code base uses on purpose.
dotnet_diagnostic.RVX0008.severity = none
```

`dotnet_analyzer_diagnostic.category-Relevox.severity` sets every Relevox rule at once, the dispatch rules too.

### A handler that does not pass its token on

There is no Relevox rule for a handler that takes a `CancellationToken` and does not pass it to the calls it
awaits, because .NET's own CA2016 already reports exactly that, inside handlers as everywhere else, with a code
fix and *Fix all*. It reports each call that could take the token and does not, whether the token is never used
or used for only some of the calls. It is on by default as a suggestion; to make it count, raise it:

```ini
[*.cs]
dotnet_diagnostic.CA2016.severity = warning
```

CA2016 does not look inside lambdas, so a token captured by a lambda and not passed on is not reported.

## RVX0001

**Request has no handler.** Warning.

A request or stream request exists and nothing in this project, or in the projects it references, handles
it. Sending it compiles and then throws `InvalidOperationException`, as it would with MediatR.

It is a warning rather than an error because a request often exists for a while before its handler does,
halfway through a change. A build that treats warnings as errors still stops on it.

**Fix:** add the handler, or, if it lives in a project this one does not reference, add the reference. The code
fix **Add handler 'PingHandler'** writes one in a new file next to the request: the right interface and `Handle`
signature, the request's namespace, only the usings the project does not already have, and a body that throws
`NotImplementedException`. It has no *Fix all*, so it cannot silence every RVX0001 at once with handlers that
throw ([ADR 0028](adr/0028-writing-handlers-and-requests.md)). The same action is a refactoring on the request's
declaration, offered as you type, since RVX0001 itself is only reported once the whole project has been analysed.
Two more refactorings cover the other starting points: on a class or record, **Make 'Ping' a request**, with or
without its handler, and on a handler whose request does not exist yet, **Add request 'Ping'**, which writes the
request, stream request or notification it names.

If the request is sent only from another application that has the handler, suppress the warning for that type:

```csharp
#pragma warning disable RVX0001 // handled by the billing service, which sends it over the bus
public sealed record ChargeCard(Guid OrderId) : IRequest<Receipt>;
#pragma warning restore RVX0001
```

**When the handler is generated code.** Relevox leaves out handlers in generated code, which MediatR's scan finds
([compatibility.md](compatibility.md#not-supported)). When a class there implements the request's handler
interface, the message names it and its file, and says how to count it:

> 'Shop.Ping' has no handler the generator can use, so sending it would throw. 'Shop.PingHandler' in
> Handlers.g.cs implements one but is generated code, which Relevox leaves out; to count it, set
> generated_code = false for that file in .editorconfig.

Set `generated_code = false` for that file, or move the handler into a file of your own. A `[GeneratedCode]`
attribute on the class, or on a class that contains it, keeps it out whatever `.editorconfig` says, so then the
message names the type to remove it from; when both apply, it names both. **Add handler** is not offered here:
the handler exists, and a second one would make two once that file counts.

A handler that another source generator writes, such as a Razor component, cannot be counted at all: this
generator never sees another's output, and neither remedy changes that. The analyzer cannot tell such a file from
one of your own, so the message gives the same advice for it, and that advice will not help.

## RVX0002

**Request has more than one handler.** Error.

A request is handled by exactly one handler. With two there is no right answer: MediatR keeps whichever its
assembly scan registered first, which depends on type order in metadata, and Relevox refuses to guess. Neither
handler is dispatched until the conflict is gone.

This includes a concrete handler and a concrete subclass of it, which MediatR registers as two handlers for
the same request.

**Fix:** remove one, or make the base handler `abstract`. If several pieces of code really should all react,
the message is a notification: implement `INotification` and `INotificationHandler<T>` instead.

## RVX0003

**Handler cannot be called from generated code.** Error.

The generated mediator is ordinary C# compiled into the project that calls `AddRelevox`, so it can only call
handlers that project can see. The message says why this one cannot: the handler, or a request, response or
exception type it handles, is `private`, `protected`, file-local, nested in such a type, or `internal` to another
project, which it names. A handler in another project is reported at the `AddRelevox` call of the project that cannot reach it;
one in the same project is reported at the handler. A handler whose type, or whose
request or response type, is marked `[Obsolete]` as an error is reported here too, because calling it would
not compile. So is a handler written as a `struct`: handlers are created by the container and held as
objects, so they have to be classes.

**Fix:** make the handler a `class` if it is a `struct`. Otherwise make it `public`, or give the project that calls `AddRelevox` access with
`[assembly: InternalsVisibleTo("YourApp")]` in the project that declares the handler. That reaches `internal`
types only: a `private` handler, such as one nested in the class of its use case, has to become `internal` first.

The code fix **Make the handler reachable** does both: it makes a `private` or `protected` handler, request or
response `internal`, and adds `[assembly: InternalsVisibleTo("YourApp")]` to the declaring project when that
project does not give it yet. For a generic handler it changes the open definition. The attribute goes into the
project's `AssemblyInfo.cs`, or, when there is none, at the top of the file that declares the first, by path, of
the types that need it, which can be the request's file rather than the handler's. The declaring project can be another project of the solution, as long as the
calling project references it. *Fix all* makes one change per project however many handlers need it, and it runs
from the command line too:

```bash
dotnet format analyzers YourSolution.slnx --diagnostics RVX0003
```

There is no fix when `internal` and `InternalsVisibleTo` would not be enough: a handler nested in a `private`
type, a `private` type argument, or a file-local type. There is none either for a handler from a package or a
binary reference, or one in a file a tool writes.

## RVX0004

**Generic handler cannot be registered.** Warning.

The generated code calls closed types, so a generic handler is registered by closing it while the project
builds ([ADR 0008](adr/0008-generic-handlers.md)):

- A notification handler declared as `Audit<T> : INotificationHandler<T>` is closed over every notification
  type the build can see that satisfies its constraints, and over any other at run time, as MediatR's container
  closes it ([ADR 0009](adr/0009-open-notification-handlers-at-run-time.md)).
- A request or stream handler such as `GetByIdHandler<T> : IRequestHandler<GetById<T>, string>
  where T : IEntity` is closed over every type in the solution that satisfies its constraints, as MediatR does
  with `RegisterGenericHandlers`.
- A generic processor, exception handler or exception action whose type parameters are exactly the
  interface's, such as `Logging<TRequest> : IRequestPreProcessor<TRequest>`, is registered open, as MediatR
  registers it.

The message says which of these a handler missed:

| The message says | Because |
|---|---|
| has no constraint naming a type declared in this solution | An unconstrained type parameter, or one constrained only to a type from .NET or a NuGet package such as `IComparable<T>`, would mean closing it over far too many types. |
| no type in this solution satisfies its constraints | Nothing to close it over yet. |
| more than the 256 type combinations the generator will write | The constraints admit too many types, or too many combinations of them. |
| declared as H&lt;T&gt; : INotificationHandler&lt;T&gt;, with one type parameter | The notification is built from the type parameter, as in `INotificationHandler<Envelope<T>>`, or the handler has more type parameters than the notification. MediatR throws on every publish for the first shape. |
| registered only when its type parameters are exactly the interface's | A generic processor, exception handler or action such as `Pre<T> : IRequestPreProcessor<Wrapper<T>>`, which the container cannot close. |
| nested in a generic type | The handler's own type parameters come from the type around it. |
| constrained in a way only one accessible exception class can be | A generic exception handler or action whose exception type parameter is constrained to an interface, to a value type, to `new()`, or to more than one type, such as `where TException : Exception, IRetryable`. Relevox closes open exception handlers and actions over `Exception`, or over the one exception class they are constrained to (`where TException : DomainException`), and nothing in a thrown exception's chain of classes can meet these. Write one closed handler per exception type instead, or constrain the type parameter to a single exception class. |

An inaccessible generic handler, such as a `private` nested one or an `internal` one in another project, is
reported as [RVX0003](#rvx0003), like a written one.

**Fix:** constrain the type parameter to an interface or base class declared in the solution, or make the
generic handler `abstract` and declare one closed handler per request:

```csharp
public abstract class GetByIdHandler<T>(Store store) : IRequestHandler<GetById<T>, T?>
{
    public Task<T?> Handle(GetById<T> request, CancellationToken cancellationToken) => store.FindAsync<T>(request.Id, cancellationToken);
}

public sealed class GetCustomerById(Store store) : GetByIdHandler<Customer>(store);
public sealed class GetOrderById(Store store) : GetByIdHandler<Order>(store);
```

## RVX0005

**Referenced project has its own mediator.** Warning.

A project this one references also references the `Relevox` package, so its build generated a mediator of its
own, and its handlers belong to that mediator rather than to this one. That is how a library uses Relevox
privately. The warning appears only when that project declares public handlers, which usually means it was
meant to contribute handlers to the application and referenced the wrong package.

**Fix:** in the referenced project, replace the `Relevox` package with `Relevox.Contracts`. Only the project that
calls `AddRelevox`, usually the host, references `Relevox`. If the library really does keep its own mediator,
make its handlers `internal` and the warning goes away.

A test project that declares handler classes of its own, such as test doubles, gets this warning about the
application it tests: those classes make it generate a mediator of its own, which nothing uses. The advice above
does not apply when the referenced project is the one that calls `AddRelevox`; suppress the warning in the test
project.

## RVX0006

**AddRelevox call registers another project's mediator.** Warning.

Every project that references the `Relevox` package gets an `AddRelevox` of its own, which registers that
project's mediator and the handlers it found. When another project's `AddRelevox` is visible too, because that
project gives this one `InternalsVisibleTo`, a call can bind to the other one. It compiles, and this project's
handlers are never registered: the first request sent fails with "no handler".

The usual cases are a test project that references `Relevox` and the application it tests, and a library that
uses Relevox privately and grants the host access to its internals.

**Fix:** call this project's method by its full name, which the message gives:

```csharp
global::Shop.Tests.RelevoxServiceCollectionExtensions.AddRelevox(services);
```

If registering the other project's mediator is what you meant, suppress the warning at that call.

## RVX0007

**MediatR code to move to Relevox.** Info.

Reported once the MediatR package is gone, on each piece of MediatR code the compiler can no longer resolve: a
name rooted at `MediatR`, in a `using` directive, an alias, a `using static`, a type, an expression such as
`MediatR.Unit.Value` or a documentation `cref`; `MediatRServiceConfiguration`; and every `AddMediatR` call.
Nothing is reported while the MediatR package is still referenced, so a project can move over when it is ready.
Files marked
`<auto-generated>` are reported too; *Fix all* skips them unless `.editorconfig` says `generated_code = false` for
them, as [migration-from-mediator.md](migration-from-mediator.md#2-scaffolded-files) describes. Files a tool
wrote, by `.editorconfig` or by name (`*.g.cs`, `*.designer.cs` and the like), source generators' output among
them, are not.

The compiler already reports the same code as errors, under several ids. RVX0007 gives it one, so that the code
fix **Move from MediatR to Relevox** can be applied to all of it with a single *Fix all occurrences in: Solution*.

**Fix:** apply the code fix. It renames `MediatR` to `Relevox` and `MediatRServiceConfiguration` to `RelevoxOptions`,
which lives in `Microsoft.Extensions.DependencyInjection` as MediatR's configuration does, writes
`RequestExceptionActionProcessorStrategy` as `Relevox.RequestExceptionActionProcessorStrategy`, drops a
`using Relevox;` the rename would repeat,
and turns `AddMediatR` into `AddRelevox`, removing the settings that only drove MediatR's assembly scan, its licence
check or its run-time closing of generic handlers, and keeping comments and `#if` blocks around them. A comment
at the end of a removed line goes with it, since it was about that line. It leaves
alone, for a person to decide:

- an options object it cannot turn into a lambda without risk, as described below;
- names in MediatR namespaces Relevox has no counterpart for, such as `MediatR.Registration`, and a documentation
  `cref` whose Relevox counterpart does not resolve to a Relevox type or member, such as `MediatR.Mediator`, or
  `MediatRServiceConfiguration` where a type of your own called `RelevoxOptions` is in scope: the compiler's
  CS1574 points at it;
- a namespace of your own called `MediatR`, which resolves and so is not reported: rename it first.

A documentation `cref` is moved as a whole, so one with MediatR names in its parameters, such as
`MediatR.ISender.Send{TResponse}(MediatR.IRequest{TResponse}, System.Threading.CancellationToken)`, is rewritten in
one step. A short `cref` such as `IMediator` is not reported: it resolves again once the `using` is moved. Nor is one that
does not parse: it is left as written for the compiler's CS1584.

`AddRelevox` takes a lambda, not an options object, so an object passed to `AddMediatR` becomes one
([ADR 0029](adr/0029-options-object-to-lambda.md)). That works for an object made in the call,
`AddMediatR(new MediatRServiceConfiguration().RegisterServicesFromAssembly(...))`, and for a local made with `new`,
with or without an object initializer or a chain of calls, in the block that makes the call, filled in by
statements of the form `config.Member(...);` or `config.Member = value;` and used nowhere else:

```csharp
// Before
var config = new MediatRServiceConfiguration { Lifetime = ServiceLifetime.Scoped };
config.RegisterServicesFromAssembly(typeof(Program).Assembly);
config.AddOpenBehavior(typeof(LoggingBehavior<,>));
services.AddMediatR(config);

// After
services.AddRelevox(config =>
{
    config.Lifetime = ServiceLifetime.Scoped;
    config.AddOpenBehavior(typeof(LoggingBehavior<,>));
});
```

The statements now run when `AddRelevox` calls the lambda, after any statements that stood between them and the
call. Other statements may stand there only if they mention no variable, field, property or event the moved code
mentions, and every argument and assigned value in the moved code is a literal, `default`, a `typeof` or a member
of one, a constant or enum member, a lambda, or a read of a local or parameter. Otherwise the object is left alone,
and the compiler error stays. So it is when a moved statement declares a variable or contains an `await`, when a
`#if`, `#region` or other directive stands between the declaration and the call, or when the object is passed to a
method, stored, used after the call, filled in inside an `if` or a loop, returned by a method, built in another
method, or passed from inside a lambda. An object made in the call is left alone when something called `options`,
the name the lambda's parameter takes, is already in scope. Where the call stays, the MediatR names inside the
object are still moved by the fix for that call.

## RVX0008

**Handler sends another request.** Info.

Reported at each `Send` or `CreateStream` call made on `ISender`, `IMediator` or the generated mediator from inside
a handler: a request, stream or notification handler, including lambdas and other methods of the handler class.
`Publish` is not reported; raising events from a handler is what notifications are for.

A request sent from a handler goes through a pipeline of its own inside the pipeline of the request being
handled. Every behaviour runs again, so a transaction behaviour opens a second transaction, a logging behaviour
logs twice, and a validation failure deep inside comes out of the outer `Send`. A chain of these is hard to
follow, and a loop between handlers is found only when the stack overflows (RVX0009).

**Fix:** move the work both handlers need into a service they both call, and keep `Send` for the edges of the
application: controllers, endpoints, message consumers and jobs. Where a handler sends on purpose, suppress the
rule there. eShop's `IdentifiedCommandHandler` is an example: it wraps a command for idempotency and sends the
command inside, so its pipeline runs for both on purpose ([docs/migration-trial.md](migration-trial.md)).

```csharp
#pragma warning disable RVX0008 // The wrapped command goes through its own pipeline on purpose.
R result = await _mediator.Send(command, cancellationToken);
#pragma warning restore RVX0008
```

## RVX0009

**Handlers send each other in a cycle.** Info.

Reported at a send from a handler when the request sent leads, through the handlers in this project, back to
the request being handled: `A` sends `B`, `B` sends `A`; or `A` sends itself. The message shows the shortest way
back, such as `A -> B -> C -> A`, and each send in the cycle is reported once.

Unless something on the way stops it, such as a depth that runs out, the sends recurse until the stack
overflows. Walking a tree by sending a request per node is the usual case where they do stop.

Only sends whose message type is known at build time are followed, and only to handlers in the same project: a
send of a type parameter, of `object`, or to a handler in a referenced project ends the search. In a class that
handles more than one message, a send inside one `Handle` counts from that request, or from none when it is a
notification's `Handle`; a send elsewhere in the class, a helper method called `Handle` included, counts from
every request it handles. Sends in an abstract handler are not followed, since which of them a subclass keeps
is not known. A message that is both a request and a stream request counts as two: `Send` reaches
its request handler and `CreateStream` its stream handler, and the path marks the stream with `(stream)`.

**Fix:** break the cycle, usually by moving the shared work into a service (RVX0008). If the recursion is
bounded on purpose, suppress the rule at the send. Raise it to `error` in `.editorconfig` to make any new cycle
fail the build.

## RVX0010

**Pipeline code blocks on a task.** Info.

Reported at `.Result`, `.Wait()` and `.GetAwaiter().GetResult()`, with or without `ConfigureAwait`, on a `Task` or
`ValueTask` inside a handler, behaviour, processor, exception handler or exception action.

Each of those blocks the thread until the task finishes. Under a synchronisation context, as in classic ASP.NET,
WPF or WinForms, it can deadlock: the task waits for the thread its caller is blocking. Without one it still
holds a thread pool thread for as long as the work takes, which under load is how a service runs out of threads.
Everything the pipeline calls returns a task, so there is always somewhere to `await` instead. Blocking outside
the pipeline is left to general analyzers, such as VSTHRD002 in Microsoft.VisualStudio.Threading.Analyzers.

Not reported where the task is plainly finished, because reading those cannot block: `Task.FromResult(x)`,
`Task.CompletedTask`, `ValueTask.FromResult(x)`, `new ValueTask<T>(value)`, and the task a continuation passed
to `Task.ContinueWith` is handed, read anywhere inside it; a `ContinueWith` method of your own gets no exemption. `Wait(0)` and `Wait(TimeSpan.Zero)` are not reported either:
they ask whether the task has finished without waiting for it. A task checked with `IsCompleted` first is still reported; the rule does not follow
the check, so suppress it there.

**Fix:** make the method `async` and `await` the task:

```csharp
public async Task<Order> Handle(GetOrder request, CancellationToken cancellationToken)
{
    Customer customer = await _customers.FindAsync(request.CustomerId, cancellationToken);
    ...
}
```

## RVX0011

**Notification published from the wrong layer.** Info.

Clean Architecture projects have rules like "domain events are published by the infrastructure once the entities
that raised them are saved, never straight from an endpoint". RVX0011 checks rules of that kind, which say which
layers may publish notifications of a given kind. Nothing is reported until a project defines them, in
`.editorconfig` or a global config:

```ini
[*.cs]
# A layer is one or more namespaces, each with everything below it.
relevox.layer.domain = CleanArchitecture.Domain
relevox.layer.application = CleanArchitecture.Application
relevox.layer.infrastructure = CleanArchitecture.Infrastructure
relevox.layer.web = CleanArchitecture.Web

# Notifications that are, derive from or implement this type may only be published from this layer.
relevox.publish_from.infrastructure = CleanArchitecture.Domain.Common.BaseEvent
```

- **`relevox.layer.<name>`** lists namespaces, separated by commas. Code belongs to the layer with the longest
  namespace that contains it, so `MyApp` and `MyApp.Domain` can both be layers; code in no layer counts as
  being outside every one.
- **`relevox.publish_from.<layer>`** lists notification types by full name, separated by commas, with
  `` `1 `` for one generic parameter (``MyApp.Envelope`1``). Listing a type under two layers allows both. A
  notification of several listed kinds must satisfy each of them.
- Layer names are case-insensitive, because `.editorconfig` lower-cases keys. Types are written in the
  values, which keep their case.

Reported at each `Publish` on `IPublisher`, `IMediator` or the generated mediator whose notification type is
known where it is written. A notification passed as `object` or as a type parameter is not checked.

**Fix:** publish from the allowed layer. For domain events that usually means adding the event to the entity
and letting the code that saves it publish, as Clean Architecture's `DispatchDomainEventsInterceptor` does.

## RVX0012

**Layer setting cannot be used.** Warning.

A `relevox.layer.*` or `relevox.publish_from.*` setting that RVX0011 cannot use: a layer with no namespaces, a
`publish_from` for a layer no `relevox.layer.*` setting defines, often a typo, or a type the project cannot
find. A warning rather than Info like the rules: it is only reported to a project that wrote such a setting, and
a rule that silently checks nothing is worse than no rule. Since a settings file at the root of a repository
reaches every project, a type that cannot be found is only reported in a project that has code in one of the
layers.

**Fix:** correct the setting the message names.

## RVX0013

**Two behaviours have the same PipelineOrder.** Info.

Two pipeline behaviours, or two stream behaviours, that could run for the same request carry the same
`[PipelineOrder]` number, so they run in the order they are registered, which the attribute is there to replace
([ADR 0019](adr/0019-pipeline-order.md)). Two closed behaviours meet only when they are for the same request
type; an open one meets every other behaviour of its kind. Constraints are not compared, so two open behaviours
whose constraints never hold for the same request are still reported. A behaviour in the project that meets
one in a referenced project is reported in the project; two in the reference are reported there.

```csharp
[PipelineOrder(1)] public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> ...
[PipelineOrder(1)] public sealed class Validation<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> ... // RVX0013
```

**Fix:** give each behaviour its own number, or remove the attribute from both if registration order is what
you want.

## RVX0014

**Code still on MediatR.** Info.

Reported at the `AddMediatRBridge` call while MediatR and Relevox run side by side
([ADR 0022](adr/0022-mediatr-bridge.md)). It counts what still runs on MediatR in the project and the projects it
references: handlers on MediatR's interfaces, and behaviours and processors that have MediatR's interface without
Relevox's. A referenced project is usually seen through its reference assembly, which leaves out internal types
unless `InternalsVisibleTo` grants them, so internal handlers in other projects may be missing from the count.

```
Still on MediatR, in this project and the projects it references: handlers 12, behaviours 2, processors 0
```

**Fix:** nothing to fix; it is a progress report. Raise it to `warning` in `.editorconfig` to see it on every
build.

## RVX0015

**A MediatR behaviour does not run for requests moved to Relevox.** Warning.

Through the bridge each request runs the pipeline of the library that handles it. A behaviour or processor with
only MediatR's interface runs for the requests still on MediatR and never for those that have moved, so whatever
it does, logging, authorisation, a transaction, silently stops for them. Reported once something has moved: when
the project, or a project it references, declares a message with both libraries' interfaces, or when the project
references `Relevox.MediatRBridge` and it or a project it references has a Relevox handler. Adding the bridge with
nothing moved yet reports nothing. A behaviour in a project below the one that moved cannot see the move, so
there it is counted by [RVX0014](#rvx0014) at the bridge call but not warned about.

```csharp
public sealed class Audit<TRequest, TResponse> : MediatR.IPipelineBehavior<TRequest, TResponse> ... // RVX0015
```

**Fix:** implement Relevox's interface as well, with a second `Handle` taking Relevox's delegate, and register
the behaviour with `AddRelevox` as well as `AddMediatR`. Each request still runs it once.

## RVX0016

**Nothing is left on MediatR.** Info.

Reported at the `AddMediatRBridge` call once no handler in the project or the projects it references is on
MediatR: the bridge sends nothing to MediatR any more.

**Fix:** remove `AddMediatRBridge`, `AddMediatR`, MediatR's interfaces from the messages and the MediatR
package, then finish with [the migration steps](migration.md).

## RVX0017

**Mediator code to move to Relevox.** Info.

Reported once the [Mediator](https://github.com/martinothamar/Mediator) package is gone, on each piece of Mediator
code the compiler can no longer resolve. It has four kinds, under the one id so that a single *Fix all
occurrences in: Solution* does the whole move:

- a name rooted at `Mediator`, in a `using` directive or a qualified name such as `Mediator.IMediator` or
  `global::Mediator.Unit.Value`;
- a documentation `cref` naming Mediator code, reported as a whole and only when its Relevox counterpart
  resolves to a Relevox type or member;
- a class, record, struct or interface in Mediator's shape, reported as a whole: its base list names `ICommand`,
  `IQuery`, `IStreamCommand`, `IStreamQuery`, a void `IRequest` or one of their handlers, or it implements a
  handler or a behaviour and has a `Handle` method that returns `ValueTask` or takes a `MessageHandlerDelegate`
  or `StreamHandlerDelegate`;
- every `AddMediator` call.

Nothing is reported while the Mediator package is still referenced, so a project can move over when it is ready.
Names that resolve to something of your own are not reported either: your own `ICommand<T>` or your own
namespace called `Mediator` stays as it is. Files marked `<auto-generated>` are reported like any other, but
*Fix all* and `dotnet format` skip them unless `.editorconfig` says `generated_code = false` for them
([migration-from-mediator.md](migration-from-mediator.md#2-scaffolded-files)). Files a tool wrote, by
`.editorconfig` or by name (`*.g.cs`, `*.designer.cs` and the like), source generators' output among them, are
not reported: nobody can edit them. A type the fix cannot map, such as a `MessageExceptionHandler` subclass, gets no
diagnostic of its own; only its `Mediator` names do.

**Fix:** apply the code fix **Move from Mediator to Relevox**. It renames `Mediator` to `Relevox`, keeping the usings
in order and dropping a `using Relevox;` the rename would repeat, and rewrites each type in one go, so a type is
either moved or left untouched, never half moved:

- commands and queries become requests (`ICommand<T>` and `IQuery<T>` to `IRequest<T>`, the streams to
  `IStreamRequest<T>`, the handlers to `IRequestHandler` and `IStreamRequestHandler`), and a void `ICommand` or
  `IRequest` becomes `IRequest<Unit>`, so its handler's `return Unit.Value;` stays valid;
- `ValueTask<T>` and `ValueTask` on `Handle` become `Task<T>` and `Task`. A method that is not `async` also has the
  completed returns rewritten: `new ValueTask<T>(x)`, `new(x)` and `ValueTask.FromResult(x)` to
  `Task.FromResult(x)`, or to `x` when it is a `Task<T>`, `ValueTask.CompletedTask` and `default` (for `ValueTask`) to `Task.CompletedTask`, `default` (for `ValueTask<T>`) to `Task.FromResult<T>(default!)`, and
  `Unit.ValueTask` to `Task.FromResult(Unit.Value)`, and a returned `ValueTask` of your own, such as a call to a
  private helper, gets `.AsTask()`;
- in a behaviour, `MessageHandlerDelegate<TMessage, TResponse>` becomes `RequestHandlerDelegate<TResponse>`,
  `StreamHandlerDelegate<TMessage, TResponse>` becomes `StreamHandlerDelegate<TResponse>`, and `next(message,
  cancellationToken)` becomes `next(cancellationToken)`, or `next()` for a stream, when the message passed on is
  the behaviour's own, losing an `.AsTask()` after it; an `IMessage` constraint becomes `notnull`, or is dropped
  where the list has other constraints;
- `AddMediator(...)` becomes `AddRelevox(...)` with the lifetime written out. Mediator's is `Singleton` unless
  `ServiceLifetime` says otherwise, and covers the mediator, the handlers and the behaviours, so the fix sets
  `Lifetime`, `HandlerLifetime` and each behaviour's registration to it rather than slip into Relevox's transient
  default. `PipelineBehaviors` and `StreamPipelineBehaviors` written as an array or collection of `typeof(...)`
  become `AddOpenBehavior` and `AddOpenStreamBehavior` calls (`AddBehavior` and `AddStreamBehavior` for a closed
  type), leaving out the classes it can see derive from `MessageExceptionHandler`, which Relevox finds at build
  time once they implement `IRequestExceptionHandler`. `NotificationPublisherType` naming Mediator's
  `ForeachAwaitPublisher` or `TaskWhenAllPublisher` names Relevox's, and one naming a publisher of your own,
  whatever it is called, is kept. `Namespace`, `GenerateTypesAsInternal` and
  `Assemblies` are dropped, since Relevox finds handlers at build time across the project and its references.

It leaves alone, for a person to decide, and the compiler errors stay to point at them:

- a type that derives from `MessagePreProcessor`, `MessagePostProcessor` or `MessageExceptionHandler`, or names
  `INotificationPublisher` or another Mediator type Relevox has no counterpart for;
- a returned expression that is none of the forms above and whose type the compiler cannot tell, usually because
  it was Mediator's;
- a `next` call that passes a different message from the one the behaviour received, which Relevox's pipeline,
  carrying one request, cannot express;
- an options object passed to `AddMediator`, a method group, a behaviour list that is not written out as
  `typeof(...)`, an option the fix does not know, and a lambda with a comment or an `#if` in it, which the fix
  would otherwise lose;
- a documentation `cref` whose Relevox counterpart would not resolve to a Relevox type or member: one to a type
  Relevox has no counterpart for, such as `Mediator.MessagePreProcessor{TMessage, TResponse}`, to a member
  Relevox's type lacks, one that would name a type of your own, such as your own `IStreamRequest<T>`, and a short
  one in a file with no `using Mediator;` to become `using Relevox;`, and one that does not parse. The compiler's
  CS1574 or CS1584 points at it;
- variables, fields and parameters typed `ValueTask` at call sites, and `@using Mediator` in Razor files, which
  code fixes cannot reach.

A documentation `cref` is moved as a whole, as the code it describes is: `Mediator` at its root becomes `Relevox`,
and a name in the table becomes its row's as a generic type definition, with a type parameter called `Unit` where
the row adds `Unit`. So `Mediator.ICommand{TResponse}` becomes `Relevox.IRequest{TResponse}`,
`ICommandHandler{TCommand}` becomes `IRequestHandler{TCommand, Unit}`, and
`ISender.Send{TResponse}(IQuery{TResponse}, CancellationToken)` becomes
`ISender.Send{TResponse}(IRequest{TResponse}, CancellationToken)`. A `cref` in a type that is moved moves with
the type. One through an alias, `M.ICommand{TResponse}` with `using M = Mediator;`, keeps the alias, which the
fix points at `Relevox`. A short `cref` that keeps its name, such as `IMediator`, is not reported: it resolves again once the
`using` is moved.

The mapping and the reasons are in [ADR 0024](adr/0024-moving-from-mediator.md), and what to write by hand for
each case in [migration-from-mediator.md](migration-from-mediator.md#4-what-the-fix-leaves).
