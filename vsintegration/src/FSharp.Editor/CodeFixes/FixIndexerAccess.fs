// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open FSharp.Compiler.Diagnostics

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.RemoveIndexerDotBeforeBracket); Shared>]
type internal RemoveDotFromIndexerAccessOptInCodeFixProvider() =
    inherit CodeFixProvider()

    static let title =
        CompilerDiagnostics.GetErrorMessage FSharpDiagnosticKind.RemoveIndexerDot

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS3366"

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    override this.GetFixAllProvider() = this.RegisterFsharpFixAll()

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            CancellableTask.singleton (
                ValueSome
                    {
                    _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                    _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): Name → {Name}", context, Name)
                    _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): Message → {Message}", context, Message)
                    _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): Changes → {Changes}", context, Changes)
                        Name = CodeFix.RemoveIndexerDotBeforeBracket
                        _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)
                        Message = title
                        Changes = [ TextChange(context.Span, "") ]
                    }
            )
