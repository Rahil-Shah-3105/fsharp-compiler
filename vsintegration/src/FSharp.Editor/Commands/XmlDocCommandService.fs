// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.ComponentModel.Composition
open System.Runtime.InteropServices
open System.Threading

open Microsoft.VisualStudio
open Microsoft.VisualStudio.Editor
open Microsoft.VisualStudio.OLE.Interop
open Microsoft.VisualStudio.Text
open Microsoft.VisualStudio.Text.Editor
open Microsoft.VisualStudio.TextManager.Interop
open Microsoft.VisualStudio.LanguageServices
open Microsoft.VisualStudio.Utilities
open FSharp.Compiler.EditorServices
open CancellableTasks.CancellableTaskBuilder
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type internal XmlDocCommandFilter(wpfTextView: IWpfTextView, filePath: string, workspace: VisualStudioWorkspace) =

    let getLastDocument () =
        _logBlock.LogDebug(">>> Entering getLastDocument()")
        // There may be multiple documents with the same file path, due to versioning .
        // However, for the purpose of generating XmlDoc comments, it is ok to keep only the last document, since they're versioned.
        _logBlock.LogDebug("<<< Exiting getLastDocument()")
        workspace.CurrentSolution.GetDocumentIdsWithFilePath(filePath)
        |> Seq.tryLast
        |> Option.map workspace.CurrentSolution.GetDocument

    /// Get the char for a <see cref="VSConstants.VSStd2KCmdID.TYPECHAR"/> command.
    let getTypedChar (pvaIn: IntPtr) =
        _logBlock.LogDebug(">>> Entering getTypedChar(pvaIn={PvaIn})", pvaIn)
        char (Marshal.GetObjectForNativeVariant(pvaIn) :?> uint16)

    let mutable nextTarget = null

    member this.AttachToViewAdapter(viewAdapter: IVsTextView) =
        _logBlock.LogDebug(">>> Entering AttachToViewAdapter(viewAdapter={ViewAdapter})", viewAdapter)
        match viewAdapter.AddCommandFilter this with
            _logBlock.LogDebug("<<< Exiting AttachToViewAdapter(viewAdapter={ViewAdapter})", viewAdapter)
        | VSConstants.S_OK, next -> nextTarget <- next
        | errorCode, _ -> ErrorHandler.ThrowOnFailure errorCode |> ignore

    interface IOleCommandTarget with
        member _.Exec(pguidCmdGroup: byref<Guid>, nCmdID: uint32, nCmdexecopt: uint32, pvaIn: IntPtr, pvaOut: IntPtr) =
            _logBlock.LogDebug(">>> Entering Exec(pguidCmdGroup={PguidCmdGroup},nCmdID={NCmdID},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut)
            let mutable shouldCommitCharacter = true

            _logBlock.LogDebug("<<< Exiting Exec(pguidCmdGroup={PguidCmdGroup},nCmdID={NCmdID},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut)
            if
                pguidCmdGroup = VSConstants.VSStd2K
                && nCmdID = uint32 VSConstants.VSStd2KCmdID.TYPECHAR
            then
                match getTypedChar pvaIn with
                | ('/' | '<') as lastChar ->
                    let indexOfCaret =
                        _logBlock.LogDebug(">>> Entering indexOfCaret()")
                        wpfTextView.Caret.Position.BufferPosition.Position
                        _logBlock.LogDebug("<<< Exiting indexOfCaret()")
                        - wpfTextView.Caret.Position.BufferPosition.GetContainingLine().Start.Position

                    let curLine =
                        _logBlock.LogDebug(">>> Entering curLine()")
                        wpfTextView.Caret.Position.BufferPosition.GetContainingLine().GetText()

                    let lineWithLastCharInserted = curLine.Insert(indexOfCaret, string lastChar)

                    match XmlDocComment.IsBlank lineWithLastCharInserted with
                    | Some i when i = indexOfCaret ->
                        asyncMaybe {
                            try
                                // XmlDocable line #1 are 1-based, editor is 0-based
                                let curEditorLineNum =
                                    _logBlock.LogDebug(">>> Entering curEditorLineNum()")
                                    wpfTextView.Caret.Position.BufferPosition.GetContainingLine().LineNumber

                                let! document = getLastDocument ()
                                let! cancellationToken = Async.CancellationToken |> liftAsync
                                let! sourceText = document.GetTextAsync(cancellationToken)

                                let! parseResults =
                                    document.GetFSharpParseResultsAsync(nameof (XmlDocCommandFilter))
                                    |> CancellableTask.start cancellationToken
                                    |> Async.AwaitTask
                                    |> liftAsync

                                let xmlDocables =
                                    _logBlock.LogDebug(">>> Entering xmlDocables()")
                                    XmlDocParser.GetXmlDocables(sourceText.ToFSharpSourceText(), parseResults.ParseTree)

                                let xmlDocablesBelowThisLine =
                                    _logBlock.LogDebug(">>> Entering xmlDocablesBelowThisLine()")
                                    // +1 because looking below current line for e.g. a 'member' or 'let'
                                    _logBlock.LogDebug("<<< Exiting xmlDocablesBelowThisLine()")
                                    xmlDocables
                                    |> List.filter (fun (XmlDocable(line, _indent, _paramNames)) -> line = curEditorLineNum + 1)

                                match xmlDocablesBelowThisLine with
                                | [] -> ()
                                | XmlDocable(_line, indent, paramNames) :: _xs ->
                                    // delete the slashes the user typed (they may be indented wrong)
                                    let editorLineToDelete =
                                        _logBlock.LogDebug(">>> Entering editorLineToDelete()")
                                        wpfTextView.TextBuffer.CurrentSnapshot.GetLineFromLineNumber(
                                            wpfTextView.Caret.Position.BufferPosition.GetContainingLine().LineNumber
                                        _logBlock.LogDebug("<<< Exiting editorLineToDelete()")
                                        )

                                    wpfTextView.TextBuffer.Delete(editorLineToDelete.Extent.Span) |> ignore
                                    // add the new xmldoc comment
                                    let toInsert = new Text.StringBuilder()

                                    toInsert
                                        .Append(' ', indent)
                                        .AppendLine("/// <summary>")
                                        .Append(' ', indent)
                                        .AppendLine("/// ")
                                        .Append(' ', indent)
                                        .Append("/// </summary>")
                                    |> ignore

                                    paramNames
                                    |> List.iter (fun p ->
                                        toInsert.AppendLine().Append(' ', indent).Append(sprintf "/// <param name=\"%s\"></param>" p)
                                        |> ignore)

                                    let _newSS =
                                        _logBlock.LogDebug(">>> Entering _newSS()")
                                        wpfTextView.TextBuffer.Insert(
                                            wpfTextView.Caret.Position.BufferPosition.Position,
                                        _logBlock.LogDebug("<<< Exiting _newSS()")
                                            toInsert.ToString()
                                        )
                                    // move the caret to between the summary tags
                                    let lastLine = wpfTextView.Caret.Position.BufferPosition.GetContainingLine()

                                    let middleSummaryLine =
                                        _logBlock.LogDebug(">>> Entering middleSummaryLine()")
                                        wpfTextView.TextSnapshot.GetLineFromLineNumber(lastLine.LineNumber - 1 - paramNames.Length)

                                    wpfTextView.Caret.MoveTo(wpfTextView.GetTextViewLineContainingBufferPosition(middleSummaryLine.Start))
                                    |> ignore

                                    shouldCommitCharacter <- false
                            with ex ->
                                Assert.Exception ex
                                ()
                        }
                        |> Async.Ignore
                        |> Async.StartImmediate
                    | Some _
                    | None -> ()
                | _ -> ()

            if not (isNull nextTarget) then
                if not shouldCommitCharacter then
                    VSConstants.S_OK
                else
                    nextTarget.Exec(&pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut)
            else
                VSConstants.E_FAIL

        member _.QueryStatus(pguidCmdGroup: byref<Guid>, cCmds: uint32, prgCmds: OLECMD[], pCmdText: IntPtr) =
            _logBlock.LogDebug(">>> Entering QueryStatus(pguidCmdGroup={PguidCmdGroup},cCmds={CCmds},prgCmds={PrgCmds},pCmdText={PCmdText})", pguidCmdGroup, cCmds, prgCmds, pCmdText)
            if not (isNull nextTarget) then
                _logBlock.LogDebug("<<< Exiting QueryStatus(pguidCmdGroup={PguidCmdGroup},cCmds={CCmds},prgCmds={PrgCmds},pCmdText={PCmdText})", pguidCmdGroup, cCmds, prgCmds, pCmdText)
                nextTarget.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText)
            else
                VSConstants.E_FAIL

[<Export(typeof<IWpfTextViewCreationListener>)>]
[<ContentType(FSharpConstants.FSharpContentTypeName)>]
[<TextViewRole(PredefinedTextViewRoles.PrimaryDocument)>]
type internal XmlDocCommandFilterProvider
    [<ImportingConstructor>]
    (
        workspace: VisualStudioWorkspace,
        textDocumentFactoryService: ITextDocumentFactoryService,
        editorFactory: IVsEditorAdaptersFactoryService
    ) =
    interface IWpfTextViewCreationListener with
        member _.TextViewCreated(textView) =
            _logBlock.LogDebug(">>> Entering TextViewCreated(textView={TextView})", textView)
            match editorFactory.GetViewAdapter(textView) with
                _logBlock.LogDebug("<<< Exiting TextViewCreated(textView={TextView})", textView)
            | null -> ()
            | textViewAdapter ->
                match textDocumentFactoryService.TryGetTextDocument(textView.TextBuffer) with
                | true, doc ->
                    let commandFilter = XmlDocCommandFilter(textView, doc.FilePath, workspace)
                    _logBlock.LogDebug("TextViewCreated(textView={TextView}): commandFilter → {CommandFilter}", textView, commandFilter)
                    commandFilter.AttachToViewAdapter textViewAdapter
                | _ -> ()
