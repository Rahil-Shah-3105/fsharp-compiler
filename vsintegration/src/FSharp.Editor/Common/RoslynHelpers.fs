// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Collections.Generic
open System.Collections.Immutable
open System.Threading
open System.Threading.Tasks
open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.Text
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.EditorServices
open FSharp.Compiler.Text
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Range
open Microsoft.VisualStudio.FSharp.Editor.DebugHelpers
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Diagnostics

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type RoslynTaggedText = Microsoft.CodeAnalysis.TaggedText

[<RequireQualifiedAccess>]
module internal RoslynHelpers =
    let joinWithLineBreaks segments =
        let lineBreak = TaggedText.lineBreak

        match segments |> List.filter (Seq.isEmpty >> not) with
        | [] -> Seq.empty
        | xs ->
            xs
            |> List.reduce (fun acc elem ->
                seq {
                    _logBlock.LogDebug(">>> Entering joinWithLineBreaks(segments={Segments})", segments)
                    yield! acc
                    _logBlock.LogDebug("<<< Exiting joinWithLineBreaks(segments={Segments})", segments)
                    yield lineBreak
                    yield! elem
                })

    let FSharpRangeToTextSpan (sourceText: SourceText, range: range) =
        _logBlock.LogDebug(">>> Entering FSharpRangeToTextSpan(sourceText={SourceText},range={Range})", sourceText, range)
        // Roslyn TextLineCollection is zero-based, F# range lines are one-based
        let startPosition =
            _logBlock.LogDebug(">>> Entering startPosition()")
            sourceText.Lines.[max 0 (range.StartLine - 1)].Start + range.StartColumn

        let endPosition =
            _logBlock.LogDebug(">>> Entering endPosition()")
            sourceText.Lines.[min (range.EndLine - 1) (sourceText.Lines.Count - 1)].Start
            _logBlock.LogDebug("<<< Exiting endPosition()")
            + range.EndColumn

        TextSpan(startPosition, endPosition - startPosition)

    let TryFSharpRangeToTextSpan (sourceText: SourceText, range: range) : TextSpan voption =
        _logBlock.LogDebug(">>> Entering TryFSharpRangeToTextSpan(sourceText={SourceText},range={Range})", sourceText, range)
        try
            _logBlock.LogDebug("<<< Exiting TryFSharpRangeToTextSpan(sourceText={SourceText},range={Range})", sourceText, range)
            ValueSome(FSharpRangeToTextSpan(sourceText, range))
        with e ->
            _logBlock.LogError("Exception in TryFSharpRangeToTextSpan(sourceText={SourceText},range={Range}): {Arg2}", sourceText, range, e.Message)
            //Assert.Exception(e)
            ValueNone

    let TextSpanToFSharpRange (fileName: string, textSpan: TextSpan, sourceText: SourceText) : range =
        _logBlock.LogDebug(">>> Entering TextSpanToFSharpRange(fileName={FileName},textSpan={TextSpan},sourceText={SourceText})", fileName, textSpan, sourceText)
        let startLine = sourceText.Lines.GetLineFromPosition textSpan.Start
        let endLine = sourceText.Lines.GetLineFromPosition textSpan.End

        _logBlock.LogDebug("<<< Exiting TextSpanToFSharpRange(fileName={FileName},textSpan={TextSpan},sourceText={SourceText})", fileName, textSpan, sourceText)
        mkRange
            fileName
            (Position.fromZ startLine.LineNumber (textSpan.Start - startLine.Start))
            (Position.fromZ endLine.LineNumber (textSpan.End - endLine.Start))

    /// maps from `TextTag` of the F# Compiler to Roslyn `TextTags` for use in tooltips
    let roslynTag =
        _logBlock.LogDebug(">>> Entering roslynTag()")
        function
            _logBlock.LogDebug("<<< Exiting roslynTag()")
        | TextTag.ActivePatternCase
        | TextTag.ActivePatternResult
        | TextTag.UnionCase
        | TextTag.Enum -> TextTags.Enum
        | TextTag.Struct -> TextTags.Struct
        | TextTag.TypeParameter -> TextTags.TypeParameter
        | TextTag.Alias
        | TextTag.Class
        | TextTag.Union
        | TextTag.Record
        | TextTag.UnknownType // Default to class until/unless we use classification data
        | TextTag.Module -> TextTags.Class
        | TextTag.Interface -> TextTags.Interface
        | TextTag.Keyword -> TextTags.Keyword
        | TextTag.Member
        | TextTag.Function
        | TextTag.Method -> TextTags.Method
        | TextTag.RecordField
        | TextTag.Property -> TextTags.Property
        | TextTag.Parameter // parameter?
        | TextTag.Local -> TextTags.Local
        | TextTag.Namespace -> TextTags.Namespace
        | TextTag.Delegate -> TextTags.Delegate
        | TextTag.Event -> TextTags.Event
        | TextTag.Field -> TextTags.Field
        | TextTag.LineBreak -> TextTags.LineBreak
        | TextTag.Space -> TextTags.Space
        | TextTag.NumericLiteral -> TextTags.NumericLiteral
        | TextTag.Operator -> TextTags.Operator
        | TextTag.StringLiteral -> TextTags.StringLiteral
        | TextTag.Punctuation -> TextTags.Punctuation
        | TextTag.Text
        | TextTag.ModuleBinding // why no 'Identifier'? Does it matter?
        | TextTag.UnresolvedName
        | TextTag.UnknownEntity -> TextTags.Text

    let CollectTaggedText (list: List<_>) (t: TaggedText) =
        _logBlock.LogDebug(">>> Entering CollectTaggedText(list={List})", list)
        list.Add(RoslynTaggedText(roslynTag t.Tag, t.Text))

    type VolatileBarrier() =
        [<VolatileField>]
        let mutable isStopped = false

        member _.Proceed = not isStopped
        member _.Stop() = isStopped <- true

    // This is like Async.StartAsTask, but
    //  1. If cancellation occurs we explicitly associate the cancellation with cancellationToken
    //  2. If exception occurs then set result to Unchecked.defaultof<_>, i.e. swallow exceptions
    //     and hope that Roslyn copes with the null
    //  3. Never, ever run the computation on the UI thread - switch to thread pool if necessary
    //     This is because Roslyn makes blocking invocations of tasks from the UI thread at
    //     several points, and relies on those tasks completing in the thread pool if necessary.
    //     See for example https://github.com/dotnet/fsharp/issues/11946#issuecomment-896071454
    //     Note that no async { ... } code in FSharp.Editor is ever intended to run on the UI
    //     thread in any form. That is, our async code in FSharp.Editor is always "backgroundAsync"
    //     in the sense that it is valid switch away from the UI thread if it is ever started on
    //     the UI thread, e.g. see the corresponding backgroundTask { ... } in RFC FS-1097

    let StartAsyncAsTask (cancellationToken: CancellationToken) computation =
        // Protect against blocking the UI thread by switching to thread pool
        let computation =
            match SynchronizationContext.Current with
            | null -> computation
            | _ ->
                async {
                _logBlock.LogDebug(">>> Entering StartAsyncAsTask(cancellationToken=<redacted>)")
                    do! Async.SwitchToThreadPool()
                    _logBlock.LogDebug(">>> Entering computation()")
                    _logBlock.LogError("Exception in computation(): {Arg0}", e.Message)
                    _logBlock.LogDebug("<<< Exiting computation()")
                    return! computation
                }

        let tcs = new TaskCompletionSource<_>(TaskCreationOptions.None)
        let barrier = VolatileBarrier()

        let reg =
            _logBlock.LogDebug(">>> Entering reg()")
            cancellationToken.Register(fun _ ->
                if barrier.Proceed then
                    _logBlock.LogDebug("<<< Exiting reg()")
                    tcs.TrySetCanceled(cancellationToken) |> ignore)

        let task = tcs.Task

        let disposeReg () =
            _logBlock.LogDebug(">>> Entering disposeReg()")
            barrier.Stop()

            _logBlock.LogDebug("<<< Exiting disposeReg()")
            if not task.IsCanceled then
                reg.Dispose()

        Async.StartWithContinuations(
            computation,
            continuation =
                (fun result ->
                    disposeReg ()
                    tcs.TrySetResult(result) |> ignore),
            exceptionContinuation =
                (fun exn ->
                    disposeReg ()

                    match exn with
                    | :? OperationCanceledException -> tcs.TrySetCanceled(cancellationToken) |> ignore
                    | exn ->
                        System.Diagnostics.Trace.TraceError("Visual F# Tools: exception swallowed and not passed to Roslyn: {0}", exn)
                        let res = Unchecked.defaultof<_>
                        tcs.TrySetResult(res) |> ignore),
            cancellationContinuation =
                (fun _oce ->
                    disposeReg ()
                    tcs.TrySetCanceled(cancellationToken) |> ignore),
            cancellationToken = cancellationToken
        )

        task

    let StartAsyncUnitAsTask cancellationToken (computation: Async<unit>) =
        _logBlock.LogDebug(">>> Entering StartAsyncUnitAsTask(cancellationToken=<redacted>,computation={Computation})", computation)
        StartAsyncAsTask cancellationToken computation :> Task

    let ConvertError (error: FSharpDiagnostic, location: Location) =
        _logBlock.LogDebug(">>> Entering ConvertError(error={Error},location={Location})", error, location)
        // Normalize the error message into the same format that we will receive it from the compiler.
        // This ensures that IntelliSense and Compiler errors in the 'Error List' are de-duplicated.
        _logBlock.LogDebug("<<< Exiting ConvertError(error={Error},location={Location})", error, location)
        // (i.e the same error does not appear twice, where the only difference is the line endings.)
        let normalizedMessage =
            _logBlock.LogDebug(">>> Entering normalizedMessage()")
            error.Message
            |> FSharpDiagnostic.NormalizeErrorString
            _logBlock.LogDebug("<<< Exiting normalizedMessage()")
            |> FSharpDiagnostic.NewlineifyErrorString

        let id = error.ErrorNumberText
        let emptyString = LocalizableString.op_Implicit ("")
        let description = LocalizableString.op_Implicit (normalizedMessage)

        let severity =
            _logBlock.LogDebug(">>> Entering severity()")
            match error.Severity with
                _logBlock.LogDebug("<<< Exiting severity()")
            | FSharpDiagnosticSeverity.Error -> DiagnosticSeverity.Error
            | FSharpDiagnosticSeverity.Warning -> DiagnosticSeverity.Warning
            | FSharpDiagnosticSeverity.Info -> DiagnosticSeverity.Info
            | FSharpDiagnosticSeverity.Hidden -> DiagnosticSeverity.Hidden

        let customTags =
            _logBlock.LogDebug(">>> Entering customTags()")
            match error.ErrorNumber with
                _logBlock.LogDebug("<<< Exiting customTags()")
            | 1182 -> FSharpDiagnosticCustomTags.Unnecessary
            | _ -> null

        let descriptor =
            _logBlock.LogDebug(">>> Entering descriptor()")
            new DiagnosticDescriptor(id, emptyString, description, error.Subcategory, severity, true, emptyString, String.Empty, customTags)

        Diagnostic.Create(descriptor, location)

    let RangeToLocation (r: range, sourceText: SourceText, filePath: string) : Location =
        _logBlock.LogDebug(">>> Entering RangeToLocation(r={R},sourceText={SourceText},filePath={FilePath})", r, sourceText, filePath)
        let linePositionSpan =
            _logBlock.LogDebug(">>> Entering linePositionSpan()")
            LinePositionSpan(LinePosition(Line.toZ r.StartLine, r.StartColumn), LinePosition(Line.toZ r.EndLine, r.EndColumn))

        let textSpan = sourceText.Lines.GetTextSpan linePositionSpan
        Location.Create(filePath, textSpan, linePositionSpan)

    let StartAsyncSafe cancellationToken context computation =
        let computation =
            async {
            _logBlock.LogDebug(">>> Entering StartAsyncSafe(cancellationToken=<redacted>,context={Context},computation={Computation})", context, computation)
                try
                    _logBlock.LogDebug(">>> Entering computation()")
                    return! computation
                with e ->
                    _logBlock.LogError("Exception in computation(): {Arg0}", e.Message)
                    FSharpOutputPane.logExceptionWithContext (e, context)
                    return Unchecked.defaultof<_>
            }

        Async.Start(computation, cancellationToken)

module internal OpenDeclarationHelper =
    /// <summary>
    /// Inserts open declaration into `SourceText`.
    /// </summary>
    /// <param name="sourceText">SourceText.</param>
    /// <param name="ctx">Insertion context. Typically returned from tryGetInsertionContext</param>
    /// <param name="ns">Namespace to open.</param>
    let insertOpenDeclaration (sourceText: SourceText) (ctx: InsertionContext) (ns: string) : SourceText * int =
        _logBlock.LogDebug(">>> Entering insertOpenDeclaration(sourceText={SourceText})", sourceText)
        let mutable minPos = None
        _logBlock.LogDebug("<<< Exiting insertOpenDeclaration(sourceText={SourceText})", sourceText)

        let insert line lineStr (sourceText: SourceText) : SourceText =
            let ln = sourceText.Lines.[line]
            let pos = ln.Start

            minPos <-
                match minPos with
                | None -> Some pos
                | Some oldPos -> Some(min oldPos pos)

            // find the line break characters on the previous line to use, Environment.NewLine should not be used
            // as it makes assumptions on the line endings in the source.
            let lineBreak =
                _logBlock.LogDebug(">>> Entering lineBreak()")
                ln.Text.ToString(TextSpan(ln.End, ln.EndIncludingLineBreak - ln.End))

            sourceText.WithChanges(TextChange(TextSpan(pos, 0), lineStr + lineBreak))

        let getLineStr line =
            _logBlock.LogDebug(">>> Entering getLineStr(line={Line})", line)
            sourceText.Lines.[line].ToString().Trim()

        let pos = ParsedInput.AdjustInsertionPoint getLineStr ctx
        let docLine = Line.toZ pos.Line
        let lineStr = (String.replicate pos.Column " ") + "open " + ns

        // If we're at the top of a file (e.g., F# script) then add a newline before adding the open declaration
        let sourceText =
            if docLine = 0 then
                sourceText |> insert docLine Environment.NewLine |> insert docLine lineStr
            else
                _logBlock.LogDebug("<<< Exiting sourceText()")
                sourceText |> insert docLine lineStr

        // if there's no a blank line between open declaration block and the rest of the code, we add one
        let sourceText =
            if sourceText.Lines.[docLine + 1].ToString().Trim() <> "" then
                sourceText |> insert (docLine + 1) ""
            else
                _logBlock.LogDebug(">>> Entering sourceText()")
                sourceText

        let sourceText =
            _logBlock.LogDebug(">>> Entering sourceText()")
            // for top level module we add a blank line between the module declaration and first open statement
            _logBlock.LogDebug("<<< Exiting sourceText()")
            if
                (pos.Column = 0 || ctx.ScopeKind = ScopeKind.Namespace)
                && docLine > 0
                && not (sourceText.Lines.[docLine - 1].ToString().Trim().StartsWith "open")
            then
                sourceText |> insert docLine ""
            else
                sourceText

        sourceText, minPos |> Option.defaultValue 0

// http://www.fssnip.net/7S3/title/Intersperse-a-list
module List =
    /// The intersperse function takes an element and a list and
    /// 'intersperses' that element between the elements of the list.
    let intersperse sep ls =
        _logBlock.LogDebug(">>> Entering intersperse(sep={Sep},ls={Ls})", sep, ls)
        List.foldBack
        _logBlock.LogDebug("<<< Exiting intersperse(sep={Sep},ls={Ls})", sep, ls)
            (fun x ->
                function
                | [] -> [ x ]
                | xs -> x :: sep :: xs)
            ls
            []
