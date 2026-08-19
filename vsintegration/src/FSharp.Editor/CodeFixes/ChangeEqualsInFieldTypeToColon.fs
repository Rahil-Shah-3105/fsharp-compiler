// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Collections.Immutable
open System.Threading.Tasks

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open FSharp.Compiler.Text

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.ChangeEqualsInFieldTypeToColon)>]
type internal ChangeEqualsInFieldTypeToColonCodeFixProvider() =
    inherit CodeFixProvider()

    static let errorMessage = SR.UnexpectedEqualsInFieldExpectedColon()

    let isInRecord (document: Document) (range: range) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering isInRecord(document={Document})", document)
            let! parseResults = document.GetFSharpParseResultsAsync(nameof ChangeEqualsInFieldTypeToColonCodeFixProvider)
            _logBlock.LogDebug("<<< Exiting isInRecord(document={Document})", document)

            return parseResults.IsPositionWithinRecordDefinition(range.Start)
        }

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS0010"

    override this.RegisterCodeFixesAsync context =
        // This is a performance shortcut.
        // Since FS0010 fires all too often, we're just stopping any processing if it's a different error message.
        // The code fix logic itself still has this logic and implements it more reliably.
        if context.Diagnostics |> Seq.exists (fun d -> d.GetMessage() = errorMessage) then
            context.RegisterFsharpFix this
        else
            Task.CompletedTask

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let! spanText = context.GetSquigglyTextAsync()
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                if spanText <> "=" then
                    return ValueNone

                else
                    let! errorRange = context.GetErrorRangeAsync()
                    let! isInRecord = errorRange |> isInRecord context.Document

                    if not isInRecord then
                        return ValueNone

                    else
                        let codeFix =
                            _logBlock.LogDebug(">>> Entering codeFix()")
                            {
                                Name = CodeFix.ChangeEqualsInFieldTypeToColon
                                Message = SR.ChangeEqualsInFieldTypeToColon()
                                _logBlock.LogDebug("codeFix(): Message → {Message}", Message)
                                _logBlock.LogDebug("codeFix(): Changes → {Changes}", Changes)
                                _logBlock.LogDebug("codeFix(): Name → {Name}", Name)
                                _logBlock.LogDebug("<<< Exiting codeFix()")
                                Changes = [ TextChange(TextSpan(context.Span.Start, context.Span.Length), ":") ]
                            }

                        return (ValueSome codeFix)
            }
