using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.DependencyInjection;

namespace Relevox.CompatibilityTests;

/// <summary>
/// The library as one release's generator built it, loaded next to the runtime built from this repository. Its
/// members are reached by name, since each release's build is a separate assembly with the same name.
/// </summary>
internal sealed class Release
{
    private static readonly ConcurrentDictionary<string, Release> Loaded = new();

    private readonly Type library;

    private Release(string version)
    {
        Version = version;
        string root = Metadata("ReleaseLibraryOutput").Single();
        string configuration = Metadata("ReleaseLibraryConfiguration").Single();

        // A release before 1.7.0 ships net10.0 only, and a library built with it is net10.0 only; an application on
        // .NET 11 loads that build, so the net11.0 tests do too.
        string build = Path.Combine(root, version, configuration, Framework);
        if (!Directory.Exists(build))
        {
            build = Path.Combine(root, version, configuration, "net10.0");
        }

        string path = Path.Combine(build, "Relevox.CompatibilityTests.Library.dll");
        File.Exists(path).ShouldBeTrue($"The library built against Relevox {version} is missing at {path}. Build this project, which builds it.");

        Assembly assembly = new ReleaseLoadContext(version).LoadFromAssemblyPath(path);
        library = assembly.GetType("Compat.Library.CompatLibrary", throwOnError: true)!;
        ReferencedRelevox = assembly.GetReferencedAssemblies().Single(name => name.Name == "Relevox").Version!;
    }

    /// <summary>The releases in the project file's list, oldest first.</summary>
    public static TheoryData<string> Versions => [.. Metadata("RelevoxRelease")];

    public string Version { get; }

    /// <summary>The Relevox version the library was compiled against, read from its references.</summary>
    public System.Version ReferencedRelevox { get; }

    public bool TelemetrySupported => (bool)library.GetProperty("TelemetrySupported")!.GetValue(null)!;

    public static Release Get(string version) => Loaded.GetOrAdd(version, static version => new Release(version));

    /// <summary>A container with the library registered, as an application that uses it would build one.</summary>
    public ServiceProvider Container(ServiceLifetime handlerLifetime = ServiceLifetime.Transient, bool behaviour = false, bool telemetry = false)
    {
        ServiceCollection services = new();
        Register(services, handlerLifetime, behaviour, telemetry);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public void Register(IServiceCollection services, ServiceLifetime handlerLifetime = ServiceLifetime.Transient, bool behaviour = false, bool telemetry = false) =>
        Call<IServiceCollection>("AddCompatLibrary", services, handlerLifetime, behaviour, telemetry);

    /// <summary>Runs one of the library's scenarios, which returns its result and then what ran, in order.</summary>
    public Task<string> Run(string scenario, IServiceProvider services) => Call<Task<string>>(scenario, services);

    public override string ToString() => Version;

    private T Call<T>(string name, params object[] arguments)
    {
        MethodInfo method = library.GetMethod(name, BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingMethodException(library.FullName, name);
        try
        {
            return (T)method.Invoke(null, arguments)!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(exception.InnerException);
            throw;
        }
    }

    private static IEnumerable<string> Metadata(string key) =>
        typeof(Release).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Key == key)
            .Select(attribute => attribute.Value!);

    private static string Framework =>
#if NET11_0_OR_GREATER
        "net11.0";
#else
        "net10.0";
#endif

    /// <summary>
    /// Loads one release's library and hands it this repository's Relevox and Relevox.Contracts whatever version it
    /// asks for. The repository builds them as 1.0.0.0, below the 1.9.0.0 a library built with 1.9.0 references,
    /// and the default context refuses a lower version. An application has the released assembly, which is never
    /// below the library's, so this stands in for that and nothing else; every other reference resolves as usual.
    /// </summary>
    private sealed class ReleaseLoadContext(string version) : AssemblyLoadContext($"Relevox {version}")
    {
        protected override Assembly? Load(AssemblyName assemblyName) => assemblyName.Name switch
        {
            "Relevox" => typeof(Internal.PipelineState<>).Assembly,
            "Relevox.Contracts" => typeof(IMediator).Assembly,
            _ => null,
        };
    }
}
