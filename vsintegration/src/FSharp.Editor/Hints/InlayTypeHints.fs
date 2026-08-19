// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open Microsoft.VisualStudio.FSharp.Editor
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Position
open Hints
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type InlayTypeHints(parseResults: FSharpParseFileResults, symbol: FSharpMemberOrFunctionOrValue) =

    let getHintParts (symbol: FSharpMemberOrFunctionOrValue) (symbolUse: FSharpSymbolUse) =
        _logBlock.LogDebug(">>> Entering getHintParts(symbol={Symbol})", symbol)

        match symbol.GetReturnTypeRichText symbolUse.DisplayContext with
        | Some typeInfo ->
            let colon = TaggedText(TextTag.Text, ": ")
            _logBlock.LogDebug("getHintParts(symbol={Symbol}): colon → {Colon}", symbol, colon)
            _logBlock.LogDebug("<<< Exiting getHintParts(symbol={Symbol})", symbol)
            colon :: (typeInfo.Parts |> Array.toList)

        // not sure when this can happen
        | None -> []

    let getTooltip _ =
        cancellableTask {
            // Done this way because I am not sure if we want to show full-blown types everywhere,
            // e.g. Microsoft.FSharp.Core.string instead of string.
            // On the other hand, for user types this could be useful.
            // Then there should be some smarter algorithm here.
            _logBlock.LogDebug(">>> Entering getTooltip()")
            let text =
                _logBlock.LogDebug(">>> Entering text()")
                if symbol.FullType.HasTypeDefinition then
                    _logBlock.LogDebug("<<< Exiting text()")
                    let typeAsString = symbol.FullType.TypeDefinition.ToString()
                    _logBlock.LogDebug("text(): typeAsString → {TypeAsString}", typeAsString)
                    $"type {typeAsString}"
                else
                    // already includes the word "type"
                    symbol.FullType.ToString()

            _logBlock.LogDebug("<<< Exiting getTooltip()")
            return [ TaggedText(TextTag.Text, text) ]
        }

    let getHint symbol (symbolUse: FSharpSymbolUse) =
        _logBlock.LogDebug(">>> Entering getHint(symbol={Symbol},symbolUse={SymbolUse})", symbol, symbolUse)
        {
            Kind = HintKind.TypeHint
            Range = symbolUse.Range.EndRange
            Parts = getHintParts symbol symbolUse
            _logBlock.LogDebug("getHint(symbol={Symbol},symbolUse={SymbolUse}): Parts → {Parts}", symbol, symbolUse, Parts)
            _logBlock.LogDebug("getHint(symbol={Symbol},symbolUse={SymbolUse}): Range → {Range}", symbol, symbolUse, Range)
            _logBlock.LogDebug("getHint(symbol={Symbol},symbolUse={SymbolUse}): Kind → {Kind}", symbol, symbolUse, Kind)
            _logBlock.LogDebug("getHint(symbol={Symbol},symbolUse={SymbolUse}): GetTooltip → {GetTooltip}", symbol, symbolUse, GetTooltip)
            _logBlock.LogDebug("<<< Exiting getHint(symbol={Symbol},symbolUse={SymbolUse})", symbol, symbolUse)
            GetTooltip = getTooltip
        }

    let isSolved (symbol: FSharpMemberOrFunctionOrValue) =
        if symbol.GenericParameters.Count > 0 then
            _logBlock.LogDebug(">>> Entering isSolved(symbol={Symbol})", symbol)
            _logBlock.LogDebug("<<< Exiting isSolved(symbol={Symbol})", symbol)
            symbol.GenericParameters |> Seq.forall (fun p -> p.IsSolveAtCompileTime)

        elif symbol.FullType.IsGenericParameter then
            symbol.FullType.GenericParameter.DisplayNameCore <> "?"

        else
            true

    let isValidForHint (symbolUse: FSharpSymbolUse) =
        _logBlock.LogDebug(">>> Entering isValidForHint(symbolUse={SymbolUse})", symbolUse)

        let isOptionalParameter =
            _logBlock.LogDebug(">>> Entering isOptionalParameter()")
            symbolUse.IsFromDefinition
            && symbol.FullType.IsAbbreviation
            _logBlock.LogDebug("<<< Exiting isOptionalParameter()")
            && symbol.FullType.TypeDefinition.DisplayName = "option"

        let adjustedRangeStart =
            _logBlock.LogDebug(">>> Entering adjustedRangeStart()")
            if isOptionalParameter then
                _logBlock.LogDebug("<<< Exiting adjustedRangeStart()")
                // we need the position to start at the '?' symbol
                mkPos symbolUse.Range.StartLine (symbolUse.Range.StartColumn - 1)
            else
                symbolUse.Range.Start

        let isNotAnnotatedManually =
            _logBlock.LogDebug(">>> Entering isNotAnnotatedManually()")
            not (parseResults.IsTypeAnnotationGivenAtPosition adjustedRangeStart)

        let isNotAfterDot = symbolUse.IsFromDefinition && not symbol.IsMemberThisValue

        let isNotTypeAlias = not symbol.IsConstructorThisValue

        symbol.IsValue // we'll be adding other stuff gradually here
        && isSolved symbol
        && isNotAnnotatedManually
        && isNotAfterDot
        && isNotTypeAlias

    member _.GetHints symbolUse =
        _logBlock.LogDebug(">>> Entering GetHints(symbolUse={SymbolUse})", symbolUse)
        [
            if isValidForHint symbolUse then
                getHint symbol symbolUse
        _logBlock.LogDebug("<<< Exiting GetHints(symbolUse={SymbolUse})", symbolUse)
        ]
