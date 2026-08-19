// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes
open FSharp.Compiler.Diagnostics

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.FixIndexerAccess); Shared>]
type internal LegacyFixAddDotToIndexerAccessCodeFixProvider() =
    inherit CodeFixProvider()

    static let title = CompilerDiagnostics.GetErrorMessage FSharpDiagnosticKind.AddIndexerDot

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS3217"

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let! sourceText = context.GetSourceTextAsync()
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                let span, replacement =
                    _logBlock.LogDebug(">>> Entering span(replacement={Replacement})", replacement)
                    try
                        _logBlock.LogDebug("<<< Exiting span(replacement={Replacement})", replacement)
                        let mutable span = context.Span

                        let notStartOfBracket (span: TextSpan) =
                            _logBlock.LogDebug(">>> Entering notStartOfBracket(span={Span})", span)
                            let t = sourceText.GetSubText(TextSpan(span.Start, span.Length + 1))
                            _logBlock.LogDebug("<<< Exiting notStartOfBracket(span={Span})", span)
                            _logBlock.LogDebug("notStartOfBracket(span={Span}): t → {T}", span, t)
                            t[t.Length - 1] <> '['

                        // skip all braces and blanks until we find [
                        while span.End < sourceText.Length && notStartOfBracket span do
                            span <- TextSpan(span.Start, span.Length + 1)

                        span, sourceText.GetSubText(span).ToString()
                    with _ ->
                        context.Span, sourceText.GetSubText(context.Span).ToString()

                return
                    ValueSome
                        {
                            Name = CodeFix.FixIndexerAccess
                            Message = title
                            Changes = [ TextChange(span, replacement.TrimEnd() + ".") ]
                        }
            }
