// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open FSharp.Compiler.EditorServices
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.AddOpen); Shared>]
type internal AddOpenCodeFixProvider [<ImportingConstructor>] (assemblyContentProvider: AssemblyContentProvider) =
    inherit CodeFixProvider()

    static let br = Environment.NewLine

    let fixUnderscoresInMenuText (text: string) = text.Replace("_", "__")

    let qualifySymbolFix (context: CodeFixContext) (fullName, qualifier) =
        _logBlock.LogDebug(">>> Entering qualifySymbolFix(context={Context},qualifier={Qualifier})", context, qualifier)
        {
            Name = CodeFix.AddOpen
            Message = fixUnderscoresInMenuText fullName
            _logBlock.LogDebug("qualifySymbolFix(context={Context},qualifier={Qualifier}): Message → {Message}", context, qualifier, Message)
            _logBlock.LogDebug("qualifySymbolFix(context={Context},qualifier={Qualifier}): Changes → {Changes}", context, qualifier, Changes)
            _logBlock.LogDebug("qualifySymbolFix(context={Context},qualifier={Qualifier}): Name → {Name}", context, qualifier, Name)
            _logBlock.LogDebug("<<< Exiting qualifySymbolFix(context={Context},qualifier={Qualifier})", context, qualifier)
            Changes = [ TextChange(context.Span, qualifier) ]
        }

    // With the fix in ServiceParsedInputOps, the InsertionContext now correctly
    // points to the line after the module/namespace keyword (excluding attributes).
    // However, we still need to handle implicit top-level modules and nested modules.
    let getOpenDeclaration (sourceText: SourceText) (ctx: InsertionContext) (ns: string) =
        _logBlock.LogDebug(">>> Entering getOpenDeclaration(sourceText={SourceText})", sourceText)
        // insertion context counts from 2, make the world sane
        let insertionLineNumber = ctx.Pos.Line - 2
        _logBlock.LogDebug("<<< Exiting getOpenDeclaration(sourceText={SourceText})", sourceText)
        let margin = String(' ', ctx.Pos.Column)
        _logBlock.LogDebug("getOpenDeclaration(sourceText={SourceText}): margin → {Margin}", sourceText, margin)

        let startLineNumber, openDeclaration =
            _logBlock.LogDebug(">>> Entering startLineNumber(openDeclaration={OpenDeclaration})", openDeclaration)
            match ctx.ScopeKind with
                _logBlock.LogDebug("<<< Exiting startLineNumber(openDeclaration={OpenDeclaration})", openDeclaration)
            | ScopeKind.TopModule ->
                match sourceText.Lines[insertionLineNumber].ToString().Trim() with

                // explicit top level module
                | line when line.StartsWith "module" && not (line.EndsWith "=") -> insertionLineNumber + 2, $"{margin}open {ns}{br}{br}"

                // nested module, shouldn't be here
                | line when line.StartsWith "module" -> insertionLineNumber, $"{margin}open {ns}{br}{br}"

                // implicit top level module
                | _ -> insertionLineNumber, $"{margin}open {ns}{br}{br}"

            | ScopeKind.Namespace -> insertionLineNumber + 3, $"{margin}open {ns}{br}{br}"
            | ScopeKind.NestedModule -> insertionLineNumber + 2, $"{margin}open {ns}{br}{br}"
            | ScopeKind.OpenDeclaration -> insertionLineNumber + 1, $"{margin}open {ns}{br}"
            | ScopeKind.HashDirective -> insertionLineNumber + 1, $"open {ns}{br}{br}"

        let start = sourceText.Lines[startLineNumber].Start
        TextChange(TextSpan(start, 0), openDeclaration)

    let openNamespaceFix ctx name ns multipleNames sourceText =
        let displayText = $"open {ns}" + (if multipleNames then " (" + name + ")" else "")
        let change = getOpenDeclaration sourceText ctx ns

        {
            Name = CodeFix.AddOpen
            Message = fixUnderscoresInMenuText displayText
            _logBlock.LogDebug("<<< Exiting openNamespaceFix(ctx={Ctx},name={Name},ns={Ns},multipleNames={MultipleNames},sourceText={SourceText})", ctx, name, ns, multipleNames, sourceText)
            Changes = [ change ]
        }

    let getSuggestionsAsCodeFixes
        (context: CodeFixContext)
        (sourceText: SourceText)
        (candidates: (InsertionContextEntity * InsertionContext) list)
        =
        seq {
            candidates
            |> Seq.choose (fun (entity, ctx) -> entity.Namespace |> Option.map (fun ns -> ns, entity.FullDisplayName, ctx))
            |> Seq.groupBy (fun (ns, _, _) -> ns)
            |> Seq.map (fun (ns, xs) ->
                ns,
                xs
                |> Seq.map (fun (_, name, ctx) -> name, ctx)
                |> Seq.distinctBy (fun (name, _) -> name)
                |> Seq.sortBy fst
                |> Seq.toArray)
            |> Seq.map (fun (ns, names) ->
                let multipleNames = names |> Array.length > 1
                names |> Seq.map (fun (name, ctx) -> ns, name, ctx, multipleNames))
            |> Seq.concat
            |> Seq.map (fun (ns, name, ctx, multipleNames) -> openNamespaceFix ctx name ns multipleNames sourceText)

            candidates
            |> Seq.filter (fun (entity, _) -> not (entity.LastIdent.StartsWith "op_")) // Don't include qualified operator names. The resultant codefix won't compile because it won't be an infix operator anymore.
            |> Seq.map (fun (entity, _) -> entity.FullRelativeName, entity.Qualifier)
            |> Seq.distinct
            |> Seq.sort
            |> Seq.map (qualifySymbolFix context)

        }
        |> Seq.concat

    override _.FixableDiagnosticIds = ImmutableArray.Create("FS0039", "FS0043")

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let document = context.Document
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                let! sourceText = context.GetSourceTextAsync()

                let! parseResults, checkResults = document.GetFSharpParseAndCheckResultsAsync(nameof AddOpenCodeFixProvider)

                let line = sourceText.Lines.GetLineFromPosition(context.Span.End)
                _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): line → {Line}", context, line)
                let linePos = sourceText.Lines.GetLinePosition(context.Span.End)
                _logBlock.LogDebug("GetCodeFixIfAppliesAsync(context={Context}): linePos → {LinePos}", context, linePos)

                let! defines, langVersion = document.GetFsharpParsingOptionsAsync(nameof AddOpenCodeFixProvider)

                return
                    Tokenizer.getSymbolAtPosition (
                        document.Id,
                        sourceText,
                        context.Span.End,
                        document.FilePath,
                        defines,
                        SymbolLookupKind.Greedy,
                        false,
                        false,
                        Some langVersion,
                        context.CancellationToken
                    )
                    |> Option.filter (fun lexerSymbol ->
                        let symbolOpt =
                            checkResults.GetSymbolUseAtLocation(
                                Line.fromZ linePos.Line,
                                lexerSymbol.Ident.idRange.EndColumn,
                                line.ToString(),
                                lexerSymbol.FullIsland
                            )

                        match symbolOpt with
                        | None -> true
                        // this is for operators for FS0043
                        | Some symbol when PrettyNaming.IsLogicalOpName symbol.Symbol.DisplayName -> true
                        | _ -> false)
                    |> Option.bind (fun _ ->
                        let unresolvedIdentRange =
                            let startLinePos = sourceText.Lines.GetLinePosition context.Span.Start
                            let startPos = Position.fromZ startLinePos.Line startLinePos.Character
                            let endLinePos = sourceText.Lines.GetLinePosition context.Span.End
                            let endPos = Position.fromZ endLinePos.Line endLinePos.Character
                            Range.mkRange context.Document.FilePath startPos endPos

                        let isAttribute =
                            ParsedInput.GetEntityKind(unresolvedIdentRange.Start, parseResults.ParseTree) = Some EntityKind.Attribute

                        let entities =
                            assemblyContentProvider.GetAllEntitiesInProjectAndReferencedAssemblies checkResults
                            |> Array.collect (fun s ->
                                [|
                                    yield s.TopRequireQualifiedAccessParent, s.AutoOpenParent, s.Namespace, s.CleanedIdents
                                    if isAttribute then
                                        let lastIdent = s.CleanedIdents.[s.CleanedIdents.Length - 1]

                                        if
                                            lastIdent.EndsWith "Attribute"
                                            && s.Kind LookupType.Precise = EntityKind.Attribute
                                        then
                                            yield
                                                s.TopRequireQualifiedAccessParent,
                                                s.AutoOpenParent,
                                                s.Namespace,
                                                s.CleanedIdents
                                                |> Array.replace
                                                    (s.CleanedIdents.Length - 1)
                                                    (lastIdent.Substring(0, lastIdent.Length - 9))
                                |])

                        ParsedInput.GetLongIdentAt parseResults.ParseTree unresolvedIdentRange.End
                        |> Option.bind (fun longIdent ->
                            let maybeUnresolvedIdents =
                                longIdent
                                |> List.map (fun ident ->
                                    {
                                        _logBlock.LogDebug(">>> Entering maybeUnresolvedIdents()")
                                        _logBlock.LogDebug("maybeUnresolvedIdents(): Ident → {Ident}", Ident)
                                        _logBlock.LogDebug("maybeUnresolvedIdents(): Resolved → {Resolved}", Resolved)
                                        Ident = ident.idText
                                        _logBlock.LogDebug("<<< Exiting maybeUnresolvedIdents()")
                                        Resolved = not (ident.idRange = unresolvedIdentRange)
                                    })
                                |> List.toArray

                            let insertionPoint =
                                if document.Project.IsFSharpCodeFixesAlwaysPlaceOpensAtTopLevelEnabled then
                                    OpenStatementInsertionPoint.TopLevel
                                else
                                    OpenStatementInsertionPoint.Nearest

                            let createEntity =
                                ParsedInput.TryFindInsertionContext
                                    unresolvedIdentRange.StartLine
                                    parseResults.ParseTree
                                    maybeUnresolvedIdents
                                    insertionPoint

                            entities
                            |> Seq.map createEntity
                            |> Seq.concat
                            |> Seq.toList
                            |> getSuggestionsAsCodeFixes context sourceText
                            |> Seq.tryHead))

                    |> ValueOption.ofOption
            }
