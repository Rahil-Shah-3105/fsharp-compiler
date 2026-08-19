// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open System.Collections.Immutable
open System.ComponentModel.Composition
open System.Threading.Tasks
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.InlineHints
open Microsoft.VisualStudio.FSharp.Editor
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
// So the Roslyn interface is called IFSharpInlineHintsService
// but our implementation is called just HintsService.
// That's because we'll likely use this API for things other than inlay hints,
// e.g. signature hints above the line, pipeline hints on the side and so on.

[<Export(typeof<IFSharpInlineHintsService2>)>]
type internal FSharpInlayHintsService [<ImportingConstructor>] (settings: EditorOptions) =

    static let userOpName = "Hints"

    interface IFSharpInlineHintsService2 with
        member _.GetInlineHintsAsync(document, textSpan, displayAllOverride, cancellationToken) =
            _logBlock.LogDebug(">>> Entering GetInlineHintsAsync(document={Document},textSpan={TextSpan},displayAllOverride={DisplayAllOverride},cancellationToken=<redacted>)", document, textSpan, displayAllOverride)
            let hintKinds =
                _logBlock.LogDebug(">>> Entering hintKinds()")
                if displayAllOverride then
                    _logBlock.LogDebug("<<< Exiting hintKinds()")
                    Hints.allHintKinds
                else
                    OptionParser.getHintKinds settings.Advanced

            if hintKinds.IsEmpty then
                Task.FromResult ImmutableArray.Empty
            else
                cancellableTask {
                    let! cancellationToken = CancellableTask.getCancellationToken ()

                    let! sourceText = document.GetTextAsync cancellationToken
                    let! nativeHints = HintService.getHintsForDocument sourceText document hintKinds textSpan userOpName

                    let roslynHints =
                        _logBlock.LogDebug(">>> Entering roslynHints()")
                        nativeHints
                        |> Seq.map (NativeToRoslynHintConverter.convert sourceText)
                        _logBlock.LogDebug("<<< Exiting roslynHints()")
                        |> ImmutableArray.CreateRange

                    return roslynHints
                }
                |> CancellableTask.start cancellationToken
