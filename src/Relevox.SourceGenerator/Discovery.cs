using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Relevox.SourceGenerator;

/// <summary>
/// Decides what a type contributes: handler contracts, a concrete message, or a reason it was left out.
/// </summary>
/// <remarks>
/// The same rules apply to types declared in source and to types read from referenced assemblies, so a
/// handler behaves the same whichever project it lives in. That is the reason this is one class rather than
/// two passes that could drift apart.
/// </remarks>
internal static partial class Discovery
{
    private const string ContractsNamespace = "Relevox";
    private const string PipelineNamespace = "Relevox.Pipeline";
    private const string ContractsAssembly = "Relevox.Contracts";

    private static readonly SymbolDisplayFormat PlainFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    private static readonly SymbolDisplayFormat AnnotatedFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static DiscoveryModel Empty { get; } = new(
        EquatableArray<HandlerModel>.Empty,
        EquatableArray<MessageModel>.Empty,
        EquatableArray<SkippedModel>.Empty,
        EquatableArray<OpenRegistration>.Empty,
        EquatableArray<string>.Empty,
        EquatableArray<OpenNotificationHandler>.Empty);

    /// <param name="symbol">The type.</param>
    /// <param name="compilation">The compilation the generated code will be part of.</param>
    /// <param name="fromSource">Whether the type is declared in that compilation.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <param name="closedFrom">
    /// For a handler the generator closed from a generic one, that generic definition: it gives the order and
    /// the location, and a closing that cannot be used is dropped rather than reported, because nobody wrote it.
    /// </param>
    /// <param name="closing">
    /// For such a handler, the contracts being closed, by metadata name. A generic class can implement several;
    /// only the one it is being closed for is registered, as MediatR's container closes only that one.
    /// </param>
    public static DiscoveryModel Classify(
        INamedTypeSymbol symbol,
        Compilation compilation,
        bool fromSource,
        CancellationToken cancellationToken,
        INamedTypeSymbol? closedFrom = null,
        ICollection<string>? closing = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (symbol.IsStatic || symbol.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            return Empty;
        }

        List<HandlerModel> handlers = [];
        List<MessageModel> messages = [];
        List<SkippedModel> skipped = [];
        List<OpenRegistration> open = [];
        HashSet<string> experimental = [];

        LocationModel? location = closedFrom is not null ? ToLocationModel(closedFrom) : fromSource ? ToLocationModel(symbol) : null;
        bool concrete = !symbol.IsAbstract;
        bool accessible = IsAccessible(symbol, compilation);

        foreach (INamedTypeSymbol contract in symbol.AllInterfaces)
        {
            if (contract.ContainingAssembly?.Name != ContractsAssembly
                || (closing is not null && !closing.Contains(contract.MetadataName)))
            {
                continue;
            }

            if (contract.ContainingNamespace?.ToDisplayString() == PipelineNamespace)
            {
                switch (contract.MetadataName)
                {
                    case "IRequestPreProcessor`1":
                        AddHandler(HandlerKind.PreProcessor, contract.TypeArguments[0], null, contract);
                        break;
                    case "IRequestPostProcessor`2":
                        AddHandler(HandlerKind.PostProcessor, contract.TypeArguments[0], contract.TypeArguments[1], contract);
                        break;
                    case "IRequestExceptionHandler`3":
                        AddHandler(HandlerKind.ExceptionHandler, contract.TypeArguments[0], contract.TypeArguments[1], contract, contract.TypeArguments[2]);
                        break;
                    case "IRequestExceptionAction`2":
                        AddHandler(HandlerKind.ExceptionAction, contract.TypeArguments[0], null, contract, contract.TypeArguments[1]);
                        break;
                    default:
                        break;
                }

                continue;
            }

            if (contract.ContainingNamespace?.ToDisplayString() != ContractsNamespace)
            {
                continue;
            }

            switch (contract.MetadataName)
            {
                case "IRequestHandler`2":
                    AddHandler(HandlerKind.Request, contract.TypeArguments[0], DeclaredResponse(contract.TypeArguments[0], "IRequest`1", contract.TypeArguments[1]), contract);
                    break;
                case "IRequestHandler`1":
                    AddHandler(HandlerKind.VoidRequest, contract.TypeArguments[0], null, contract);
                    break;
                case "INotificationHandler`1":
                    AddHandler(HandlerKind.Notification, contract.TypeArguments[0], null, contract);

                    // Discovery never visits an interface, so a notification interface a handler names is taken from
                    // here, for its list of handlers. INotification itself is not one.
                    if (contract.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Interface } named
                        && named.ContainingAssembly?.Name != ContractsAssembly)
                    {
                        AddMessage(named, MessageKind.Notification, null, declaredHere: false);
                    }

                    break;
                case "IStreamRequestHandler`2":
                    AddHandler(HandlerKind.Stream, contract.TypeArguments[0], DeclaredResponse(contract.TypeArguments[0], "IStreamRequest`1", contract.TypeArguments[1]), contract);
                    break;
                case "IRequest`1" or "IRequest":
                    AddMessage(symbol, MessageKind.Request, location, fromSource);
                    break;
                case "INotification":
                    AddMessage(symbol, MessageKind.Notification, location, fromSource);
                    break;
                case "IStreamRequest`1":
                    AddMessage(symbol, MessageKind.Stream, location, fromSource);
                    break;
                default:
                    break;
            }
        }

        return handlers.Count == 0 && messages.Count == 0 && skipped.Count == 0 && open.Count == 0
            ? Empty
            : new DiscoveryModel(
                handlers.Distinct().ToEquatableArray(),
                messages.Distinct().ToEquatableArray(),
                skipped.Distinct().ToEquatableArray(),
                open.Distinct().ToEquatableArray(),
                experimental.OrderBy(static id => id, System.StringComparer.Ordinal).ToEquatableArray(),
                EquatableArray<OpenNotificationHandler>.Empty);

        void AddHandler(HandlerKind kind, ITypeSymbol message, ITypeSymbol? response, INamedTypeSymbol contract, ITypeSymbol? exception = null)
        {
            // A struct handler would otherwise vanish, leaving only RVX0001 for its request, which points the wrong way.
            if (concrete && symbol.TypeKind == TypeKind.Struct && closedFrom is null)
            {
                skipped.Add(Skip(Diagnostics.Inaccessible.Id, location, Display(symbol), "is a struct; handlers are resolved from the container and have to be classes"));
                return;
            }

            if (!concrete || symbol.TypeKind != TypeKind.Class)
            {
                return;
            }

            bool unclosed = IsOpen(symbol);

            // A generic processor whose type parameters are exactly the contract's, such as
            // LoggingPreProcessor<T> : IRequestPreProcessor<T>, applies to every request. It is registered open
            // and the container closes it, as MediatR's scan does.
            if (unclosed
                && kind is HandlerKind.PreProcessor or HandlerKind.PostProcessor or HandlerKind.ExceptionHandler or HandlerKind.ExceptionAction
                && accessible
                && contract.TypeArguments.Length == symbol.TypeParameters.Length
                && contract.TypeArguments.Select((argument, index) => SymbolEqualityComparer.Default.Equals(argument, symbol.TypeParameters[index])).All(static same => same))
            {
                // Open exception handlers and actions are closed by the container over the exception types each
                // request's catalog asks about. That is Exception, or for one constrained to a narrower class, such
                // as TException : DomainException, that class: the container skips a closing that breaks the
                // constraint. Any other constraint could never be met by a class in the thrown exception's chain.
                string? closedOver = null;
                if (exception is ITypeParameterSymbol { } thrown)
                {
                    ITypeSymbol[] bounds = [.. thrown.ConstraintTypes.Where(static bound => bound.ToDisplayString() != "System.Exception")];
                    if (thrown.HasValueTypeConstraint
                        || thrown.HasUnmanagedTypeConstraint
                        || thrown.HasConstructorConstraint
                        || bounds.Length > 1
                        || (bounds.Length == 1 && (bounds[0].TypeKind != TypeKind.Class || ContainsTypeParameters(bounds[0]) || !IsAccessible(bounds[0], compilation))))
                    {
                        skipped.Add(Skip(
                            SourceGenerator.Diagnostics.GenericHandler.Id,
                            location,
                            Display(symbol),
                            $"its exception type parameter '{thrown.Name}' is constrained in a way only one accessible exception class can be, and a generic exception handler or action is closed over Exception or that class"));
                        return;
                    }

                    closedOver = bounds.Length == 1 ? Plain(bounds[0]) : "global::System.Exception";
                }

                open.Add(new OpenRegistration(
                    contract.ConstructUnboundGenericType().ToDisplayString(PlainFormat),
                    symbol.ConstructUnboundGenericType().ToDisplayString(PlainFormat),
                    closedOver,
                    // Only closed bounds can be checked against a request's types here. One that names another type
                    // parameter, such as IRequest<TResponse>, is left to the container, which skips the closings
                    // that break it.
                    closedOver is not null && message is ITypeParameterSymbol requestParameter
                        ? requestParameter.ConstraintTypes.Where(static bound => !ContainsTypeParameters(bound)).Select(Plain).ToEquatableArray()
                        : EquatableArray<string>.Empty));
                return;
            }

            // Any other generic handler is closed, or reported, by CloseGenerics, which can see every type it might
            // be closed over.
            if (unclosed)
            {
                return;
            }

            ITypeSymbol[] named = [symbol, message, .. response is null ? [] : new[] { response }, .. exception is null ? [] : new[] { exception }];

            if (!accessible || named.Any(type => !IsAccessible(type, compilation)))
            {
                if (closedFrom is not null)
                {
                    return;
                }

                (string reason, string? reach) = Unreachable(
                    [(symbol, null), (message, "handles"), .. response is null ? [] : new[] { (response, (string?)"returns") }, .. exception is null ? [] : new[] { (exception, (string?)"handles") }],
                    compilation);
                skipped.Add(Skip(Diagnostics.Inaccessible.Id, location, Display(symbol), reason) with { Reach = reach });
                return;
            }

            if (named.Any(IsObsoleteAsError))
            {
                if (closedFrom is not null)
                {
                    return;
                }

                skipped.Add(Skip(Diagnostics.Inaccessible.Id, location, Display(symbol), "or a type it handles is marked [Obsolete] as an error"));
                return;
            }

            foreach (ITypeSymbol type in named)
            {
                CollectExperimental(type, experimental);
            }

            handlers.Add(new HandlerModel(
                kind,
                // Annotated: a closing such as Audit<Envelope<string?>> is cast to INotificationHandler<Envelope<string?>>,
                // and the plain name, Audit<Envelope<string>>, fails that cast with CS8619. A class name is never
                // annotated at the top level, so the name still works in typeof.
                AnnotatedName(symbol),
                TelemetryName(symbol, full: true),
                Shape(message),
                response is null ? null : Plain(response),
                response is null ? null : AnnotatedName(response),
                exception is null ? EquatableArray<string>.Empty : Chain(exception),
                kind == HandlerKind.PostProcessor && response is not null ? AssignableTo(response) : EquatableArray<string>.Empty,
                symbol.DeclaredAccessibility == Accessibility.Public,
                closedFrom is null
                    ? OrderOf(symbol, compilation, fromSource)
                    : OrderOf(closedFrom, compilation, closedFrom.Locations.Any(static candidate => candidate.IsInSource)),
                IsClosure: closedFrom is not null,
                location));

            // The message a handler names gets a dispatch entry whether or not its declaration is scanned. Some are
            // declared nowhere as such: a request closed from a generic handler, such as GetById<Customer>, or a
            // closed generic notification, such as Created<Order>, whose definition is skipped below. Others are
            // declared in an assembly whose messages are not scanned, such as a library with a mediator of its own,
            // while this project's handler for them still has to run, as MediatR's scan registers it.
            if (kind is HandlerKind.Request or HandlerKind.VoidRequest or HandlerKind.Stream or HandlerKind.Notification
                && message is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } handled)
            {
                MessageKind messageKind = kind switch
                {
                    HandlerKind.Stream => MessageKind.Stream,
                    HandlerKind.Notification => MessageKind.Notification,
                    _ => MessageKind.Request,
                };
                AddMessage(handled, messageKind, null, declaredHere: false);
            }
        }

        void AddMessage(INamedTypeSymbol message, MessageKind kind, LocationModel? at, bool declaredHere)
        {
            // Only types that can actually be instantiated and sent get a dispatch entry. An abstract base or
            // an interface still matters for notifications, through the AssignableTo list of each concrete type
            // that derives from it, and it is kept as a message of its own so that its handlers can be registered
            // under it as MediatR registers them; the planner keeps it out of dispatch. An open generic is reached
            // through its closed forms, which handlers name.
            if ((message.IsAbstract && kind != MessageKind.Notification) || message.IsUnboundGenericType || IsOpen(message) || !IsAccessible(message, compilation))
            {
                return;
            }

            CollectExperimental(message, experimental);
            messages.Add(new MessageModel(kind, Shape(message), AssignableTo(message), declaredHere, at));
        }
    }

    /// <summary>
    /// Walks the referenced assemblies that can contain handlers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only assemblies that can see Relevox.Contracts, directly or through another reference, can declare a
    /// handler, so everything else, the framework included, is skipped without being opened. The check is
    /// transitive because the compiler only records a reference to an assembly whose tokens are used: a
    /// handler deriving from a base handler in another project may carry no reference to the contracts at all.
    /// </para>
    /// <para>
    /// An assembly with its own generated mediator owns its handlers, so they are left to it. That is what lets
    /// a library use Relevox internally without its handlers leaking into every application that references it.
    /// Projects whose handlers belong to the application should reference Relevox.Contracts, not Relevox.
    /// </para>
    /// </remarks>
    public static DiscoveryModel ScanReferences(Compilation compilation, CancellationToken cancellationToken)
    {
        List<DiscoveryModel> found = [];
        Dictionary<IAssemblySymbol, bool> reachesContracts = new(SymbolEqualityComparer.Default);

        foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (assembly.Name is ContractsAssembly or "Relevox" || !ReachesContracts(assembly, reachesContracts))
            {
                continue;
            }

            (DiscoveryModel[] parts, bool ownsMediator) = ScanAssembly(assembly, compilation, cancellationToken);

            if (!ownsMediator)
            {
                found.AddRange(parts);
                continue;
            }

            string[] shared =
            [
                .. parts.SelectMany(static part => part.Handlers)
                    .Where(static handler => handler.IsPublic)
                    .Select(static handler => Planner.Trim(handler.HandlerType))
                    .Distinct()
                    .OrderBy(static name => name, System.StringComparer.Ordinal),
            ];

            if (shared.Length > 0)
            {
                found.Add(Empty with
                {
                    Skipped = new[] { Skip(Diagnostics.OwnMediator.Id, null, assembly.Name, string.Join(", ", shared.Take(3)) + (shared.Length > 3 ? ", ..." : string.Empty)) }.ToEquatableArray(),
                });
            }
        }

        return Merge(found);
    }

    /// <summary>
    /// What one referenced assembly contributes, remembered for as long as Roslyn keeps the assembly's symbol.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without this the walk over every type of every handler-bearing reference ran again on each keystroke:
    /// its output compared equal, so nothing downstream re-ran, but the walk itself did. Roslyn reuses the
    /// symbol of an unchanged metadata reference across compilations, so it is a natural cache key.
    /// </para>
    /// <para>
    /// The result also depends on the consuming assembly, through InternalsVisibleTo, and on the reference's
    /// position, which orders its handlers. Several projects in one solution consume the same reference at
    /// once, so each symbol keeps one entry per consumer and position rather than a single slot they would
    /// keep overwriting. The generator and the analyzer can scan at the same moment, so every access holds the
    /// entry's lock; the M4 review found that two unguarded misses could make the second one throw.
    /// </para>
    /// </remarks>
    private static (DiscoveryModel[] Parts, bool OwnsMediator) ScanAssembly(IAssemblySymbol assembly, Compilation compilation, CancellationToken cancellationToken)
    {
        string consumer = compilation.Assembly.Identity.ToString();
        int position = 0;
        foreach (IAssemblySymbol referenced in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (SymbolEqualityComparer.Default.Equals(referenced, assembly))
            {
                break;
            }

            position++;
        }

        ScanEntries entries = ScanCache.GetValue(assembly, static _ => new ScanEntries());
        string key = consumer + "|" + position.ToString(System.Globalization.CultureInfo.InvariantCulture);
        lock (entries)
        {
            if (entries.TryGetValue(key, out (DiscoveryModel[] Parts, bool OwnsMediator) cached))
            {
                return cached;
            }
        }

        List<DiscoveryModel> parts = [];
        bool ownsMediator = false;
        foreach (INamedTypeSymbol type in AllTypes(assembly.GlobalNamespace))
        {
            ownsMediator |= IsGeneratedMediator(type);
            DiscoveryModel model = Classify(type, compilation, fromSource: false, cancellationToken);
            if (!model.IsEmpty)
            {
                parts.Add(model);
            }
        }

        (DiscoveryModel[] Parts, bool OwnsMediator) result = ([.. parts], ownsMediator);
        lock (entries)
        {
            entries[key] = result;
        }

        return result;
    }

    private static readonly ConditionalWeakTable<IAssemblySymbol, ScanEntries> ScanCache = new();

    /// <summary>One cached scan per consumer and position. Guarded by locking the instance.</summary>
    private sealed class ScanEntries : Dictionary<string, (DiscoveryModel[] Parts, bool OwnsMediator)>
    {
        public ScanEntries()
            : base(System.StringComparer.Ordinal)
        {
        }
    }

    public static DiscoveryModel Merge(IEnumerable<DiscoveryModel> parts)
    {
        List<DiscoveryModel> list = [.. parts];
        return new DiscoveryModel(
            list.SelectMany(static part => part.Handlers).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.Messages).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.Skipped).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.Open).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.Experimental).Distinct().OrderBy(static id => id, System.StringComparer.Ordinal).ToEquatableArray(),
            list.SelectMany(static part => part.OpenNotifications).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.ExceptionFamilies).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.ValidationDefinitions).Distinct().ToEquatableArray(),
            list.SelectMany(static part => part.Validations).Distinct().ToEquatableArray());
    }

    private static bool ReachesContracts(IAssemblySymbol assembly, Dictionary<IAssemblySymbol, bool> memo)
    {
        if (memo.TryGetValue(assembly, out bool known))
        {
            return known;
        }

        // Guards against reference cycles, which metadata allows: a cycle that has not found the contracts
        // yet is treated as not reaching them, and the real answer is filled in on the way back out.
        memo[assembly] = false;
        bool reaches = assembly.Name == ContractsAssembly
            || assembly.Modules.Any(module => module.ReferencedAssemblySymbols.Any(referenced => ReachesContracts(referenced, memo)));
        memo[assembly] = reaches;
        return reaches;
    }

    /// <summary>
    /// Whether a referenced project has a mediator, and every handler this project can see in its other
    /// references belongs to one.
    /// </summary>
    /// <remarks>
    /// A handler in a contracts-only library that no mediator dispatches to would otherwise vanish without a word
    /// when this project generates nothing, so its presence makes this project generate, and report, as before.
    /// A mediator that dispatches to a handler, processor or generic handler names its type, so the assembly
    /// holding it is a direct reference of the mediator's; being reachable through some other reference proves
    /// nothing. A library with nothing but skipped types only has to be reachable: nothing in it is dispatched,
    /// and the mediator's project, which reported the skips, need not reference it directly.
    /// </remarks>
    public static bool MediatorCoversReferences(Compilation compilation, CancellationToken cancellationToken)
    {
        Dictionary<IAssemblySymbol, bool> reachesContracts = new(SymbolEqualityComparer.Default);
        List<IAssemblySymbol> owners = [];
        List<IAssemblySymbol> dispatched = [];
        List<IAssemblySymbol> skippedOnly = [];
        foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (assembly.Name is ContractsAssembly or "Relevox" || !ReachesContracts(assembly, reachesContracts))
            {
                continue;
            }

            (DiscoveryModel[] parts, bool ownsMediator) = ScanAssembly(assembly, compilation, cancellationToken);
            if (ownsMediator)
            {
                owners.Add(assembly);
            }
            else if (parts.Any(static part => part.Handlers.Length > 0 || part.Open.Length > 0) || HasGenericHandlers(assembly, compilation))
            {
                dispatched.Add(assembly);
            }
            else if (parts.Any(static part => part.Skipped.Length > 0))
            {
                skippedOnly.Add(assembly);
            }
        }

        return owners.Count > 0
            && dispatched.All(library => owners.Any(owner => owner.Modules.Any(module =>
                module.ReferencedAssemblySymbols.Contains(library, SymbolEqualityComparer.Default))))
            && skippedOnly.All(library =>
            {
                Dictionary<IAssemblySymbol, bool> memo = new(SymbolEqualityComparer.Default);
                return owners.Any(owner => Reaches(owner, library, memo));
            });
    }

    /// <summary>
    /// Whether a referenced assembly's generated <c>AddRelevox</c> sits in the shared namespace and is visible
    /// here through InternalsVisibleTo. One metadata lookup per reference that grants access; nothing is walked.
    /// </summary>
    public static bool SeesAnotherRegistration(Compilation compilation)
    {
        foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (assembly.GivesAccessTo(compilation.Assembly)
                && assembly.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.RelevoxServiceCollectionExtensions") is { } registration
                && IsGeneratedByRelevox(registration))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsGeneratedMediator(INamedTypeSymbol type) => type.Name == "RelevoxMediator" && IsGeneratedByRelevox(type);

    public static bool IsGeneratedByRelevox(INamedTypeSymbol type) =>
        type.GetAttributes().Any(static attribute =>
            attribute.AttributeClass?.ToDisplayString() == "System.CodeDom.Compiler.GeneratedCodeAttribute"
            && attribute.ConstructorArguments.Length > 0
            && attribute.ConstructorArguments[0].Value is "Relevox");

    internal static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol root)
    {
        Stack<INamespaceOrTypeSymbol> pending = new();
        pending.Push(root);

        while (pending.Count > 0)
        {
            INamespaceOrTypeSymbol current = pending.Pop();

            // Types and namespaces only: asking for all members would make the compiler build every method and
            // property of every type, which on a large project was most of a keystroke's cost.
            if (current is INamespaceSymbol ns)
            {
                foreach (INamespaceSymbol child in ns.GetNamespaceMembers())
                {
                    pending.Push(child);
                }
            }

            foreach (INamedTypeSymbol type in current.GetTypeMembers())
            {
                yield return type;
                pending.Push(type);
            }
        }
    }

    private static MessageShape Shape(ITypeSymbol type) => new(
        Plain(type),
        AnnotatedName(type),
        type.IsValueType,
        type.IsValueType || type.IsSealed,
        type.IsAbstract || type.TypeKind == TypeKind.Interface,
        TelemetryName(type, full: false),
        TelemetryName(type, full: true));

    /// <summary>
    /// A type's name for spans and their attributes: the CLR name, without arity marks, nested types joined
    /// with a dot, generic arguments in angle brackets, such as <c>Shop.Paged&lt;System.Int32&gt;</c>.
    /// </summary>
    /// <remarks>
    /// Not the C# display name, because a notification type the build never saw is named at run time from
    /// <c>Type.Name</c> and <c>Type.FullName</c>, and the two have to agree: <c>Int32</c> rather than <c>int</c>,
    /// <c>Nullable&lt;Int32&gt;</c> rather than <c>int?</c>. A nested type takes every generic argument of the
    /// types around it, outermost first, as <c>Type.GetGenericArguments</c> lists them.
    /// </remarks>
    private static string TelemetryName(ITypeSymbol type, bool full)
    {
        if (type is IArrayTypeSymbol array)
        {
            return TelemetryName(array.ElementType, full) + "[" + new string(',', array.Rank - 1) + "]";
        }

        // dynamic is System.Object to the runtime, which is how a type known only at run time is named.
        if (type.TypeKind == TypeKind.Dynamic)
        {
            return full ? "System.Object" : "Object";
        }

        if (type is not INamedTypeSymbol named)
        {
            return type.Name;
        }

        named = named.TupleUnderlyingType ?? named;
        string name = named.Name;
        List<ITypeSymbol> arguments = [.. named.TypeArguments];
        for (INamedTypeSymbol? containing = named.ContainingType; containing is not null; containing = containing.ContainingType)
        {
            if (full)
            {
                name = containing.Name + "." + name;
            }

            arguments.InsertRange(0, containing.TypeArguments);
        }

        // From each namespace's Name, not ToDisplayString, which writes a keyword such as class as @class; the
        // runtime's FullName has no @.
        for (INamespaceSymbol? space = full ? named.ContainingNamespace : null; space is { IsGlobalNamespace: false }; space = space.ContainingNamespace)
        {
            name = space.Name + "." + name;
        }

        return arguments.Count == 0
            ? name
            : name + "<" + string.Join(", ", arguments.Select(argument => TelemetryName(argument, full))) + ">";
    }

    /// <summary>
    /// Whether generated code in this compilation can name the type: the type itself, every type it is nested
    /// in, and every type argument.
    /// </summary>
    private static bool IsAccessible(ITypeSymbol type, Compilation compilation)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current is INamedTypeSymbol { IsFileLocal: true })
            {
                return false;
            }

            if (current is INamedTypeSymbol named && named.TypeArguments.Any(argument => argument.TypeKind != TypeKind.TypeParameter && !IsAccessible(argument, compilation)))
            {
                return false;
            }
        }

        return type is IArrayTypeSymbol array
            ? IsAccessible(array.ElementType, compilation)
            : compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);
    }

    /// <summary>
    /// Why generated code in this compilation cannot name a handler, and what would let it.
    /// </summary>
    /// <param name="named">The handler first, then each type it names, with the verb that relates it to the handler.</param>
    /// <param name="compilation">The compilation the generated code is part of.</param>
    /// <remarks>
    /// <para>
    /// Every type in reach of each named type is checked: the type, the types it is nested in and its type
    /// arguments. A private, protected or file-local one is named before one that is internal to another assembly,
    /// because <c>InternalsVisibleTo</c> cannot help it. Among equals, the handler comes first, and in each type's
    /// chain the outermost type, since making an inner one internal changes nothing while its container is private.
    /// </para>
    /// <para>
    /// The second value is for the code fix, one line per change: <c>internal</c>, an assembly and a metadata name
    /// for a named type to make internal; <c>access</c>, an assembly and a metadata name for a type whose assembly
    /// has to give this assembly <c>InternalsVisibleTo</c>, which the fix writes beside that type when the assembly
    /// has no <c>AssemblyInfo.cs</c>. It is null when that would not be enough: a type it is nested in, or a type
    /// argument, is private, or one is file-local. Changing those is a decision about code the handler only uses.
    /// </para>
    /// </remarks>
    private static (string Reason, string? Reach) Unreachable((ITypeSymbol Type, string? Verb)[] named, Compilation compilation)
    {
        string? reason = null;
        bool blocked = false;
        bool fixable = true;
        SortedSet<string> reach = new(System.StringComparer.Ordinal);

        foreach ((ITypeSymbol root, string? verb) in named)
        {
            foreach ((INamedTypeSymbol type, Relation relation) in Chain(root, Relation.Self))
            {
                bool here = SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
                string assembly = type.ContainingAssembly?.Name ?? string.Empty;
                string where = here ? string.Empty : $" in '{assembly}'";
                bool hidden;
                string phrase;
                if (IsFileLocal(type))
                {
                    (hidden, phrase) = (true, "file-local" + where);
                    fixable = false;
                }
                else if (type.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
                {
                    (hidden, phrase) = (true, Keyword(type.DeclaredAccessibility) + where);
                    if (relation != Relation.Self || type.ContainingType is null)
                    {
                        fixable = false;
                    }

                    string name = MetadataName(type.OriginalDefinition);
                    reach.Add($"internal\t{assembly}\t{name}");
                    if (!here && type.ContainingAssembly?.GivesAccessTo(compilation.Assembly) != true)
                    {
                        reach.Add($"access\t{assembly}\t{name}");
                    }
                }
                else if (type.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
                    && !here
                    && type.ContainingAssembly?.GivesAccessTo(compilation.Assembly) != true)
                {
                    (hidden, phrase) = (false, type.DeclaredAccessibility == Accessibility.Internal ? $"internal to '{assembly}'" : $"protected internal in '{assembly}'");
                    reach.Add($"access\t{assembly}\t{MetadataName(type.OriginalDefinition)}");
                }
                else
                {
                    continue;
                }

                if (reason is null || (hidden && !blocked))
                {
                    string said = relation switch
                    {
                        Relation.Self => $"is {phrase}",
                        Relation.Container => $"is nested in '{Display(type)}', which is {phrase}",
                        _ => $"uses '{Display(type)}', which is {phrase}",
                    };
                    reason = verb is null ? said : $"{verb} '{Display(root)}', which {said}";
                    blocked = hidden;
                }
            }
        }

        return (reason ?? "is not accessible from the rest of this assembly", fixable && reach.Count > 0 ? string.Join("\n", reach) : null);

        static string Keyword(Accessibility accessibility) => accessibility switch
        {
            Accessibility.Private => "private",
            Accessibility.Protected => "protected",
            _ => "private protected",
        };

        // Read from metadata, a file-local type is internal, under the name the compiler gave it there,
        // <file>F<checksum>__Name, so IsFileLocal is false and the name is how to tell.
        static bool IsFileLocal(INamedTypeSymbol type) =>
            type.IsFileLocal
            || (type.MetadataName.StartsWith("<", System.StringComparison.Ordinal)
                && type.MetadataName.IndexOf(">F", System.StringComparison.Ordinal) > 0
                && type.MetadataName.IndexOf("__", System.StringComparison.Ordinal) > 0);
    }

    /// <summary>A type, the types it is nested in, outermost first, and its type arguments, with how each relates to it.</summary>
    private static IEnumerable<(INamedTypeSymbol Type, Relation Relation)> Chain(ITypeSymbol type, Relation relation)
    {
        if (type is IArrayTypeSymbol array)
        {
            foreach ((INamedTypeSymbol, Relation) found in Chain(array.ElementType, Relation.Argument))
            {
                yield return found;
            }

            yield break;
        }

        if (type is not INamedTypeSymbol named)
        {
            yield break;
        }

        List<INamedTypeSymbol> containers = [];
        for (INamedTypeSymbol? current = named.ContainingType; current is not null; current = current.ContainingType)
        {
            containers.Insert(0, current);
        }

        foreach (INamedTypeSymbol container in containers)
        {
            yield return (container, relation == Relation.Self ? Relation.Container : relation);
        }

        yield return (named, relation);

        foreach (INamedTypeSymbol current in containers.Append(named))
        {
            foreach (ITypeSymbol argument in current.TypeArguments)
            {
                foreach ((INamedTypeSymbol, Relation) found in Chain(argument, Relation.Argument))
                {
                    yield return found;
                }
            }
        }
    }

    /// <summary>The name <c>GetTypeByMetadataName</c> finds the type by, such as <c>Shop.GetThing+Handler</c>.</summary>
    private static string MetadataName(INamedTypeSymbol type)
    {
        if (type.ContainingType is { } container)
        {
            return MetadataName(container) + "+" + type.MetadataName;
        }

        // From each namespace's Name, as in TelemetryName: ToDisplayString would escape a keyword with @.
        string name = type.MetadataName;
        for (INamespaceSymbol? space = type.ContainingNamespace; space is { IsGlobalNamespace: false }; space = space.ContainingNamespace)
        {
            name = space.Name + "." + name;
        }

        return name;
    }

    private enum Relation
    {
        Self,
        Container,
        Argument,
    }

    /// <summary>Whether the type still has type parameters to fill in, its own or an enclosing type's.</summary>
    private static bool IsOpen(INamedTypeSymbol symbol)
    {
        for (INamedTypeSymbol? current = symbol; current is not null; current = current.ContainingType)
        {
            if (current.TypeArguments.Any(ContainsTypeParameters))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsTypeParameters(ITypeSymbol type) =>
        type.TypeKind == TypeKind.TypeParameter
        || (type is INamedTypeSymbol named && named.TypeArguments.Any(ContainsTypeParameters));

    private static bool IsObsoleteAsError(ITypeSymbol type)
    {
        // A type parameter's containing type is the generic type that declares it, which names the parameter
        // again: walking on would never end.
        for (ITypeSymbol? current = type; current is not null and not ITypeParameterSymbol; current = current.ContainingType)
        {
            foreach (AttributeData attribute in current.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute"
                    && attribute.ConstructorArguments.Length == 2
                    && attribute.ConstructorArguments[1].Value is true)
                {
                    return true;
                }
            }

            if (current is INamedTypeSymbol named && named.TypeArguments.Any(IsObsoleteAsError))
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectExperimental(ITypeSymbol type, HashSet<string> ids)
    {
        for (ITypeSymbol? current = type; current is not null and not ITypeParameterSymbol; current = current.ContainingType)
        {
            foreach (AttributeData attribute in current.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.ExperimentalAttribute"
                    && attribute.ConstructorArguments.Length > 0
                    && attribute.ConstructorArguments[0].Value is string id
                    && id.Length > 0)
                {
                    ids.Add(id);
                }
            }

            if (current is INamedTypeSymbol named)
            {
                foreach (ITypeSymbol argument in named.TypeArguments)
                {
                    CollectExperimental(argument, ids);
                }
            }
        }
    }

    private static EquatableArray<string> AssignableTo(ITypeSymbol symbol)
    {
        if (symbol.IsValueType)
        {
            return new[] { Plain(symbol) }.ToEquatableArray();
        }

        List<string> names = [];
        for (ITypeSymbol? current = symbol; current is not null; current = current.BaseType)
        {
            names.Add(Plain(current));
        }

        names.AddRange(symbol.AllInterfaces.Select(static contract => Plain(contract)));
        return names.Distinct().ToEquatableArray();
    }

    private static DeclarationOrder OrderOf(INamedTypeSymbol symbol, Compilation compilation, bool fromSource)
    {
        if (!fromSource)
        {
            int assembly = 1;
            foreach (IAssemblySymbol referenced in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                if (SymbolEqualityComparer.Default.Equals(referenced, symbol.ContainingAssembly))
                {
                    break;
                }

                assembly++;
            }

            return new DeclarationOrder(assembly, string.Empty, 0, symbol.MetadataToken);
        }

        // A nested type is placed by the top-level type it is declared in, then by its own position at each level.
        INamedTypeSymbol outer = symbol;
        List<int> nesting = [];
        while (outer.ContainingType is { } containing)
        {
            nesting.Insert(0, outer.Locations.FirstOrDefault(static candidate => candidate.IsInSource)?.SourceSpan.Start ?? 0);
            outer = containing;
        }

        string ns = outer.ContainingNamespace is { IsGlobalNamespace: false } containingNamespace
            ? containingNamespace.ToDisplayString()
            : string.Empty;

        Location? location = outer.Locations.FirstOrDefault(static candidate => candidate.IsInSource);
        int tree = location?.SourceTree is { } declared && TreeIndex.GetValue(compilation, IndexTrees).TryGetValue(declared, out int index)
            ? index
            : int.MaxValue;

        return new DeclarationOrder(0, ns, tree, location?.SourceSpan.Start ?? 0, nesting.ToEquatableArray());
    }

    /// <summary>
    /// Each syntax tree's position in its compilation, kept for as long as the compilation is: every handler asks,
    /// and walking the trees for each one grows with handlers times files. Two threads asking first at the same
    /// moment may each build it; both get the same positions and one copy is kept.
    /// </summary>
    private static readonly ConditionalWeakTable<Compilation, Dictionary<SyntaxTree, int>> TreeIndex = new();

    private static Dictionary<SyntaxTree, int> IndexTrees(Compilation compilation)
    {
        Dictionary<SyntaxTree, int> index = [];
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            // A compilation refuses the same tree twice, so the count is the position.
            index.Add(tree, index.Count);
        }

        return index;
    }

    private static EquatableArray<string> Chain(ITypeSymbol type)
    {
        List<string> names = [];
        for (ITypeSymbol? current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            names.Add(Plain(current));
        }

        return names.ToEquatableArray();
    }

    private static SkippedModel Skip(string rule, LocationModel? location, params string[] arguments) =>
        new(rule, arguments.ToEquatableArray(), location);

    private static string Plain(ITypeSymbol symbol) => symbol.ToDisplayString(PlainFormat);

    private static string AnnotatedName(ITypeSymbol symbol) => symbol.ToDisplayString(AnnotatedFormat);

    /// <summary>
    /// The response as the request declares it in its <c>IRequest&lt;T&gt;</c> or <c>IStreamRequest&lt;T&gt;</c>, rather
    /// than as the handler writes it. They are the same type, but a handler compiled with nullable annotations off
    /// says <c>string</c> where the request says <c>string?</c>, and generated code naming the handler's version
    /// breaks the request's constraint (CS8631).
    /// </summary>
    private static ITypeSymbol DeclaredResponse(ITypeSymbol message, string contract, ITypeSymbol handled)
    {
        IEnumerable<INamedTypeSymbol> candidates = message is INamedTypeSymbol { TypeKind: TypeKind.Interface } self
            ? message.AllInterfaces.Prepend(self)
            : message.AllInterfaces;
        foreach (INamedTypeSymbol candidate in candidates)
        {
            if (candidate.MetadataName == contract
                && candidate.ContainingNamespace?.ToDisplayString() == ContractsNamespace
                && SymbolEqualityComparer.Default.Equals(candidate.TypeArguments[0], handled))
            {
                return candidate.TypeArguments[0];
            }
        }

        return handled;
    }

    private static string Display(ITypeSymbol symbol) =>
        symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private static LocationModel? ToLocationModel(ISymbol symbol)
    {
        Location? location = symbol.Locations.FirstOrDefault(static candidate => candidate.IsInSource);
        if (location is null)
        {
            return null;
        }

        FileLinePositionSpan span = location.GetLineSpan();
        return new LocationModel(
            location.SourceTree?.FilePath ?? string.Empty,
            location.SourceSpan.Start,
            location.SourceSpan.Length,
            span.StartLinePosition.Line,
            span.StartLinePosition.Character,
            span.EndLinePosition.Line,
            span.EndLinePosition.Character);
    }
}
