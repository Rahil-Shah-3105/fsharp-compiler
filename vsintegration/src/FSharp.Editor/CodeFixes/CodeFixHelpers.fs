// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Collections.Immutable
open System.Diagnostics

open Microsoft
open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes
open Microsoft.CodeAnalysis.CodeActions
open Microsoft.VisualStudio.FSharp.Editor.Telemetry

open FSharp.Compiler.Symbols
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module internal UnusedCodeFixHelper =
    let getUnusedSymbol textSpan (document: Document) (sourceText: SourceText) codeFixName =
        let ident = sourceText.ToString textSpan

        // Prefixing operators and backticked identifiers does not make sense.
        // We have to use the additional check for backticks
        if PrettyNaming.IsIdentifierName ident then
            cancellableTask {
            _logBlock.LogDebug(">>> Entering getUnusedSymbol(textSpan={TextSpan},document={Document},sourceText={SourceText})", textSpan, document, sourceText)
                let! lexerSymbol =
                    _logBlock.LogDebug("<<< Exiting getUnusedSymbol(textSpan={TextSpan},document={Document},sourceText={SourceText})", textSpan, document, sourceText)
                    document.TryFindFSharpLexerSymbolAsync(textSpan.Start, SymbolLookupKind.Greedy, false, false, CodeFix.RenameUnusedValue)

                let m = RoslynHelpers.TextSpanToFSharpRange(document.FilePath, textSpan, sourceText)
                _logBlock.LogDebug("getUnusedSymbol(textSpan={TextSpan},document={Document},sourceText={SourceText}): m → {M}", textSpan, document, sourceText, m)

                let lineText = (sourceText.Lines.GetLineFromPosition textSpan.Start).ToString()
                _logBlock.LogDebug("getUnusedSymbol(textSpan={TextSpan},document={Document},sourceText={SourceText}): lineText → {LineText}", textSpan, document, sourceText, lineText)

                let! _, checkResults = document.GetFSharpParseAndCheckResultsAsync codeFixName

                return
                    lexerSymbol
                    |> Option.bind (fun symbol ->
                        checkResults.GetSymbolUseAtLocation(m.StartLine, m.EndColumn, lineText, symbol.FullIsland))
                    |> ValueOption.ofOption
                    |> ValueOption.bind (fun symbolUse ->
                        match symbolUse.Symbol with
                        | :? FSharpMemberOrFunctionOrValue as func when func.IsValue -> ValueSome symbolUse.Symbol
                        | _ ->
                          _logBlock.LogError("Exception in getUnusedSymbol(textSpan={TextSpan},document={Document},sourceText={SourceText}): {Arg3}", textSpan, document, sourceText, _.Message)
                          ValueNone)
            }
        else
            CancellableTask.singleton ValueNone

[<RequireQualifiedAccess>]
module internal CodeFixHelpers =
    let reportCodeFixTelemetry
        (diagnostics: ImmutableArray<Diagnostic>)
        (doc: Document)
        (staticName: string)
        (additionalProps: (string * obj) array)
        =
        let ids =
            _logBlock.LogDebug(">>> Entering ids()")
            diagnostics |> Seq.map (fun d -> d.Id) |> Seq.distinct |> String.concat ","

        let defaultProps: (string * obj) array =
            _logBlock.LogDebug(">>> Entering defaultProps(string={String})", string)
            [|
                "name", staticName
                "ids", ids
                "context.document.project.id", doc.Project.Id.Id.ToString()
                "context.document.id", doc.Id.Id.ToString()
                _logBlock.LogDebug("<<< Exiting defaultProps(string={String})", string)
                "context.diagnostics.count", diagnostics.Length
            |]

        let props: (string * obj) array = Array.concat [ additionalProps; defaultProps ]

        TelemetryReporter.ReportSingleEvent(TelemetryEvents.CodefixActivated, props)

    let createTextChangeCodeFix (codeFix: FSharpCodeFix, context: CodeFixContext) =
        CodeAction.Create(
            codeFix.Message,
            (fun cancellationToken ->
                cancellableTask {
                    _logBlock.LogDebug(">>> Entering createTextChangeCodeFix(codeFix={CodeFix},context={Context})", codeFix, context)
                    let! sourceText = context.Document.GetTextAsync cancellationToken
                    _logBlock.LogDebug("<<< Exiting createTextChangeCodeFix(codeFix={CodeFix},context={Context})", codeFix, context)
                    let doc = context.Document.WithText(sourceText.WithChanges(codeFix.Changes))
                    _logBlock.LogDebug("createTextChangeCodeFix(codeFix={CodeFix},context={Context}): doc → {Doc}", codeFix, context, doc)
                    reportCodeFixTelemetry context.Diagnostics context.Document codeFix.Name [||]
                    return doc
                }
                |> CancellableTask.start cancellationToken)
        )

[<AutoOpen>]
module internal CodeFixExtensions =
    type CodeFixContext with

        member ctx.RegisterFsharpFix(codeFix: IFSharpCodeFixProvider) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering RegisterFsharpFix(codeFix={CodeFix})", codeFix)
                match! codeFix.GetCodeFixIfAppliesAsync ctx with
                    _logBlock.LogDebug("<<< Exiting RegisterFsharpFix(codeFix={CodeFix})", codeFix)
                | ValueSome codeFix ->
                    let codeAction = CodeFixHelpers.createTextChangeCodeFix (codeFix, ctx)
                    _logBlock.LogDebug("RegisterFsharpFix(codeFix={CodeFix}): codeAction → {CodeAction}", codeFix, codeAction)
                    ctx.RegisterCodeFix(codeAction, ctx.Diagnostics)
                | ValueNone -> ()
            }
            |> CancellableTask.startAsTask ctx.CancellationToken

        member ctx.RegisterFsharpFixes(codeFix: IFSharpMultiCodeFixProvider) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering RegisterFsharpFixes(codeFix={CodeFix})", codeFix)
                let! codeFixes = codeFix.GetCodeFixesAsync ctx
                _logBlock.LogDebug("<<< Exiting RegisterFsharpFixes(codeFix={CodeFix})", codeFix)

                for codeFix in codeFixes do
                    let codeAction = CodeFixHelpers.createTextChangeCodeFix (codeFix, ctx)
                    _logBlock.LogDebug("RegisterFsharpFixes(codeFix={CodeFix}): codeAction → {CodeAction}", codeFix, codeAction)
                    ctx.RegisterCodeFix(codeAction, ctx.Diagnostics)
            }
            |> CancellableTask.startAsTask ctx.CancellationToken

        member ctx.GetSourceTextAsync() =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetSourceTextAsync()")
                let! cancellationToken = CancellableTask.getCancellationToken ()
                return! ctx.Document.GetTextAsync cancellationToken
            }

        member ctx.GetSquigglyTextAsync() =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetSquigglyTextAsync()")
                let! sourceText = ctx.GetSourceTextAsync()
                return sourceText.GetSubText(ctx.Span).ToString()
            }

        member ctx.GetErrorRangeAsync() =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetErrorRangeAsync()")
                let! sourceText = ctx.GetSourceTextAsync()
                return RoslynHelpers.TextSpanToFSharpRange(ctx.Document.FilePath, ctx.Span, sourceText)
            }

        member ctx.GetLineNumberAndText position =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetLineNumberAndText(position={Position})", position)
                let! sourceText = ctx.GetSourceTextAsync()
                _logBlock.LogDebug("<<< Exiting GetLineNumberAndText(position={Position})", position)
                let textLine = sourceText.Lines.GetLineFromPosition position
                let textLinePos = sourceText.Lines.GetLinePosition position
                let fcsTextLineNumber = Line.fromZ textLinePos.Line
                return fcsTextLineNumber, textLine.ToString()
            }

// This cannot be an extension on the code fix context
// because the underlying GetFixAllProvider method doesn't take the context in.

[<AutoOpen>]
module IFSharpCodeFixProviderExtensions =
    // Cache this no-op delegate.
    let private registerCodeFix =
        Action<CodeActions.CodeAction, ImmutableArray<Diagnostic>>(fun _ _ -> ())

    type IFSharpCodeFixProvider with

        member private provider.FixAllAsync (fixAllCtx: FixAllContext) (doc: Document) (allDiagnostics: ImmutableArray<Diagnostic>) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering registerCodeFix()")
                let sw = Stopwatch.StartNew()
                _logBlock.LogDebug(">>> Entering private(fixAllCtx={FixAllCtx},doc={Doc},allDiagnostics={AllDiagnostics})", fixAllCtx, doc, allDiagnostics)

                let! token = CancellableTask.getCancellationToken ()
                let! sourceText = doc.GetTextAsync token

                let! codeFixOpts =
                    allDiagnostics
                    // The distinction is to avoid collisions of compiler and analyzer diags.
                    // See: https://github.com/dotnet/fsharp/issues/15620
                    // TODO: this crops the diags on a very high level,
                    // a proper fix is needed.
                    |> Seq.distinctBy (fun d -> d.Id, d.Location)
                    |> Seq.map (fun diag ->
                        let context = CodeFixContext(doc, diag, registerCodeFix, token)
                        provider.GetCodeFixIfAppliesAsync context)
                    _logBlock.LogDebug("private(fixAllCtx={FixAllCtx},doc={Doc},allDiagnostics={AllDiagnostics}): context → {Context}", fixAllCtx, doc, allDiagnostics, context)
                    |> CancellableTask.whenAll

                let codeFixes = codeFixOpts |> Seq.map ValueOption.toOption |> Seq.choose id
                let changes = codeFixes |> Seq.collect (fun codeFix -> codeFix.Changes)
                _logBlock.LogDebug("private(fixAllCtx={FixAllCtx},doc={Doc},allDiagnostics={AllDiagnostics}): changes → {Changes}", fixAllCtx, doc, allDiagnostics, changes)
                let updatedDoc = doc.WithText(sourceText.WithChanges changes)
                _logBlock.LogDebug("private(fixAllCtx={FixAllCtx},doc={Doc},allDiagnostics={AllDiagnostics}): updatedDoc → {UpdatedDoc}", fixAllCtx, doc, allDiagnostics, updatedDoc)

                let name =
                    _logBlock.LogDebug(">>> Entering name()")
                    codeFixes
                    |> Seq.tryHead
                    |> Option.map (fun fix -> fix.Name)
                    // Now, I cannot see this happening.
                    // How could a bulk code fix get activated for zero changes?
                    // But since that's for telemetry purposes,
                    _logBlock.LogDebug("<<< Exiting name()")
                    // let's be on the safe side.
                    |> Option.defaultValue "UnknownCodeFix"

                CodeFixHelpers.reportCodeFixTelemetry
                    allDiagnostics
                    updatedDoc
                    name
                    [| "scope", fixAllCtx.Scope.ToString(); "elapsedMs", sw.ElapsedMilliseconds |]

                _logBlock.LogDebug("<<< Exiting private(fixAllCtx={FixAllCtx},doc={Doc},allDiagnostics={AllDiagnostics})", fixAllCtx, doc, allDiagnostics)
                return updatedDoc
            }

        member provider.RegisterFsharpFixAll() =
            _logBlock.LogDebug(">>> Entering RegisterFsharpFixAll()")
            FixAllProvider.Create(fun fixAllCtx doc allDiagnostics ->
                provider.FixAllAsync fixAllCtx doc allDiagnostics
                _logBlock.LogDebug("<<< Exiting RegisterFsharpFixAll()")
            _logBlock.LogDebug("<<< Exiting RegisterFsharpFixAll(filter={Filter})", filter)
                |> CancellableTask.start fixAllCtx.CancellationToken)

        member provider.RegisterFsharpFixAll filter =
            FixAllProvider.Create(fun fixAllCtx doc allDiagnostics ->
                let filteredDiagnostics = filter allDiagnostics

                provider.FixAllAsync fixAllCtx doc filteredDiagnostics
                |> CancellableTask.start fixAllCtx.CancellationToken)
