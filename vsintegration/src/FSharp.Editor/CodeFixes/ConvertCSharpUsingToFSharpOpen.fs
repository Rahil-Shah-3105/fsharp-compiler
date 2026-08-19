// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.ConvertCSharpUsingToFSharpOpen); Shared>]
type internal ConvertCSharpUsingToFSharpOpenCodeFixProvider [<ImportingConstructor>] () =
    inherit CodeFixProvider()

    static let title = SR.ConvertCSharpUsingToFSharpOpen()
    let usingLength = "using".Length

    let isCSharpUsingShapeWithPos (errorSpan: TextSpan) (sourceText: SourceText) =
        _logBlock.LogDebug(">>> Entering isCSharpUsingShapeWithPos(errorSpan={ErrorSpan})", errorSpan)
        // Walk back until whitespace
        let mutable pos = errorSpan.Start
        let mutable ch = sourceText[pos]

        while pos > 0 && not (Char.IsWhiteSpace(ch)) do
            pos <- pos - 1
            ch <- sourceText[pos]

        // Walk back whitespace
        ch <- sourceText[pos]

        while pos > 0 && Char.IsWhiteSpace(ch) do
            pos <- pos - 1
            ch <- sourceText[pos]

        // Take 'using' slice and don't forget that offset because computer math is annoying
        let start = pos - usingLength + 1

        _logBlock.LogDebug("<<< Exiting isCSharpUsingShapeWithPos(errorSpan={ErrorSpan})", errorSpan)
        if start < 0 then
            false
        else
            let span = TextSpan(start, usingLength)
            _logBlock.LogDebug("isCSharpUsingShapeWithPos(errorSpan={ErrorSpan}): span → {Span}", errorSpan, span)
            let slice = sourceText.GetSubText(span).ToString()
            _logBlock.LogDebug("isCSharpUsingShapeWithPos(errorSpan={ErrorSpan}): slice → {Slice}", errorSpan, slice)
            slice = "using"

    override _.FixableDiagnosticIds = ImmutableArray.Create("FS0039", "FS0201")

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    override this.GetFixAllProvider() = this.RegisterFsharpFixAll()

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let diagnostic = context.Diagnostics[0]
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)
                let! errorText = context.GetSquigglyTextAsync()
                let! sourceText = context.GetSourceTextAsync()

                let isValidCase =
                    _logBlock.LogDebug(">>> Entering isValidCase()")
                    match diagnostic.Id with
                    // using is included in the squiggly
                    | "FS0201" when errorText.Contains("using ") ->
                      _logBlock.LogDebug("<<< Exiting isValidCase()")
                      true
                    // using is not included in the squiggly
                    | "FS0039" when isCSharpUsingShapeWithPos context.Span sourceText -> true
                    | _ -> false

                if isValidCase then
                    let lineNumber = sourceText.Lines.GetLinePositionSpan(context.Span).Start.Line
                    let line = sourceText.Lines[lineNumber]

                    let change =
                        _logBlock.LogDebug(">>> Entering change()")
                        TextChange(line.Span, line.ToString().Replace("using", "open").Replace(";", ""))

                    return
                        ValueSome
                            {
                                Name = CodeFix.ConvertCSharpUsingToFSharpOpen
                                Message = title
                                Changes = [ change ]
                            }
                else
                    return ValueNone
            }
