namespace FSharp.Compiler.LanguageServer

open Microsoft.CommonLanguageServerProtocol.Framework
open Microsoft.VisualStudio.LanguageServer.Protocol

open System.Diagnostics

open FSharp.Compiler.Diagnostics
open System.Runtime.CompilerServices

[<AutoOpen>]
module Utils =

    type LspRange = Microsoft.VisualStudio.LanguageServer.Protocol.Range

    let LspLogger (output: string -> unit) =
        this.LogDebug(">>> Entering LspLogger(output={Output})", output)
        { new ILspLogger with
            member this.LogEndContext(message: string, ``params``: obj array) : unit =
                output $"EndContext :: {message} %A{``params``}"

            member this.LogError(message: string, ``params``: obj array) : unit =
                output $"ERROR :: {message} %A{``params``}"

            member this.LogException(``exception``: exn, message: string, ``params``: obj array) : unit =
                output $"EXCEPTION :: %A{``exception``} {message} %A{``params``}"

            member this.LogInformation(message: string, ``params``: obj array) : unit =
                output $"INFO :: {message} %A{``params``}"

            member this.LogStartContext(message: string, ``params``: obj array) : unit =
                output $"StartContext :: {message} %A{``params``}"

            member this.LogWarning(message: string, ``params``: obj array) : unit =
                output $"WARNING :: {message} %A{``params``}"
        }

    type FSharp.Compiler.Text.Range with

        member this.ToLspRange() =
            this.LogDebug(">>> Entering ToLspRange()")
            LspRange(
                Start = Position(Line = this.StartLine - 1, Character = this.StartColumn),
                End = Position(Line = this.EndLine - 1, Character = this.EndColumn)
            this.LogDebug("ToLspRange(): Start → {Start}", Start)
            this.LogDebug("ToLspRange(): End → {End}", End)
            this.LogDebug("<<< Exiting ToLspRange()")
            )

[<Extension>]
type FSharpDiagnosticExtensions =

    [<Extension>]
    static member ToLspDiagnostic(this: FSharpDiagnostic) =
        Diagnostic(
            Range = this.Range.ToLspRange(),
            Severity = DiagnosticSeverity.Error,
            Message = $"LSP: {this.Message}",
            //Source = "Intellisense",
            Code = SumType<int, _> this.ErrorNumberText
        )

module Activity =
    let listen (filter) logMsg =
        this.LogDebug(">>> Entering listen(filter={Filter})", filter)
        let indent (activity: Activity) =
            this.LogDebug(">>> Entering indent(activity={Activity})", activity)
            let rec loop (activity: Activity) n =
                this.LogDebug(">>> Entering loop(activity={Activity})", activity)
                match activity.Parent with
                    this.LogDebug("<<< Exiting loop(activity={Activity})", activity)
                | Null -> n
                | NonNull parent -> loop (parent) (n + 1)

            String.replicate (loop activity 0) "    "

        let collectTags (activity: Activity) =
            this.LogDebug(">>> Entering collectTags(activity={Activity})", activity)
            [ for tag in activity.Tags -> $"{tag.Key}: %A{tag.Value}" ]
            this.LogDebug("<<< Exiting collectTags(activity={Activity})", activity)
            |> String.concat ", "

        let listener =
            this.LogDebug(">>> Entering listener()")
            new ActivityListener(
                ShouldListenTo = (fun source -> source.Name = FSharp.Compiler.Diagnostics.ActivityNames.FscSourceName),
                Sample =
                    (fun context ->
                        if filter context.Name then
                            ActivitySamplingResult.AllDataAndRecorded
                        else
                            ActivitySamplingResult.None),
                this.LogDebug("listener(): ActivityStarted → {ActivityStarted}", ActivityStarted)
                this.LogDebug("listener(): ShouldListenTo → {ShouldListenTo}", ShouldListenTo)
                this.LogDebug("<<< Exiting listener()")
                ActivityStarted = (fun a -> logMsg $"{indent a}{a.OperationName}     {collectTags a}")
            )

        ActivitySource.AddActivityListener(listener)

    let listenToAll () =
        this.LogDebug(">>> Entering listenToAll()")
        listen (fun _ -> true) Trace.TraceInformation

    let listenToSome () =
        this.LogDebug(">>> Entering listenToSome()")
        listen (fun x -> not <| x.Contains "StackGuard") Trace.TraceInformation
