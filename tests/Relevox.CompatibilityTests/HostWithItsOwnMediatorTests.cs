using Microsoft.Extensions.DependencyInjection;

namespace Relevox.CompatibilityTests;

public sealed record HostPing : IRequest<string>;

public sealed class HostPingHandler : IRequestHandler<HostPing, string>
{
    public Task<string> Handle(HostPing request, CancellationToken cancellationToken) => Task.FromResult("host pong");
}

/// <summary>
/// An application that calls its own <c>AddRelevox</c> and also uses a library with a mediator of its own. Every
/// generated <c>AddRelevox</c>, from 1.0.1 on, throws when another project's has already run in the same
/// collection, so the two cannot share a container in either order. These tests pin that, and the arrangement that
/// does work: the library keeps its mediator in a container of its own.
/// </summary>
public sealed class HostWithItsOwnMediatorTests
{
    public static TheoryData<string> Versions => Release.Versions;

    [Theory]
    [MemberData(nameof(Versions))]
    public void TheHostsAddRelevoxThrowsAfterTheLibrarys(string version)
    {
        ServiceCollection services = new();
        Release.Get(version).Register(services);

        Should.Throw<InvalidOperationException>(() => services.AddRelevox())
            .Message.ShouldContain("IMediator is already registered");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void TheLibrarysAddRelevoxThrowsAfterTheHosts(string version)
    {
        ServiceCollection services = new();
        services.AddRelevox();

        Should.Throw<InvalidOperationException>(() => Release.Get(version).Register(services))
            .Message.ShouldContain("IMediator is already registered");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task EachKeepsItsMediatorInAContainerOfItsOwn(string version)
    {
        await using ServiceProvider library = Release.Get(version).Container();
        ServiceCollection services = new();
        services.AddRelevox();
        await using ServiceProvider host = services.BuildServiceProvider();

        (await host.GetRequiredService<ISender>().Send(new HostPing())).ShouldBe("host pong");
        (await Release.Get(version).Run("SendWithResponse", library)).ShouldBe("pong 7 | handler Ping");
    }
}
