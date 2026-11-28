using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Relevox.CodeFixes;

namespace Relevox.SourceGenerator.Tests;

/// <summary>
/// RVX0003 for a handler the generated mediator cannot call: what it says, where it is, and the fix that makes
/// the handler reachable, in its own project or another one.
/// </summary>
/// <remarks>
/// The fix tests build a solution in a workspace, as the IDE and <c>dotnet format</c> see one: the handlers in
/// library projects, and an application project that references them and calls <c>AddRelevox</c>. After a fix,
/// the application is built with the generator and must have no errors and no Relevox rule left.
/// </remarks>
public sealed class ReachHandlerTests
{
    private const string Usings = """
        using Relevox;
        using System.Threading;
        using System.Threading.Tasks;

        namespace Lib;

        """;

    // Usings, after the fix has given App access in that file.
    private const string WithAccess = """
        using Relevox;
        using System.Runtime.CompilerServices;
        using System.Threading;
        using System.Threading.Tasks;

        [assembly: InternalsVisibleTo("App")]

        namespace Lib;

        """;

    private const string Program = """
        using Microsoft.Extensions.DependencyInjection;

        public static class Program
        {
            public static void Configure(IServiceCollection services) => services.AddRelevox();
        }
        """;

    private const string PrivateHandler = """
        public static class GetThing
        {
            public sealed record Query : IRequest<int>;
            private sealed class Handler : IRequestHandler<Query, int>
            {
                public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
            }
        }
        """;

    private const string NestedInPrivate = """
        public sealed record Query : IRequest<int>;
        public static class Outer
        {
            private static class GetThing
            {
                public sealed class Handler : IRequestHandler<Query, int>
                {
                    public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
                }
            }
        }
        """;

    private const string InternalHandler = """
        public sealed record Query : IRequest<int>;
        internal sealed class Handler : IRequestHandler<Query, int>
        {
            public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
        }
        """;

    // Each shape of #188, with the handler in a referenced assembly: the reason the message gives, and whether the
    // analyzer tells the fix how to reach the handler.
    public static TheoryData<string, string, bool> Shapes => new()
    {
        {
            PrivateHandler,
            "'Lib.GetThing.Handler' is private in 'Lib', so",
            true
        },
        {
            NestedInPrivate,
            "'Lib.Outer.GetThing.Handler' is nested in 'Lib.Outer.GetThing', which is private in 'Lib', so",
            false
        },
        {
            InternalHandler,
            "'Lib.Handler' is internal to 'Lib', so",
            true
        },
        {
            """
            public static class Holder
            {
                private sealed record Secret : IRequest<int>;
                public sealed class Handler : IRequestHandler<Secret, int>
                {
                    Task<int> IRequestHandler<Secret, int>.Handle(Secret request, CancellationToken cancellationToken) => Task.FromResult(1);
                }
            }
            """,
            "'Lib.Holder.Handler' handles 'Lib.Holder.Secret', which is private in 'Lib', so",
            true
        },
        {
            """
            public static class Holder
            {
                private static class Inner
                {
                    public sealed record Secret : IRequest<int>;
                }

                public sealed class Handler : IRequestHandler<Inner.Secret, int>
                {
                    Task<int> IRequestHandler<Inner.Secret, int>.Handle(Inner.Secret request, CancellationToken cancellationToken) => Task.FromResult(1);
                }
            }
            """,
            "'Lib.Holder.Handler' handles 'Lib.Holder.Inner.Secret', which is nested in 'Lib.Holder.Inner', which is private in 'Lib', so",
            false
        },
        {
            """
            internal sealed record Secret : IRequest<int>;
            public sealed class Handler : IRequestHandler<Secret, int>
            {
                Task<int> IRequestHandler<Secret, int>.Handle(Secret request, CancellationToken cancellationToken) => Task.FromResult(1);
            }
            """,
            "'Lib.Handler' handles 'Lib.Secret', which is internal to 'Lib', so",
            true
        },
        {
            """
            public static class Holder
            {
                private sealed record Answer;
                public sealed record Ask : IRequest<Answer>;
                public sealed class Handler : IRequestHandler<Ask, Answer>
                {
                    Task<Answer> IRequestHandler<Ask, Answer>.Handle(Ask request, CancellationToken cancellationToken) => Task.FromResult(new Answer());
                }
            }
            """,
            "'Lib.Holder.Handler' returns 'Lib.Holder.Answer', which is private in 'Lib', so",
            true
        },
        {
            """
            public static class Holder
            {
                private static class Inner
                {
                    public sealed record Answer;
                }

                public sealed record Ask : IRequest<Inner.Answer>;
                public sealed class Handler : IRequestHandler<Ask, Inner.Answer>
                {
                    Task<Inner.Answer> IRequestHandler<Ask, Inner.Answer>.Handle(Ask request, CancellationToken cancellationToken) => Task.FromResult(new Inner.Answer());
                }
            }
            """,
            "'Lib.Holder.Handler' returns 'Lib.Holder.Inner.Answer', which is nested in 'Lib.Holder.Inner', which is private in 'Lib', so",
            false
        },
        {
            """
            internal sealed record Answer;
            public sealed record Ask : IRequest<Answer>;
            public sealed class Handler : IRequestHandler<Ask, Answer>
            {
                Task<Answer> IRequestHandler<Ask, Answer>.Handle(Ask request, CancellationToken cancellationToken) => Task.FromResult(new Answer());
            }
            """,
            "'Lib.Handler' returns 'Lib.Answer', which is internal to 'Lib', so",
            true
        },
        {
            Nested("protected"),
            "'Lib.Holder.Handler' is protected in 'Lib', so",
            true
        },
        {
            Nested("protected internal"),
            "'Lib.Holder.Handler' is protected internal in 'Lib', so",
            true
        },
        {
            Nested("private protected"),
            "'Lib.Holder.Handler' is private protected in 'Lib', so",
            true
        },
        {
            // No modifier on a nested type is private.
            Nested(string.Empty),
            "'Lib.Holder.Handler' is private in 'Lib', so",
            true
        },
        {
            Declined("private sealed class Oops : System.Exception;"),
            "'Lib.Holder.Declined' handles 'Lib.Holder.Oops', which is private in 'Lib', so",
            true
        },
        {
            Declined("private static class Inner { public sealed class Oops : System.Exception; }", "Inner.Oops"),
            "'Lib.Holder.Declined' handles 'Lib.Holder.Inner.Oops', which is nested in 'Lib.Holder.Inner', which is private in 'Lib', so",
            false
        },
        {
            Declined("internal sealed class Oops : System.Exception;"),
            "'Lib.Holder.Declined' handles 'Lib.Holder.Oops', which is internal to 'Lib', so",
            true
        },
        {
            """
            public sealed record Query : IRequest<int>;
            internal static class Outer
            {
                public sealed class Handler : IRequestHandler<Query, int>
                {
                    public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
                }
            }
            """,
            "'Lib.Outer.Handler' is nested in 'Lib.Outer', which is internal to 'Lib', so",
            true
        },
        {
            """
            public sealed record Query : IRequest<int>;
            file sealed class Handler : IRequestHandler<Query, int>
            {
                public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
            }
            """,
            "'Lib.Handler' is file-local in 'Lib', so",
            false
        },
        {
            GenericHandler,
            "'Lib.Handler<T>' is internal to 'Lib', so",
            true
        },
        {
            // A private type argument cannot be fixed by changing the handler.
            """
            public sealed record Ask<T> : IRequest<int>;
            public static class Holder
            {
                private sealed record Secret;
                public sealed class Handler : IRequestHandler<Ask<Secret>, int>
                {
                    Task<int> IRequestHandler<Ask<Secret>, int>.Handle(Ask<Secret> request, CancellationToken cancellationToken) => Task.FromResult(1);
                }
            }
            """,
            "'Lib.Holder.Handler' handles 'Lib.Ask<Lib.Holder.Secret>', which uses 'Lib.Holder.Secret', which is private in 'Lib', so",
            false
        },
    };

    private const string GenericHandler = """
        public interface IThing;
        public sealed class Thing : IThing;
        public sealed record Ask<T> : IRequest<int> where T : IThing;
        internal sealed class Handler<T> : IRequestHandler<Ask<T>, int> where T : IThing
        {
            public Task<int> Handle(Ask<T> request, CancellationToken cancellationToken) => Task.FromResult(1);
        }
        """;

    // A handler nested in a public class, with the given modifiers.
    private static string Nested(string modifiers) => $$"""
        public class Holder
        {
            public sealed record Query : IRequest<int>;
            {{modifiers}} sealed class Handler : IRequestHandler<Query, int>
            {
                public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
            }
        }
        """;

    // An exception handler for a request that has its own handler, handling the exception type declared as given.
    private static string Declined(string exception, string name = "Oops") => $$"""
        public sealed record Pay : IRequest<string>;
        public sealed class PayHandler : IRequestHandler<Pay, string>
        {
            public Task<string> Handle(Pay request, CancellationToken cancellationToken) => Task.FromResult("paid");
        }

        public static class Holder
        {
            {{exception}}
            public sealed class Declined : Relevox.Pipeline.IRequestExceptionHandler<Pay, string, {{name}}>
            {
                Task Relevox.Pipeline.IRequestExceptionHandler<Pay, string, {{name}}>.Handle(Pay request, {{name}} exception, Relevox.Pipeline.RequestExceptionHandlerState<string> state, CancellationToken cancellationToken) => Task.CompletedTask;
            }
        }
        """;

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_message_says_why_a_handler_in_another_project_cannot_be_called(string library, string reason, bool fixable)
    {
        MetadataReference lib = GeneratorHarness.Library("Lib", Usings + library);

        GeneratorRun app = GeneratorHarness.Run("App", [lib], Program);

        Diagnostic reported = app.Diagnostics.ShouldHaveSingleItem();
        reported.Id.ShouldBe("RVX0003");
        reported.GetMessage(System.Globalization.CultureInfo.InvariantCulture).ShouldStartWith(reason);
        reported.Properties.ContainsKey("Reach").ShouldBe(fixable);
    }

    [Fact]
    public void A_private_handler_in_this_project_is_called_private()
    {
        GeneratorRun run = GeneratorHarness.Run(Usings + """
            public static class GetThing
            {
                public sealed record Query : IRequest<int>;
                private sealed class Handler : IRequestHandler<Query, int>
                {
                    public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
                }
            }
            """);

        Diagnostic reported = run.Diagnostics.Single(static diagnostic => diagnostic.Id == "RVX0003");
        reported.GetMessage(System.Globalization.CultureInfo.InvariantCulture).ShouldStartWith("'Lib.GetThing.Handler' is private, so");
        reported.Location.SourceTree!.GetText().ToString(reported.Location.SourceSpan).ShouldBe("Handler");
    }

    [Fact]
    public void A_handler_in_another_project_is_reported_at_the_AddRelevox_call()
    {
        MetadataReference lib = GeneratorHarness.Library("Lib", Usings + PrivateHandler);

        GeneratorRun app = GeneratorHarness.Run("App", [lib], Program);

        Location location = app.Diagnostics.ShouldHaveSingleItem().Location;
        location.IsInSource.ShouldBeTrue();
        location.SourceTree!.GetText().ToString(location.SourceSpan).ShouldBe("services.AddRelevox()");
    }

    [Fact]
    public void Without_an_AddRelevox_call_a_handler_in_another_project_has_no_location()
    {
        MetadataReference lib = GeneratorHarness.Library("Lib", Usings + PrivateHandler);

        GeneratorRun app = GeneratorHarness.Run("App", [lib], "public static class Program;");

        app.Diagnostics.ShouldHaveSingleItem().Location.ShouldBe(Location.None);
    }

    [Fact]
    public async Task The_fix_makes_a_private_handler_internal_and_gives_access_beside_it()
    {
        Solution solution = Build(("Lib", [("Queries/GetThing.cs", Usings + PrivateHandler)]));

        CodeAction action = (await Fixes(solution)).ShouldHaveSingleItem();
        action.Title.ShouldBe("Make the handler reachable from 'App'");
        solution = await Apply(action);

        // No file is added: dotnet format would list it in the project file, and the SDK already compiles it.
        solution.Projects.Single(static project => project.Name == "Lib").Documents.Count().ShouldBe(1);
        (await Text(solution, "Lib", "Queries/GetThing.cs")).ShouldBe(WithAccess + PrivateHandler.Replace("private sealed class", "internal sealed class", StringComparison.Ordinal));
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task An_internal_handler_only_gets_InternalsVisibleTo()
    {
        Solution solution = Build(("Lib", [("Handler.cs", Usings + InternalHandler)]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "Handler.cs")).ShouldBe(WithAccess + InternalHandler);
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task A_private_request_and_response_become_internal_with_the_handler()
    {
        Solution solution = Build(("Lib", [("Holder.cs", Usings + """
            public static class Holder
            {
                private sealed record Answer;
                private sealed record Ask : IRequest<Answer>;
                private sealed class Handler : IRequestHandler<Ask, Answer>
                {
                    public Task<Answer> Handle(Ask request, CancellationToken cancellationToken) => Task.FromResult(new Answer());
                }
            }
            """)]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        string text = await Text(solution, "Lib", "Holder.cs");
        text.ShouldContain("    internal sealed record Answer;");
        text.ShouldContain("    internal sealed record Ask : IRequest<Answer>;");
        text.ShouldContain("    internal sealed class Handler : IRequestHandler<Ask, Answer>");
        await ShouldBuildClean(solution);
    }

    [Theory]
    [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]\n")]
    [InlineData("using System.Runtime.CompilerServices;\n\n[assembly: InternalsVisibleToAttribute(\"App\")]\n")]
    public async Task An_existing_InternalsVisibleTo_is_not_repeated(string friends)
    {
        Solution solution = Build(("Lib", [
            ("Queries/GetThing.cs", Usings + PrivateHandler),
            ("Friends.cs", friends),
        ]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "Queries/GetThing.cs")).ShouldBe(Usings + PrivateHandler.Replace("private sealed class", "internal sealed class", StringComparison.Ordinal));
        solution.Projects.Single(static project => project.Name == "Lib").Documents.Select(static document => document.Name).ShouldBe(["GetThing.cs", "Friends.cs"], ignoreOrder: true);
        (await Text(solution, "Lib", "Friends.cs")).ShouldBe(friends);
        await ShouldBuildClean(solution);
    }

    // Each shape the fix can make reachable, declared in a library project of the solution.
    public static TheoryData<string> Fixable => new()
    {
        Nested("protected"),
        Nested("protected internal"),
        Nested("private protected"),
        Nested(string.Empty),
        Declined("private sealed class Oops : System.Exception;"),
        Declined("internal sealed class Oops : System.Exception;"),
        """
        public sealed record Query : IRequest<int>;
        internal static class Outer
        {
            public sealed class Handler : IRequestHandler<Query, int>
            {
                public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
            }
        }
        """,
        GenericHandler,
    };

    [Theory]
    [MemberData(nameof(Fixable))]
    public async Task The_fix_makes_each_fixable_shape_build(string library)
    {
        Solution solution = Build(("Lib", [("Lib.cs", Usings + library)]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        await ShouldBuildClean(solution);
    }

    [Theory]
    [InlineData("""
        public sealed record Query : IRequest<int>;
        file sealed class Handler : IRequestHandler<Query, int>
        {
            public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
        }
        """)]
    [InlineData("""
        public sealed record Ask<T> : IRequest<int>;
        public static class Holder
        {
            private sealed record Secret;
            public sealed class Handler : IRequestHandler<Ask<Secret>, int>
            {
                Task<int> IRequestHandler<Ask<Secret>, int>.Handle(Ask<Secret> request, CancellationToken cancellationToken) => Task.FromResult(1);
            }
        }
        """)]
    public async Task No_fix_when_internal_and_InternalsVisibleTo_are_not_enough(string library)
    {
        Solution solution = Build(("Lib", [("Lib.cs", Usings + library)]));

        (await Diagnostics(solution)).ShouldHaveSingleItem().Id.ShouldBe("RVX0003");
        (await Fixes(solution)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_leading_define_stays_first_in_the_file()
    {
        // #define has to come before any code, and the file has no usings for the attribute to follow.
        Solution solution = Build(("Lib", [
            ("Queries/GetThing.cs", Usings + PrivateHandler),
            ("AssemblyInfo.cs", "// Kept by hand.\n#define TRACING\n\nnamespace Lib;\n\ninternal static class Marker;\n"),
        ]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "AssemblyInfo.cs")).ShouldBe(
            "// Kept by hand.\n#define TRACING\n[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]\n\nnamespace Lib;\n\ninternal static class Marker;\n");
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task A_type_of_the_same_name_in_scope_gets_the_attribute_written_in_full()
    {
        Solution solution = Build(("Lib", [
            ("Queries/GetThing.cs", Usings + PrivateHandler),
            ("Shadow.cs", "public sealed class InternalsVisibleToAttribute(string name) : System.Attribute\n{\n    public string Name { get; } = name;\n}\n"),
        ]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "Queries/GetThing.cs")).ShouldBe(
            Usings.Replace("namespace Lib;", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]\n\nnamespace Lib;", StringComparison.Ordinal)
            + PrivateHandler.Replace("private sealed class", "internal sealed class", StringComparison.Ordinal));
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task Every_part_of_a_partial_handler_that_states_its_accessibility_changes()
    {
        Solution solution = Build(("Lib", [
            ("A.cs", Usings + """
                public static partial class GetThing
                {
                    private sealed partial class Handler : IRequestHandler<Query, int>
                    {
                        public Task<int> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult(1);
                    }
                }
                """),
            ("B.cs", Usings + """
                public static partial class GetThing
                {
                    public sealed record Query : IRequest<int>;

                    sealed partial class Handler
                    {
                    }
                }
                """),
        ]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "A.cs")).ShouldContain("    internal sealed partial class Handler : IRequestHandler<Query, int>");
        (await Text(solution, "Lib", "B.cs")).ShouldContain("\n    sealed partial class Handler\n");
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task Fix_all_gives_access_to_every_project_that_calls_AddRelevox()
    {
        Solution solution = Build(("Lib", [("GetThing.cs", Usings + PrivateHandler)]));
        Project lib = solution.Projects.Single(static project => project.Name == "Lib");
        ProjectId second = ProjectId.CreateNewId("Api");
        solution = solution.AddProject(ProjectInfo.Create(second, VersionStamp.Default, "Api", "Api", LanguageNames.CSharp, filePath: "/repo/Api/Api.csproj")
                .WithCompilationOptions(Options)
                .WithParseOptions(Parse)
                .WithMetadataReferences(GeneratorHarness.References)
                .WithProjectReferences([new ProjectReference(lib.Id)]))
            .AddDocument(DocumentId.CreateNewId(second), "Program.cs", SourceText.From(Program), filePath: "/repo/Api/Program.cs");

        solution = await FixAll(solution);

        (await Text(solution, "Lib", "GetThing.cs")).ShouldBe(
            WithAccess.Replace("[assembly: InternalsVisibleTo(\"App\")]", "[assembly: InternalsVisibleTo(\"Api\")]\n[assembly: InternalsVisibleTo(\"App\")]", StringComparison.Ordinal)
            + PrivateHandler.Replace("private sealed class", "internal sealed class", StringComparison.Ordinal));
        await ShouldBuildClean(solution);
        await ShouldBuildClean(solution, "Api");
    }

    [Fact]
    public async Task The_attribute_goes_in_an_existing_AssemblyInfo_with_a_using()
    {
        const string AssemblyInfo = """
            // Kept by hand.
            using System.Diagnostics.CodeAnalysis;
            using System.Reflection;

            [assembly: AssemblyDescription("Queries")]

            namespace Lib;

            [ExcludeFromCodeCoverage]
            internal static class Marker;

            """;
        Solution solution = Build(("Lib", [("Queries/GetThing.cs", Usings + PrivateHandler), ("AssemblyInfo.cs", AssemblyInfo.Replace("\n", "\r\n", StringComparison.Ordinal))]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "AssemblyInfo.cs")).ShouldBe("""
            // Kept by hand.
            using System.Diagnostics.CodeAnalysis;
            using System.Reflection;
            using System.Runtime.CompilerServices;

            [assembly: AssemblyDescription("Queries")]
            [assembly: InternalsVisibleTo("App")]

            namespace Lib;

            [ExcludeFromCodeCoverage]
            internal static class Marker;

            """.Replace("\n", "\r\n", StringComparison.Ordinal));
        solution.Projects.Single(static project => project.Name == "Lib").Documents.Count().ShouldBe(2);
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task An_AssemblyInfo_without_attributes_gets_one_after_its_usings()
    {
        // The shape of the trial's AssemblyInfo.cs files: usings, then a namespace.
        Solution solution = Build(("Lib", [
            ("Queries/GetThing.cs", Usings + PrivateHandler),
            ("AssemblyInfo.cs", "using System.Reflection;\n\nnamespace Lib;\n\ninternal static class Marker;\n"),
        ]));

        solution = await Apply((await Fixes(solution)).ShouldHaveSingleItem());

        (await Text(solution, "Lib", "AssemblyInfo.cs")).ShouldBe(
            "using System.Reflection;\nusing System.Runtime.CompilerServices;\n\n[assembly: InternalsVisibleTo(\"App\")]\n\nnamespace Lib;\n\ninternal static class Marker;\n");
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task Fix_all_makes_one_change_per_project_for_several_handlers()
    {
        const string Second = """
            public static class GetOther
            {
                public sealed record Query : IRequest<string>;
                private sealed class Handler : IRequestHandler<Query, string>
                {
                    public Task<string> Handle(Query request, CancellationToken cancellationToken) => Task.FromResult("x");
                }
            }
            """;
        Solution solution = Build(
            ("Lib", [("GetThing.cs", Usings + PrivateHandler), ("GetOther.cs", Usings + Second)]),
            ("Other", [("Handler.cs", Usings.Replace("namespace Lib;", "namespace Other;", StringComparison.Ordinal) + InternalHandler)]));

        solution = await FixAll(solution);

        // One InternalsVisibleTo per project, in the first file by path of the handlers that need it.
        (await Text(solution, "Lib", "GetOther.cs")).ShouldBe(WithAccess + Second.Replace("private sealed class", "internal sealed class", StringComparison.Ordinal));
        (await Text(solution, "Lib", "GetThing.cs")).ShouldBe(Usings + PrivateHandler.Replace("private sealed class", "internal sealed class", StringComparison.Ordinal));
        (await Text(solution, "Other", "Handler.cs")).ShouldBe(WithAccess.Replace("namespace Lib;", "namespace Other;", StringComparison.Ordinal) + InternalHandler);
        solution.Projects.Sum(static project => project.Documents.Count()).ShouldBe(4);
        await ShouldBuildClean(solution);
    }

    [Fact]
    public async Task No_fix_for_a_handler_nested_in_a_private_type()
    {
        Solution solution = Build(("Lib", [("Handler.cs", Usings + NestedInPrivate)]));

        (await Diagnostics(solution)).ShouldHaveSingleItem().Id.ShouldBe("RVX0003");
        (await Fixes(solution)).ShouldBeEmpty();
    }

    [Fact]
    public async Task No_fix_for_a_handler_from_a_binary_reference()
    {
        MetadataReference binary = GeneratorHarness.Library("Lib", Usings + PrivateHandler);
        using AdhocWorkspace workspace = new();
        Solution solution = workspace.CurrentSolution;
        ProjectId app = ProjectId.CreateNewId();
        solution = solution.AddProject(ProjectInfo.Create(app, VersionStamp.Default, "App", "App", LanguageNames.CSharp)
                .WithCompilationOptions(Options)
                .WithParseOptions(Parse)
                .WithMetadataReferences([.. GeneratorHarness.References, binary]))
            .AddDocument(DocumentId.CreateNewId(app), "Program.cs", Program);

        (await Diagnostics(solution)).ShouldHaveSingleItem().Properties.ContainsKey("Reach").ShouldBeTrue();
        (await Fixes(solution)).ShouldBeEmpty();
    }

    [Fact]
    public async Task No_fix_when_the_handler_is_in_a_file_a_tool_writes()
    {
        Solution solution = Build(("Lib", [("GetThing.Designer.cs", "// <auto-generated/>\n" + Usings + PrivateHandler)]));

        (await Diagnostics(solution)).ShouldHaveSingleItem().Properties.ContainsKey("Reach").ShouldBeTrue();
        (await Fixes(solution)).ShouldBeEmpty();
    }

    private static readonly CSharpCompilationOptions Options = new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);

    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Preview);

    /// <summary>The libraries, each with its files, and an application "App" that references them all and calls AddRelevox.</summary>
    private static Solution Build(params (string Name, (string Path, string Source)[] Files)[] libraries)
    {
        Solution solution = new AdhocWorkspace().CurrentSolution;
        List<ProjectReference> references = [];
        foreach ((string name, (string Path, string Source)[] files) in libraries)
        {
            ProjectId id = ProjectId.CreateNewId(name);
            solution = solution.AddProject(ProjectInfo.Create(id, VersionStamp.Default, name, name, LanguageNames.CSharp)
                .WithCompilationOptions(Options)
                .WithParseOptions(Parse)
                .WithMetadataReferences(GeneratorHarness.References));
            foreach ((string path, string source) in files)
            {
                string[] parts = path.Split('/');
                solution = solution.AddDocument(DocumentId.CreateNewId(id), parts[^1], SourceText.From(source), parts[..^1], $"/repo/{name}/{path}");
            }

            references.Add(new ProjectReference(id));
        }

        ProjectId app = ProjectId.CreateNewId("App");
        return solution.AddProject(ProjectInfo.Create(app, VersionStamp.Default, "App", "App", LanguageNames.CSharp, filePath: "/repo/App/App.csproj")
                .WithCompilationOptions(Options)
                .WithParseOptions(Parse)
                .WithMetadataReferences(GeneratorHarness.References)
                .WithProjectReferences(references))
            .AddDocument(DocumentId.CreateNewId(app), "Program.cs", SourceText.From(Program), filePath: "/repo/App/Program.cs");
    }

    private static Project App(Solution solution) => solution.Projects.Single(static project => project.Name == "App");

    private static async Task<ImmutableArray<Diagnostic>> Diagnostics(Solution solution) =>
        await Collect(App(solution), CancellationToken.None);

    private static async Task<ImmutableArray<Diagnostic>> Collect(Project project, CancellationToken cancellationToken)
    {
        Compilation compilation = (await project.GetCompilationAsync(cancellationToken))!;
        return await compilation.WithAnalyzers([new RelevoxAnalyzer()]).GetAnalyzerDiagnosticsAsync(cancellationToken);
    }

    /// <summary>What the IDE offers for each RVX0003, on the document the analyzer reports it in.</summary>
    private static async Task<CodeAction[]> Fixes(Solution solution)
    {
        List<CodeAction> actions = [];
        foreach (Diagnostic diagnostic in await Diagnostics(solution))
        {
            Document document = solution.GetDocument(diagnostic.Location.SourceTree)!;
            await new ReachHandler().RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None));
        }

        return [.. actions];
    }

    /// <summary>Runs the fix-all the way <c>dotnet format</c> does: solution scope, started on the first diagnostic.</summary>
    private static async Task<Solution> FixAll(Solution solution)
    {
        ImmutableArray<Diagnostic> all = await Diagnostics(solution);
        Document first = solution.GetDocument(all[0].Location.SourceTree)!;
        ReachHandler fix = new();
        FixAllContext context = new(first, fix, FixAllScope.Solution, "ReachHandler", ["RVX0003"], new AnalyzerDiagnostics(), CancellationToken.None);
        CodeAction action = (await fix.GetFixAllProvider().GetFixAsync(context))!;
        return await Apply(action);
    }

    private static async Task<Solution> Apply(CodeAction action) =>
        (await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>().Single().ChangedSolution;

    private static async Task<string> Text(Solution solution, string project, string path)
    {
        string[] parts = path.Split('/');
        Document document = solution.Projects.Single(candidate => candidate.Name == project).Documents
            .Single(candidate => candidate.Name == parts[^1] && candidate.Folders.SequenceEqual(parts[..^1]));
        return (await document.GetTextAsync()).ToString();
    }

    /// <summary>Builds the application with the generator: no errors, and no Relevox rule left to report.</summary>
    /// <remarks>
    /// Every document is parsed again from its text first, as the next build reads the saved file, so a change whose
    /// syntax tree compiles but whose text does not, such as an attribute put above a <c>#define</c>, fails here.
    /// Every library has to compile too.
    /// </remarks>
    private static async Task ShouldBuildClean(Solution solution, string app = "App")
    {
        foreach (Document document in solution.Projects.SelectMany(static project => project.Documents).ToArray())
        {
            solution = solution.WithDocumentText(document.Id, SourceText.From((await document.GetTextAsync()).ToString()));
        }

        foreach (Project library in solution.Projects.Where(static project => !project.ProjectReferences.Any()))
        {
            (await library.GetCompilationAsync())!.GetDiagnostics()
                .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(static diagnostic => diagnostic.ToString())
                .ShouldBeEmpty();
        }

        Compilation compilation = (await solution.Projects.Single(project => project.Name == app).GetCompilationAsync())!;
        CSharpGeneratorDriver
            .Create([new RelevoxGenerator().AsSourceGenerator()], parseOptions: Parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

        output.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(static diagnostic => diagnostic.ToString()).ShouldBeEmpty();
        (await output.WithAnalyzers([new RelevoxAnalyzer()]).GetAnalyzerDiagnosticsAsync()).Select(static diagnostic => diagnostic.ToString()).ShouldBeEmpty();
    }

    /// <summary>What <c>dotnet format</c> hands a fix-all: the analyzer's diagnostics, by project.</summary>
    private sealed class AnalyzerDiagnostics : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            await Collect(project, cancellationToken).ConfigureAwait(false);

        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            SyntaxTree? tree = await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
            return (await Collect(document.Project, cancellationToken).ConfigureAwait(false)).Where(diagnostic => diagnostic.Location.SourceTree == tree);
        }

        public override async Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            await Collect(project, cancellationToken).ConfigureAwait(false);
    }
}
