// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.ChangePrefixNegationToInfixSubtraction); Shared>]
type internal ChangePrefixNegationToInfixSubtractionCodeFixProvider() =
    inherit CodeFixProvider()

    static let title = SR.ChangePrefixNegationToInfixSubtraction()

    static let rec findNextNonWhitespacePos (sourceText: SourceText) pos =
        if pos < sourceText.Length - 1 then
            if Char.IsWhiteSpace sourceText[pos] then
                findNextNonWhitespacePos sourceText (pos + 1)
            else
                ValueSome pos
        else
            ValueNone

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS0003"

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let! sourceText = context.GetSourceTextAsync()
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                // in a line like "... x  -1 ...",
                // squiggly goes for "x", not for "-", hence we search for "-"
                let fix =
                    findNextNonWhitespacePos sourceText (context.Span.End + 1)
                    |> ValueOption.filter (fun pos -> sourceText[pos] = '-')
                    |> ValueOption.map (fun pos ->
                        {
                            _logBlock.LogDebug(">>> Entering fix()")
                            _logBlock.LogDebug("fix(): Name → {Name}", Name)
                            _logBlock.LogDebug("fix(): Message → {Message}", Message)
                            _logBlock.LogDebug("fix(): Changes → {Changes}", Changes)
                            Name = CodeFix.ChangePrefixNegationToInfixSubtraction
                            _logBlock.LogDebug("<<< Exiting fix()")
                            Message = title
                            Changes = [ TextChange(TextSpan(pos + 1, 0), " ") ]
                        })

                return fix
            }
