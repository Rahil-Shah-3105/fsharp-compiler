// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open System

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.Text
open Microsoft.VisualStudio.FSharp.Editor
open FSharp.Compiler.Symbols
open Hints
open CancellableTasks
open Microsoft.VisualStudio.FSharp.Editor.Telemetry

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module HintService =

    let semanticClassificationCache =
        _logBlock.LogDebug(">>> Entering semanticClassificationCache()")
        new DocumentCache<NativeHint list>("fsharp-hints-cache")

    let private getHints sourceText parseResults hintKinds symbolUses (symbol: FSharpSymbol) =
        _logBlock.LogDebug(">>> Entering getHints(sourceText={SourceText},parseResults={ParseResults},hintKinds={HintKinds},symbolUses={SymbolUses},symbol={Symbol})", sourceText, parseResults, hintKinds, symbolUses, symbol)

        let getHintsPerKind hintKind =
            _logBlock.LogDebug(">>> Entering getHintsPerKind(hintKind={HintKind})", hintKind)
            match hintKind, symbol with
                _logBlock.LogDebug("<<< Exiting getHintsPerKind(hintKind={HintKind})", hintKind)
            | HintKind.TypeHint, (:? FSharpMemberOrFunctionOrValue as symbol) ->
                symbolUses |> Seq.collect (InlayTypeHints(parseResults, symbol)).GetHints
            | HintKind.ReturnTypeHint, (:? FSharpMemberOrFunctionOrValue as symbol) ->
                symbolUses |> Seq.collect (InlayReturnTypeHints(parseResults, symbol).GetHints)
            | HintKind.ParameterNameHint, (:? FSharpMemberOrFunctionOrValue as symbol) ->
                symbolUses
                |> Seq.collect (InlayParameterNameHints(parseResults).GetHintsForMemberOrFunctionOrValue sourceText symbol)
            | HintKind.ParameterNameHint, (:? FSharpUnionCase as symbol) ->
                symbolUses
                |> Seq.collect (InlayParameterNameHints(parseResults).GetHintsForUnionCase sourceText symbol)
            | _ -> []

        hintKinds |> Set.toList |> List.map getHintsPerKind

    let private getHintsForSymbol (sourceText: SourceText) parseResults hintKinds (symbol, symbolUses) =
        let hints = getHints sourceText parseResults hintKinds symbolUses symbol
        _logBlock.LogDebug(">>> Entering getHintsForSymbol(sourceText={SourceText},symbolUses={SymbolUses})", sourceText, symbolUses)
        _logBlock.LogDebug("<<< Exiting getHintsForSymbol(sourceText={SourceText},symbolUses={SymbolUses})", sourceText, symbolUses)
        Seq.concat hints

    let getHintsForDocument (sourceText: SourceText) (document: Document) hintKinds (textSpan: TextSpan) userOpName =
        cancellableTask {
            if isSignatureFile document.FilePath then
        _logBlock.LogDebug(">>> Entering getHintsForDocument(sourceText={SourceText})", sourceText)
                return List.empty
            else
                _logBlock.LogDebug("<<< Exiting getHintsForDocument(sourceText={SourceText})", sourceText)
                let hintKindsSerialized = hintKinds |> Set.map Hints.serialize |> String.concat ","

                match! semanticClassificationCache.TryGetValueAsync document with
                | ValueSome nativeHints ->
                    do
                        TelemetryReporter.ReportSingleEvent(
                            TelemetryEvents.Hints,
                            [| ("hints.kinds", hintKindsSerialized); ("cacheHit", true) |]
                        )

                    return nativeHints
                | ValueNone ->
                    do
                        TelemetryReporter.ReportSingleEvent(
                            TelemetryEvents.Hints,
                            [| ("hints.kinds", hintKindsSerialized); ("cacheHit", false) |]
                        )

                    let! cancellationToken = CancellableTask.getCancellationToken ()
                    let! parseResults, checkResults = document.GetFSharpParseAndCheckResultsAsync userOpName

                    let nativeHints =
                        _logBlock.LogDebug(">>> Entering nativeHints()")
                        checkResults.GetAllUsesOfAllSymbolsInFile cancellationToken
                        |> Seq.groupBy (fun symbolUse -> symbolUse.Symbol)
                        |> Seq.collect (getHintsForSymbol sourceText parseResults hintKinds)
                        _logBlock.LogDebug("<<< Exiting nativeHints()")
                        |> Seq.toList

                    do! semanticClassificationCache.SetAsync(document, nativeHints)

                    return nativeHints
        }
        |> CancellableTask.map (
            List.filter (fun hint ->
                let hintSpan = RoslynHelpers.FSharpRangeToTextSpan(sourceText, hint.Range)
                textSpan.IntersectsWith hintSpan)
        )
