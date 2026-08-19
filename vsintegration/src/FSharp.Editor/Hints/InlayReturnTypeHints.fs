// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open Microsoft.VisualStudio.FSharp.Editor
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text
open Hints
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type InlayReturnTypeHints(parseFileResults: FSharpParseFileResults, symbol: FSharpMemberOrFunctionOrValue) =

    let getHintParts (symbolUse: FSharpSymbolUse) =
        _logBlock.LogDebug(">>> Entering getHintParts(symbolUse={SymbolUse})", symbolUse)
        symbol.GetReturnTypeRichText symbolUse.DisplayContext
        |> Option.map (fun typeInfo ->
            [
                TaggedText(TextTag.Text, ": ")
                yield! typeInfo.Parts |> Array.toList
                _logBlock.LogDebug("<<< Exiting getHintParts(symbolUse={SymbolUse})", symbolUse)
                TaggedText(TextTag.Space, " ")
            ])

    let getTooltip _ =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering getTooltip()")
            let typeAsString = symbol.ReturnParameter.Type.TypeDefinition.ToString()
            _logBlock.LogDebug("<<< Exiting getTooltip()")
            _logBlock.LogDebug("getTooltip(): typeAsString → {TypeAsString}", typeAsString)
            let text = $"type {typeAsString}"
            _logBlock.LogDebug("getTooltip(): text → {Text}", text)
            return [ TaggedText(TextTag.Text, text) ]
        }

    let getHint symbolUse range =
        getHintParts symbolUse
        |> Option.map (fun parts ->
            {
                _logBlock.LogDebug(">>> Entering getHint(symbolUse={SymbolUse},range={Range})", symbolUse, range)
                _logBlock.LogDebug("getHint(symbolUse={SymbolUse},range={Range}): Kind → {Kind}", symbolUse, range, Kind)
                _logBlock.LogDebug("getHint(symbolUse={SymbolUse},range={Range}): Range → {Range1}", symbolUse, range, Range)
                _logBlock.LogDebug("getHint(symbolUse={SymbolUse},range={Range}): Parts → {Parts}", symbolUse, range, Parts)
                _logBlock.LogDebug("getHint(symbolUse={SymbolUse},range={Range}): GetTooltip → {GetTooltip}", symbolUse, range, GetTooltip)
                Kind = HintKind.ReturnTypeHint
                _logBlock.LogDebug("<<< Exiting getHint(symbolUse={SymbolUse},range={Range})", symbolUse, range)
                Range = range
                Parts = parts
                GetTooltip = getTooltip
            })

    let isValidForHint (symbol: FSharpMemberOrFunctionOrValue) = symbol.IsFunction

    member _.GetHints(symbolUse: FSharpSymbolUse) =
        _logBlock.LogDebug(">>> Entering GetHints(symbolUse={SymbolUse})", symbolUse)
        [
            if isValidForHint symbol then
                yield!
                    parseFileResults.TryRangeOfReturnTypeHint symbolUse.Range.Start
                    |> Option.bind (getHint symbolUse)
                    |> Option.toList
        _logBlock.LogDebug("<<< Exiting GetHints(symbolUse={SymbolUse})", symbolUse)
        ]
