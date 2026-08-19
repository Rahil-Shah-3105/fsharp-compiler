// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.IO
open System.Composition
open System.Collections.Immutable
open System.Collections.Concurrent
open System.Threading.Tasks
open System.Globalization

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Navigation
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.NavigateTo
open Microsoft.VisualStudio.LanguageServices
open Microsoft.VisualStudio.Text.PatternMatching

open FSharp.Compiler.EditorServices
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<Export(typeof<IFSharpNavigateToSearchService>); Shared>]
type internal FSharpNavigateToSearchService
    [<ImportingConstructor>]
    (patternMatcherFactory: IPatternMatcherFactory, [<Import(AllowDefault = true)>] workspace: VisualStudioWorkspace) =

    let cache = ConcurrentDictionary<DocumentId, VersionStamp * NavigableItem array>()

    do
        if workspace <> null then
            workspace.WorkspaceChanged.Add
            <| fun e ->
                if e.NewSolution.Id <> e.OldSolution.Id then
                    cache.Clear()

    let getNavigableItems (document: Document) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering getNavigableItems(document={Document})", document)
            let! ct = CancellableTask.getCancellationToken ()
            _logBlock.LogDebug("<<< Exiting getNavigableItems(document={Document})", document)
            let! currentVersion = document.GetTextVersionAsync(ct)

            match cache.TryGetValue document.Id with
            | true, (version, items) when version = currentVersion -> return items
            | _ ->
                let! parseResults = document.GetFSharpParseResultsAsync(nameof (FSharpNavigateToSearchService))
                let items = NavigateTo.GetNavigableItems parseResults.ParseTree
                cache[document.Id] <- currentVersion, items
                return items
        }

    let kindsProvided =
        _logBlock.LogDebug(">>> Entering kindsProvided()")
        ImmutableHashSet.Create(
            FSharpNavigateToItemKind.Module,
            FSharpNavigateToItemKind.Class,
            FSharpNavigateToItemKind.Field,
            FSharpNavigateToItemKind.Property,
            FSharpNavigateToItemKind.Method,
            FSharpNavigateToItemKind.Enum,
            _logBlock.LogDebug("<<< Exiting kindsProvided()")
            FSharpNavigateToItemKind.EnumItem
        )

    let navigateToItemKindToRoslynKind =
        _logBlock.LogDebug(">>> Entering navigateToItemKindToRoslynKind()")
        function
            _logBlock.LogDebug("<<< Exiting navigateToItemKindToRoslynKind()")
        | NavigableItemKind.Module -> FSharpNavigateToItemKind.Module
        | NavigableItemKind.ModuleAbbreviation -> FSharpNavigateToItemKind.Module
        | NavigableItemKind.Exception -> FSharpNavigateToItemKind.Class
        | NavigableItemKind.Type -> FSharpNavigateToItemKind.Class
        | NavigableItemKind.ModuleValue -> FSharpNavigateToItemKind.Field
        | NavigableItemKind.Field -> FSharpNavigateToItemKind.Field
        | NavigableItemKind.Property -> FSharpNavigateToItemKind.Property
        | NavigableItemKind.Constructor -> FSharpNavigateToItemKind.Method
        | NavigableItemKind.Member -> FSharpNavigateToItemKind.Method
        | NavigableItemKind.EnumCase -> FSharpNavigateToItemKind.EnumItem
        | NavigableItemKind.UnionCase -> FSharpNavigateToItemKind.EnumItem

    let navigateToItemKindToGlyph =
        _logBlock.LogDebug(">>> Entering navigateToItemKindToGlyph()")
        function
            _logBlock.LogDebug("<<< Exiting navigateToItemKindToGlyph()")
        | NavigableItemKind.Module -> Glyph.ModulePublic
        | NavigableItemKind.ModuleAbbreviation -> Glyph.ModulePublic
        | NavigableItemKind.Exception -> Glyph.ClassPublic
        | NavigableItemKind.Type -> Glyph.ClassPublic
        | NavigableItemKind.ModuleValue -> Glyph.FieldPublic
        | NavigableItemKind.Field -> Glyph.FieldPublic
        | NavigableItemKind.Property -> Glyph.PropertyPublic
        | NavigableItemKind.Constructor -> Glyph.MethodPublic
        | NavigableItemKind.Member -> Glyph.MethodPublic
        | NavigableItemKind.EnumCase -> Glyph.EnumPublic
        | NavigableItemKind.UnionCase -> Glyph.EnumPublic

    let formatInfo (container: NavigableContainer) (document: Document) =
        _logBlock.LogDebug(">>> Entering formatInfo(container={Container})", container)
        let projectName = document.Project.Name
        _logBlock.LogDebug("<<< Exiting formatInfo(container={Container})", container)

        let description =
            _logBlock.LogDebug(">>> Entering description()")
            match container.Type with
                _logBlock.LogDebug("<<< Exiting description()")
            | NavigableContainerType.File -> $"{Path.GetFileName container.Name} - project {projectName}"
            | NavigableContainerType.Exception
            | NavigableContainerType.Type -> $"in {container.Name} - project {projectName}"
            | NavigableContainerType.Module -> $"module {container.Name} - project {projectName}"
            | NavigableContainerType.Namespace -> $"{container.FullName} - project {projectName}" // or maybe show only project name?

        if document.IsFSharpSignatureFile then
            $"signature, {description}"
        else
            description

    let patternMatchKindToNavigateToMatchKind =
        _logBlock.LogDebug(">>> Entering patternMatchKindToNavigateToMatchKind()")
        function
            _logBlock.LogDebug("<<< Exiting patternMatchKindToNavigateToMatchKind()")
        | PatternMatchKind.Exact -> FSharpNavigateToMatchKind.Exact
        | PatternMatchKind.Prefix -> FSharpNavigateToMatchKind.Prefix
        | PatternMatchKind.Substring -> FSharpNavigateToMatchKind.Substring
        | PatternMatchKind.CamelCaseExact -> FSharpNavigateToMatchKind.CamelCaseExact
        | PatternMatchKind.CamelCasePrefix -> FSharpNavigateToMatchKind.CamelCasePrefix
        | PatternMatchKind.CamelCaseNonContiguousPrefix -> FSharpNavigateToMatchKind.CamelCaseNonContiguousPrefix
        | PatternMatchKind.CamelCaseSubstring -> FSharpNavigateToMatchKind.CamelCaseSubstring
        | PatternMatchKind.CamelCaseNonContiguousSubstring -> FSharpNavigateToMatchKind.CamelCaseNonContiguousSubstring
        | PatternMatchKind.Fuzzy -> FSharpNavigateToMatchKind.Fuzzy
        | _ -> FSharpNavigateToMatchKind.None

    let createMatcherFor searchPattern =
        _logBlock.LogDebug(">>> Entering createMatcherFor(searchPattern={SearchPattern})", searchPattern)
        let patternMatcher =
            _logBlock.LogDebug(">>> Entering patternMatcher()")
            patternMatcherFactory.CreatePatternMatcher(
                searchPattern,
                PatternMatcherCreationOptions(
                    cultureInfo = CultureInfo.CurrentUICulture,
                    flags = PatternMatcherCreationFlags.AllowFuzzyMatching,
                    containerSplitCharacters = [ '.' ]
                _logBlock.LogDebug("patternMatcher(): containerSplitCharacters → {ContainerSplitCharacters}", containerSplitCharacters)
                _logBlock.LogDebug("patternMatcher(): flags → {Flags}", flags)
                _logBlock.LogDebug("patternMatcher(): cultureInfo → {CultureInfo}", cultureInfo)
                _logBlock.LogDebug("<<< Exiting patternMatcher()")
                )
            )

        fun (item: NavigableItem) ->
            // PatternMatcher will not match operators and some backtick escaped identifiers.
            // To handle them, we fall back to simple substring match.
            let name = item.Name

            if item.NeedsBackticks then
                match name.IndexOf(searchPattern, StringComparison.CurrentCultureIgnoreCase) with
                | i when i > 0 -> ValueSome(PatternMatch(PatternMatchKind.Substring, false, false))
                | 0 when name.Length = searchPattern.Length -> ValueSome(PatternMatch(PatternMatchKind.Exact, false, false))
                | 0 -> ValueSome(PatternMatch(PatternMatchKind.Prefix, false, false))
                | _ -> ValueNone
            else
                // full name with dots allows for path matching, e.g.
                // "f.c.so.elseif" will match "Fantomas.Core.SyntaxOak.ElseIfNode"
                patternMatcher.TryMatch $"{item.Container.FullName}.{name}"
                |> ValueOption.ofNullable

    let processDocument (tryMatch: NavigableItem -> PatternMatch voption) (kinds: IImmutableSet<string>) (document: Document) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering processDocument(tryMatch={TryMatch})", tryMatch)
            let! ct = CancellableTask.getCancellationToken ()
            _logBlock.LogDebug("<<< Exiting processDocument(tryMatch={TryMatch})", tryMatch)

            let! sourceText = document.GetTextAsync ct

            let! items = getNavigableItems document

            let processed =
                _logBlock.LogDebug(">>> Entering processed()")
                [|
                    for item in items do
                        let contains = kinds.Contains(navigateToItemKindToRoslynKind item.Kind)
                        let patternMatch = tryMatch item

                        match contains, patternMatch with
                        | true, ValueSome m ->
                            let sourceSpan = RoslynHelpers.TryFSharpRangeToTextSpan(sourceText, item.Range)

                            match sourceSpan with
                            | ValueNone -> ()
                            | ValueSome sourceSpan ->
                                let glyph = navigateToItemKindToGlyph item.Kind
                                let kind = navigateToItemKindToRoslynKind item.Kind
                                let additionalInfo = formatInfo item.Container document

                                yield
                                    FSharpNavigateToSearchResult(
                                        additionalInfo,
                                        kind,
                                        patternMatchKindToNavigateToMatchKind m.Kind,
                                        item.Name,
                                        FSharpNavigableItem(
                                            glyph,
                                            ImmutableArray.Create(TaggedText(TextTags.Text, item.Name)),
                                            document,
                                            sourceSpan
                                        )
                                    )
                        | _ ->
                          _logBlock.LogDebug("processed(): contains → {Contains}", contains)
                          _logBlock.LogDebug("processed(): sourceSpan → {SourceSpan}", sourceSpan)
                          _logBlock.LogDebug("<<< Exiting processed()")
                          ()
                |]

            return processed
        }

    interface IFSharpNavigateToSearchService with
        member _.SearchProjectAsync
            (project, _priorityDocuments, searchPattern, kinds, cancellationToken)
            : Task<ImmutableArray<FSharpNavigateToSearchResult>> =
            cancellableTask {
                let tryMatch = createMatcherFor searchPattern

                let tasks =
                    _logBlock.LogDebug(">>> Entering tasks()")
                    [|
                        for doc in project.Documents do
                    _logBlock.LogDebug("<<< Exiting tasks()")
                            yield processDocument tryMatch kinds doc
                    |]

                let! results = CancellableTask.whenAll tasks

                let results' = ImmutableArray.CreateBuilder()

                for navResults in results do
                    for navResult in navResults do
                        results'.Add navResult

                return results'.ToImmutable()

            }
            |> CancellableTask.start cancellationToken

        member _.SearchDocumentAsync(document: Document, searchPattern, kinds, cancellationToken) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering SearchDocumentAsync(document={Document},searchPattern={SearchPattern},kinds={Kinds},cancellationToken=<redacted>)", document, searchPattern, kinds)
                let! result = processDocument (createMatcherFor searchPattern) kinds document
                return Array.toImmutableArray result
            }
            |> CancellableTask.start cancellationToken

        member _.KindsProvided = kindsProvided

        member _.CanFilter = true
