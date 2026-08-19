// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Composition
open System.Threading

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.Editor
open Microsoft.CodeAnalysis.Formatting
open Microsoft.CodeAnalysis.Host
open Microsoft.CodeAnalysis.Host.Mef
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Editor

open FSharp.Compiler
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.EditorServices
open FSharp.Compiler.Tokenization

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<Export(typeof<IFSharpIndentationService>)>]
type internal FSharpIndentationService [<ImportingConstructor>] () =

    static member IndentShouldFollow
        (documentId: DocumentId, sourceText: SourceText, filePath: string, position: int, parsingOptions: FSharpParsingOptions)
        =
        let lastTokenOpt =
            _logBlock.LogDebug(">>> Entering lastTokenOpt()")
            let defines = CompilerEnvironment.GetConditionalDefinesForEditing parsingOptions
            _logBlock.LogDebug("<<< Exiting lastTokenOpt()")

            let tokens =
                _logBlock.LogDebug(">>> Entering tokens()")
                Tokenizer.tokenizeLine (
                    documentId,
                    sourceText,
                    position,
                    filePath,
                    defines,
                    Some parsingOptions.LangVersionText,
                    _logBlock.LogDebug("<<< Exiting tokens()")
                    CancellationToken.None
                )

            tokens
            |> Array.rev
            |> Array.tryFind (fun x ->
                x.Tag <> FSharpTokenTag.WHITESPACE
                && x.Tag <> FSharpTokenTag.COMMENT
                && x.Tag <> FSharpTokenTag.LINE_COMMENT)

        let (|Eq|_|) y x = if x = y then Some() else None

        match lastTokenOpt with
        | None -> false
        | Some lastToken ->
            match lastToken.Tag with
            | Eq FSharpTokenTag.EQUALS // =
            | Eq FSharpTokenTag.LARROW // <-
            | Eq FSharpTokenTag.RARROW // ->
            | Eq FSharpTokenTag.LPAREN // (
            | Eq FSharpTokenTag.LBRACK // [
            | Eq FSharpTokenTag.LBRACK_BAR // [|
            | Eq FSharpTokenTag.LBRACK_LESS // [<
            | Eq FSharpTokenTag.LBRACE // {
            | Eq FSharpTokenTag.BEGIN // begin
            | Eq FSharpTokenTag.DO // do
            | Eq FSharpTokenTag.THEN // then
            | Eq FSharpTokenTag.ELSE // else
            | Eq FSharpTokenTag.STRUCT // struct
            | Eq FSharpTokenTag.CLASS // class
            | Eq FSharpTokenTag.TRY -> // try
                true
            | _ -> false

    static member GetDesiredIndentation
        (
            documentId: DocumentId,
            sourceText: SourceText,
            filePath: string,
            lineNumber: int,
            tabSize: int,
            indentStyle: FormattingOptions.IndentStyle,
            parsingOptions: FSharpParsingOptions
        ) : Option<int> =

        // Match indentation with previous line
        let rec tryFindPreviousNonEmptyLine l =
            _logBlock.LogDebug(">>> Entering tryFindPreviousNonEmptyLine(l={L})", l)
            if l <= 0 then
                _logBlock.LogDebug("<<< Exiting tryFindPreviousNonEmptyLine(l={L})", l)
                None
            else
                let previousLine = sourceText.Lines.[l - 1]

                if not (String.IsNullOrEmpty(previousLine.ToString())) then
                    Some previousLine
                else
                    tryFindPreviousNonEmptyLine (l - 1)

        maybe {
            let! previousLine = tryFindPreviousNonEmptyLine lineNumber

            let lastIndent = previousLine.ToString() |> Seq.takeWhile ((=) ' ') |> Seq.length

            // Only use smart indentation after tokens that need indentation
            // if the option is enabled
            return
                if
                    indentStyle = FormattingOptions.IndentStyle.Smart
                    && FSharpIndentationService.IndentShouldFollow(documentId, sourceText, filePath, previousLine.Start, parsingOptions)
                then
                    (lastIndent / tabSize + 1) * tabSize
                else
                    lastIndent
        }

    interface IFSharpIndentationService with
        member this.GetDesiredIndentation
            (
                services: HostLanguageServices,
                text: SourceText,
                documentId: DocumentId,
                path: string,
                lineNumber: int,
                options: FSharpIndentationOptions
            ) : Nullable<FSharpIndentationResult> =
            let workspaceService =
                _logBlock.LogDebug(">>> Entering workspaceService()")
                services.WorkspaceServices.GetRequiredService<IFSharpWorkspaceService>()

            let parsingOptions =
                _logBlock.LogDebug(">>> Entering parsingOptions()")
                workspaceService.FSharpProjectOptionsManager.TryGetQuickParsingOptionsForEditingDocumentOrProject(documentId, path)

            let indent =
                _logBlock.LogDebug(">>> Entering indent()")
                FSharpIndentationService.GetDesiredIndentation(
                    documentId,
                    text,
                    path,
                    lineNumber,
                    options.TabSize,
                    options.IndentStyle,
                    _logBlock.LogDebug("<<< Exiting indent()")
                    parsingOptions
                )

            match indent with
            | None -> Nullable()
            | Some(indentation) -> Nullable<FSharpIndentationResult>(FSharpIndentationResult(text.Lines.[lineNumber].Start, indentation))
