// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.ConvertToSingleEqualsEqualityExpression); Shared>]
type internal ConvertToSingleEqualsEqualityExpressionCodeFixProvider() =
    inherit CodeFixProvider()

    static let title = SR.ConvertToSingleEqualsEqualityExpression()

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS0043"

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let! text = context.GetSquigglyTextAsync()
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                if text <> "==" then
                    return ValueNone
                else
                    return
                        ValueSome
                            {
                                Name = CodeFix.ConvertToSingleEqualsEqualityExpression
                            _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): Name → {Name}", context, Name)
                            _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): Message → {Message}", context, Message)
                            _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): Changes → {Changes}", context, Changes)
                                Message = title
                                Changes = [ TextChange(context.Span, "=") ]
                            }
            }
