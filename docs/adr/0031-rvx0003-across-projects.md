# 31. RVX0003 keeps its id for a handler in another project, and gets a location and a fix

Status: accepted
Date: 2026-11-28

## Context

The third migration trial (#176) failed its first build with 11 RVX0003 errors, one for each query handler
declared `private class Handler` inside a static class per use case, in three Application projects. Two things
made that slow (#188, #189):

- The message said every handler "is internal to" its project, whatever its real accessibility. The fix the rule
  page gives for that, `InternalsVisibleTo`, was added first and changed nothing, because a private type cannot be
  reached from another assembly at all.
- A handler in another project comes from metadata, so the diagnostic had no location. It showed as
  `CSC : error RVX0003`, with no file to open and nothing a code fix could attach to. All 11 handlers were made
  `internal` by hand, and each declaring project's `AssemblyInfo.cs` was given `InternalsVisibleTo` for the
  project that calls `AddRelevox`.

Giving it a location and a fix means changing where RVX0003 is reported, and RVX0003 is a build error. The
question was whether to do that on RVX0003 or to report the cross-project case under a new id.

## Decision

**RVX0003 keeps its id, category and severity.** It is one problem, a handler the generated mediator cannot
call, whichever project the handler is in. A second id would split it in two: anyone who reads the rule page,
links to it, or sets `dotnet_diagnostic.RVX0003.severity` would have to learn that a private handler in this
project and the same handler moved to a library are different rules.

**A handler in another project is reported at the `AddRelevox` call of the project that cannot reach it.** That
is the code that fails: the generated mediator lives next to that call. When a project has more than one call,
the first by file path and position is used, so the location is the same on every build. The message names the
handler with its namespace and the project it is in, for example
`'Shop.GetThing.Handler' is private in 'Shop.Application'`. A handler in the project itself keeps its location on
the handler. A project with no `AddRelevox` call gets the diagnostic with no location, as before, unless another
project's mediator already covers its references: such a project uses that mediator and has said nothing about
handlers in other projects since before this change, and it still says nothing.

**The message says what is true.** The analyzer looks at the handler, the types it is nested in, and the request,
response and exception types it handles, with their type arguments. A private, protected or file-local type is
named before one that is internal or protected internal in another project, because `InternalsVisibleTo` cannot
help it; among equals the handler comes first, and in a chain of nested types the outermost one. So the message is
one of "is private in 'Lib'", "is nested in 'X', which is private in 'Lib'", "handles 'Q', which is private in
'Lib'", "returns 'R', which is internal to 'Lib'", "is file-local in 'Lib'", and so on. A file-local type read from
metadata is internal there, under a name the compiler makes up, and is recognised by that name. The same check
gives the message for a handler in the project itself, which used to say only that it "is not accessible from the
rest of this assembly".

**The code fix is on RVX0003.** It makes the handler reachable with the narrowest change that works: a private or
protected handler, request or response becomes `internal`, and the declaring project gets
`[assembly: InternalsVisibleTo("App")]` for the calling project, with its public key when the calling project is
signed. For a generic handler the open definition, such as `Handler<T>`, is the type that changes. A code action may change another project's documents, so the fix runs from the `AddRelevox` call and
edits the library. The analyzer, which has the symbols, works out what is needed and passes it to the fix in the
diagnostic's `Reach` property; the fix only finds the types again by metadata name in the declaring project.

The attribute goes into the project's `AssemblyInfo.cs` when it has one. Otherwise it goes at the top of the file
that declares the first, by path, of the types that need it: the handler's file, or the request's or response's
when one of those is the type in the way and sorts first. A header comment and directives such as `#define` stay
above it, and the attribute is written with its full name when the file has a type of the same name in scope.
The fix never adds a file: `dotnet format` applies an added document by writing a
`<Compile Include>` item into the project file, and an SDK-style project already compiles every `.cs` file under
its folder, so the next build failed with NETSDK1022. A first version added `Properties/AssemblyInfo.cs`, passed
its tests in an in-memory workspace, and broke the build the first time it ran through `dotnet format`.

**There is no fix when `internal` and `InternalsVisibleTo` are not enough.** That is a handler nested in a private
type, a private type argument, or a file-local type. Making the containing type internal is a decision about code
the handler only sits in, and the message already says which type is in the way. There is also no fix for a
handler from a package or a binary reference, or one declared in a file a tool writes.

**Fix all is written by hand.** The batch fixer merges text changes per document and drops edits that overlap,
which is exactly what two handlers asking one project for the same `InternalsVisibleTo` produce. The fix-all
gathers every change first and makes each once, so `dotnet format analyzers --diagnostics RVX0003` finishes a
migration like the trial's from the command line. The default severity filter of `dotnet format` already includes
errors, so no `--severity` is needed.

## Consequences

- A cross-project RVX0003 now has a file and line, so the build output and the IDE both lead somewhere. Settings
  by id, such as a severity in `.editorconfig`, are unchanged.
- The fix can make a protected handler internal. The rest of the declaring project can then name it, and a type
  deriving from its container in another project no longer can; the fix does not ask which was meant.
- A file that declares a handler or its request can end up holding an assembly attribute. That is less tidy than an
  `AssemblyInfo.cs`, and it is what makes the fix safe to run through `dotnet format`.
- Release tracking has no row for a moved location or a changed message, so `AnalyzerReleases.Unshipped.md` says
  so in a comment, as it does for RVX0001.

## Alternatives considered

- **A new id for a handler in another project, with the fix on it.** Clean to describe in release notes, but it
  splits one problem in two, and RVX0003 would either keep firing with no location next to it or stop firing for a
  case it covered in every release so far.
- **Make the handler `public`.** Enough when the handler itself is the type in the way, as in the trial, but not
  when it is nested in a private type or handles one, and it puts handlers into the library's public API only so
  that generated code can call them.
- **An `<InternalsVisibleTo Include="App" />` item in the project file.** The tidiest result, and the SDK turns it
  into the attribute. A code action cannot edit a project file, so the fix reads such an item when deciding what is
  already granted but does not write one.
- **A new `Properties/AssemblyInfo.cs`.** Tried first; see above.
