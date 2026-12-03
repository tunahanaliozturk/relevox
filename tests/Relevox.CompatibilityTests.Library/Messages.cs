using System.Runtime.CompilerServices;
using Relevox;
using Relevox.Pipeline;

namespace Compat.Library;

// Everything here is internal: the library uses Relevox privately, and only CompatLibrary is its public face.
// The same source is compiled against every release in the test project's list, so it uses only what 1.0.x had.

/// <summary>What ran, in order. Each scenario clears it first and returns it.</summary>
internal sealed class Journal
{
    public List<string> Lines { get; } = [];

    public void Write(string line)
    {
        lock (Lines)
        {
            Lines.Add(line);
        }
    }
}

internal sealed class LibraryException(string message) : Exception(message);

internal sealed record Ping(int Value) : IRequest<string>;

internal sealed class PingHandler(Journal journal) : IRequestHandler<Ping, string>
{
    public Task<string> Handle(Ping request, CancellationToken cancellationToken)
    {
        journal.Write("handler Ping");
        return Task.FromResult($"pong {request.Value}");
    }
}

internal sealed record Ring(string Name) : IRequest;

internal sealed class RingHandler(Journal journal) : IRequestHandler<Ring>
{
    public Task Handle(Ring request, CancellationToken cancellationToken)
    {
        journal.Write($"handler Ring {request.Name}");
        return Task.CompletedTask;
    }
}

internal sealed record Placed(int Order) : INotification;

internal sealed class PlacedFirst(Journal journal) : INotificationHandler<Placed>
{
    public Task Handle(Placed notification, CancellationToken cancellationToken)
    {
        journal.Write($"first {notification.Order}");
        return Task.CompletedTask;
    }
}

internal sealed class PlacedSecond(Journal journal) : INotificationHandler<Placed>
{
    public async Task Handle(Placed notification, CancellationToken cancellationToken)
    {
        await Task.Yield();
        journal.Write($"second {notification.Order}");
    }
}

internal sealed class PlacedThird(Journal journal) : INotificationHandler<Placed>
{
    public Task Handle(Placed notification, CancellationToken cancellationToken)
    {
        journal.Write($"third {notification.Order}");
        return Task.CompletedTask;
    }
}

internal sealed record Count(int To) : IStreamRequest<int>;

internal sealed class CountHandler(Journal journal) : IStreamRequestHandler<Count, int>
{
    public async IAsyncEnumerable<int> Handle(Count request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        journal.Write("stream started");
        for (int value = 1; value <= request.To; value++)
        {
            await Task.Yield();
            yield return value;
        }
    }
}

/// <summary>Throws, and an exception handler recovers it.</summary>
internal sealed record Fail(string Reason) : IRequest<string>;

internal sealed class FailHandler : IRequestHandler<Fail, string>
{
    public Task<string> Handle(Fail request, CancellationToken cancellationToken) => throw new LibraryException(request.Reason);
}

internal sealed class FailRecovery(Journal journal) : IRequestExceptionHandler<Fail, string, LibraryException>
{
    public Task Handle(Fail request, LibraryException exception, RequestExceptionHandlerState<string> state, CancellationToken cancellationToken)
    {
        journal.Write($"recovered {exception.Message}");
        state.SetHandled("recovered");
        return Task.CompletedTask;
    }
}

/// <summary>Throws, and only an exception action sees it; the exception still reaches the caller.</summary>
internal sealed record Crash(string Reason) : IRequest<string>;

internal sealed class CrashHandler : IRequestHandler<Crash, string>
{
    public Task<string> Handle(Crash request, CancellationToken cancellationToken) => throw new LibraryException(request.Reason);
}

internal sealed class CrashAction(Journal journal) : IRequestExceptionAction<Crash, LibraryException>
{
    public Task Execute(Crash request, LibraryException exception, CancellationToken cancellationToken)
    {
        journal.Write($"action {exception.Message}");
        return Task.CompletedTask;
    }
}

/// <summary>Has a pre and a post processor, which run only because CompatLibrary adds them through the options.</summary>
internal sealed record Audited(int Value) : IRequest<int>;

internal sealed class AuditedHandler(Journal journal) : IRequestHandler<Audited, int>
{
    public Task<int> Handle(Audited request, CancellationToken cancellationToken)
    {
        journal.Write("handler Audited");
        return Task.FromResult(request.Value * 2);
    }
}

internal sealed class AuditBefore(Journal journal) : IRequestPreProcessor<Audited>
{
    public Task Process(Audited request, CancellationToken cancellationToken)
    {
        journal.Write($"pre {request.Value}");
        return Task.CompletedTask;
    }
}

internal sealed class AuditAfter(Journal journal) : IRequestPostProcessor<Audited, int>
{
    public Task Process(Audited request, int response, CancellationToken cancellationToken)
    {
        journal.Write($"post {response}");
        return Task.CompletedTask;
    }
}

/// <summary>Answers with the number of the handler instance that served it, to show which lifetime held it.</summary>
internal sealed record WhoServes : IRequest<int>;

internal sealed class WhoServesHandler : IRequestHandler<WhoServes, int>
{
    private static int created;
    private readonly int number = Interlocked.Increment(ref created);

    public Task<int> Handle(WhoServes request, CancellationToken cancellationToken) => Task.FromResult(number);
}

internal sealed class Wrap<TRequest, TResponse>(Journal journal) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        journal.Write($"behaviour in {typeof(TRequest).Name}");
        TResponse response = await next(cancellationToken);
        journal.Write($"behaviour out {typeof(TRequest).Name}");
        return response;
    }
}
