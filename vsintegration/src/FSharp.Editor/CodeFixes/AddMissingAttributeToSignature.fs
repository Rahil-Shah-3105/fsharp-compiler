// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.CodeActions
open Microsoft.CodeAnalysis.CodeFixes
open Microsoft.CodeAnalysis.Text

open FSharp.Compiler.Symbols

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.AddMissingAttributeToSignature); Shared>]
type internal AddMissingAttributeToSignatureCodeFixProvider [<ImportingConstructor>] () =
    inherit CodeFixProvider()

    // Normalize for slash/case/relative differences between FCS and Roslyn.
    let tryFindSigDocument (document: Document) (sigFilePath: string) =
        _logBlock.LogDebug(">>> Entering tryFindSigDocument(document={Document})", document)
        let solution = document.Project.Solution
        _logBlock.LogDebug("<<< Exiting tryFindSigDocument(document={Document})", document)

        let normalizedPath =
            _logBlock.LogDebug(">>> Entering normalizedPath()")
            try
                _logBlock.LogDebug("<<< Exiting normalizedPath()")
                System.IO.Path.GetFullPath(sigFilePath)
            with _ ->
                _logBlock.LogError("Exception in normalizedPath(): {Arg0}", _.Message)
                sigFilePath

        let docIds = solution.GetDocumentIdsWithFilePath(normalizedPath)

        if docIds.IsEmpty then
            None
        else
            let preferred = docIds |> Seq.tryFind (fun id -> id.ProjectId = document.Project.Id)

            (preferred |> Option.defaultValue docIds.[0])
            |> solution.GetDocument
            |> Option.ofObj

    // `Conditional("DEBUG")` -> `"Conditional"`, `"(\"DEBUG\")"`.
    let splitAttribHead (text: string) : struct (string * string) =
        _logBlock.LogDebug(">>> Entering splitAttribHead(text={Text})", text)
        let mutable i = 0

        while i < text.Length && text.[i] <> '(' && not (Char.IsWhiteSpace(text.[i])) do
            _logBlock.LogDebug("<<< Exiting splitAttribHead(text={Text})", text)
            i <- i + 1

        struct (text.Substring(0, i), text.Substring(i))

    // Lookbehind avoids re-qualifying `X.Foo.` or matching a substring of a longer identifier.
    let qualifyEnumToken (simple: string) (qualified: string) (text: string) : string =
        _logBlock.LogDebug(">>> Entering qualifyEnumToken(simple={Simple})", simple)
        let pattern = $@"(?<![\w\.]){System.Text.RegularExpressions.Regex.Escape(simple)}\."
        _logBlock.LogDebug("qualifyEnumToken(simple={Simple}): pattern → {Pattern}", simple, pattern)
        let replacement = qualified + "."
        _logBlock.LogDebug("qualifyEnumToken(simple={Simple}): replacement → {Replacement}", simple, replacement)
        _logBlock.LogDebug("<<< Exiting qualifyEnumToken(simple={Simple})", simple)
        System.Text.RegularExpressions.Regex.Replace(text, pattern, replacement)

    // Inserted text must compile inside the .fsi without requiring extra `open`s.
    let canonicalizeAttribName (attribText: string) : string =
        _logBlock.LogDebug(">>> Entering canonicalizeAttribName(attribText={AttribText})", attribText)
        let struct (head, rest) = splitAttribHead attribText
        _logBlock.LogDebug("<<< Exiting canonicalizeAttribName(attribText={AttribText})", attribText)

        let qualifiedHead =
            _logBlock.LogDebug(">>> Entering qualifiedHead()")
            if head.Contains(".") then
                _logBlock.LogDebug("<<< Exiting qualifiedHead()")
                head
            else
                match head with
                | "Conditional"
                | "ConditionalAttribute" -> "System.Diagnostics." + head
                | "EditorBrowsable"
                | "EditorBrowsableAttribute" -> "System.ComponentModel." + head
                | "NoEagerConstraintApplication"
                | "NoEagerConstraintApplicationAttribute" -> "Microsoft.FSharp.Core.CompilerServices." + head
                | "Obsolete"
                | "ObsoleteAttribute" -> "System." + head
                | "AttributeUsage"
                | "AttributeUsageAttribute" -> "System." + head
                | "Unverifiable"
                | "UnverifiableAttribute" -> "Microsoft.FSharp.Core.CompilerServices." + head
                | _ -> head

        let qualifiedRest =
            _logBlock.LogDebug(">>> Entering qualifiedRest()")
            rest
            |> qualifyEnumToken "EditorBrowsableState" "System.ComponentModel.EditorBrowsableState"
            _logBlock.LogDebug("<<< Exiting qualifiedRest()")
            |> qualifyEnumToken "AttributeTargets" "System.AttributeTargets"

        qualifiedHead + qualifiedRest

    let indentOfLine (sigSourceText: SourceText) (lineStart: int) =
        _logBlock.LogDebug(">>> Entering indentOfLine(sigSourceText={SigSourceText})", sigSourceText)
        let line = sigSourceText.Lines.GetLineFromPosition(lineStart).ToString()
        let mutable i = 0
        _logBlock.LogDebug("indentOfLine(sigSourceText={SigSourceText}): line → {Line}", sigSourceText, line)

        while i < line.Length && (line.[i] = ' ' || line.[i] = '\t') do
            _logBlock.LogDebug("<<< Exiting indentOfLine(sigSourceText={SigSourceText})", sigSourceText)
            i <- i + 1

        line.Substring(0, i)

    // Match the .fsi's existing newline; fall back to Environment.NewLine.
    let lineBreakAt (sigSourceText: SourceText) (lineStart: int) =
        _logBlock.LogDebug(">>> Entering lineBreakAt(sigSourceText={SigSourceText})", sigSourceText)
        let inline lineBreakOf (line: TextLine) =
            _logBlock.LogDebug(">>> Entering inline(lineBreakOf={LineBreakOf},line={Line})", lineBreakOf, line)
            let lbLen = line.EndIncludingLineBreak - line.End

            _logBlock.LogDebug("<<< Exiting inline(lineBreakOf={LineBreakOf},line={Line})", lineBreakOf, line)
            if lbLen > 0 then
                Some(sigSourceText.ToString(TextSpan(line.End, lbLen)))
            else
                None

        let lines = sigSourceText.Lines
        let startLineNo = lines.GetLineFromPosition(lineStart).LineNumber
        let mutable result: string option = None
        let mutable i = startLineNo

        while result.IsNone && i >= 0 do
            result <- lineBreakOf lines.[i]
            i <- i - 1

        result |> Option.defaultValue Environment.NewLine

    // Returns None if the .fsi was truncated between registration and apply.
    let tryFSharpRangeToTextSpan (text: SourceText) (range: FSharp.Compiler.Text.range) =
        _logBlock.LogDebug(">>> Entering tryFSharpRangeToTextSpan(text={Text})", text)
        try
            _logBlock.LogDebug("<<< Exiting tryFSharpRangeToTextSpan(text={Text})", text)
            Some(RoslynHelpers.FSharpRangeToTextSpan(text, range))
        with
            _logBlock.LogError("Exception in tryFSharpRangeToTextSpan(text={Text}): {Arg1}", text, _.Message)
        | :? ArgumentOutOfRangeException
        | :? IndexOutOfRangeException -> None

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS3888"

    override _.RegisterCodeFixesAsync context =
        cancellableTask {
            let document = context.Document
            let! sourceText = document.GetTextAsync(context.CancellationToken)

            // SynAttribute.Range covers one attribute body, no `[<` `>]` or sibling separators.
            let attribSpan = context.Span
            let rawAttribText = sourceText.GetSubText(attribSpan).ToString()

            if String.IsNullOrWhiteSpace rawAttribText then
                ()
            else

                let attribText = canonicalizeAttribName rawAttribText
                let bracketed = $"[<{attribText}>]"

                // Position lookup is unreliable inside `[<A; B>]` and `[<A>]\n[<B>]`; enumerate symbol uses instead.
                let! _, checkResults = document.GetFSharpParseAndCheckResultsAsync "AddMissingAttributeToSignature"

                let diagFsRange =
                    _logBlock.LogDebug(">>> Entering diagFsRange()")
                    RoslynHelpers.TextSpanToFSharpRange(document.FilePath, attribSpan, sourceText)

                let candidates =
                    _logBlock.LogDebug(">>> Entering candidates()")
                    checkResults.GetAllUsesOfAllSymbolsInFile(context.CancellationToken)
                    |> Seq.filter (fun (u: FSharp.Compiler.CodeAnalysis.FSharpSymbolUse) ->
                        u.IsFromDefinition
                        && u.Symbol.SignatureLocation.IsSome
                        // The wildcard `_` in `member _.F = ...` is reported as a definition with SignatureLocation in the .fs.
                        && (match u.Symbol.SignatureLocation with
                            | Some sigLoc -> not (String.Equals(sigLoc.FileName, document.FilePath, StringComparison.OrdinalIgnoreCase))
                            | None -> false)
                        // `type T() = ...` reports an implicit ctor whose SignatureLocation is `new: ...`.
                        && (match u.Symbol with
                            | :? FSharpMemberOrFunctionOrValue as mfv -> not mfv.IsConstructor
                            | _ -> true)
                        _logBlock.LogError("Exception in candidates(): {Arg0}", mfv.getMessage())
                        _logBlock.LogDebug("<<< Exiting candidates()")
                        && (u.Range.StartLine > diagFsRange.EndLine
                            || (u.Range.StartLine = diagFsRange.EndLine
                                && u.Range.StartColumn >= diagFsRange.EndColumn)))
                    |> Seq.toArray

                let symbolUse =
                    _logBlock.LogDebug(">>> Entering symbolUse()")
                    if candidates.Length = 0 then
                        _logBlock.LogDebug("<<< Exiting symbolUse()")
                        None
                    else
                        // Tie-break by name for deterministic overload/ctor selection.
                        candidates
                        |> Array.minBy (fun u ->
                            u.Range.StartLine, u.Range.StartColumn, u.Range.EndLine, u.Range.EndColumn, u.Symbol.FullName)
                        |> Some

                match symbolUse |> Option.bind (fun u -> u.Symbol.SignatureLocation) with
                | Some sigRange when not (String.Equals(sigRange.FileName, document.FilePath, StringComparison.OrdinalIgnoreCase)) ->
                    match tryFindSigDocument document sigRange.FileName with
                    | Some sigDoc ->
                        // Re-resolve at apply time so intervening .fsi edits are observed.
                        let sigDocId = sigDoc.Id

                        let normalizedSigPath =
                            _logBlock.LogDebug(">>> Entering normalizedSigPath()")
                            try
                                _logBlock.LogDebug("<<< Exiting normalizedSigPath()")
                                System.IO.Path.GetFullPath(sigRange.FileName)
                            with _ ->
                                _logBlock.LogError("Exception in normalizedSigPath(): {Arg0}", _.Message)
                                sigRange.FileName

                        let createChangedSolution
                            (cancellationToken: System.Threading.CancellationToken)
                            : System.Threading.Tasks.Task<Solution> =
                            task {
                                let currentSolution = document.Project.Solution

                                match currentSolution.GetDocument(sigDocId) |> Option.ofObj with
                                | None -> return currentSolution
                                | Some liveSigDoc ->
                                    let! current = liveSigDoc.GetTextAsync(cancellationToken)

                                    match tryFSharpRangeToTextSpan current sigRange with
                                    | None -> return currentSolution
                                    | Some currentSigSpan ->
                                        let currentLineStart = current.Lines.GetLineFromPosition(currentSigSpan.Start).Start
                                        let currentIndent = indentOfLine current currentLineStart
                                        let currentLineBreak = lineBreakAt current currentLineStart
                                        let currentInsertion = $"{currentIndent}{bracketed}{currentLineBreak}"

                                        let updated =
                                            _logBlock.LogDebug(">>> Entering updated()")
                                            current.WithChanges(TextChange(TextSpan(currentLineStart, 0), currentInsertion))

                                        return liveSigDoc.WithText(updated).Project.Solution
                            }

                        let action =
                            _logBlock.LogDebug(">>> Entering action()")
                            CodeAction.Create(
                                $"Add {bracketed} to signature",
                                System.Func<System.Threading.CancellationToken, System.Threading.Tasks.Task<Solution>>(
                                    createChangedSolution
                                ),
                                equivalenceKey =
                                    $"{CodeFix.AddMissingAttributeToSignature}:{bracketed}:{normalizedSigPath}:{sigRange.StartLine}:{sigRange.StartColumn}:{sigRange.EndLine}:{sigRange.EndColumn}"
                            _logBlock.LogDebug("<<< Exiting action()")
                            )

                        context.RegisterCodeFix(action, context.Diagnostics)
                    | None -> ()
                | Some _
                | None -> ()
        }
        |> CancellableTask.startAsTask context.CancellationToken
