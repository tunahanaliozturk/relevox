using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Text;

namespace Relevox.CodeFixes;

/// <summary>
/// Lets the generated mediator call a handler it cannot reach: the fix for RVX0003.
/// </summary>
/// <remarks>
/// <para>
/// The analyzer says what would be enough, in the diagnostic's <c>Reach</c> property: which of the handler and
/// the types it handles to make <c>internal</c>, and which projects have to give the calling project
/// <c>InternalsVisibleTo</c>. Without the property there is no fix, as for a handler nested in a private type.
/// </para>
/// <para>
/// The declaring project can be another project of the solution, which a code action may change. It has to be
/// in the workspace as source and referenced by the calling project; a handler from a package or a binary
/// reference gets no fix. A type is not changed when any of its declarations is in a file a tool writes.
/// </para>
/// <para>
/// There is a fix-all, so <c>dotnet format analyzers --diagnostics RVX0003</c> can finish a migration
/// (ADR 0031). It collects every change first and makes each once, so two handlers in one project add one
/// <c>InternalsVisibleTo</c>, not two edits to the same line.
/// </para>
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ReachHandler))]
[Shared]
public sealed class ReachHandler : CodeFixProvider
{
    private const string EquivalenceKey = "ReachHandler";
    private const string ReachProperty = "Reach";
    private const string InternalsVisibleTo = "System.Runtime.CompilerServices.InternalsVisibleToAttribute";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["RVX0003"];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => FixAll.Instance;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        Solution solution = context.Document.Project.Solution;
        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(ReachProperty, out string? reach) || reach is null)
            {
                continue;
            }

            Plan plan = new();
            if (await plan.AddAsync(solution, context.Document.Project, reach, context.CancellationToken).ConfigureAwait(false))
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        $"Make the handler reachable from '{context.Document.Project.AssemblyName}'",
                        cancellationToken => plan.ApplyAsync(solution, cancellationToken),
                        EquivalenceKey),
                    diagnostic);
            }
        }
    }

    /// <summary>The changes for one or more diagnostics, each made once.</summary>
    private sealed class Plan
    {
        // Declaring project and metadata name of each type to make internal.
        private readonly HashSet<(ProjectId Project, string Type)> _internal = [];

        // Declaring project, the names it has to give InternalsVisibleTo, and the types that need it, beside which
        // the attribute goes when the project has no AssemblyInfo.cs.
        private readonly Dictionary<ProjectId, (SortedSet<string> Friends, SortedSet<string> Types)> _access = [];

        /// <summary>Adds what one diagnostic needs, or nothing and false when any of it cannot be done here.</summary>
        public async Task<bool> AddAsync(Solution solution, Project consumer, string reach, CancellationToken cancellationToken)
        {
            List<(ProjectId, string)> types = [];
            List<(ProjectId, string)> access = [];
            foreach (string[] line in reach.Split('\n').Select(static line => line.Split('\t')))
            {
                if (line.Length != 3
                    || line[0] is not ("access" or "internal")
                    || Declaring(solution, consumer, line[1]) is not { } project
                    || !await Editable(project, line[2], cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }

                (line[0] == "access" ? access : types).Add((project.Id, line[2]));
            }

            string friend = await FriendName(consumer, cancellationToken).ConfigureAwait(false);
            _internal.UnionWith(types);
            foreach ((ProjectId project, string type) in access)
            {
                if (!_access.TryGetValue(project, out (SortedSet<string> Friends, SortedSet<string> Types) entry))
                {
                    _access[project] = entry = (new(StringComparer.Ordinal), new(StringComparer.Ordinal));
                }

                entry.Friends.Add(friend);
                entry.Types.Add(type);
            }

            return true;
        }

        public async Task<Solution> ApplyAsync(Solution solution, CancellationToken cancellationToken)
        {
            // Every declaration to change, by document, so that each file is rewritten once.
            Dictionary<DocumentId, List<SyntaxNode>> declarations = [];
            foreach (IGrouping<ProjectId, (ProjectId Project, string Type)> group in _internal.GroupBy(static entry => entry.Project))
            {
                Compilation? compilation = await solution.GetProject(group.Key)!.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                foreach ((_, string name) in group)
                {
                    if (compilation?.Assembly.GetTypeByMetadataName(name) is not { } type)
                    {
                        continue;
                    }

                    SyntaxNode[] nodes = [.. type.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellationToken))];

                    // A partial type takes its accessibility from whichever part states one; only those change, or
                    // the first part when none does.
                    SyntaxNode[] stated = [.. nodes.Where(static node => node is MemberDeclarationSyntax member && member.Modifiers.Any(static modifier =>
                        modifier.Kind() is SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.InternalKeyword or SyntaxKind.PublicKeyword))];
                    foreach (SyntaxNode node in stated.Length > 0 ? stated : nodes.Take(1))
                    {
                        if (solution.GetDocumentId(node.SyntaxTree) is { } document)
                        {
                            (declarations.TryGetValue(document, out List<SyntaxNode>? list) ? list : declarations[document] = []).Add(node);
                        }
                    }
                }
            }

            foreach (KeyValuePair<DocumentId, List<SyntaxNode>> entry in declarations)
            {
                Document document = solution.GetDocument(entry.Key)!;
                SyntaxNode root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
                SyntaxGenerator generator = SyntaxGenerator.GetGenerator(document);
                solution = document.WithSyntaxRoot(root.ReplaceNodes(entry.Value, (_, node) => generator.WithAccessibility(node, Accessibility.Internal))).Project.Solution;
            }

            foreach (KeyValuePair<ProjectId, (SortedSet<string> Friends, SortedSet<string> Types)> entry in _access)
            {
                solution = await GrantAsync(solution.GetProject(entry.Key)!, entry.Value.Friends, entry.Value.Types, cancellationToken).ConfigureAwait(false);
            }

            return solution;
        }
    }

    /// <summary>
    /// The project that builds <paramref name="assembly"/>: the consumer itself, or a project it references,
    /// directly or not. Null for an assembly that is not built from source in this solution.
    /// </summary>
    private static Project? Declaring(Solution solution, Project consumer, string assembly) =>
        consumer.AssemblyName == assembly
            ? consumer
            : solution.GetProjectDependencyGraph()
                .GetProjectsThatThisProjectTransitivelyDependsOn(consumer.Id)
                .Select(solution.GetProject)
                .FirstOrDefault(project => project is { Language: LanguageNames.CSharp } && project.AssemblyName == assembly);

    /// <summary>Whether the type is in the project, with every declaration in a file the fix may change.</summary>
    private static async Task<bool> Editable(Project project, string name, CancellationToken cancellationToken)
    {
        Compilation? compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        if (compilation?.Assembly.GetTypeByMetadataName(name) is not { DeclaringSyntaxReferences.Length: > 0 } type)
        {
            return false;
        }

        foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
        {
            if (project.GetDocument(reference.SyntaxTree) is not { } document
                || !MessageFiles.Editable(document, reference.SyntaxTree, compilation, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The name <c>InternalsVisibleTo</c> needs for the consumer, with its public key when it is signed.</summary>
    private static async Task<string> FriendName(Project consumer, CancellationToken cancellationToken)
    {
        Compilation? compilation = await consumer.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        string name = consumer.AssemblyName;
        return compilation?.Assembly.Identity is { HasPublicKey: true } identity
            ? $"{name}, PublicKey={string.Concat(identity.PublicKey.Select(static part => part.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)))}"
            : name;
    }

    /// <summary>
    /// Adds <c>[assembly: InternalsVisibleTo]</c> for each name the project does not give access to yet, to its
    /// <c>AssemblyInfo.cs</c> or, when it has none, to the file that declares the first of <paramref name="types"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What the project already grants is read from the compiled assembly, so an attribute in any file counts, and
    /// so does an <c>&lt;InternalsVisibleTo&gt;</c> item in the project file, which the SDK turns into one.
    /// </para>
    /// <para>
    /// It never adds a file. <c>dotnet format</c> applies an added document by writing a <c>&lt;Compile&gt;</c>
    /// item into the project file, and an SDK-style project already compiles every file under its folder, so the
    /// next build fails with NETSDK1022 (ADR 0031).
    /// </para>
    /// </remarks>
    private static async Task<Solution> GrantAsync(Project project, IEnumerable<string> friends, IEnumerable<string> types, CancellationToken cancellationToken)
    {
        Compilation? compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        HashSet<string> granted = new(
            compilation?.Assembly.GetAttributes()
                .Where(static attribute => attribute.AttributeClass?.ToDisplayString() == InternalsVisibleTo)
                .Select(static attribute => attribute.ConstructorArguments.FirstOrDefault().Value as string)
                .OfType<string>()
                .Select(static value => value.Split(',')[0].Trim()) ?? [],
            StringComparer.OrdinalIgnoreCase);
        string[] missing = [.. friends.Where(friend => !granted.Contains(friend.Split(',')[0].Trim()))];
        if (missing.Length == 0)
        {
            return project.Solution;
        }

        Document? assemblyInfo = project.Documents
            .Where(static document => string.Equals(document.Name, "AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static document => document.FilePath, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        Document? beside = types
            .SelectMany(name => compilation?.Assembly.GetTypeByMetadataName(name)?.DeclaringSyntaxReferences ?? [])
            .Select(reference => project.GetDocument(reference.SyntaxTree))
            .OfType<Document>()
            .OrderBy(static document => document.FilePath, StringComparer.Ordinal)
            .FirstOrDefault();
        if ((await TargetAsync(assemblyInfo, cancellationToken).ConfigureAwait(false)
            ?? await TargetAsync(beside, cancellationToken).ConfigureAwait(false)) is not { } target)
        {
            return project.Solution;
        }

        (Document file, CompilationUnitSyntax root, SemanticModel model) = target;

        SourceText text = await file.GetTextAsync(cancellationToken).ConfigureAwait(false);
        string newLine = MessageFiles.NewLine(text) ?? "\n";

        // The short name when the file can already use it, through a using or a global using; otherwise a using is
        // added when the file has others to sit with, and the name is written in full when it has none. Attribute
        // lookup tries both InternalsVisibleTo and InternalsVisibleToAttribute, so a type of either name that is
        // not this one, such as the project's own, means the name is written in full.
        int position = root.Members.FirstOrDefault()?.SpanStart ?? root.EndOfFileToken.SpanStart;
        ImmutableArray<ISymbol> found = model.LookupNamespacesAndTypes(position, name: "InternalsVisibleToAttribute");
        bool free = model.LookupNamespacesAndTypes(position, name: "InternalsVisibleTo").IsEmpty;
        bool inScope = free && found.Length == 1 && found[0].ToDisplayString() == InternalsVisibleTo;
        bool addUsing = free && found.IsEmpty && root.Usings.Any(static directive => directive.GlobalKeyword.IsKind(SyntaxKind.None));
        ImmutableArray<ISymbol> systems = model.LookupNamespacesAndTypes(position, name: "System");
        bool system = systems.Length == 1 && systems[0] is INamespaceSymbol { ContainingNamespace.IsGlobalNamespace: true };
        string attribute = inScope || addUsing
            ? "InternalsVisibleTo"
            : (system ? string.Empty : "global::") + "System.Runtime.CompilerServices.InternalsVisibleTo";

        AttributeListSyntax[] lists =
        [
            .. missing.Select(friend => SyntaxFactory.ParseCompilationUnit($"[assembly: {attribute}(\"{friend}\")]{newLine}").AttributeLists[0]),
        ];
        if (root.AttributeLists.Count == 0 && root.Usings.Count > 0)
        {
            lists[0] = lists[0].WithLeadingTrivia(SyntaxFactory.EndOfLine(newLine));
        }
        else if (root.AttributeLists.Count == 0 && root.Externs.Count == 0 && root.Members.FirstOrDefault() is { } first)
        {
            // With nothing above the code, the attribute would go above its leading trivia, and a #define there
            // has to stay ahead of any code. So the header and the directives that may not follow code move above
            // the attribute; a blank line, and an #if or #region with what follows it, stay with the code.
            SyntaxTriviaList leading = first.GetLeadingTrivia();
            int take = 0;
            for (int index = 0; index < leading.Count && Above(leading[index]) is bool above; index++)
            {
                if (above)
                {
                    take = leading[index].IsDirective || index + 1 == leading.Count || !leading[index + 1].IsKind(SyntaxKind.EndOfLineTrivia) ? index + 1 : index + 2;
                }
            }

            if (take > 0)
            {
                SyntaxTriviaList rest = SyntaxFactory.TriviaList(leading.Skip(take));
                lists[0] = lists[0].WithLeadingTrivia(leading.Take(take));
                root = root.ReplaceNode(first, first.WithLeadingTrivia(rest.Count > 0 ? rest : SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(newLine))));
            }
        }

        root = root.WithAttributeLists(root.AttributeLists.AddRange(lists));
        if (addUsing)
        {
            root = WithUsing(root, newLine);
        }

        return file.WithSyntaxRoot(root).Project.Solution;
    }

    /// <summary>
    /// For leading trivia of a file's first code: true for a comment or a directive that goes above an attribute
    /// put there, false for white space, and null for what ends the run, such as <c>#if</c> or <c>#region</c>.
    /// </summary>
    private static bool? Above(SyntaxTrivia trivia) => trivia.Kind() switch
    {
        SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia => false,
        SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia => true,
        SyntaxKind.IfDirectiveTrivia or SyntaxKind.ElifDirectiveTrivia or SyntaxKind.ElseDirectiveTrivia or SyntaxKind.EndIfDirectiveTrivia
            or SyntaxKind.RegionDirectiveTrivia or SyntaxKind.EndRegionDirectiveTrivia => null,
        _ => trivia.IsDirective ? true : null,
    };

    /// <summary>Adds <c>using System.Runtime.CompilerServices;</c> where it sorts among the file's usings.</summary>
    private static CompilationUnitSyntax WithUsing(CompilationUnitSyntax root, string newLine)
    {
        const string Namespace = "System.Runtime.CompilerServices";
        UsingDirectiveSyntax added = SyntaxFactory.ParseCompilationUnit($"using {Namespace};{newLine}").Usings[0];
        SyntaxList<UsingDirectiveSyntax> usings = root.Usings;
        int index = 0;
        while (index < usings.Count
            && (usings[index].GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)
                || usings[index].Alias is not null
                || !usings[index].StaticKeyword.IsKind(SyntaxKind.None)
                || string.CompareOrdinal(usings[index].NamespaceOrType.ToString(), Namespace) < 0))
        {
            index++;
        }

        if (index == 0)
        {
            // The first using carries the file's header, which stays at the top.
            added = added.WithLeadingTrivia(usings[0].GetLeadingTrivia());
            usings = usings.Replace(usings[0], usings[0].WithLeadingTrivia());
        }

        return root.WithUsings(usings.Insert(index, added));
    }

    /// <summary>The document, its root and its semantic model, when it is a C# file the fix may change.</summary>
    private static async Task<(Document File, CompilationUnitSyntax Root, SemanticModel Model)?> TargetAsync(Document? file, CancellationToken cancellationToken) =>
        file is not null
        && await file.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is CompilationUnitSyntax root
        && await file.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is { } model
        && MessageFiles.Editable(file, root.SyntaxTree, model.Compilation, cancellationToken)
            ? (file, root, model)
            : null;

    /// <summary>
    /// Fix all: every RVX0003 in scope that carries what the fix needs, made in one solution change.
    /// </summary>
    /// <remarks>
    /// The batch fixer merges text changes per document, drops a document a fix adds, and leaves out overlapping
    /// edits, which is what two handlers asking one project for the same <c>InternalsVisibleTo</c> make. So the
    /// changes are gathered first and made once instead. A handler that cannot be fixed is left out and the rest
    /// still are.
    /// </remarks>
    private sealed class FixAll : FixAllProvider
    {
        public static readonly FixAll Instance = new();

        public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => [FixAllScope.Document, FixAllScope.Project, FixAllScope.Solution];

        public override async Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            Solution solution = fixAllContext.Solution;
            List<Diagnostic> found = [];
            if (fixAllContext.Scope == FixAllScope.Document && fixAllContext.Document is { } document)
            {
                found.AddRange(await fixAllContext.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false));
            }
            else
            {
                foreach (Project project in fixAllContext.Scope == FixAllScope.Solution ? solution.Projects : [fixAllContext.Project])
                {
                    found.AddRange(await fixAllContext.GetAllDiagnosticsAsync(project).ConfigureAwait(false));
                }
            }

            Plan plan = new();
            bool any = false;
            foreach (Diagnostic diagnostic in found)
            {
                if (diagnostic.Properties.TryGetValue(ReachProperty, out string? reach)
                    && reach is not null
                    && diagnostic.Location.SourceTree is { } tree
                    && solution.GetDocument(tree)?.Project is { } consumer)
                {
                    any |= await plan.AddAsync(solution, consumer, reach, fixAllContext.CancellationToken).ConfigureAwait(false);
                }
            }

            // dotnet format asks one copy of this provider per project that loads it, each with the diagnostics it
            // found before the first copy changed anything, keyed by the old projects, so every copy after the first
            // finds none. Null would log "didn't return a Fix All action" for each; an action that changes nothing
            // is logged as nothing. Diagnostics found and refused still give null, which is the true answer.
            return any || found.Count == 0
                ? CodeAction.Create("Make handlers reachable from generated code", cancellationToken => any ? plan.ApplyAsync(solution, cancellationToken) : Task.FromResult(solution), EquivalenceKey)
                : null;
        }
    }
}
