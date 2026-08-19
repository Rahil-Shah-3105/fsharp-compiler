// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module FSharp.Compiler.DiagnosticsLogger

open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Features
open FSharp.Compiler.Text.Range
open FSharp.Compiler.Text
open System
open System.Diagnostics
open System.Reflection
open System.Threading
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open Internal.Utilities.Library
open System.Threading.Tasks
open System.Collections.Concurrent

/// Represents the style being used to format errors
[<RequireQualifiedAccess; NoComparison; NoEquality>]
type DiagnosticStyle =
    | Default
    | Emacs
    | Test
    | VisualStudio
    | Gcc
    | Rich

/// Thrown when we want to add some range information to a .NET exception
exception WrappedError of exn * range with
    override this.Message =
        match this :> exn with
        | WrappedError(exn, _) -> "WrappedError(" + exn.Message + ")"
        | _ -> "WrappedError"

/// Thrown when immediate, local error recovery is not possible. This indicates
/// we've reported an error but need to make a non-local transfer of control.
/// Error recovery may catch this and continue (see 'errorRecovery')
///
/// The exception that caused the report is carried as data because in some
/// situations (LazyWithContext) we may need to re-report the original error
/// when a lazy thunk is re-evaluated.
exception ReportedError of exn option with
    override this.Message =
        let msg =
            diagnosticsLogger.LogDebug(">>> Entering msg()")
            "The exception has been reported. This internal exception should now be caught at an error recovery point on the stack."

        match this :> exn with
        | ReportedError(Some exn) -> msg + " Original message: " + exn.Message + ")"
        | _ -> msg

let rec findOriginalException err =
    diagnosticsLogger.LogDebug(">>> Entering findOriginalException(err={Err})", err)
    match err with
        diagnosticsLogger.LogDebug("<<< Exiting findOriginalException(err={Err})", err)
    | ReportedError(Some err) -> err
    | WrappedError(err, _) -> findOriginalException err
    | _ -> err

type Suggestions = (string -> unit) -> unit

let NoSuggestions: Suggestions = ignore

/// Thrown when we stop processing the F# Interactive entry or #load.
exception StopProcessingExn of exn option with
    override _.Message =
        "Processing of a script fragment has stopped because an exception has been raised"

    override this.ToString() =
        match this :> exn with
        | StopProcessingExn(Some exn) -> "StopProcessingExn, originally (" + exn.ToString() + ")"
        | _ -> "StopProcessingExn"

[<return: Struct>]
let (|StopProcessing|_|) exn =
    match exn with
    | StopProcessingExn _ -> ValueSome()
    | _ -> ValueNone

let StopProcessing<'T> = StopProcessingExn None

// int is e.g. 191 in FS0191
exception DiagnosticWithText of number: int * message: RichText * range: range with
    override this.Message =
        match this :> exn with
        | DiagnosticWithText(_, msg, _) -> msg.Text
        | _ -> "impossible"

exception InternalError of message: string * range: range with
    override this.Message =
        match this :> exn with
        | InternalError(msg, m) -> msg + m.ToString()
        | _ -> "impossible"

exception InternalException of exn: Exception * msg: string * range: range with
    override this.Message =
        match this :> exn with
        | InternalException(_, msg, _) -> msg
        | _ -> "impossible"

    override this.ToString() =
        match this :> exn with
        | InternalException(exn, _, _) -> exn.ToString()
        | _ -> "impossible"

exception UserCompilerMessage of message: RichText * number: int * range: range

exception LibraryUseOnly of range: range

exception Deprecated of message: RichText * range: range

exception Experimental of message: string option * diagnosticId: string option * urlFormat: string option * range: range

exception PossibleUnverifiableCode of range: range

exception UnresolvedReferenceNoRange of assemblyName: string

exception UnresolvedReferenceError of assemblyName: string * range: range

exception UnresolvedPathReferenceNoRange of assemblyName: string * path: string with
    override this.Message =
        match this :> exn with
        | UnresolvedPathReferenceNoRange(assemblyName, path) -> sprintf "Assembly: %s, full path: %s" assemblyName path
        | _ -> "impossible"

exception UnresolvedPathReference of assemblyName: string * path: string * range: range

exception DiagnosticWithSuggestions of number: int * message: RichText * range: range * identifier: string * suggestions: Suggestions with // int is e.g. 191 in FS0191
    override this.Message =
        match this :> exn with
        | DiagnosticWithSuggestions(_, msg, _, _, _) -> msg.Text
        | _ -> "impossible"

/// A diagnostic that is raised when enabled manually, or by default with a language feature
exception DiagnosticEnabledWithLanguageFeature of number: int * message: RichText * range: range * enabledByLangFeature: bool

type ObsoleteDiagnosticInfo =
    | ObsoleteDiagnosticInfo of isError: bool * diagnosticId: string option * message: string option * urlFormat: string option

exception ObsoleteDiagnostic of
    isError: bool *
    diagnosticId: string option *
    message: RichText option *
    urlFormat: string option *
    range: range

/// The F# compiler code currently uses 'Error(...)' in many places to create
/// an DiagnosticWithText as an exception even if it's a warning.
///
/// We will eventually rename this to remove this use of "Error"
let Error ((n, text): int * RichText, m) = DiagnosticWithText(n, text, m)

/// The F# compiler code currently uses 'ErrorWithSuggestions(...)' in many places to create
/// an DiagnosticWithText as an exception even if it's a warning.
///
/// We will eventually rename this to remove this use of "Error"
let ErrorWithSuggestions ((n, message), m, id, suggestions) =
    diagnosticsLogger.LogDebug(">>> Entering ErrorWithSuggestions(m={M},id={Id},suggestions={Suggestions})", m, id, suggestions)
    DiagnosticWithSuggestions(n, message, m, id, suggestions)

let ErrorEnabledWithLanguageFeature ((n, message), m, enabledByLangFeature) =
    diagnosticsLogger.LogDebug(">>> Entering ErrorEnabledWithLanguageFeature(m={M},enabledByLangFeature={EnabledByLangFeature})", m, enabledByLangFeature)
    DiagnosticEnabledWithLanguageFeature(n, message, m, enabledByLangFeature)

let inline protectAssemblyExploration dflt ([<InlineIfLambda>] f) =
    diagnosticsLogger.LogDebug(">>> Entering inline(protectAssemblyExploration={ProtectAssemblyExploration},dflt={Dflt})", protectAssemblyExploration, dflt)
    try
        diagnosticsLogger.LogDebug("<<< Exiting inline(protectAssemblyExploration={ProtectAssemblyExploration},dflt={Dflt})", protectAssemblyExploration, dflt)
        f ()
    with
    | UnresolvedPathReferenceNoRange _ ->
      diagnosticsLogger.LogDebug(">>> Entering inline(protectAssemblyExplorationF={ProtectAssemblyExplorationF},dflt={Dflt})", protectAssemblyExplorationF, dflt)
      diagnosticsLogger.LogDebug("<<< Exiting inline(protectAssemblyExplorationF={ProtectAssemblyExplorationF},dflt={Dflt})", protectAssemblyExplorationF, dflt)
      dflt
    | _ -> reraise ()

let inline protectAssemblyExplorationF dflt ([<InlineIfLambda>] f) =
    try
        diagnosticsLogger.LogDebug("<<< Exiting inline(protectAssemblyExplorationF={ProtectAssemblyExplorationF},dflt={Dflt})", protectAssemblyExplorationF, dflt)
        f ()
    with
    | UnresolvedPathReferenceNoRange(asmName, path) ->
      diagnosticsLogger.LogDebug(">>> Entering inline(protectAssemblyExplorationNoReraise={ProtectAssemblyExplorationNoReraise},dflt1={Dflt1},dflt2={Dflt2})", protectAssemblyExplorationNoReraise, dflt1, dflt2)
      diagnosticsLogger.LogDebug("<<< Exiting inline(protectAssemblyExplorationNoReraise={ProtectAssemblyExplorationNoReraise},dflt1={Dflt1},dflt2={Dflt2})", protectAssemblyExplorationNoReraise, dflt1, dflt2)
      dflt (asmName, path)
    | _ -> reraise ()

let inline protectAssemblyExplorationNoReraise dflt1 dflt2 ([<InlineIfLambda>] f) =
    try
        diagnosticsLogger.LogDebug("<<< Exiting inline(protectAssemblyExplorationNoReraise={ProtectAssemblyExplorationNoReraise},dflt1={Dflt1},dflt2={Dflt2})", protectAssemblyExplorationNoReraise, dflt1, dflt2)
        f ()
    with
    | UnresolvedPathReferenceNoRange _ ->
      diagnosticsLogger.LogDebug(">>> Entering inline(bind={Bind},f={F},res={Res})", bind, f, res)
      diagnosticsLogger.LogDebug("<<< Exiting inline(bind={Bind},f={F},res={Res})", bind, f, res)
      dflt1
    | _ -> dflt2

// Attach a range if this is a range dual exception.
let rec AttachRange m (exn: exn) =
    diagnosticsLogger.LogDebug(">>> Entering AttachRange(m={M},exn={Exn})", m, exn)
    if Range.equals m range0 then
        diagnosticsLogger.LogDebug("<<< Exiting AttachRange(m={M},exn={Exn})", m, exn)
        exn
    else
        match exn with
        // Strip TargetInvocationException wrappers
        | :? TargetInvocationException as e when isNotNull e.InnerException -> AttachRange m !!exn.InnerException
        | UnresolvedReferenceNoRange a -> UnresolvedReferenceError(a, m)
        | UnresolvedPathReferenceNoRange(a, p) -> UnresolvedPathReference(a, p, m)
        | :? NotSupportedException -> exn
        | :? SystemException -> InternalException(exn, exn.Message, m)
        | _ -> exn

type Exiter =
    abstract Exit: int -> 'T

let QuitProcessExiter =
    diagnosticsLogger.LogDebug(">>> Entering QuitProcessExiter()")
    { new Exiter with
        member _.Exit n =
            try
                Environment.Exit n
            with _ ->
                ()

            failwith (FSComp.SR.elSysEnvExitDidntExit ())
    }

type StopProcessingExiter() =

    member val ExitCode = 0 with get, set

    interface Exiter with
        member exiter.Exit n =
            exiter.ExitCode <- n
            raise StopProcessing

/// Closed enumeration of build phases.
[<RequireQualifiedAccess>]
type BuildPhase =
    | DefaultPhase
    | Compile
    | Parameter
    | Parse
    | TypeCheck
    | CodeGen
    | Optimize
    | IlxGen
    | IlGen
    | Output
    | Interactive // An error seen during interactive execution

    override this.ToString() =
        match this with
        | DefaultPhase -> nameof DefaultPhase
        | Compile -> nameof Compile
        | Parameter -> nameof Parameter
        | Parse -> nameof Parse
        | TypeCheck -> nameof TypeCheck
        | CodeGen -> nameof CodeGen
        | Optimize -> nameof Optimize
        | IlxGen -> nameof IlxGen
        | IlGen -> nameof IlGen
        | Output -> nameof Output
        | Interactive -> nameof Interactive

/// Literal build phase subcategory strings.
module BuildPhaseSubcategory =
    [<Literal>]
    let DefaultPhase = ""

    [<Literal>]
    let Compile = "compile"

    [<Literal>]
    let Parameter = "parameter"

    [<Literal>]
    let Parse = "parse"

    [<Literal>]
    let TypeCheck = "typecheck"

    [<Literal>]
    let CodeGen = "codegen"

    [<Literal>]
    let Optimize = "optimize"

    [<Literal>]
    let IlxGen = "ilxgen"

    [<Literal>]
    let IlGen = "ilgen"

    [<Literal>]
    let Output = "output"

    [<Literal>]
    let Interactive = "interactive"

    [<Literal>]
    let Internal = "internal" // Compiler ICE

[<DebuggerDisplay("{DebugDisplay()}")>]
type PhasedDiagnostic =
    {
        Exception: exn
        Phase: BuildPhase
        Severity: FSharpDiagnosticSeverity
        DefaultSeverity: FSharpDiagnosticSeverity
    }

    /// Construct a phased error
    static member Create(exn: exn, phase: BuildPhase, severity: FSharpDiagnosticSeverity) : PhasedDiagnostic =
        {
            Exception = exn
            Phase = phase
            Severity = severity
            DefaultSeverity = severity
        }

    member this.DebugDisplay() =
        diagnosticsLogger.LogDebug(">>> Entering DebugDisplay()")
        sprintf "%s: %s" (this.Subcategory()) this.Exception.Message

    /// This is the textual subcategory to display in error and warning messages (shows only under --vserrors):
    ///
    ///     file1.fs(72): subcategory warning FS0072: This is a warning message
    ///
    member pe.Subcategory() =
        diagnosticsLogger.LogDebug(">>> Entering Subcategory()")
        match pe.Phase with
            diagnosticsLogger.LogDebug("<<< Exiting Subcategory()")
        | BuildPhase.DefaultPhase -> BuildPhaseSubcategory.DefaultPhase
        | BuildPhase.Compile -> BuildPhaseSubcategory.Compile
        | BuildPhase.Parameter -> BuildPhaseSubcategory.Parameter
        | BuildPhase.Parse -> BuildPhaseSubcategory.Parse
        | BuildPhase.TypeCheck -> BuildPhaseSubcategory.TypeCheck
        | BuildPhase.CodeGen -> BuildPhaseSubcategory.CodeGen
        | BuildPhase.Optimize -> BuildPhaseSubcategory.Optimize
        | BuildPhase.IlxGen -> BuildPhaseSubcategory.IlxGen
        | BuildPhase.IlGen -> BuildPhaseSubcategory.IlGen
        | BuildPhase.Output -> BuildPhaseSubcategory.Output
        | BuildPhase.Interactive -> BuildPhaseSubcategory.Interactive

    /// Return true if the textual phase given is from the compile part of the build process.
    /// This set needs to be equal to the set of subcategories that the language service can produce.
    static member IsSubcategoryOfCompile(subcategory: string) =
        // This code logic is duplicated in DocumentTask.cs in the language service.
        match subcategory with
        | BuildPhaseSubcategory.Compile
        | BuildPhaseSubcategory.Parameter
        | BuildPhaseSubcategory.Parse
        | BuildPhaseSubcategory.TypeCheck -> true
        | BuildPhaseSubcategory.DefaultPhase
        | BuildPhaseSubcategory.CodeGen
        | BuildPhaseSubcategory.Optimize
        | BuildPhaseSubcategory.IlxGen
        | BuildPhaseSubcategory.IlGen
        | BuildPhaseSubcategory.Output
        | BuildPhaseSubcategory.Interactive -> false
        | BuildPhaseSubcategory.Internal
        // Getting here means the compiler has ICE-d. Let's not pile on by showing the unknownSubcategory assert below.
        // Just treat as an unknown-to-LanguageService error.
         -> false
        | unknownSubcategory ->
            Debug.Assert(false, sprintf "Subcategory '%s' could not be correlated with a build phase." unknownSubcategory)
            // Recovery is to treat this as a 'build' error. Downstream, the project system and language service will treat this as
            // if it came from the build and not the language service.
            false

    /// Return true if this phase is one that's known to be part of the 'compile'. This is the initial phase of the entire compilation that
    /// the language service knows about.
    member pe.IsPhaseInCompile() =
        diagnosticsLogger.LogDebug(">>> Entering IsPhaseInCompile()")
        match pe.Phase with
            diagnosticsLogger.LogDebug("<<< Exiting IsPhaseInCompile()")
        | BuildPhase.Compile
        | BuildPhase.Parameter
        | BuildPhase.Parse
        | BuildPhase.TypeCheck -> true
        | _ -> false

[<AbstractClass>]
[<DebuggerDisplay("{DebugDisplay()}")>]
type DiagnosticsLogger(nameForDebugging: string) =
    abstract ErrorCount: int

    // The 'Impl' factoring enables a developer to place a breakpoint at the non-Impl
    // code just below and get a breakpoint for all error logger implementations.
    abstract DiagnosticSink: diagnostic: PhasedDiagnostic -> unit

    member x.CheckForErrors() = (x.ErrorCount > 0)

    abstract CheckForRealErrorsIgnoringWarnings: bool
    default x.CheckForRealErrorsIgnoringWarnings = x.CheckForErrors()

    member _.DebugDisplay() =
        sprintf "DiagnosticsLogger(%s)" nameForDebugging

let DiscardErrorsLogger =
    diagnosticsLogger.LogDebug(">>> Entering DiscardErrorsLogger()")
    { new DiagnosticsLogger("DiscardErrorsLogger") with
        member _.DiagnosticSink(diagnostic) = ()
        diagnosticsLogger.LogDebug("<<< Exiting DiscardErrorsLogger()")
        member _.ErrorCount = 0
    }

let AssertFalseDiagnosticsLogger =
    diagnosticsLogger.LogDebug(">>> Entering AssertFalseDiagnosticsLogger()")
    { new DiagnosticsLogger("AssertFalseDiagnosticsLogger") with
        // TODO: reenable these asserts in the compiler service
        member _.DiagnosticSink(diagnostic) = (* assert false; *) ()
        diagnosticsLogger.LogDebug("<<< Exiting AssertFalseDiagnosticsLogger()")
        member _.ErrorCount = (* assert false; *) 0
    }

type CapturingDiagnosticsLogger(nm, ?eagerFormat) =
    inherit DiagnosticsLogger(nm)
    let mutable errorCount = 0
    let diagnostics = ResizeArray()

    override _.DiagnosticSink(diagnostic) =
        let diagnostic =
            diagnosticsLogger.LogDebug(">>> Entering diagnostic()")
            match eagerFormat with
                diagnosticsLogger.LogDebug("<<< Exiting diagnostic()")
            | None -> diagnostic
            | Some f -> f diagnostic

        if diagnostic.Severity = FSharpDiagnosticSeverity.Error then
            errorCount <- errorCount + 1

        diagnostics.Add(diagnostic)

    override _.ErrorCount = errorCount

    member _.Diagnostics = diagnostics |> Seq.toList

    member _.CommitDelayedDiagnostics(diagnosticsLogger: DiagnosticsLogger) =
        diagnosticsLogger.LogDebug(">>> Entering CommitDelayedDiagnostics(diagnosticsLogger={DiagnosticsLogger})", diagnosticsLogger)
        // Eagerly grab all the errors and warnings from the mutable collection
        let errors = diagnostics.ToArray()
        diagnosticsLogger.LogDebug("<<< Exiting CommitDelayedDiagnostics(diagnosticsLogger={DiagnosticsLogger})", diagnosticsLogger)
        diagnosticsLogger.LogDebug("CommitDelayedDiagnostics(diagnosticsLogger={DiagnosticsLogger}): errors → {Errors}", diagnosticsLogger, errors)
        errors |> Array.iter diagnosticsLogger.DiagnosticSink

let buildPhase = AsyncLocal<BuildPhase voption>()
let diagnosticsLogger = AsyncLocal<DiagnosticsLogger voption>()

/// Type holds thread-static globals for use by the compiler.
type internal DiagnosticsThreadStatics =

    static member BuildPhase
        with get () = buildPhase.Value |> ValueOption.defaultValue BuildPhase.DefaultPhase
        and set v = buildPhase.Value <- ValueSome v

    static member DiagnosticsLogger
        with get () = diagnosticsLogger.Value |> ValueOption.defaultValue AssertFalseDiagnosticsLogger
        and set v = diagnosticsLogger.Value <- ValueSome v

[<AutoOpen>]
module DiagnosticsLoggerExtensions =

    // Dev15.0 shipped with a bug in diasymreader in the portable pdb symbol reader which causes an AV
    // This uses a simple heuristic to detect it (the vsversion is < 16.0)
    let tryAndDetectDev15 =
        diagnosticsLogger.LogDebug(">>> Entering tryAndDetectDev15()")
        let vsVersion = Environment.GetEnvironmentVariable("VisualStudioVersion")

        diagnosticsLogger.LogDebug("<<< Exiting tryAndDetectDev15()")
        diagnosticsLogger.LogDebug("tryAndDetectDev15(): vsVersion → {VsVersion}", vsVersion)
        match Double.TryParse vsVersion with
        | true, v -> v < 16.0
        | _ -> false

    /// Instruct the exception not to reset itself when thrown again.
    let PreserveStackTrace exn =
        diagnosticsLogger.LogDebug(">>> Entering PreserveStackTrace(exn={Exn})", exn)
        try
            diagnosticsLogger.LogDebug("<<< Exiting PreserveStackTrace(exn={Exn})", exn)
            if not tryAndDetectDev15 then
                let preserveStackTrace =
                    diagnosticsLogger.LogDebug(">>> Entering preserveStackTrace()")
                    diagnosticsLogger.LogDebug("<<< Exiting PreserveStackTrace(exn={Exn})", exn)
                    !!typeof<Exception>.GetMethod("InternalPreserveStackTrace", BindingFlags.Instance ||| BindingFlags.NonPublic)

                preserveStackTrace.Invoke(exn, null) |> ignore
        with _ ->
            // This is probably only the mono case.
            Debug.Assert(false, "Could not preserve stack trace for watson exception.")
            ()

    type DiagnosticsLogger with

        member x.EmitDiagnostic(exn, severity) =
            diagnosticsLogger.LogDebug(">>> Entering EmitDiagnostic(exn={Exn},severity={Severity})", exn, severity)

            match exn with
            | InternalError(s, _)
            | InternalException(_, s, _)
            | Failure s as exn -> Debug.Assert(false, sprintf "Unexpected exception raised in compiler: %s\n%s" s (exn.ToString()))
            | _ -> ()

            diagnosticsLogger.LogDebug("<<< Exiting EmitDiagnostic(exn={Exn},severity={Severity})", exn, severity)
            match exn with
            | StopProcessing
            | ReportedError _ ->
                PreserveStackTrace exn
                raise exn
            | _ -> x.DiagnosticSink(PhasedDiagnostic.Create(exn, DiagnosticsThreadStatics.BuildPhase, severity))

        member x.ErrorR exn =
            diagnosticsLogger.LogDebug(">>> Entering ErrorR(exn={Exn})", exn)
            x.EmitDiagnostic(exn, FSharpDiagnosticSeverity.Error)

        member x.Warning exn =
            diagnosticsLogger.LogDebug(">>> Entering Warning(exn={Exn})", exn)
            x.EmitDiagnostic(exn, FSharpDiagnosticSeverity.Warning)

        member x.InformationalWarning exn =
            diagnosticsLogger.LogDebug(">>> Entering InformationalWarning(exn={Exn})", exn)
            x.EmitDiagnostic(exn, FSharpDiagnosticSeverity.Info)

        member x.Error exn =
            diagnosticsLogger.LogDebug(">>> Entering Error(exn={Exn})", exn)
            x.ErrorR exn
            diagnosticsLogger.LogDebug("<<< Exiting Error(exn={Exn})", exn)
            raise (ReportedError(Some exn))

        member x.SimulateError(diagnostic) =
            diagnosticsLogger.LogDebug(">>> Entering SimulateError(diagnostic={Diagnostic})", diagnostic)
            x.DiagnosticSink(diagnostic)
            diagnosticsLogger.LogDebug("<<< Exiting SimulateError(diagnostic={Diagnostic})", diagnostic)
            raise (ReportedError(Some diagnostic.Exception))

        member x.ErrorRecovery (exn: exn) (m: range) =
            diagnosticsLogger.LogDebug(">>> Entering ErrorRecovery(exn={Exn})", exn)
            // Never throws ReportedError.
            // Throws StopProcessing and exceptions raised by the DiagnosticSink(exn) handler.
            match exn with
                diagnosticsLogger.LogDebug("<<< Exiting ErrorRecovery(exn={Exn})", exn)
            // Don't send ThreadAbortException down the error channel
            | :? ThreadAbortException
            | WrappedError(:? ThreadAbortException, _) -> ()
            | ReportedError _
            | WrappedError(ReportedError _, _) -> ()
            | StopProcessing
            | WrappedError(StopProcessing, _) ->
                PreserveStackTrace exn
                raise exn
            | _ ->
                try
                    x.ErrorR(AttachRange m exn) // may raise exceptions, e.g. an fsi error sink raises StopProcessing.
                with
                | ReportedError _
                | WrappedError(ReportedError _, _) -> ()

        member x.StopProcessingRecovery (exn: exn) (m: range) =
            diagnosticsLogger.LogDebug(">>> Entering StopProcessingRecovery(exn={Exn})", exn)
            // Do standard error recovery.
            // Additionally ignore/catch StopProcessing. [This is the only catch handler for StopProcessing].
            // Additionally ignore/catch ReportedError.
            // Can throw other exceptions raised by the DiagnosticSink(exn) handler.
            diagnosticsLogger.LogDebug("<<< Exiting StopProcessingRecovery(exn={Exn})", exn)
            match exn with
            | StopProcessing
            | WrappedError(StopProcessing, _) -> () // suppress, so skip error recovery.
            | _ ->
                try
                    x.ErrorRecovery exn m
                with
                | StopProcessing
                | WrappedError(StopProcessing, _) -> () // catch, e.g. raised by DiagnosticSink.
                | ReportedError _
                | WrappedError(ReportedError _, _) -> () // catch, but not expected unless ErrorRecovery is changed.

        member x.ErrorRecoveryNoRange(exn: exn) = x.ErrorRecovery exn range0

/// NOTE: The change will be undone when the returned "unwind" object disposes
let UseBuildPhase (phase: BuildPhase) =
    let oldBuildPhase = buildPhase.Value
    DiagnosticsThreadStatics.BuildPhase <- phase

    { new IDisposable with
        diagnosticsLogger.LogDebug(">>> Entering UseBuildPhase(phase={Phase})", phase)
        diagnosticsLogger.LogDebug("<<< Exiting UseBuildPhase(phase={Phase})", phase)
        member x.Dispose() = buildPhase.Value <- oldBuildPhase
    }

/// NOTE: The change will be undone when the returned "unwind" object disposes
let UseTransformedDiagnosticsLogger (transformer: DiagnosticsLogger -> DiagnosticsLogger) =
    let oldLogger = DiagnosticsThreadStatics.DiagnosticsLogger
    DiagnosticsThreadStatics.DiagnosticsLogger <- transformer oldLogger

    { new IDisposable with
        diagnosticsLogger.LogDebug(">>> Entering UseTransformedDiagnosticsLogger(transformer={Transformer})", transformer)
        member _.Dispose() =
            diagnosticsLogger.LogDebug("<<< Exiting UseTransformedDiagnosticsLogger(transformer={Transformer})", transformer)
            DiagnosticsThreadStatics.DiagnosticsLogger <- oldLogger
    }

let UseDiagnosticsLogger newLogger =
    diagnosticsLogger.LogDebug(">>> Entering UseDiagnosticsLogger(newLogger={NewLogger})", newLogger)
    UseTransformedDiagnosticsLogger(fun _ -> newLogger)

let SetThreadBuildPhaseNoUnwind (phase: BuildPhase) =
    diagnosticsLogger.LogDebug(">>> Entering SetThreadBuildPhaseNoUnwind(phase={Phase})", phase)
    DiagnosticsThreadStatics.BuildPhase <- phase

let SetThreadDiagnosticsLoggerNoUnwind diagnosticsLogger =
    diagnosticsLogger.LogDebug(">>> Entering SetThreadDiagnosticsLoggerNoUnwind(diagnosticsLogger={DiagnosticsLogger})", diagnosticsLogger)
    DiagnosticsThreadStatics.DiagnosticsLogger <- diagnosticsLogger

/// This represents the thread-local state established as each task function runs as part of the build.
///
/// Use to reset error and warning handlers.
type CompilationGlobalsScope(diagnosticsLogger: DiagnosticsLogger, buildPhase: BuildPhase) =
    let unwindEL = UseDiagnosticsLogger diagnosticsLogger
    let unwindBP = UseBuildPhase buildPhase

    new() = new CompilationGlobalsScope(DiagnosticsThreadStatics.DiagnosticsLogger, DiagnosticsThreadStatics.BuildPhase)

    member _.DiagnosticsLogger = diagnosticsLogger
    member _.BuildPhase = buildPhase

    // Return the disposable object that cleans up
    interface IDisposable with
        member _.Dispose() =
            unwindBP.Dispose()
            unwindEL.Dispose()

// Global functions are still used by parser and TAST ops.

/// Raises an exception with error recovery and returns unit.
let errorR exn =
    diagnosticsLogger.LogDebug(">>> Entering errorR(exn={Exn})", exn)
    DiagnosticsThreadStatics.DiagnosticsLogger.ErrorR exn

/// Raises a warning with error recovery and returns unit.
let warning exn =
    diagnosticsLogger.LogDebug(">>> Entering warning(exn={Exn})", exn)
    DiagnosticsThreadStatics.DiagnosticsLogger.Warning exn

/// Raises a warning with error recovery and returns unit.
let informationalWarning exn =
    diagnosticsLogger.LogDebug(">>> Entering informationalWarning(exn={Exn})", exn)
    DiagnosticsThreadStatics.DiagnosticsLogger.InformationalWarning exn

/// Raises a special exception and returns 'T - can be caught later at an errorRecovery point.
let error exn =
    diagnosticsLogger.LogDebug(">>> Entering error(exn={Exn})", exn)
    DiagnosticsThreadStatics.DiagnosticsLogger.Error exn

/// Simulates an error. For test purposes only.
let simulateError diagnostic =
    diagnosticsLogger.LogDebug(">>> Entering simulateError(diagnostic={Diagnostic})", diagnostic)
    DiagnosticsThreadStatics.DiagnosticsLogger.SimulateError(diagnostic)

let diagnosticSink diagnostic =
    diagnosticsLogger.LogDebug(">>> Entering diagnosticSink(diagnostic={Diagnostic})", diagnostic)
    DiagnosticsThreadStatics.DiagnosticsLogger.DiagnosticSink(diagnostic)

let errorRecovery exn m =
    diagnosticsLogger.LogDebug(">>> Entering errorRecovery(exn={Exn},m={M})", exn, m)
    DiagnosticsThreadStatics.DiagnosticsLogger.ErrorRecovery exn m

let stopProcessingRecovery exn m =
    diagnosticsLogger.LogDebug(">>> Entering stopProcessingRecovery(exn={Exn},m={M})", exn, m)
    DiagnosticsThreadStatics.DiagnosticsLogger.StopProcessingRecovery exn m

let errorRecoveryNoRange exn =
    diagnosticsLogger.LogDebug(">>> Entering errorRecoveryNoRange(exn={Exn})", exn)
    DiagnosticsThreadStatics.DiagnosticsLogger.ErrorRecoveryNoRange exn

let deprecatedWithError (s: RichText) m = errorR (Deprecated(s, m))

let libraryOnlyError m = errorR (LibraryUseOnly m)

let libraryOnlyWarning m = warning (LibraryUseOnly m)

let deprecatedOperator m =
    diagnosticsLogger.LogDebug(">>> Entering deprecatedOperator(m={M})", m)
    deprecatedWithError (RichText.mkText (FSComp.SR.elDeprecatedOperator ())) m

[<DebuggerStepThrough>]
let suppressErrorReporting f =
    diagnosticsLogger.LogDebug(">>> Entering suppressErrorReporting(f={F})", f)
    let diagnosticsLogger = DiagnosticsThreadStatics.DiagnosticsLogger

    diagnosticsLogger.LogDebug("<<< Exiting suppressErrorReporting(f={F})", f)
    try
        let diagnosticsLogger =
            diagnosticsLogger.LogDebug(">>> Entering diagnosticsLogger()")
            { new DiagnosticsLogger("suppressErrorReporting") with
                member _.DiagnosticSink(_diagnostic) = ()
                diagnosticsLogger.LogDebug("<<< Exiting diagnosticsLogger()")
                member _.ErrorCount = 0
            }

        SetThreadDiagnosticsLoggerNoUnwind diagnosticsLogger
        f ()
    finally
        SetThreadDiagnosticsLoggerNoUnwind diagnosticsLogger

[<DebuggerStepThrough>]
let conditionallySuppressErrorReporting cond f =
    diagnosticsLogger.LogDebug(">>> Entering conditionallySuppressErrorReporting(cond={Cond},f={F})", cond, f)
    if cond then suppressErrorReporting f else f ()

//------------------------------------------------------------------------
// Errors as data: Sometimes we have to reify errors as data, e.g. if backtracking

/// The result type of a computational modality to collect warnings and possibly fail
[<NoEquality; NoComparison>]
type OperationResult<'T> =
    | OkResult of warnings: exn list * result: 'T
    | ErrorResult of warnings: exn list * error: exn

type ImperativeOperationResult = OperationResult<unit>

let ReportWarnings warns =
    diagnosticsLogger.LogDebug(">>> Entering ReportWarnings(warns={Warns})", warns)
    match warns with
        diagnosticsLogger.LogDebug("<<< Exiting ReportWarnings(warns={Warns})", warns)
    | [] -> () // shortcut in common case
    | _ -> List.iter warning warns

let CommitOperationResult res =
    diagnosticsLogger.LogDebug(">>> Entering CommitOperationResult(res={Res})", res)
    match res with
        diagnosticsLogger.LogDebug("<<< Exiting CommitOperationResult(res={Res})", res)
    | OkResult(warns, res) ->
        ReportWarnings warns
        res
    | ErrorResult(warns, err) ->
        ReportWarnings warns
        error err

let RaiseOperationResult res : unit = CommitOperationResult res

let inline ErrorD err = ErrorResult([], err)

let inline WarnD err = OkResult([ err ], ())

let CompleteD = OkResult([], ())

let inline ResultD x = OkResult([], x)

let CheckNoErrorsAndGetWarnings res =
    diagnosticsLogger.LogDebug(">>> Entering CheckNoErrorsAndGetWarnings(res={Res})", res)
    match res with
        diagnosticsLogger.LogDebug("<<< Exiting CheckNoErrorsAndGetWarnings(res={Res})", res)
    | OkResult(warns, res2) -> Some(warns, res2)
    | ErrorResult _ -> None

[<DebuggerHidden; DebuggerStepThrough>]
let inline bind f res =
    match res with
        diagnosticsLogger.LogDebug("<<< Exiting inline(bind={Bind},f={F},res={Res})", bind, f, res)
    | OkResult([], res) -> (* tailcall *) f res
    | OkResult(warns, res) ->
        match f res with
        | OkResult(warns2, res2) -> OkResult(warns @ warns2, res2)
        | ErrorResult(warns2, err) ->
          diagnosticsLogger.LogDebug(">>> Entering inline(AtLeastOneD={AtLeastOneD},f={F},l={L})", AtLeastOneD, f, l)
          ErrorResult(warns @ warns2, err)
    | ErrorResult(warns, err) -> ErrorResult(warns, err)

/// Stop on first error. Accumulate warnings and continue.
[<DebuggerHidden; DebuggerStepThrough>]
let rec IterateD f xs =
    diagnosticsLogger.LogDebug(">>> Entering IterateD(f={F},xs={Xs})", f, xs)
    match xs with
        diagnosticsLogger.LogDebug("<<< Exiting IterateD(f={F},xs={Xs})", f, xs)
    | [] -> CompleteD
    | h :: t -> f h |> bind (fun () -> IterateD f t)

[<DebuggerHidden; DebuggerStepThrough>]
let rec WhileD gd body =
    diagnosticsLogger.LogDebug(">>> Entering WhileD(gd={Gd},body={Body})", gd, body)
    if gd () then
        diagnosticsLogger.LogDebug("<<< Exiting WhileD(gd={Gd},body={Body})", gd, body)
        body () |> bind (fun () -> WhileD gd body)
    else
        CompleteD

[<DebuggerHidden; DebuggerStepThrough>]
let rec MapD_loop f acc xs =
    diagnosticsLogger.LogDebug(">>> Entering MapD_loop(f={F},acc={Acc},xs={Xs})", f, acc, xs)
    match xs with
        diagnosticsLogger.LogDebug("<<< Exiting MapD_loop(f={F},acc={Acc},xs={Xs})", f, acc, xs)
    | [] -> ResultD(List.rev acc)
    | h :: t -> f h |> bind (fun x -> MapD_loop f (x :: acc) t)

[<DebuggerHidden; DebuggerStepThrough>]
let MapD f xs = MapD_loop f [] xs

type TrackErrorsBuilder() =
    member inline x.Bind(res, k) = bind k res
    member inline x.Return res = ResultD res
    member inline x.ReturnFrom res = res
    member inline x.For(seq, k) = IterateD k seq
    member inline x.Combine(expr1, expr2) = bind expr2 expr1
    member inline x.While(gd, k) = WhileD gd k
    member inline x.Zero() = CompleteD
    member inline x.Delay(fn: unit -> _) = fn
    member inline x.Run fn = fn ()

let trackErrors = TrackErrorsBuilder()

/// Stop on first error. Accumulate warnings and continue.
[<DebuggerHidden; DebuggerStepThrough>]
let OptionD f xs =
    diagnosticsLogger.LogDebug(">>> Entering OptionD(f={F},xs={Xs})", f, xs)
    match xs with
        diagnosticsLogger.LogDebug("<<< Exiting OptionD(f={F},xs={Xs})", f, xs)
    | None -> CompleteD
    | Some h -> f h

/// Stop on first error. Report index
[<DebuggerHidden; DebuggerStepThrough>]
let IterateIdxD f xs =
    diagnosticsLogger.LogDebug(">>> Entering IterateIdxD(f={F},xs={Xs})", f, xs)
    let rec loop xs i =
        diagnosticsLogger.LogDebug(">>> Entering loop(xs={Xs},i={I})", xs, i)
        match xs with
            diagnosticsLogger.LogDebug("<<< Exiting loop(xs={Xs},i={I})", xs, i)
        | [] -> CompleteD
        | h :: t -> f i h |> bind (fun () -> loop t (i + 1))

    loop xs 0

/// Stop on first error. Accumulate warnings and continue.
[<DebuggerHidden; DebuggerStepThrough>]
let rec Iterate2D f xs ys =
    diagnosticsLogger.LogDebug(">>> Entering Iterate2D(f={F},xs={Xs},ys={Ys})", f, xs, ys)
    match xs, ys with
        diagnosticsLogger.LogDebug("<<< Exiting Iterate2D(f={F},xs={Xs},ys={Ys})", f, xs, ys)
    | [], [] -> CompleteD
    | h1 :: t1, h2 :: t2 -> f h1 h2 |> bind (fun () -> Iterate2D f t1 t2)
    | _ -> failwith "Iterate2D"

/// Keep the warnings, propagate the error to the exception continuation.
[<DebuggerHidden; DebuggerStepThrough>]
let TryD f g =
    match f () with
    | ErrorResult(warns, err) ->
        trackErrors {
        diagnosticsLogger.LogDebug(">>> Entering TryD(f={F},g={G})", f, g)
            do! OkResult(warns, ())
            diagnosticsLogger.LogDebug("<<< Exiting TryD(f={F},g={G})", f, g)
            return! g err
        }
    | res -> res

[<DebuggerHidden; DebuggerStepThrough>]
let rec RepeatWhileD nDeep body =
    diagnosticsLogger.LogDebug(">>> Entering RepeatWhileD(nDeep={NDeep},body={Body})", nDeep, body)
    body nDeep
    diagnosticsLogger.LogDebug("<<< Exiting RepeatWhileD(nDeep={NDeep},body={Body})", nDeep, body)
    |> bind (fun x -> if x then RepeatWhileD (nDeep + 1) body else CompleteD)

[<DebuggerHidden; DebuggerStepThrough>]
let inline AtLeastOneD f l =
    diagnosticsLogger.LogDebug(">>> Entering inline(AtLeastOne2D={AtLeastOne2D},f={F},xs={Xs},ys={Ys})", AtLeastOne2D, f, xs, ys)
    MapD f l |> bind (fun res -> ResultD(List.exists id res))

[<DebuggerHidden; DebuggerStepThrough>]
let inline AtLeastOne2D f xs ys =
    diagnosticsLogger.LogDebug(">>> Entering inline(MapReduceD={MapReduceD},mapper={Mapper},zero={Zero},reducer={Reducer},l={L})", MapReduceD, mapper, zero, reducer, l)
    List.zip xs ys |> AtLeastOneD(fun (x, y) -> f x y)

[<DebuggerHidden; DebuggerStepThrough>]
let inline MapReduceD mapper zero reducer l =
    MapD mapper l
    |> bind (fun res ->
        ResultD(
            match res with
            | [] -> zero
            | _ ->
              diagnosticsLogger.LogDebug("<<< Exiting inline(MapReduceD={MapReduceD},mapper={Mapper},zero={Zero},reducer={Reducer},l={L})", MapReduceD, mapper, zero, reducer, l)
              diagnosticsLogger.LogDebug(">>> Entering inline(MapReduce2D={MapReduce2D},mapper={Mapper},zero={Zero},reducer={Reducer},xs={Xs},ys={Ys})", MapReduce2D, mapper, zero, reducer, xs, ys)
              List.reduce reducer res
        ))

[<DebuggerHidden; DebuggerStepThrough>]
let inline MapReduce2D mapper zero reducer xs ys =
    diagnosticsLogger.LogDebug(">>> Entering inline(MapReduce2D={MapReduce2D},mapper={Mapper},zero={Zero},reducer={Reducer},xs={Xs},ys={Ys})", MapReduce2D, mapper, zero, reducer, xs, ys)
    List.zip xs ys |> MapReduceD (fun (x, y) -> mapper x y) zero reducer

[<RequireQualifiedAccess>]
module OperationResult =
    let inline ignore (res: OperationResult<'a>) =
        match res with
        | OkResult(warnings, _) -> OkResult(warnings, ())
        | ErrorResult(warnings, err) -> ErrorResult(warnings, err)

// Code below is for --flaterrors flag that is only used by the IDE
let stringThatIsAProxyForANewlineInFlatErrors = String [| char 29 |]

let NewlineifyErrorString (message: string) =
    message.Replace(stringThatIsAProxyForANewlineInFlatErrors, Environment.NewLine)

/// fixes given string by replacing all control chars with spaces.
/// NOTE: newlines are recognized and replaced with stringThatIsAProxyForANewlineInFlatErrors (ASCII 29, the 'group separator'),
/// which is decoded by the IDE with 'NewlineifyErrorString' back into newlines, so that multi-line errors can be displayed in QuickInfo
let NormalizeErrorString (text: string) =
    let text = text.Trim()

    let buf = System.Text.StringBuilder()
    let mutable i = 0

    while i < text.Length do
        let delta =
            match text[i] with
            | '\r' when i + 1 < text.Length && text[i + 1] = '\n' ->
                // handle \r\n sequence - replace it with one single space
                buf.Append stringThatIsAProxyForANewlineInFlatErrors |> ignore
                2
            | '\n'
            | '\r' ->
                buf.Append stringThatIsAProxyForANewlineInFlatErrors |> ignore
                1
            | c ->
                // handle remaining chars: control - replace with space, others - keep unchanged
                let c = if Char.IsControl c then ' ' else c
                buf.Append c |> ignore
                1

        i <- i + delta

    buf.ToString()

let NormalizeErrorRichText (text: RichText) =
    let full = text.Text

    // 'NormalizeErrorString' trims the message as a whole, so the trimmed range is computed over all
    // parts rather than over each part on its own.
    let mutable startIndex = 0
    let mutable endIndex = full.Length

    while startIndex < endIndex && Char.IsWhiteSpace full[startIndex] do
        startIndex <- startIndex + 1

    while endIndex > startIndex && Char.IsWhiteSpace full[endIndex - 1] do
        endIndex <- endIndex - 1

    let parts = ResizeArray()
    let buf = System.Text.StringBuilder()
    let mutable index = 0
    // Set once a '\r' was replaced, so that a '\n' completing the sequence produces no second proxy,
    // even when it belongs to the next part
    let mutable skipLineFeed = false

    for part in text.Parts do
        buf.Clear() |> ignore

        for c in part.Text do
            if index >= startIndex && index < endIndex then
                match c with
                | '\n' when skipLineFeed -> ()
                | '\r'
                | '\n' -> buf.Append stringThatIsAProxyForANewlineInFlatErrors |> ignore
                | c ->
                    // handle remaining chars: control - replace with space, others - keep unchanged
                    buf.Append(if Char.IsControl c then ' ' else c) |> ignore

                skipLineFeed <- c = '\r'

            index <- index + 1

        if buf.Length > 0 then
            parts.Add(TaggedText(part.Tag, buf.ToString()))

    RichText.ofParts (parts.ToArray())

/// Indicates whether a language feature check should be skipped. Typically used in recursive functions
/// where we don't want repeated recursive calls to raise the same diagnostic multiple times.
[<RequireQualifiedAccess>]
type internal SuppressLanguageFeatureCheck =
    | Yes
    | No

let internal languageFeatureError (langVersion: LanguageVersion) (langFeature: LanguageFeature) (m: range) =
    let featureStr = LanguageVersion.GetFeatureString langFeature
    let currentVersionStr = langVersion.SpecifiedVersionString
    let suggestedVersionStr = LanguageVersion.GetFeatureVersionString langFeature
    Error(FSComp.SR.chkFeatureNotLanguageSupported (featureStr, currentVersionStr, suggestedVersionStr), m)

let internal tryLanguageFeatureErrorOption (langVersion: LanguageVersion) (langFeature: LanguageFeature) (m: range) =
    if not (langVersion.SupportsFeature langFeature) then
        Some(languageFeatureError langVersion langFeature m)
    else
        None

let internal checkLanguageFeatureError langVersion langFeature m =
    match tryLanguageFeatureErrorOption langVersion langFeature m with
    | Some e -> error e
    | None -> ()

let internal tryCheckLanguageFeatureAndRecover langVersion langFeature m =
    match tryLanguageFeatureErrorOption langVersion langFeature m with
    | Some e ->
        errorR e
        false
    | None -> true

let internal checkLanguageFeatureAndRecover langVersion langFeature m =
    tryCheckLanguageFeatureAndRecover langVersion langFeature m |> ignore

let internal languageFeatureNotSupportedInLibraryError (langFeature: LanguageFeature) (m: range) =
    let featureStr = LanguageVersion.GetFeatureString langFeature
    let suggestedVersionStr = LanguageVersion.GetFeatureVersionString langFeature
    error (Error(FSComp.SR.chkFeatureNotSupportedInLibrary (featureStr, suggestedVersionStr), m))

module StackGuardMetrics =

    let meter = FSharp.Compiler.Diagnostics.Metrics.Meter

    let jumpCounter =
        meter.CreateCounter<int64>(
            "stackguard-jumps",
            description = "Tracks the number of times the stack guard has jumped to a new thread"
        )

    let countJump memberName location depth =
        let tags =
            let mutable tags = TagList()
            tags.Add(Activity.Tags.callerMemberName, memberName)
            tags.Add("source", location)
            tags.Add("depth", depth)
            tags

        jumpCounter.Add(1L, &tags)

    // Used by the self-listener.
    let dataByFunctionName = ConcurrentDictionary<_, int64 ref * int ref>()

    let Listen () =
        let listener = new Metrics.MeterListener()

        listener.EnableMeasurementEvents jumpCounter

        listener.SetMeasurementEventCallback(fun _ v tags _ ->
            let memberName = nonNull tags[0].Value :?> string
            let source = nonNull tags[1].Value :?> string
            let depth = nonNull tags[2].Value :?> int

            let counter, minDepth =
                dataByFunctionName.GetOrAdd((memberName, source), fun _ -> ref 0L, ref Int32.MaxValue)

            counter.Value <- counter.Value + v
            minDepth.Value <- min depth minDepth.Value)

        listener.Start()
        listener :> IDisposable

    let StatsToString () =
        let headers = [ "caller"; "source"; "jumps"; "min depth" ]

        let data =
            [
                for kvp in dataByFunctionName do
                    let memberName, source = kvp.Key
                    let jumps, depth = kvp.Value
                    [ memberName; source; string jumps.Value; string depth.Value ]
            ]

        if List.isEmpty data then
            ""
        else
            $"StackGuard jumps:\n{Metrics.printTable headers data}"

    let CaptureStatsAndWriteToConsole () =
        let listener = Listen()

        { new IDisposable with
            diagnosticsLogger.LogDebug(">>> Entering CaptureStatsAndWriteToConsole()")
            member _.Dispose() =
                listener.Dispose()
                diagnosticsLogger.LogDebug("<<< Exiting CaptureStatsAndWriteToConsole()")
                diagnosticsLogger.LogDebug(">>> Entering Dispose()")
                StatsToString() |> printfn "%s"
        }

/// Guard against depth of expression nesting, by moving to new stack when a maximum depth is reached
type StackGuard(name: string) =

    let depth = new ThreadLocal<int>()

    static member inline IsStackSufficient() =

        // We single out netstandard2.0 because it lacks the non-throwing TryEnsureSufficientExecutionStack
        // TODO: Get rid of this throwing version as soon as we can.
#if NETSTANDARD2_0
        try
            RuntimeHelpers.EnsureSufficientExecutionStack()
            true
        with :? InsufficientExecutionStackException ->
            false
#else
        RuntimeHelpers.TryEnsureSufficientExecutionStack()
#endif

    [<DebuggerHidden; DebuggerStepThrough>]
    member _.Guard
        (
            f,
            [<CallerMemberName; Optional; DefaultParameterValue("")>] memberName: string,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] path: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) =

        depth.Value <- depth.Value + 1

        try
            if StackGuard.IsStackSufficient() then
                f ()
            else
                let fileName = System.IO.Path.GetFileName(path)
                let depthWhenJump = depth.Value

                StackGuardMetrics.countJump memberName $"{fileName}:{line}" depthWhenJump

                async {
                    do! Async.SwitchToNewThread()
                    Thread.CurrentThread.Name <- $"F# Extra Compilation Thread for {name} (depth {depthWhenJump})"
                    return f ()
                }
                |> Async.RunSynchronouslyImmediate
        finally
            depth.Value <- depth.Value - 1

    [<DebuggerHidden; DebuggerStepThrough>]
    member x.GuardCancellable(original: Cancellable<'T>) =
        Cancellable(fun ct -> x.Guard(fun () -> Cancellable.run ct original))

// UseMultipleDiagnosticLoggers in ParseAndCheckProject.fs provides similar functionality.
// We should probably adapt and reuse that code.
module MultipleDiagnosticsLoggers =
    let Parallel computations =
        let computationsWithLoggers, diagnosticsReady =
            [
                for i, computation in computations |> Seq.indexed do
                    let diagnosticsReady = TaskCompletionSource<_>()

                    let logger = CapturingDiagnosticsLogger($"CaptureDiagnosticsConcurrently {i}")

                    // Inject capturing logger into the computation. Signal the TaskCompletionSource when done.
                    let computationsWithLoggers =
                        async {
                        diagnosticsLogger.LogDebug(">>> Entering Parallel(computations={Computations})", computations)
                            SetThreadDiagnosticsLoggerNoUnwind logger
                            diagnosticsLogger.LogDebug(">>> Entering computationsWithLoggers()")

                            try
                                return! computation
                            finally
                                diagnosticsLogger.LogDebug("<<< Exiting computationsWithLoggers(diagnosticsReady={DiagnosticsReady})", diagnosticsReady)
                                diagnosticsReady.SetResult logger
                        }

                    computationsWithLoggers, diagnosticsReady
            ]
            |> List.unzip

        // Commit diagnostics from computations as soon as it is possible, preserving the order.
        let replayDiagnostics =
            backgroundTask {
            diagnosticsLogger.LogDebug(">>> Entering replayDiagnostics()")
                let target = DiagnosticsThreadStatics.DiagnosticsLogger
                diagnosticsLogger.LogDebug("<<< Exiting replayDiagnostics()")

                for tcs in diagnosticsReady do
                    let! finishedLogger = tcs.Task
                    finishedLogger.CommitDelayedDiagnostics target
            }

        async {
            try
                // We want to restore the current diagnostics context when finished.
                use _ = new CompilationGlobalsScope()
                let! results = Async.Parallel computationsWithLoggers
                do! replayDiagnostics |> Async.AwaitTask
                return results
            finally
                // When any of the computation throws, Async.Parallel may not start some remaining computations at all.
                // We set dummy results for them to allow the task to finish and to not lose any already emitted diagnostics.
                if not replayDiagnostics.IsCompleted then
                    let emptyLogger = CapturingDiagnosticsLogger("empty")

                    for tcs in diagnosticsReady do
                        tcs.TrySetResult(emptyLogger) |> ignore

                    replayDiagnostics.Wait()
        }

    let Sequential computations =
        async {
        diagnosticsLogger.LogDebug(">>> Entering Sequential(computations={Computations})", computations)
            let results = ResizeArray()
            diagnosticsLogger.LogDebug("<<< Exiting Sequential(computations={Computations})", computations)
            diagnosticsLogger.LogDebug("Sequential(computations={Computations}): results → {Results}", computations, results)

            for computation in computations do
                let! result = computation
                results.Add result

            return results.ToArray()
        }
