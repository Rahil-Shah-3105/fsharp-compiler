// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open System.Collections.Immutable
open System.Threading
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.InlineHints
open Microsoft.VisualStudio.FSharp.Editor
open Microsoft.CodeAnalysis
open FSharp.Compiler.Text
open Hints
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module NativeToRoslynHintConverter =

    let rangeToSpan range sourceText =
        _logBlock.LogDebug(">>> Entering rangeToSpan(range={Range},sourceText={SourceText})", range, sourceText)
        let symbolSpan = RoslynHelpers.FSharpRangeToTextSpan(sourceText, range)
        let overshadowLength = 0 // anything >0 means overlaying the code
        _logBlock.LogDebug("<<< Exiting rangeToSpan(range={Range},sourceText={SourceText})", range, sourceText)
        _logBlock.LogDebug("rangeToSpan(range={Range},sourceText={SourceText}): symbolSpan → {SymbolSpan}", range, sourceText, symbolSpan)
        TextSpan(symbolSpan.End, overshadowLength)

    let nativeToRoslynText (taggedText: TaggedText) =
        _logBlock.LogDebug(">>> Entering nativeToRoslynText(taggedText={TaggedText})", taggedText)
        let tag = RoslynHelpers.roslynTag taggedText.Tag
        let text = taggedText.Text
        _logBlock.LogDebug("<<< Exiting nativeToRoslynText(taggedText={TaggedText})", taggedText)
        RoslynTaggedText(tag, text)

    let convert sourceText hint =

        let getDescriptionAsync (doc: Document) (ct: CancellationToken) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering convert(sourceText={SourceText},hint={Hint})", sourceText, hint)
                let! taggedText = hint.GetTooltip doc
                _logBlock.LogDebug(">>> Entering getDescriptionAsync(doc={Doc})", doc)
                _logBlock.LogDebug("<<< Exiting getDescriptionAsync(doc={Doc})", doc)
                return taggedText |> List.map nativeToRoslynText |> ImmutableArray.CreateRange
            }
            |> CancellableTask.start ct

        let span = rangeToSpan hint.Range sourceText
        let displayParts = hint.Parts |> Seq.map nativeToRoslynText

        FSharpInlineHint(span, displayParts.ToImmutableArray(), getDescriptionAsync)
