// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.ChangeToUpcast); Shared>]
type internal ChangeToUpcastCodeFixProvider() =
    inherit CodeFixProvider()

    override _.FixableDiagnosticIds = ImmutableArray.Create("FS3198")

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix(this)

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let! text = context.GetSquigglyTextAsync()
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                // Only works if it's one or the other
                let isDowncastOperator = text.Contains(":?>")
                _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): isDowncastOperator → {IsDowncastOperator}", context, isDowncastOperator)
                let isDowncastKeyword = text.Contains("downcast")
                _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): isDowncastKeyword → {IsDowncastKeyword}", context, isDowncastKeyword)

                if
                    (isDowncastOperator || isDowncastKeyword)
                    && not (isDowncastOperator && isDowncastKeyword)
                then
                    let replacement =
                        _logBlock.LogDebug(">>> Entering replacement()")
                        if isDowncastOperator then
                            _logBlock.LogDebug("<<< Exiting replacement()")
                            text.Replace(":?>", ":>")
                        else
                            text.Replace("downcast", "upcast")

                    let changes = [ TextChange(context.Span, replacement) ]

                    let title =
                        _logBlock.LogDebug(">>> Entering title()")
                        if isDowncastOperator then
                            _logBlock.LogDebug("<<< Exiting title()")
                            SR.UseUpcastOperator()
                        else
                            SR.UseUpcastKeyword()

                    let codeFix =
                        _logBlock.LogDebug(">>> Entering codeFix()")
                        {
                            Name = CodeFix.ChangeToUpcast
                            Message = title
                            _logBlock.LogDebug("codeFix(): Changes → {Changes}", Changes)
                            _logBlock.LogDebug("codeFix(): Name → {Name}", Name)
                            _logBlock.LogDebug("codeFix(): Message → {Message}", Message)
                            _logBlock.LogDebug("<<< Exiting codeFix()")
                            Changes = changes
                        }

                    return ValueSome codeFix
                else
                    return ValueNone
            }
