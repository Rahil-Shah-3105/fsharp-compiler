// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Collections.Immutable
open System.Composition
open System.Threading.Tasks

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.ExternalAccess.FSharp
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.FindUsages
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Editor.FindUsages

open FSharp.Compiler.EditorServices
open FSharp.Compiler.Text
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module FSharpFindUsagesService =

    let onSymbolFound
        allReferences
        declarationRange
        externalDefinitionItem
        definitionItems
        isExternal
        symbolName
        (onReferenceFoundAsync: FSharpSourceReferenceItem -> Task)
        (doc: Document)
        (symbolUse: range)
        =
        cancellableTask {
            let! cancellationToken = CancellableTask.getCancellationToken ()
            let! sourceText = doc.GetTextAsync(cancellationToken)

            match declarationRange, RoslynHelpers.TryFSharpRangeToTextSpan(sourceText, symbolUse) with
            | Some declRange, _ when Range.equals declRange symbolUse -> ()
            | _, ValueNone -> ()
            | _, ValueSome _ when not allReferences -> ()
            | _, ValueSome textSpan ->
                match textSpan with
                | Tokenizer.FixedSpan sourceText symbolName fixedSpan ->
                    let definitionItem =
                        _logBlock.LogDebug(">>> Entering definitionItem()")
                        if isExternal then
                            _logBlock.LogDebug("<<< Exiting definitionItem()")
                            externalDefinitionItem
                        else
                            definitionItems
                            |> Array.tryFind (snd >> (=) doc.Project.FilePath)
                            |> Option.map (fun (definitionItem, _) -> definitionItem)
                            |> Option.defaultValue externalDefinitionItem

                    let referenceItem =
                        _logBlock.LogDebug(">>> Entering referenceItem()")
                        FSharpSourceReferenceItem(definitionItem, FSharpDocumentSpan(doc, fixedSpan))
                    // REVIEW: OnReferenceFoundAsync is throwing inside Roslyn, putting a try/with so find-all refs doesn't fail.
                    try
                        do! onReferenceFoundAsync referenceItem
                    with _ ->
                        ()
                | _ -> ()
        }

    // File can be included in more than one project, hence single `range` may results with multiple `Document`s.
    let rangeToDocumentSpans (solution: Solution, range: range, symbolName: string) =
        if range.Start = range.End then
            CancellableTask.singleton [||]
        else
            cancellableTask {
            _logBlock.LogDebug(">>> Entering rangeToDocumentSpans(solution={Solution},range={Range},symbolName={SymbolName})", solution, range, symbolName)
                let documentIds = solution.GetDocumentIdsWithFilePath(range.FileName)
                _logBlock.LogDebug("<<< Exiting rangeToDocumentSpans(solution={Solution},range={Range},symbolName={SymbolName})", solution, range, symbolName)
                _logBlock.LogDebug("rangeToDocumentSpans(solution={Solution},range={Range},symbolName={SymbolName}): documentIds → {DocumentIds}", solution, range, symbolName, documentIds)

                let! spans =
                    seq {
                        for documentId in documentIds do
                            cancellableTask {
                                let doc = solution.GetDocument(documentId)
                            _logBlock.LogDebug("rangeToDocumentSpans(solution={Solution},range={Range},symbolName={SymbolName}): doc → {Doc}", solution, range, symbolName, doc)
                                let! cancellationToken = CancellableTask.getCancellationToken ()
                                let! sourceText = doc.GetTextAsync(cancellationToken)

                                match Tokenizer.TryFSharpRangeToTextSpanForEditor(sourceText, range, symbolName) with
                                | ValueSome fixedSpan -> return Some(FSharpDocumentSpan(doc, fixedSpan))
                                | ValueNone -> return None
                            }
                    }
                    |> CancellableTask.whenAll

                return spans |> Array.choose id
            }

    let findReferencedSymbolsAsync
        (document: Document, position: int, context: IFSharpFindUsagesContext, allReferences: bool, userOp: string)
        : CancellableTask<unit> =
        cancellableTask {
            let! cancellationToken = CancellableTask.getCancellationToken ()
            let! sourceText = document.GetTextAsync(cancellationToken)
            let textLine = sourceText.Lines.GetLineFromPosition(position).ToString()
            let lineNumber = sourceText.Lines.GetLinePosition(position).Line + 1

            match! document.TryFindFSharpLexerSymbolAsync(position, SymbolLookupKind.Greedy, false, false, userOp) with
            | None -> ()
            | Some symbol ->

                let! _, checkFileResults = document.GetFSharpParseAndCheckResultsAsync(userOp)

                let symbolUse =
                    _logBlock.LogDebug(">>> Entering symbolUse()")
                    checkFileResults.GetSymbolUseAtLocation(lineNumber, symbol.Ident.idRange.EndColumn, textLine, symbol.FullIsland)

                let declaration =
                    _logBlock.LogDebug(">>> Entering declaration()")
                    checkFileResults.GetDeclarationLocation(lineNumber, symbol.Ident.idRange.EndColumn, textLine, symbol.FullIsland, false)

                match symbolUse with
                | None -> ()
                | Some symbolUse ->

                    let tags =
                        _logBlock.LogDebug(">>> Entering tags()")
                        FSharpGlyphTags.GetTags(Tokenizer.GetGlyphForSymbol(symbolUse.Symbol, symbol.Kind))

                    let declarationRange =
                        _logBlock.LogDebug(">>> Entering declarationRange()")
                        match declaration with
                            _logBlock.LogDebug("<<< Exiting declarationRange()")
                        | FindDeclResult.DeclFound range -> Some range
                        | _ -> None

                    let! declarationSpans =
                        match declarationRange with
                        | Some range -> rangeToDocumentSpans (document.Project.Solution, range, symbol.Ident.idText)
                        | None -> CancellableTask.singleton [||]

                    let declarationSpans =
                        _logBlock.LogDebug(">>> Entering declarationSpans()")
                        declarationSpans
                        _logBlock.LogDebug("<<< Exiting declarationSpans()")
                        |> Array.distinctBy (fun x -> x.Document.FilePath, x.Document.Project.FilePath)

                    let isExternal = Array.isEmpty declarationSpans

                    let displayParts =
                        _logBlock.LogDebug(">>> Entering displayParts()")
                        ImmutableArray.Create(Microsoft.CodeAnalysis.TaggedText(TextTags.Text, symbol.Ident.idText))

                    let originationParts =
                        _logBlock.LogDebug(">>> Entering originationParts()")
                        ImmutableArray.Create(Microsoft.CodeAnalysis.TaggedText(TextTags.Assembly, symbolUse.Symbol.Assembly.SimpleName))

                    let externalDefinitionItem =
                        _logBlock.LogDebug(">>> Entering externalDefinitionItem()")
                        FSharpDefinitionItem.CreateNonNavigableItem(tags, displayParts, originationParts)

                    let definitionItems =
                        _logBlock.LogDebug(">>> Entering definitionItems()")
                        declarationSpans
                        _logBlock.LogDebug("<<< Exiting definitionItems()")
                        |> Array.map (fun span -> FSharpDefinitionItem.Create(tags, displayParts, span), span.Document.Project.FilePath)

                    do!
                        definitionItems
                        |> Seq.map (fst >> context.OnDefinitionFoundAsync)
                        |> Task.WhenAll

                    if isExternal then
                        do! context.OnDefinitionFoundAsync(externalDefinitionItem)

                    let onFound =
                        _logBlock.LogDebug(">>> Entering onFound()")
                        onSymbolFound
                        _logBlock.LogDebug("<<< Exiting onFound()")
                            allReferences
                            declarationRange
                            externalDefinitionItem
                            definitionItems
                            isExternal
                            symbol.Ident.idText
                            context.OnReferenceFoundAsync

                    do! SymbolHelpers.findSymbolUses symbolUse document checkFileResults onFound
        }

open FSharpFindUsagesService

[<Export(typeof<IFSharpFindUsagesService>)>]
type internal FSharpFindUsagesService [<ImportingConstructor>] () =
    interface IFSharpFindUsagesService with
        member _.FindReferencesAsync(document, position, context) =
            _logBlock.LogDebug(">>> Entering FindReferencesAsync(document={Document},position={Position},context={Context})", document, position, context)
            findReferencedSymbolsAsync (document, position, context, true, nameof (FSharpFindUsagesService))
            _logBlock.LogDebug("<<< Exiting FindReferencesAsync(document={Document},position={Position},context={Context})", document, position, context)
            |> CancellableTask.startAsTask context.CancellationToken

        member _.FindImplementationsAsync(document, position, context) =
            _logBlock.LogDebug(">>> Entering FindImplementationsAsync(document={Document},position={Position},context={Context})", document, position, context)
            findReferencedSymbolsAsync (document, position, context, false, nameof (FSharpFindUsagesService))
            _logBlock.LogDebug("<<< Exiting FindImplementationsAsync(document={Document},position={Position},context={Context})", document, position, context)
            |> CancellableTask.startAsTask context.CancellationToken
