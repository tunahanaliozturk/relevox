using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Relevox.CompatibilityTests;

/// <summary>
/// Code an earlier release generated, run against this repository's runtime: the promise of ADR 0011. Each test runs
/// once per release in the project file's list. The expected traces are the same for every release, because the
/// behaviour must not have changed under the library's feet.
/// </summary>
public sealed class OlderGeneratorTests
{
    public static TheoryData<string> Versions => Release.Versions;

    [Theory]
    [MemberData(nameof(Versions))]
    public void TheLibraryWasCompiledAgainstThatRelease(string version) =>
        Release.Get(version).ReferencedRelevox.ShouldBe(System.Version.Parse(version + ".0"));

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task SendWithAResponse(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container();

        (await Release.Get(version).Run("SendWithResponse", services)).ShouldBe("pong 7 | handler Ping");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task SendWithAResponseThroughAnOpenBehaviour(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container(behaviour: true);

        (await Release.Get(version).Run("SendWithResponse", services))
            .ShouldBe("pong 7 | behaviour in Ping | handler Ping | behaviour out Ping");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task SendWithoutAResponse(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container(behaviour: true);

        (await Release.Get(version).Run("SendWithoutResponse", services))
            .ShouldBe("done | behaviour in Ring | handler Ring door | behaviour out Ring");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task PublishToSeveralHandlersInOrder(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container();

        (await Release.Get(version).Run("PublishToSeveral", services)).ShouldBe("published | first 3 | second 3 | third 3");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Stream(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container();

        (await Release.Get(version).Run("Stream", services)).ShouldBe("1,2,3 | stream started");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task ExceptionHandlerRecovers(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container();

        (await Release.Get(version).Run("ExceptionHandler", services)).ShouldBe("recovered | recovered boom");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task ExceptionActionSeesAnUnhandledException(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container();

        (await Release.Get(version).Run("ExceptionAction", services)).ShouldBe("caught bang | action bang");
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task ProcessorsAddedThroughTheOptionsRun(string version)
    {
        await using ServiceProvider services = Release.Get(version).Container();

        (await Release.Get(version).Run("Processors", services)).ShouldBe("10 | pre 5 | handler Audited | post 10");
    }

    public static TheoryData<string, ServiceLifetime, string> Lifetimes()
    {
        TheoryData<string, ServiceLifetime, string> data = [];
        foreach (string version in Release.Versions)
        {
            data.Add(version, ServiceLifetime.Singleton, "a a a");
            data.Add(version, ServiceLifetime.Scoped, "a a b");
            data.Add(version, ServiceLifetime.Transient, "a b c");
        }

        return data;
    }

    /// <summary>
    /// 1.9.0 moved where a held singleton or scoped handler lives (ADR 0026); a mediator an older release generated
    /// holds its handlers its own way, through the runtime it now runs on.
    /// </summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task HandlerLifetimeIsKept(string version, ServiceLifetime lifetime, string instances)
    {
        await using ServiceProvider services = Release.Get(version).Container(lifetime, behaviour: true);

        (await Release.Get(version).Run("HandlerInstances", services)).ShouldBe(instances);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task TelemetryRecordsSendsAndPublishes(string version)
    {
        Release release = Release.Get(version);
        if (System.Version.Parse(version) < new System.Version(1, 2, 0))
        {
            // Telemetry arrived in 1.2.0: a library built with 1.0.x or 1.1.0 cannot turn it on.
            release.TelemetrySupported.ShouldBeFalse();
            return;
        }

        release.TelemetrySupported.ShouldBeTrue();
        List<Activity> activities = [];
        using ActivityListener listener = new()
        {
            // Other test classes run at the same time and may send through Relevox; only this library's messages count.
            ShouldListenTo = source => source.Name == RelevoxTelemetry.SourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.GetTagItem("relevox.message.type") is "Compat.Library.Ping" or "Compat.Library.Placed")
                {
                    lock (activities)
                    {
                        activities.Add(activity);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        await using ServiceProvider services = release.Container(telemetry: true);

        await release.Run("SendWithResponse", services);
        await release.Run("PublishToSeveral", services);

        lock (activities)
        {
            activities.Select(activity => $"{activity.DisplayName} {activity.GetTagItem("relevox.operation")}")
                .ShouldBe(["send Ping send", "publish Placed publish"], ignoreOrder: true);
        }
    }
}
