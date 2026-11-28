namespace Relevox.SourceGenerator;

// Everything in this file is strings, ints, bools and EquatableArrays of the same, and that is the most
// important property these types have. A model holding an ISymbol, a Compilation or a Location keeps the
// whole compilation alive and never compares equal across runs, so the incremental cache silently stops
// working. There is a test that asserts the cache is actually hit.
//
// Type names come in two spellings. The plain one (`global::Ns.Wrapper<string>`) identifies a type and is
// what typeof accepts. The annotated one (`global::Ns.Wrapper<string?>`) keeps nullable annotations and is
// what goes into signatures and casts, so a handler returning `Task<string?>` is not reported to callers as
// returning `Task<string>`.

/// <summary>Which contract a handler implements.</summary>
internal enum HandlerKind
{
    /// <summary><c>IRequestHandler&lt;TRequest, TResponse&gt;</c>.</summary>
    Request,

    /// <summary><c>IRequestHandler&lt;TRequest&gt;</c>.</summary>
    VoidRequest,

    /// <summary><c>INotificationHandler&lt;TNotification&gt;</c>.</summary>
    Notification,

    /// <summary><c>IStreamRequestHandler&lt;TRequest, TResponse&gt;</c>.</summary>
    Stream,

    /// <summary><c>IRequestPreProcessor&lt;TRequest&gt;</c>.</summary>
    PreProcessor,

    /// <summary><c>IRequestPostProcessor&lt;TRequest, TResponse&gt;</c>.</summary>
    PostProcessor,

    /// <summary><c>IRequestExceptionHandler&lt;TRequest, TResponse, TException&gt;</c>.</summary>
    ExceptionHandler,

    /// <summary><c>IRequestExceptionAction&lt;TRequest, TException&gt;</c>.</summary>
    ExceptionAction,
}

/// <summary>Facts about a message type that decide how it can be dispatched.</summary>
/// <param name="Type">Plain fully qualified name, for typeof and identity.</param>
/// <param name="Syntax">Annotated fully qualified name, for signatures and casts.</param>
/// <param name="IsValueType">A struct cannot be null and must not be boxed to check.</param>
/// <param name="IsSealed">
/// A sealed type, or a struct. Anything else can arrive as a derived type at run time, and a typed overload
/// has to check before it trusts the static type.
/// </param>
/// <param name="IsAbstract">An abstract class or an interface, which can never be the runtime type.</param>
/// <param name="ShortName">The name in the message's span name, such as <c>Paged&lt;Order&gt;</c> (ADR 0013).</param>
/// <param name="FullName">The name in <c>relevox.message.type</c>, such as <c>Shop.Paged&lt;Shop.Order&gt;</c>.</param>
internal sealed record MessageShape(string Type, string Syntax, bool IsValueType, bool IsSealed, bool IsAbstract, string ShortName, string FullName);

/// <summary>One handler contract one class implements. A class handling two messages yields two.</summary>
/// <param name="Kind">The contract.</param>
/// <param name="HandlerType">Fully qualified handler class.</param>
/// <param name="HandlerName">The handler's name in <c>relevox.handler.type</c>, written as message names are.</param>
/// <param name="Message">The request or notification type it handles.</param>
/// <param name="ResponseType">Plain response or stream item type, for typeof, or null when there is none.</param>
/// <param name="ResponseSyntax">Annotated response or stream item type, or null when there is none.</param>
/// <param name="ExceptionChain">
/// For exception handlers and actions: the exception type they name, then its base types, plain names.
/// Empty for everything else.
/// </param>
/// <param name="IsPublic">Visible outside its own assembly, which matters for RVX0005.</param>
/// <param name="ResponseChain">
/// For post-processors: the response type, its base types and its interfaces, plain names. Empty otherwise.
/// </param>
/// <param name="Order">
/// Where the handler is declared. MediatR registers what its scan finds in metadata order, and that
/// registration order is the order notification handlers, processors and exception handlers run in.
/// </param>
/// <param name="IsClosure">
/// Closed by the generator from a generic handler, such as <c>Audit&lt;Shipped&gt;</c> from <c>Audit&lt;T&gt;</c>.
/// MediatR registers open generic handlers after everything its scan closed itself, so they run last, and a
/// handler someone wrote for the exact request wins over one closed from a generic.
/// </param>
/// <param name="Location">Where the handler is declared, when it is in source.</param>
internal sealed record HandlerModel(
    HandlerKind Kind,
    string HandlerType,
    string HandlerName,
    MessageShape Message,
    string? ResponseType,
    string? ResponseSyntax,
    EquatableArray<string> ExceptionChain,
    EquatableArray<string> ResponseChain,
    bool IsPublic,
    DeclarationOrder Order,
    bool IsClosure,
    LocationModel? Location);

/// <summary>Where a type is declared, as the parts of a sort key that reproduces metadata order.</summary>
/// <param name="Assembly">0 for this compilation; for a reference, one more than its position among the references.</param>
/// <param name="Namespace">For source, the containing namespace, empty for the global one.</param>
/// <param name="Tree">For source, the syntax tree's index in the compilation.</param>
/// <param name="Position">
/// For source, the start of the declaration, or of the top-level type a nested type is declared in; for
/// metadata, its TypeDef token.
/// </param>
/// <param name="Nesting">
/// For a nested type in source, the start of each type from the top-level one's member down to this one. The
/// compiler writes every top-level type before any nested one, then each level of nesting in its parents'
/// order, so depth comes first.
/// </param>
/// <remarks>
/// Metadata order for a referenced assembly is simply its TypeDef table, which the token gives. For this
/// compilation it has to be reconstructed: the compiler emits a namespace's own types, in declaration order,
/// before the types of its child namespaces. The differential tests established that with a handler in a
/// nested namespace declared in the first file, which still runs last. The planner does the reconstruction,
/// because it needs every handler's namespace to order sibling namespaces.
/// </remarks>
internal sealed record DeclarationOrder(int Assembly, string Namespace, int Tree, int Position, EquatableArray<int> Nesting = default);

/// <summary>Which contract a message implements.</summary>
internal enum MessageKind
{
    /// <summary><c>IRequest&lt;TResponse&gt;</c> or <c>IRequest</c>.</summary>
    Request,

    /// <summary><c>INotification</c>.</summary>
    Notification,

    /// <summary><c>IStreamRequest&lt;TResponse&gt;</c>.</summary>
    Stream,
}

/// <summary>A concrete message type: something that can actually be sent or published.</summary>
/// <param name="Kind">What kind of message.</param>
/// <param name="Shape">Its name and dispatch facts.</param>
/// <param name="AssignableTo">
/// The type itself, every base class and every interface, plain names. A notification handler for any of
/// these receives this notification, which is how a handler for a base type sees what derives from it. For
/// a struct it is the struct alone: variance does not apply to value types, so the container would not hand
/// an <c>INotificationHandler&lt;INotification&gt;</c> to a struct notification either.
/// </param>
/// <param name="FromSource">Declared in this compilation, so a missing handler is worth reporting.</param>
/// <param name="Location">Where it is declared, when it is in source.</param>
internal sealed record MessageModel(
    MessageKind Kind,
    MessageShape Shape,
    EquatableArray<string> AssignableTo,
    bool FromSource,
    LocationModel? Location);

/// <summary>A type that looked like a handler and was left out, with the reason.</summary>
/// <param name="Rule">The diagnostic to report.</param>
/// <param name="Arguments">The message arguments.</param>
/// <param name="Location">Where it is declared, when it is in source.</param>
/// <param name="Reach">
/// For RVX0003, what would let generated code call the handler, as the code fix reads it; null when changing
/// the handler and its types to <c>internal</c> and granting <c>InternalsVisibleTo</c> would not be enough.
/// </param>
internal sealed record SkippedModel(
    string Rule,
    EquatableArray<string> Arguments,
    LocationModel? Location,
    string? Reach = null);

/// <summary>
/// An open generic registration, such as a <c>LoggingPreProcessor&lt;T&gt;</c> that applies to every request.
/// </summary>
/// <param name="ServiceType">The unbound service type, such as <c>global::Relevox.Pipeline.IRequestPreProcessor&lt;&gt;</c>.</param>
/// <param name="ImplementationType">The unbound implementation type.</param>
/// <param name="Exception">
/// For an exception handler or action, the exception type the container is asked to close it over: Exception, or
/// the class its exception type parameter is constrained to. Null for anything else.
/// </param>
/// <param name="RequestBounds">
/// The types its request type parameter is constrained to, so that only requests deriving from all of them
/// look it up. Empty for anything else.
/// </param>
/// <param name="Subclasses">
/// For an exception handler or action constrained to a class narrower than Exception, the classes derived from it
/// that the solution declares, which the container is asked to close it over too, as MediatR's would be at each
/// step of a thrown exception's chain. Filled in by the planner; empty for anything else.
/// </param>
internal sealed record OpenRegistration(string ServiceType, string ImplementationType, string? Exception = null, EquatableArray<string> RequestBounds = default, EquatableArray<string> Subclasses = default);

/// <summary>The exception classes the solution declares below one class an open exception handler is constrained to.</summary>
/// <param name="Bound">The class, such as <c>global::Shop.DomainException</c>.</param>
/// <param name="Subclasses">Every class derived from it, abstract ones included, in name order.</param>
internal sealed record ExceptionFamily(string Bound, EquatableArray<string> Subclasses);

/// <summary>
/// A generic notification handler declared as <c>H&lt;T&gt; : INotificationHandler&lt;T&gt;</c>, kept open as well as
/// closed: the mediator closes it at run time over a notification type the build never saw.
/// </summary>
/// <param name="Definition">The unbound type, such as <c>global::Ns.Audit&lt;&gt;</c>.</param>
/// <param name="Order">Where it is declared, so several run in the order MediatR registers them.</param>
internal sealed record OpenNotificationHandler(string Definition, DeclarationOrder Order);

/// <summary>What one declaration or one referenced assembly contributed.</summary>
/// <param name="Handlers">Handler contracts found.</param>
/// <param name="Messages">Concrete messages found.</param>
/// <param name="Skipped">Types left out, with reasons.</param>
/// <param name="Open">Open generic processors, registered as they are.</param>
/// <param name="Experimental">
/// Diagnostic ids from <c>[Experimental]</c> on any type the generated code names. The generated files
/// suppress exactly these, so using an experimental handler does not break a build that already opted in.
/// </param>
/// <param name="OpenNotifications">Generic notification handlers closed at run time.</param>
/// <param name="ExceptionFamilies">Subclasses of the classes open exception handlers and actions are constrained to.</param>
/// <param name="ValidationDefinitions">Relevox.FluentValidation's behaviour and the open classes derived from it.</param>
/// <param name="Validations">Each of those closed over each request a validator was found for.</param>
internal sealed record DiscoveryModel(
    EquatableArray<HandlerModel> Handlers,
    EquatableArray<MessageModel> Messages,
    EquatableArray<SkippedModel> Skipped,
    EquatableArray<OpenRegistration> Open,
    EquatableArray<string> Experimental,
    EquatableArray<OpenNotificationHandler> OpenNotifications,
    EquatableArray<ExceptionFamily> ExceptionFamilies = default,
    EquatableArray<string> ValidationDefinitions = default,
    EquatableArray<ValidationRegistration> Validations = default)
{
    public bool IsEmpty => Handlers.Length == 0 && Messages.Length == 0 && Skipped.Length == 0 && Open.Length == 0 && Experimental.Length == 0 && OpenNotifications.Length == 0 && ExceptionFamilies.Length == 0
        && ValidationDefinitions.Length == 0 && Validations.Length == 0;
}

/// <summary>A validation behaviour closed over one request that has a validator (ADR 0020).</summary>
/// <param name="Definition">The open behaviour, such as <c>global::Relevox.FluentValidation.ValidationBehavior&lt;,&gt;</c>.</param>
/// <param name="ServiceType">The closed <c>IPipelineBehavior&lt;,&gt;</c>.</param>
/// <param name="ImplementationType">The closed behaviour.</param>
/// <param name="Request">The request type, to keep the registrations to requests the mediator dispatches.</param>
internal sealed record ValidationRegistration(string Definition, string ServiceType, string ImplementationType, string Request);

/// <summary>What the referenced assemblies contributed, plus the facts taken from the compilation.</summary>
/// <param name="AssemblyName">Names the generated namespace.</param>
/// <param name="Discovery">Handlers and messages found in references.</param>
/// <param name="SeesAnotherRegistration">Whether a reference's generated <c>AddRelevox</c> is visible here.</param>
/// <param name="MediatorCoversReferences">Whether a referenced mediator owns everything the references contribute.</param>
internal sealed record ReferenceModel(string AssemblyName, DiscoveryModel Discovery, bool SeesAnotherRegistration, bool MediatorCoversReferences);

/// <summary>A source location reduced to values, because <c>Location</c> holds the syntax tree.</summary>
internal sealed record LocationModel(
    string FilePath,
    int Start,
    int Length,
    int StartLine,
    int StartCharacter,
    int EndLine,
    int EndCharacter);
