using Microsoft.Extensions.DependencyInjection;
using Relevox;

namespace Compat.Library;

/// <summary>
/// The library's public face. The test host knows it only by name, through reflection, because each version of
/// this assembly is loaded on its own; so every member here takes and returns types from the BCL and
/// Microsoft.Extensions.DependencyInjection, never Relevox's.
/// </summary>
public static class CompatLibrary
{
    /// <summary>Whether this build can turn telemetry on: <c>RelevoxOptions.Telemetry</c> arrived in 1.2.0.</summary>
    public static bool TelemetrySupported =>
#if RELEVOX_TELEMETRY
        true;
#else
        false;
#endif

    /// <summary>Registers the library, with its generated mediator, the way its users would call it.</summary>
    public static IServiceCollection AddCompatLibrary(this IServiceCollection services, ServiceLifetime handlerLifetime, bool behaviour, bool telemetry)
    {
        services.AddSingleton<Journal>();
        return services.AddRelevox(options =>
        {
            options.HandlerLifetime = handlerLifetime;
            options.AddRequestPreProcessor<Relevox.Pipeline.IRequestPreProcessor<Audited>, AuditBefore>();
            options.AddRequestPostProcessor<Relevox.Pipeline.IRequestPostProcessor<Audited, int>, AuditAfter>();
            if (behaviour)
            {
                options.AddOpenBehavior(typeof(Wrap<,>));
            }

#if RELEVOX_TELEMETRY
            options.Telemetry.Enabled = telemetry;
#else
            if (telemetry)
            {
                throw new NotSupportedException("Telemetry arrived in Relevox 1.2.0.");
            }
#endif
        });
    }

    public static Task<string> SendWithResponse(IServiceProvider services) =>
        Run(services, async sender => (await sender.Send(new Ping(7))).ToString());

    public static Task<string> SendWithoutResponse(IServiceProvider services) =>
        Run(services, async sender =>
        {
            await sender.Send(new Ring("door"));
            return "done";
        });

    public static Task<string> PublishToSeveral(IServiceProvider services) =>
        Run(services, async sender =>
        {
            await ((IPublisher)sender).Publish(new Placed(3));
            return "published";
        });

    public static Task<string> Stream(IServiceProvider services) =>
        Run(services, async sender =>
        {
            List<int> values = [];
            await foreach (int value in sender.CreateStream(new Count(3)))
            {
                values.Add(value);
            }

            return string.Join(",", values);
        });

    public static Task<string> ExceptionHandler(IServiceProvider services) =>
        Run(services, async sender => await sender.Send(new Fail("boom")));

    public static Task<string> ExceptionAction(IServiceProvider services) =>
        Run(services, async sender =>
        {
            try
            {
                return await sender.Send(new Crash("bang"));
            }
            catch (LibraryException exception)
            {
                return $"caught {exception.Message}";
            }
        });

    public static Task<string> Processors(IServiceProvider services) =>
        Run(services, async sender => (await sender.Send(new Audited(5))).ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Two sends in one scope and one in another. Returns the handler instance behind each as letters in order of
    /// first appearance: "a a a" is one instance for the container, "a a b" one per scope, "a b c" one per send.
    /// </summary>
    public static async Task<string> HandlerInstances(IServiceProvider services)
    {
        List<int> numbers = [];
        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            ISender sender = scope.ServiceProvider.GetRequiredService<ISender>();
            numbers.Add(await sender.Send(new WhoServes()));
            numbers.Add(await sender.Send(new WhoServes()));
        }

        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            numbers.Add(await scope.ServiceProvider.GetRequiredService<ISender>().Send(new WhoServes()));
        }

        List<int> seen = [];
        return string.Join(" ", numbers.Select(number =>
        {
            if (!seen.Contains(number))
            {
                seen.Add(number);
            }

            return (char)('a' + seen.IndexOf(number));
        }));
    }

    /// <summary>Runs one scenario in a scope of its own and returns its result, then what ran, in order.</summary>
    private static async Task<string> Run(IServiceProvider services, Func<ISender, Task<string>> scenario)
    {
        Journal journal = services.GetRequiredService<Journal>();
        lock (journal.Lines)
        {
            journal.Lines.Clear();
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        string result = await scenario(scope.ServiceProvider.GetRequiredService<ISender>());
        lock (journal.Lines)
        {
            return string.Join(" | ", [result, .. journal.Lines]);
        }
    }
}
