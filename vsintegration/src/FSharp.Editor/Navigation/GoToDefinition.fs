// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Threading
open System.Threading.Tasks
open System.Collections.Immutable
open System.Diagnostics
open System.IO
open System.Linq

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.FindSymbols
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Navigation

open Microsoft.VisualStudio
open Microsoft.VisualStudio.Shell
open Microsoft.VisualStudio.LanguageServices

open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.EditorServices
open FSharp.Compiler.Text
open FSharp.Compiler.Text.Range
open FSharp.Compiler.Symbols
open System.Composition
open System.Text.RegularExpressions
open CancellableTasks
open Microsoft.VisualStudio.FSharp.Editor.Telemetry
open Microsoft.VisualStudio.Telemetry
open Microsoft.VisualStudio.Threading

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module private Symbol =
    let fullName (root: ISymbol) : string =
        _logBlock.LogDebug(">>> Entering fullName(root={Root})", root)
        let rec inner parts (sym: ISymbol) =
            _logBlock.LogDebug(">>> Entering inner(parts={Parts},sym={Sym})", parts, sym)
            match sym with
            | null ->
              _logBlock.LogDebug("<<< Exiting inner(parts={Parts},sym={Sym})", parts, sym)
              parts
            // TODO: do we have any other terminating cases?
            | sym when sym.Kind = SymbolKind.NetModule || sym.Kind = SymbolKind.Assembly -> parts
            | sym when sym.MetadataName <> "" -> inner (sym.MetadataName :: parts) sym.ContainingSymbol
            | sym -> inner parts sym.ContainingSymbol

        inner [] root |> String.concat "."

module private FindDeclExternalType =
    let rec tryOfRoslynType (typesym: ITypeSymbol) : FindDeclExternalType option =
        _logBlock.LogDebug(">>> Entering tryOfRoslynType(typesym={Typesym})", typesym)
        match typesym with
            _logBlock.LogDebug("<<< Exiting tryOfRoslynType(typesym={Typesym})", typesym)
        | :? IPointerTypeSymbol as ptrparam ->
            _logBlock.LogError("Exception in tryOfRoslynType(typesym={Typesym}): {Arg1}", typesym, ptrparam.getMessage())
            tryOfRoslynType ptrparam.PointedAtType
            |> Option.map FindDeclExternalType.Pointer
        | :? IArrayTypeSymbol as arrparam -> tryOfRoslynType arrparam.ElementType |> Option.map FindDeclExternalType.Array
        | :? ITypeParameterSymbol as typaram -> Some(FindDeclExternalType.TypeVar typaram.Name)
        | :? INamedTypeSymbol as namedTypeSym ->
            namedTypeSym.TypeArguments
            |> Seq.map tryOfRoslynType
            |> List.ofSeq
            |> Option.ofOptionList
            |> Option.map (fun genericArgs -> FindDeclExternalType.Type(Symbol.fullName typesym, genericArgs))
        | _ ->
            Debug.Assert(false, sprintf "GoToDefinitionService: Unexpected Roslyn type symbol subclass: %O" (typesym.GetType()))
            None

module private FindDeclExternalParam =

    let tryOfRoslynParameter (param: IParameterSymbol) : FindDeclExternalParam option =
        _logBlock.LogDebug(">>> Entering tryOfRoslynParameter(param={Param})", param)
        FindDeclExternalType.tryOfRoslynType param.Type
        _logBlock.LogDebug("<<< Exiting tryOfRoslynParameter(param={Param})", param)
        |> Option.map (fun ty -> FindDeclExternalParam.Create(ty, param.RefKind <> RefKind.None))

    let tryOfRoslynParameters (paramSyms: ImmutableArray<IParameterSymbol>) : FindDeclExternalParam list option =
        _logBlock.LogDebug(">>> Entering tryOfRoslynParameters(paramSyms={ParamSyms})", paramSyms)
        paramSyms |> Seq.map tryOfRoslynParameter |> Seq.toList |> Option.ofOptionList

module private ExternalSymbol =
    let rec ofRoslynSymbol (symbol: ISymbol) : (ISymbol * FindDeclExternalSymbol) list =
        _logBlock.LogDebug(">>> Entering ofRoslynSymbol(symbol={Symbol})", symbol)
        let container = Symbol.fullName symbol.ContainingSymbol

        _logBlock.LogDebug("<<< Exiting ofRoslynSymbol(symbol={Symbol})", symbol)
        match symbol with
        | :? INamedTypeSymbol as typesym ->
            _logBlock.LogError("Exception in ofRoslynSymbol(symbol={Symbol}): {Arg1}", symbol, typesym.getMessage())
            let fullTypeName = Symbol.fullName typesym

            let constructors =
                _logBlock.LogDebug(">>> Entering constructors()")
                typesym.InstanceConstructors
                |> Seq.choose<_, ISymbol * FindDeclExternalSymbol> (fun methsym ->
                    FindDeclExternalParam.tryOfRoslynParameters methsym.Parameters
                    |> Option.map (fun args ->
                      _logBlock.LogDebug("<<< Exiting constructors()")
                      upcast methsym, FindDeclExternalSymbol.Constructor(fullTypeName, args)))
                |> List.ofSeq

            (symbol, FindDeclExternalSymbol.Type fullTypeName) :: constructors

        | :? IMethodSymbol as methsym ->
            FindDeclExternalParam.tryOfRoslynParameters methsym.Parameters
            |> Option.map (fun args ->
                symbol, FindDeclExternalSymbol.Method(container, methsym.MetadataName, args, methsym.TypeParameters.Length))
            |> Option.toList

        | :? IPropertySymbol as propsym ->
            [
                upcast propsym, FindDeclExternalSymbol.Property(container, propsym.MetadataName)
            ]

        | :? IFieldSymbol as fieldsym ->
            [
                upcast fieldsym, FindDeclExternalSymbol.Field(container, fieldsym.MetadataName)
            ]

        | :? IEventSymbol as eventsym ->
            [
                upcast eventsym, FindDeclExternalSymbol.Event(container, eventsym.MetadataName)
            ]

        | _ -> []

type internal FSharpGoToDefinitionNavigableItem(document, sourceSpan) =
    inherit FSharpNavigableItem(Glyph.BasicFile, ImmutableArray.Empty, document, sourceSpan)

[<RequireQualifiedAccess>]
type internal FSharpGoToDefinitionResult =
    | NavigableItem of FSharpNavigableItem
    | ExternalAssembly of FSharpSymbolUse * MetadataReference seq

type internal GoToDefinition(metadataAsSource: FSharpMetadataAsSourceService) =

    let rec areTypesEqual (ty1: FSharpType) (ty2: FSharpType) =
        _logBlock.LogDebug(">>> Entering areTypesEqual(ty1={Ty1})", ty1)
        _logBlock.LogDebug("areTypesEqual(ty1={Ty1}): ty1 → {Ty11}", ty1, ty1)
        let ty1 = ty1.StripAbbreviations()
        _logBlock.LogDebug("<<< Exiting areTypesEqual(ty1={Ty1})", ty1)
        let ty2 = ty2.StripAbbreviations()

        _logBlock.LogDebug("areTypesEqual(ty1={Ty1}): ty2 → {Ty2}", ty1, ty2)
        let generic =
            _logBlock.LogDebug(">>> Entering generic()")
            ty1.IsGenericParameter && ty2.IsGenericParameter
            || (ty1.GenericArguments.Count = ty2.GenericArguments.Count
            _logBlock.LogDebug("<<< Exiting generic()")
                && (ty1.GenericArguments, ty2.GenericArguments) ||> Seq.forall2 areTypesEqual)

        if generic then
            true
        else
            let namesEqual = ty1.TypeDefinition.DisplayName = ty2.TypeDefinition.DisplayName
            let accessPathsEqual = ty1.TypeDefinition.AccessPath = ty2.TypeDefinition.AccessPath
            namesEqual && accessPathsEqual

    let tryFindExternalSymbolUse (targetSymbolUse: FSharpSymbolUse) (x: FSharpSymbolUse) =
        _logBlock.LogDebug(">>> Entering tryFindExternalSymbolUse(targetSymbolUse={TargetSymbolUse})", targetSymbolUse)
        match x.Symbol, targetSymbolUse.Symbol with
            _logBlock.LogDebug("<<< Exiting tryFindExternalSymbolUse(targetSymbolUse={TargetSymbolUse})", targetSymbolUse)
        | (:? FSharpEntity as symbol1), (:? FSharpEntity as symbol2) when x.IsFromDefinition -> symbol1.DisplayName = symbol2.DisplayName

        | (:? FSharpMemberOrFunctionOrValue as symbol1), (:? FSharpMemberOrFunctionOrValue as symbol2) ->
            symbol1.DisplayName = symbol2.DisplayName
            && (match symbol1.DeclaringEntity, symbol2.DeclaringEntity with
                | Some e1, Some e2 -> e1.CompiledName = e2.CompiledName
                | _ -> false)
            && symbol1.GenericParameters.Count = symbol2.GenericParameters.Count
            && symbol1.CurriedParameterGroups.Count = symbol2.CurriedParameterGroups.Count
            && ((symbol1.CurriedParameterGroups, symbol2.CurriedParameterGroups)
                ||> Seq.forall2 (fun pg1 pg2 ->
                    let pg1, pg2 = pg1.ToArray(), pg2.ToArray()
                    // We filter out/fixup first "unit" parameter in the group, since it just represents the `()` call notation, for example `"string".Clone()` will have one curried group with one parameter which type is unit.
                    let pg1 = // If parameter has no name and it's unit type, filter it out
                        if
                            pg1.Length > 0
                            && Option.isNone pg1[0].Name
                            && pg1[0].Type.StripAbbreviations().TypeDefinition.DisplayName = "Unit"
                        then
                            pg1[1..]
                        else
                            pg1

                    pg1.Length = pg2.Length
                    && ((pg1, pg2) ||> Seq.forall2 (fun p1 p2 -> areTypesEqual p1.Type p2.Type))))
            _logBlock.LogDebug("tryFindExternalSymbolUse(targetSymbolUse={TargetSymbolUse}): pg1 → {Pg1}", targetSymbolUse, pg1)
            _logBlock.LogDebug("tryFindExternalSymbolUse(targetSymbolUse={TargetSymbolUse}): pg1.Length → {Arg1}", targetSymbolUse, pg1.Length)
            _logBlock.LogDebug("tryFindExternalSymbolUse(targetSymbolUse={TargetSymbolUse}): symbol1.DisplayName → {Arg1}", targetSymbolUse, symbol1.DisplayName)
            && areTypesEqual symbol1.ReturnParameter.Type symbol2.ReturnParameter.Type
        | (:? FSharpField as symbol1), (:? FSharpField as symbol2) when x.IsFromDefinition ->
            symbol1.DisplayName = symbol2.DisplayName
            && (match symbol1.DeclaringEntity, symbol2.DeclaringEntity with
                | Some e1, Some e2 -> e1.CompiledName = e2.CompiledName
                | _ -> false)
        | (:? FSharpUnionCase as symbol1), (:? FSharpUnionCase as symbol2) ->
            symbol1.DisplayName = symbol2.DisplayName
            && symbol1.DeclaringEntity.CompiledName = symbol2.DeclaringEntity.CompiledName
        | _ -> false

    /// Use an origin document to provide the solution & workspace used to
    /// find the corresponding textSpan and INavigableItem for the range
    let rangeToNavigableItem (range: range, document: Document) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering rangeToNavigableItem(range={Range},document={Document})", range, document)
            let fileName =
                _logBlock.LogDebug(">>> Entering fileName()")
                try
                    _logBlock.LogDebug("<<< Exiting fileName()")
                    System.IO.Path.GetFullPath range.FileName
                with _ ->
                    _logBlock.LogError("Exception in fileName(): {Arg0}", _.Message)
                    range.FileName

            let refDocumentIds = document.Project.Solution.GetDocumentIdsWithFilePath fileName

            if not refDocumentIds.IsEmpty then
                let refDocumentId = refDocumentIds.First()
                let refDocument = document.Project.Solution.GetDocument refDocumentId
                let! cancellationToken = Async.CancellationToken
                let! refSourceText = refDocument.GetTextAsync(cancellationToken) |> Async.AwaitTask

                match RoslynHelpers.TryFSharpRangeToTextSpan(refSourceText, range) with
                | ValueNone -> return None
                | ValueSome refTextSpan -> return Some(FSharpGoToDefinitionNavigableItem(refDocument, refTextSpan))
            else
                return None
        }

    member _.TryGetExternalDeclarationAsync(targetSymbolUse: FSharpSymbolUse, metadataReferences: seq<MetadataReference>) =
        _logBlock.LogDebug(">>> Entering TryGetExternalDeclarationAsync(targetSymbolUse={TargetSymbolUse},metadataReferences={MetadataReferences})", targetSymbolUse, metadataReferences)
        let textOpt =
            _logBlock.LogDebug(">>> Entering textOpt()")
            match targetSymbolUse.Symbol with
                _logBlock.LogDebug("<<< Exiting textOpt()")
            | :? FSharpEntity as symbol -> symbol.TryGetMetadataText() |> Option.map (fun text -> text, symbol.DisplayName)
            | :? FSharpMemberOrFunctionOrValue as symbol ->
                symbol.ApparentEnclosingEntity
                |> Option.bind (fun entity -> entity.TryGetMetadataText() |> Option.map (fun text -> text, entity.DisplayName))

            | :? FSharpField as symbol ->
                match symbol.DeclaringEntity with
                | Some entity ->
                    let text = entity.TryGetMetadataText()
                    _logBlock.LogDebug("textOpt(): text → {Text}", text)

                    match text with
                    | Some text -> Some(text, entity.DisplayName)
                    | None -> None
                | None -> None
            | :? FSharpUnionCase as symbol ->
                symbol.DeclaringEntity.TryGetMetadataText()
                |> Option.map (fun text -> text, symbol.DisplayName)
            | _ -> None

        match textOpt with
        | None -> CancellableTask.singleton None
        | Some(text, fileName) ->
            foregroundCancellableTask {
                let! cancellationToken = CancellableTask.getCancellationToken ()
                do! ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken)

                let tmpProjInfo, tmpDocInfo =
                    _logBlock.LogDebug(">>> Entering tmpProjInfo(tmpDocInfo={TmpDocInfo})", tmpDocInfo)
                    MetadataAsSource.generateTemporaryDocument (
                        AssemblyIdentity(targetSymbolUse.Symbol.Assembly.QualifiedName),
                        fileName,
                        _logBlock.LogDebug("<<< Exiting tmpProjInfo(tmpDocInfo={TmpDocInfo})", tmpDocInfo)
                        metadataReferences
                    )

                let tmpShownDocOpt =
                    _logBlock.LogDebug(">>> Entering tmpShownDocOpt()")
                    metadataAsSource.ShowDocument(tmpProjInfo, tmpDocInfo.FilePath, SourceText.From(text.ToString()))

                match tmpShownDocOpt with
                | ValueNone -> return None
                | ValueSome tmpShownDoc ->
                    let! _, checkResults = tmpShownDoc.GetFSharpParseAndCheckResultsAsync("NavigateToExternalDeclaration")

                    let r =
                        // This tries to find the best possible location of the target symbol's location in the metadata source.
                        // We really should rely on symbol equality within FCS instead of doing it here,
                        //     but the generated metadata as source isn't perfect for symbol equality.
                        let symbols = checkResults.GetAllUsesOfAllSymbolsInFile(cancellationToken)

                        symbols
                        |> Seq.tryFindV (tryFindExternalSymbolUse targetSymbolUse)
                        _logBlock.LogDebug(">>> Entering r()")
                        _logBlock.LogDebug("<<< Exiting r()")
                        |> ValueOption.map (fun x -> x.Range)

                    let! span =
                        cancellableTask {
                            let! cancellationToken = CancellableTask.getCancellationToken ()

                            match r with
                            | ValueNone -> return TextSpan.empty
                            | ValueSome r ->
                                let! text = tmpShownDoc.GetTextAsync(cancellationToken)

                                match RoslynHelpers.TryFSharpRangeToTextSpan(text, r) with
                                | ValueSome span -> return span
                                | _ -> return TextSpan.empty
                        }

                    return Some(FSharpGoToDefinitionNavigableItem(tmpShownDoc, span) :> FSharpNavigableItem)
            }

    /// Helper function that is used to determine the navigation strategy to apply, can be tuned towards signatures or implementation files.
    member private _.FindSymbolHelper(originDocument: Document, originRange: range, sourceText: SourceText, preferSignature: bool) =
        let originTextSpan = RoslynHelpers.TryFSharpRangeToTextSpan(sourceText, originRange)

        match originTextSpan with
        | ValueNone -> CancellableTask.singleton None
        | ValueSome originTextSpan ->
            cancellableTask {
            _logBlock.LogDebug(">>> Entering private(originRange={OriginRange},sourceText={SourceText},preferSignature=<redacted>,bool={Bool})", originRange, sourceText, bool)
                let userOpName = "FindSymbolHelper"
                _logBlock.LogDebug("private(originRange={OriginRange},sourceText={SourceText},preferSignature=<redacted>,bool={Bool}): userOpName → {UserOpName}", originRange, sourceText, bool, userOpName)

                _logBlock.LogDebug("<<< Exiting private(originRange={OriginRange},sourceText={SourceText},preferSignature=<redacted>,bool={Bool})", originRange, sourceText, bool)
                let position = originTextSpan.Start
                let! lexerSymbol = originDocument.TryFindFSharpLexerSymbolAsync(position, SymbolLookupKind.Greedy, false, false, userOpName)

                match lexerSymbol with
                | None -> return None
                | Some lexerSymbol ->
                    let textLinePos = sourceText.Lines.GetLinePosition position
                    let fcsTextLineNumber = Line.fromZ textLinePos.Line
                    let lineText = (sourceText.Lines.GetLineFromPosition position).ToString()
                    _logBlock.LogDebug("private(originRange={OriginRange},sourceText={SourceText},preferSignature=<redacted>,bool={Bool}): lineText → {LineText}", originRange, sourceText, bool, lineText)
                    let idRange = lexerSymbol.Ident.idRange

                    let! ct = CancellableTask.getCancellationToken ()

                    let! _, checkFileResults = originDocument.GetFSharpParseAndCheckResultsAsync(nameof (GoToDefinition))

                    let fsSymbolUse =
                        _logBlock.LogDebug(">>> Entering fsSymbolUse()")
                        checkFileResults.GetSymbolUseAtLocation(fcsTextLineNumber, idRange.EndColumn, lineText, lexerSymbol.FullIsland)

                    match fsSymbolUse with
                    | None -> return None
                    | Some fsSymbolUse ->

                        let symbol = fsSymbolUse.Symbol
                        // if the tooltip was spawned in an implementation file and we have a range targeting
                        // a signature file, try to find the corresponding implementation file and target the
                        // desired symbol
                        if isSignatureFile fsSymbolUse.FileName && preferSignature = false then
                            let fsfilePath = Path.ChangeExtension(originRange.FileName, "fs")

                            if not (File.Exists fsfilePath) then
                                return None
                            else
                                let implDoc = originDocument.Project.Solution.TryGetDocumentFromPath fsfilePath

                                match implDoc with
                                | ValueNone -> return None
                                | ValueSome implDoc ->
                                    let! implSourceText = implDoc.GetTextAsync(ct)

                                    let! _, checkFileResults = implDoc.GetFSharpParseAndCheckResultsAsync(userOpName)

                                    let symbolUses =
                                        _logBlock.LogDebug(">>> Entering symbolUses()")
                                        checkFileResults.GetUsesOfSymbolInFile(symbol, cancellationToken = ct)

                                    let implSymbol = Array.tryHeadV symbolUses

                                    match implSymbol with
                                    | ValueNone -> return None
                                    | ValueSome implSymbol ->
                                        let implTextSpan =
                                            RoslynHelpers.TryFSharpRangeToTextSpan(implSourceText, implSymbol.Range)

                                        match implTextSpan with
                                        | ValueNone -> return None
                                        | ValueSome implTextSpan -> return Some(FSharpGoToDefinitionNavigableItem(implDoc, implTextSpan))
                        else
                            let targetDocument =
                                _logBlock.LogDebug(">>> Entering targetDocument()")
                                originDocument.Project.Solution.TryGetDocumentFromFSharpRange fsSymbolUse.Range

                            match targetDocument with
                            | None -> return None
                            | Some targetDocument ->
                                let! navItem = rangeToNavigableItem (fsSymbolUse.Range, targetDocument)
                                return navItem
            }

    /// if the symbol is defined in the given file, return its declaration location, otherwise use the targetSymbol to find the first
    /// instance of its presence in the provided source file. The first case is needed to return proper declaration location for
    /// recursive type definitions, where the first its usage may not be the declaration.
    member _.FindSymbolDeclarationInDocument(targetSymbolUse: FSharpSymbolUse, document: Document) =
        asyncMaybe {
        _logBlock.LogDebug(">>> Entering FindSymbolDeclarationInDocument(targetSymbolUse={TargetSymbolUse},document={Document})", targetSymbolUse, document)
            let filePath = document.FilePath
            let! ct = Async.CancellationToken |> liftAsync

            match targetSymbolUse.Symbol.DeclarationLocation with
            | Some decl when decl.FileName = filePath -> return decl
            | _ ->
                let! _, checkFileResults =
                    document.GetFSharpParseAndCheckResultsAsync("FindSymbolDeclarationInDocument")
                    |> CancellableTask.start ct
                    |> Async.AwaitTask
                    |> liftAsync

                let symbolUses = checkFileResults.GetUsesOfSymbolInFile targetSymbolUse.Symbol

                let! implSymbol =
                    symbolUses
                    |> Array.sortByDescending (fun x -> x.IsFromDefinition)
                    |> Array.tryHead

                return implSymbol.Range
        }

    member internal this.FindDefinitionAtPosition(originDocument: Document, position: int) =
        cancellableTask {
            let userOpName = "FindDefinitionAtPosition"
            let! cancellationToken = CancellableTask.getCancellationToken ()
            let! sourceText = originDocument.GetTextAsync(cancellationToken)
            let textLine = sourceText.Lines.GetLineFromPosition position
            let textLinePos = sourceText.Lines.GetLinePosition position
            let textLineString = textLine.ToString()
            let fcsTextLineNumber = Line.fromZ textLinePos.Line
            let lineText = (sourceText.Lines.GetLineFromPosition position).ToString()

            let! cancellationToken = CancellableTask.getCancellationToken ()

            let preferSignature = isSignatureFile originDocument.FilePath

            let! lexerSymbol = originDocument.TryFindFSharpLexerSymbolAsync(position, SymbolLookupKind.Greedy, false, false, userOpName)

            match lexerSymbol with
            | None -> return ValueNone
            | Some lexerSymbol ->

                let idRange = lexerSymbol.Ident.idRange

                let! _, checkFileResults = originDocument.GetFSharpParseAndCheckResultsAsync(userOpName)

                let declarations =
                    checkFileResults.GetDeclarationLocation(
                        fcsTextLineNumber,
                        idRange.EndColumn,
                        textLineString,
                        lexerSymbol.FullIsland,
                        _logBlock.LogDebug(">>> Entering declarations()")
                        _logBlock.LogDebug("<<< Exiting declarations()")
                        preferSignature
                    )

                let targetSymbolUse =
                    _logBlock.LogDebug(">>> Entering targetSymbolUse()")
                    checkFileResults.GetSymbolUseAtLocation(fcsTextLineNumber, idRange.EndColumn, lineText, lexerSymbol.FullIsland)

                match targetSymbolUse with
                | None -> return ValueNone
                | Some targetSymbolUse ->

                    match declarations with
                    | FindDeclResult.ExternalDecl(assembly, targetExternalSym) ->
                        let projectOpt =
                            _logBlock.LogDebug(">>> Entering projectOpt()")
                            originDocument.Project.Solution.Projects
                            _logBlock.LogDebug("<<< Exiting projectOpt()")
                            |> Seq.tryFindV (fun p -> p.AssemblyName.Equals(assembly, StringComparison.OrdinalIgnoreCase))

                        match projectOpt with
                        | ValueSome project ->
                            let! symbols = SymbolFinder.FindSourceDeclarationsAsync(project, (fun _ -> true), cancellationToken)

                            let roslynSymbols = Seq.collect ExternalSymbol.ofRoslynSymbol symbols

                            let symbol =
                                _logBlock.LogDebug(">>> Entering symbol()")
                                Seq.tryPickV
                                _logBlock.LogDebug("<<< Exiting symbol()")
                                    (fun (sym, externalSym) ->
                                        if externalSym = targetExternalSym then
                                            ValueSome sym
                                        else
                                            ValueNone)
                                    roslynSymbols

                            let location =
                                _logBlock.LogDebug(">>> Entering location()")
                                symbol
                                |> ValueOption.map (fun s ->
                                  _logBlock.LogDebug("<<< Exiting location()")
                                  s.Locations)
                                |> ValueOption.bind Seq.tryHeadV

                            match location with
                            | ValueNone -> return ValueNone
                            | ValueSome location ->

                                return
                                    ValueSome(
                                        FSharpGoToDefinitionResult.NavigableItem(
                                            FSharpGoToDefinitionNavigableItem(project.GetDocument(location.SourceTree), location.SourceSpan)
                                        ),
                                        idRange
                                    )
                        | _ ->
                            let metadataReferences = originDocument.Project.MetadataReferences
                            return ValueSome(FSharpGoToDefinitionResult.ExternalAssembly(targetSymbolUse, metadataReferences), idRange)

                    | FindDeclResult.DeclFound targetRange ->
                        // If the file is not associated with a document, it's considered external.
                        if not (originDocument.Project.Solution.ContainsDocumentWithFilePath(targetRange.FileName)) then
                            let metadataReferences = originDocument.Project.MetadataReferences
                            return ValueSome(FSharpGoToDefinitionResult.ExternalAssembly(targetSymbolUse, metadataReferences), idRange)
                        else if
                            // if goto definition is called as we are already at the declaration location of a symbol in
                            // either a signature or an implementation file then we jump to its respective position in the document
                            lexerSymbol.Range = targetRange
                        then
                            // jump from signature to the corresponding implementation
                            if isSignatureFile originDocument.FilePath then
                                let implFilePath = Path.ChangeExtension(originDocument.FilePath, "fs")

                                if not (File.Exists implFilePath) then
                                    return ValueNone
                                else
                                    let implDocument =
                                        _logBlock.LogDebug(">>> Entering implDocument()")
                                        originDocument.Project.Solution.TryGetDocumentFromPath implFilePath

                                    match implDocument with
                                    | ValueNone -> return ValueNone
                                    | ValueSome implDocument ->
                                        let! targetRange = this.FindSymbolDeclarationInDocument(targetSymbolUse, implDocument)

                                        match targetRange with
                                        | None -> return ValueNone
                                        | Some targetRange ->
                                            let! implSourceText = implDocument.GetTextAsync(cancellationToken)

                                            let implTextSpan =
                                                _logBlock.LogDebug(">>> Entering implTextSpan()")
                                                RoslynHelpers.TryFSharpRangeToTextSpan(implSourceText, targetRange)

                                            match implTextSpan with
                                            | ValueNone -> return ValueNone
                                            | ValueSome implTextSpan ->
                                                let navItem = FSharpGoToDefinitionNavigableItem(implDocument, implTextSpan)
                                                return ValueSome(FSharpGoToDefinitionResult.NavigableItem(navItem), idRange)

                            else // jump from implementation to the corresponding signature
                                let declarations =
                                    _logBlock.LogDebug(">>> Entering declarations()")
                                    checkFileResults.GetDeclarationLocation(
                                        fcsTextLineNumber,
                                        idRange.EndColumn,
                                        textLineString,
                                        lexerSymbol.FullIsland,
                                        _logBlock.LogDebug("<<< Exiting declarations()")
                                        true
                                    )

                                match declarations with
                                | FindDeclResult.DeclFound targetRange ->
                                    let sigDocument =
                                        _logBlock.LogDebug(">>> Entering sigDocument()")
                                        originDocument.Project.Solution.TryGetDocumentFromPath targetRange.FileName

                                    match sigDocument with
                                    | ValueNone -> return ValueNone
                                    | ValueSome sigDocument ->
                                        let! sigSourceText = sigDocument.GetTextAsync(cancellationToken)

                                        let sigTextSpan = RoslynHelpers.TryFSharpRangeToTextSpan(sigSourceText, targetRange)

                                        match sigTextSpan with
                                        | ValueNone -> return ValueNone
                                        | ValueSome sigTextSpan ->
                                            let navItem = FSharpGoToDefinitionNavigableItem(sigDocument, sigTextSpan)
                                            return ValueSome(FSharpGoToDefinitionResult.NavigableItem(navItem), idRange)
                                | _ -> return ValueNone
                        // when the target range is different follow the navigation convention of
                        // - gotoDefn origin = signature , gotoDefn destination = signature
                        // - gotoDefn origin = implementation, gotoDefn destination = implementation
                        else
                            let sigDocument =
                                originDocument.Project.Solution.TryGetDocumentFromPath targetRange.FileName

                            match sigDocument with
                            | ValueNone -> return ValueNone
                            | ValueSome sigDocument ->
                                let! sigSourceText = sigDocument.GetTextAsync(cancellationToken)
                                let sigTextSpan = RoslynHelpers.TryFSharpRangeToTextSpan(sigSourceText, targetRange)

                                match sigTextSpan with
                                | ValueNone -> return ValueNone
                                | ValueSome sigTextSpan ->
                                    // if the gotodef call originated from a signature and the returned target is a signature, navigate there
                                    if isSignatureFile targetRange.FileName && preferSignature then
                                        let navItem = FSharpGoToDefinitionNavigableItem(sigDocument, sigTextSpan)
                                        return ValueSome(FSharpGoToDefinitionResult.NavigableItem(navItem), idRange)
                                    else // we need to get an FSharpSymbol from the targetRange found in the signature
                                        // that symbol will be used to find the destination in the corresponding implementation file
                                        let implFilePath =
                                            _logBlock.LogDebug(">>> Entering implFilePath()")
                                            // Bugfix: apparently sigDocument not always is a signature file
                                            _logBlock.LogDebug("<<< Exiting implFilePath()")
                                            if isSignatureFile sigDocument.FilePath then
                                                Path.ChangeExtension(sigDocument.FilePath, "fs")
                                            else
                                                sigDocument.FilePath

                                        let implDocument =
                                            _logBlock.LogDebug(">>> Entering implDocument()")
                                            originDocument.Project.Solution.TryGetDocumentFromPath implFilePath

                                        match implDocument with
                                        | ValueNone -> return ValueNone
                                        | ValueSome implDocument ->
                                            let! targetRange = this.FindSymbolDeclarationInDocument(targetSymbolUse, implDocument)

                                            match targetRange with
                                            | None -> return ValueNone
                                            | Some targetRange ->
                                                let! implSourceText = implDocument.GetTextAsync(cancellationToken)

                                                let implTextSpan =
                                                    _logBlock.LogDebug(">>> Entering implTextSpan()")
                                                    RoslynHelpers.TryFSharpRangeToTextSpan(implSourceText, targetRange)

                                                match implTextSpan with
                                                | ValueNone -> return ValueNone
                                                | ValueSome implTextSpan ->
                                                    let navItem = FSharpGoToDefinitionNavigableItem(implDocument, implTextSpan)
                                                    return ValueSome(FSharpGoToDefinitionResult.NavigableItem(navItem), idRange)
                    | _ -> return ValueNone
        }

    /// find the declaration location (signature file/.fsi) of the target symbol if possible, fall back to definition
    member this.FindDeclarationOfSymbolAtRange(targetDocument: Document, symbolRange: range, targetSource: SourceText) =
        _logBlock.LogDebug(">>> Entering FindDeclarationOfSymbolAtRange(targetDocument={TargetDocument},symbolRange={SymbolRange},targetSource={TargetSource})", targetDocument, symbolRange, targetSource)
        this.FindSymbolHelper(targetDocument, symbolRange, targetSource, preferSignature = true)

    /// find the definition location (implementation file/.fs) of the target symbol
    member this.FindDefinitionOfSymbolAtRange(targetDocument: Document, symbolRange: range, targetSourceText: SourceText) =
        _logBlock.LogDebug(">>> Entering FindDefinitionOfSymbolAtRange(targetDocument={TargetDocument},symbolRange={SymbolRange},targetSourceText={TargetSourceText})", targetDocument, symbolRange, targetSourceText)
        this.FindSymbolHelper(targetDocument, symbolRange, targetSourceText, preferSignature = false)

    /// Construct a task that will return a navigation target for the implementation definition of the symbol
    /// at the provided position in the document.
    member this.FindDefinitionAsync(originDocument: Document, position: int) =
        _logBlock.LogDebug(">>> Entering FindDefinitionAsync(originDocument={OriginDocument},position={Position})", originDocument, position)
        this.FindDefinitionAtPosition(originDocument, position)

    /// Navigate to the position of the textSpan in the provided document
    /// used by quickinfo link navigation when the tooltip contains the correct destination range.
    member _.TryNavigateToTextSpan(document: Document, textSpan: TextSpan, cancellationToken: CancellationToken) =
        _logBlock.LogDebug(">>> Entering TryNavigateToTextSpan(document={Document},textSpan={TextSpan},cancellationToken=<redacted>)", document, textSpan)
        let navigableItem = FSharpGoToDefinitionNavigableItem(document, textSpan)
        _logBlock.LogDebug("<<< Exiting TryNavigateToTextSpan(document={Document},textSpan={TextSpan},cancellationToken=<redacted>)", document, textSpan)
        _logBlock.LogDebug("TryNavigateToTextSpan(document={Document},textSpan={TextSpan},cancellationToken=<redacted>): navigableItem → {NavigableItem}", document, textSpan, navigableItem)
        let workspace = document.Project.Solution.Workspace

        let navigationService =
            _logBlock.LogDebug(">>> Entering navigationService()")
            workspace.Services.GetService<IFSharpDocumentNavigationService>()

        navigationService.TryNavigateToSpan(workspace, navigableItem.Document.Id, navigableItem.SourceSpan, cancellationToken)
        |> ignore

    member _.NavigateToItem(navigableItem: FSharpNavigableItem, cancellationToken: CancellationToken) =
        _logBlock.LogDebug(">>> Entering NavigateToItem(navigableItem={NavigableItem},cancellationToken=<redacted>)", navigableItem)

        _logBlock.LogDebug("<<< Exiting NavigateToItem(navigableItem={NavigableItem},cancellationToken=<redacted>)", navigableItem)
        let workspace = navigableItem.Document.Project.Solution.Workspace

        let navigationService =
            workspace.Services.GetService<IFSharpDocumentNavigationService>()

        // Prefer open documents in the preview tab.
        let result =
            _logBlock.LogDebug(">>> Entering result()")
            navigationService.TryNavigateToSpan(workspace, navigableItem.Document.Id, navigableItem.SourceSpan, cancellationToken)

        result

    /// Find the declaration location (signature file/.fsi) of the target symbol if possible, fall back to definition
    member this.NavigateToSymbolDeclarationAsync(targetDocument: Document, targetSourceText: SourceText, symbolRange: range) =
        cancellableTask {
            let! item = this.FindDeclarationOfSymbolAtRange(targetDocument, symbolRange, targetSourceText)
        _logBlock.LogDebug(">>> Entering NavigateToSymbolDeclarationAsync(targetDocument={TargetDocument},targetSourceText={TargetSourceText},symbolRange={SymbolRange})", targetDocument, targetSourceText, symbolRange)

            match item with
            | None -> return false
            | Some item ->
                let! cancellationToken = CancellableTask.getCancellationToken ()
                return this.NavigateToItem(item, cancellationToken)
        }

    /// Find the definition location (implementation file/.fs) of the target symbol
    member this.NavigateToSymbolDefinitionAsync(targetDocument: Document, targetSourceText: SourceText, symbolRange: range) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering NavigateToSymbolDefinitionAsync(targetDocument={TargetDocument},targetSourceText={TargetSourceText},symbolRange={SymbolRange})", targetDocument, targetSourceText, symbolRange)
            let! item = this.FindDefinitionOfSymbolAtRange(targetDocument, symbolRange, targetSourceText)

            match item with
            | None -> return false
            | Some item ->
                let! cancellationToken = CancellableTask.getCancellationToken ()
                return this.NavigateToItem(item, cancellationToken)
        }

    member this.NavigateToExternalDeclarationAsync(targetSymbolUse: FSharpSymbolUse, metadataReferences: seq<MetadataReference>) =
        foregroundCancellableTask {
        _logBlock.LogDebug(">>> Entering NavigateToExternalDeclarationAsync(targetSymbolUse={TargetSymbolUse},metadataReferences={MetadataReferences})", targetSymbolUse, metadataReferences)
            let! cancellationToken = CancellableTask.getCancellationToken ()
            _logBlock.LogDebug("<<< Exiting NavigateToExternalDeclarationAsync(targetSymbolUse={TargetSymbolUse},metadataReferences={MetadataReferences})", targetSymbolUse, metadataReferences)

            match! this.TryGetExternalDeclarationAsync(targetSymbolUse, metadataReferences) with
            | Some navItem -> return this.NavigateToItem(navItem, cancellationToken)
            | None -> return false
        }

    member this.NavigateToExternalDeclaration
        (targetSymbolUse: FSharpSymbolUse, metadataReferences: seq<MetadataReference>, cancellationToken: CancellationToken)
        =

        let textOpt =
            match targetSymbolUse.Symbol with
            | :? FSharpEntity as symbol -> symbol.TryGetMetadataText() |> Option.map (fun text -> text, symbol.DisplayName)
            | :? FSharpMemberOrFunctionOrValue as symbol ->
                symbol.ApparentEnclosingEntity
                |> Option.bind (fun entity -> entity.TryGetMetadataText() |> Option.map (fun text -> text, entity.DisplayName))
            | :? FSharpField as symbol ->
                match symbol.DeclaringEntity with
                | Some entity ->
                    let text = entity.TryGetMetadataText()

                    match text with
                    | Some text -> Some(text, entity.DisplayName)
                    | None -> None
                | None -> None
            | :? FSharpUnionCase as symbol ->
                symbol.DeclaringEntity.TryGetMetadataText()
                |> Option.map (fun text -> text, symbol.DisplayName)
            | _ -> None

        match textOpt with
        | Some(text, fileName) ->
            let tmpProjInfo, tmpDocInfo =
                MetadataAsSource.generateTemporaryDocument (
                    AssemblyIdentity(targetSymbolUse.Symbol.Assembly.QualifiedName),
                    fileName,
                    metadataReferences
                )

            let tmpShownDocOpt =
                metadataAsSource.ShowDocument(tmpProjInfo, tmpDocInfo.FilePath, SourceText.From(text.ToString()))

            match tmpShownDocOpt with
            | ValueSome tmpShownDoc ->
                let goToAsync =
                    cancellableTask {
                    _logBlock.LogDebug(">>> Entering goToAsync()")

                        let! cancellationToken = CancellableTask.getCancellationToken ()

                        let! _, checkResults = tmpShownDoc.GetFSharpParseAndCheckResultsAsync("NavigateToExternalDeclaration")

                        let r =
                            _logBlock.LogDebug(">>> Entering r()")
                            // This tries to find the best possible location of the target symbol's location in the metadata source.
                            // We really should rely on symbol equality within FCS instead of doing it here,
                            //     but the generated metadata as source isn't perfect for symbol equality.
                            let symbols = checkResults.GetAllUsesOfAllSymbolsInFile(cancellationToken)
                            _logBlock.LogDebug("r(): symbols → {Symbols}", symbols)

                            _logBlock.LogDebug("<<< Exiting r()")
                            symbols
                            |> Seq.tryFindV (tryFindExternalSymbolUse targetSymbolUse)
                            |> ValueOption.map (fun x -> x.Range)
                            |> ValueOption.toOption

                        match r with
                        | None -> return TextSpan.empty
                        | Some r ->
                            let! text = tmpShownDoc.GetTextAsync(cancellationToken)

                            match RoslynHelpers.TryFSharpRangeToTextSpan(text, r) with
                            | ValueSome span -> return span
                            | _ -> return TextSpan.empty

                    _logBlock.LogDebug("<<< Exiting goToAsync()")
                    }

                let span = CancellableTask.runSynchronously cancellationToken goToAsync

                let navItem = FSharpGoToDefinitionNavigableItem(tmpShownDoc, span)
                this.NavigateToItem(navItem, cancellationToken)
            | _ -> false
        | _ -> false

type internal FSharpNavigation(metadataAsSource: FSharpMetadataAsSourceService, initialDoc: Document, thisSymbolUseRange: range) =

    let workspace = initialDoc.Project.Solution.Workspace
    let solution = workspace.CurrentSolution

    member _.IsTargetValid(range: range) =
        _logBlock.LogDebug(">>> Entering IsTargetValid(range={Range})", range)
        range <> rangeStartup
        && range <> thisSymbolUseRange
        && solution.TryGetDocumentIdFromFSharpRange(range, initialDoc.Project.Id)
        _logBlock.LogDebug("<<< Exiting IsTargetValid(range={Range})", range)
           |> Option.isSome

    member _.NavigateTo(range: range) =
        try
            ThreadHelper.JoinableTaskFactory.Run(
                SR.NavigatingTo(),
                (fun _progress cancellationToken ->
                    cancellableTask {
                        _logBlock.LogDebug(">>> Entering NavigateTo(range={Range})", range)
                        let targetDoc = solution.TryGetDocumentFromFSharpRange(range, initialDoc.Project.Id)
                        _logBlock.LogDebug("<<< Exiting NavigateTo(range={Range})", range)
                        _logBlock.LogDebug("NavigateTo(range={Range}): targetDoc → {TargetDoc}", range, targetDoc)

                        match targetDoc with
                        | None -> ()
                        | Some targetDoc ->

                            let! cancellationToken = CancellableTask.getCancellationToken ()

                            let! targetSource = targetDoc.GetTextAsync(cancellationToken)
                            let targetTextSpan = RoslynHelpers.TryFSharpRangeToTextSpan(targetSource, range)
                            _logBlock.LogDebug("NavigateTo(range={Range}): targetTextSpan → {TargetTextSpan}", range, targetTextSpan)

                            match targetTextSpan with
                            | ValueNone -> ()
                            | ValueSome targetTextSpan ->

                                let gtd = GoToDefinition(metadataAsSource)
                                _logBlock.LogDebug("NavigateTo(range={Range}): gtd → {Gtd}", range, gtd)

                                // Whenever possible:
                                //  - signature files (.fsi) should navigate to other signature files
                                //  - implementation files (.fs) should navigate to other implementation files
                                if isSignatureFile initialDoc.FilePath then
                                    // Target range will point to .fsi file if only there is one so we can just use Roslyn navigation service.
                                    do gtd.TryNavigateToTextSpan(targetDoc, targetTextSpan, cancellationToken)
                                else
                                    // Navigation request was made in a .fs file, so we try to find the implementation of the symbol at target range.
                                    // This is the part that may take some time, because of type checks involved.
                                    let! result = gtd.NavigateToSymbolDefinitionAsync(targetDoc, targetSource, range)

                                    if not result then
                                        // In case the above fails, we just navigate to target range.
                                        _logBlock.LogError("Exception in NavigateTo(range={Range}): {Arg1}", range, ValueNone.Message)
                                        do gtd.TryNavigateToTextSpan(targetDoc, targetTextSpan, cancellationToken)
                    }
                    |> CancellableTask.start cancellationToken),
                // Default wait time before VS shows the dialog allowing to cancel the long running task is 2 seconds.
                // This seems a bit too long to leave the user without any feedback, so we shorten it to 1 second.
                // Note: it seems anything less than 1 second will get rounded down to zero, resulting in flashing dialog
                // on each navigation, so 1 second is as low as we cen get from JoinableTaskFactory.
                TimeSpan.FromSeconds 1
            )
        with :? OperationCanceledException ->
            ()

    member _.FindDefinitionsAsync(position) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering FindDefinitionsAsync(position={Position})", position)
            let gtd = GoToDefinition(metadataAsSource)
            _logBlock.LogDebug("<<< Exiting FindDefinitionsAsync(position={Position})", position)
            _logBlock.LogDebug("FindDefinitionsAsync(position={Position}): gtd → {Gtd}", position, gtd)
            let! result = gtd.FindDefinitionAtPosition(initialDoc, position)

            match result with
            | ValueSome(FSharpGoToDefinitionResult.NavigableItem(navItem), _) -> return ImmutableArray.create navItem
            | ValueSome(FSharpGoToDefinitionResult.ExternalAssembly(targetSymbolUse, metadataReferences), _) ->
                match! gtd.TryGetExternalDeclarationAsync(targetSymbolUse, metadataReferences) with
                | Some navItem -> return ImmutableArray.Create navItem
                | _ -> return ImmutableArray.empty
            | _ -> return ImmutableArray.empty
        }

    member _.TryGoToDefinition(position, cancellationToken) =
        _logBlock.LogDebug(">>> Entering TryGoToDefinition(position={Position},cancellationToken=<redacted>)", position)
        // Once we migrate to Roslyn-exposed MAAS and sourcelink (https://github.com/dotnet/fsharp/issues/13951), this can be a "normal" task
        // Wrap this in a try/with as if the user clicks "Cancel" on the thread dialog, we'll be cancelled.
        // Task.Wait throws an exception if the task is cancelled, so be sure to catch it.
        _logBlock.LogDebug("<<< Exiting TryGoToDefinition(position={Position},cancellationToken=<redacted>)", position)
        try
            use _ =
                TelemetryReporter.ReportSingleEventWithDuration(TelemetryEvents.GoToDefinition, [||])

            let gtd = GoToDefinition(metadataAsSource)
            _logBlock.LogDebug("TryGoToDefinition(position={Position},cancellationToken=<redacted>): gtd → {Gtd}", position, gtd)
            let gtdTask = gtd.FindDefinitionAsync (initialDoc, position) cancellationToken
            _logBlock.LogDebug("TryGoToDefinition(position={Position},cancellationToken=<redacted>): gtdTask → {GtdTask}", position, gtdTask)

            gtdTask.Wait()

            if gtdTask.Status = TaskStatus.RanToCompletion && gtdTask.Result.IsSome then
                match gtdTask.Result with
                | ValueSome(FSharpGoToDefinitionResult.NavigableItem(navItem), _) ->
                    gtd.NavigateToItem(navItem, cancellationToken) |> ignore
                    true
                | ValueSome(FSharpGoToDefinitionResult.ExternalAssembly(targetSymbolUse, metadataReferences), _) ->
                    gtd.NavigateToExternalDeclaration(targetSymbolUse, metadataReferences, cancellationToken)
                    |> ignore

                    true
                | _ -> false
            else
                false
        with exc ->
            _logBlock.LogError("Exception in TryGoToDefinition(position={Position},cancellationToken=<redacted>): {Arg2}", position, exc.Message)
            TelemetryReporter.ReportFault(TelemetryEvents.GoToDefinition, FaultSeverity.General, exc)
            false

[<RequireQualifiedAccess>]
type internal SymbolMemberType =
    | Event
    | Property
    | Method
    | Constructor
    | Other

type internal SymbolPath =
    {
        EntityPath: string list
        MemberOrValName: string
        GenericParameters: int
    }

[<RequireQualifiedAccess>]
type internal DocCommentId =
    | Member of SymbolPath * SymbolMemberType: SymbolMemberType
    | Field of SymbolPath
    | Type of EntityPath: string list
    | None

type FSharpNavigableLocation(metadataAsSource: FSharpMetadataAsSourceService, symbolRange: range, project: Project) =
    interface IFSharpNavigableLocation with
        member _.NavigateToAsync(_options: FSharpNavigationOptions2, cancellationToken: CancellationToken) : Task<bool> =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering NavigateToAsync(_options={_options},cancellationToken=<redacted>)", _options)
                let targetPath = symbolRange.FileName
                _logBlock.LogDebug("<<< Exiting NavigateToAsync(_options={_options},cancellationToken=<redacted>)", _options)

                let! cancellationToken = CancellableTask.getCancellationToken ()

                let targetDoc =
                    _logBlock.LogDebug(">>> Entering targetDoc()")
                    project.Solution.TryGetDocumentFromFSharpRange(symbolRange, project.Id)

                match targetDoc with
                | None -> return false
                | Some targetDoc ->
                    let! targetSource = targetDoc.GetTextAsync(cancellationToken)
                    let gtd = GoToDefinition(metadataAsSource)

                    let (|Signature|Implementation|) filepath =
                        if isSignatureFile filepath then
                            Signature
                        else
                            Implementation

                    match targetPath with
                    | Signature -> return! gtd.NavigateToSymbolDefinitionAsync(targetDoc, targetSource, symbolRange)
                    | Implementation -> return! gtd.NavigateToSymbolDeclarationAsync(targetDoc, targetSource, symbolRange)
            }
            |> CancellableTask.start cancellationToken

[<Export(typeof<IFSharpCrossLanguageSymbolNavigationService>)>]
[<Export(typeof<FSharpCrossLanguageSymbolNavigationService>)>]
type FSharpCrossLanguageSymbolNavigationService() =
    let componentModel =
        _logBlock.LogDebug(">>> Entering componentModel()")
        Package.GetGlobalService(typeof<ComponentModelHost.SComponentModel>) :?> ComponentModelHost.IComponentModel

    let workspace = componentModel.GetService<VisualStudioWorkspace>()

    let metadataAsSource =
        _logBlock.LogDebug(">>> Entering metadataAsSource()")
        componentModel.DefaultExportProvider.GetExport<FSharpMetadataAsSourceService>().Value

    let tryFindFieldByName (name: string) (e: FSharpEntity) =
        _logBlock.LogDebug(">>> Entering tryFindFieldByName(name={Name})", name)
        let fields =
            _logBlock.LogDebug(">>> Entering fields()")
            e.FSharpFields
            |> Seq.filter (fun x ->
              _logBlock.LogDebug("<<< Exiting fields()")
              x.DisplayName = name && not x.IsCompilerGenerated)
            |> Seq.map (fun e -> e.DeclarationLocation)

        if fields.Count() <= 0 && (e.IsFSharpUnion || e.IsFSharpRecord) then
            Seq.singleton e.DeclarationLocation
        else
            fields

    let tryFindValByNameAndType
        (name: string)
        (symbolMemberType: SymbolMemberType)
        (genericParametersCount: int)
        (e: FSharpEntity)
        (entities: FSharpMemberOrFunctionOrValue seq)
        =

        let defaultFilter (e: FSharpMemberOrFunctionOrValue) =
            _logBlock.LogDebug(">>> Entering defaultFilter(e={E})", e)
            (e.DisplayName = name || e.CompiledName = name)
            _logBlock.LogDebug("<<< Exiting defaultFilter(e={E})", e)
            && e.GenericParameters.Count = genericParametersCount

        let isProperty (e: FSharpMemberOrFunctionOrValue) = defaultFilter e && e.IsProperty
        let isConstructor (e: FSharpMemberOrFunctionOrValue) = defaultFilter e && e.IsConstructor

        let getLocation (e: FSharpMemberOrFunctionOrValue) = e.DeclarationLocation

        let filteredEntities: range seq =
            _logBlock.LogDebug(">>> Entering filteredEntities(range={Range},seq={Seq})", range, seq)
            match symbolMemberType with
            | SymbolMemberType.Other
            | SymbolMemberType.Method -> entities |> Seq.filter defaultFilter |> Seq.map getLocation
            // F# record-specific logic, if navigating to the record's ctor, then navigate to record declaration.
            // If we navigating to F# record property, we first check if it's "custom" property, if it's one of the record fields, we search for it in the fields.
            | SymbolMemberType.Constructor when e.IsFSharpRecord -> Seq.singleton e.DeclarationLocation
            | SymbolMemberType.Property when e.IsFSharpRecord ->
                let properties = entities |> Seq.filter isProperty |> Seq.map getLocation
                let fields = tryFindFieldByName name e
                Seq.append properties fields
            | SymbolMemberType.Constructor ->
              _logBlock.LogDebug("<<< Exiting filteredEntities(range={Range},seq={Seq})", range, seq)
              entities |> Seq.filter isConstructor |> Seq.map getLocation
            // When navigating to property for the record, it will be in members bag for custom ones, but will be in the fields in fields.
            | SymbolMemberType.Event // Events are just properties`
            | SymbolMemberType.Property -> entities |> Seq.filter isProperty |> Seq.map getLocation

        filteredEntities

    let tryFindVal
        (name: string)
        (documentCommentId: string)
        (symbolMemberType: SymbolMemberType)
        (genericParametersCount: int)
        (e: FSharpEntity)
        =
        let entities = e.TryGetMembersFunctionsAndValues()

        // First, try and find entity by exact xml signature, return if found,
        // otherwise, just try and match by parsed name and number of arguments.

        let entitiesByXmlSig =
            entities
            |> Seq.filter (fun e -> e.XmlDocSig = documentCommentId)
            |> Seq.map (fun e -> e.DeclarationLocation)

        if Seq.isEmpty entitiesByXmlSig then
            tryFindValByNameAndType name symbolMemberType genericParametersCount e entities
        else
            entitiesByXmlSig

    /// Convert a documentation comment ID to a navigation path.
    /// Uses the shared XmlDocSigParser from FSharp.Compiler.Symbols.
    static member internal DocCommentIdToPath(docId: string) =
        // Use the shared parser from FSharp.Compiler.Symbols
        match XmlDocSigParser.parseDocCommentId docId with
        | ParsedDocCommentId.Type path -> DocCommentId.Type path

        | ParsedDocCommentId.Member(typePath, memberName, genericArity, kind) ->
            // Convert constructor name format (.ctor in parser, ``.ctor`` needed for F# lookup)
            let memberOrValName = if memberName = ".ctor" then "``.ctor``" else memberName

            let symbolMemberType =
                match kind with
                | DocCommentIdKind.Method ->
                    if memberName = ".ctor" then
                        SymbolMemberType.Constructor
                    else
                        SymbolMemberType.Method
                | DocCommentIdKind.Property -> SymbolMemberType.Property
                | DocCommentIdKind.Event -> SymbolMemberType.Event
                | _ -> SymbolMemberType.Other

            DocCommentId.Member(
                {
                    EntityPath = typePath
                    MemberOrValName = memberOrValName
                    GenericParameters = genericArity
                },
                symbolMemberType
            )

        | ParsedDocCommentId.Field(typePath, fieldName) ->
            DocCommentId.Field
                {
                    EntityPath = typePath
                    MemberOrValName = fieldName
                    GenericParameters = 0
                }

        | ParsedDocCommentId.None -> DocCommentId.None

    interface IFSharpCrossLanguageSymbolNavigationService with
        member _.TryGetNavigableLocationAsync
            (assemblyName: string, documentationCommentId: string, cancellationToken: CancellationToken)
            : Task<IFSharpNavigableLocation> =
            let path =
                FSharpCrossLanguageSymbolNavigationService.DocCommentIdToPath documentationCommentId

            cancellableTask {
                let projects =
                    workspace.CurrentSolution.Projects
                    |> Seq.filter (fun p -> p.IsFSharp && p.AssemblyName = assemblyName)

                let mutable locations = Seq.empty

                for project in projects do
                    let! checker, _, _, options = project.GetFSharpCompilationOptionsAsync()
                    let! result = checker.ParseAndCheckProject(options)

                    match path with
                    | DocCommentId.Member({
                                              EntityPath = entityPath
                                              MemberOrValName = memberOrVal
                                              GenericParameters = genericParametersCount
                                          },
                                          memberType) ->
                        let entity = result.AssemblySignature.FindEntityByPath(entityPath)

                        entity
                        |> Option.iter (fun e ->
                            locations <-
                                e
                                |> tryFindVal memberOrVal documentationCommentId memberType genericParametersCount
                                |> Seq.map (fun m -> (m, project))
                                |> Seq.append locations)
                    | DocCommentId.Field {
                                             EntityPath = entityPath
                                             MemberOrValName = memberOrVal
                                         } ->
                        let entity = result.AssemblySignature.FindEntityByPath(entityPath)

                        entity
                        |> Option.iter (fun e ->
                            locations <-
                                e
                                |> tryFindFieldByName memberOrVal
                                |> Seq.map (fun m -> (m, project))
                                |> Seq.append locations)
                    | DocCommentId.Type entityPath ->
                        let entity = result.AssemblySignature.FindEntityByPath(entityPath)

                        entity
                        |> Option.iter (fun e -> locations <- Seq.append locations [ e.DeclarationLocation, project ])
                    | DocCommentId.None -> ()

                // TODO: Figure out the way of giving the user choice where to navigate, if there are more than one result
                // For now, we only take 1st one, since it's usually going to be only one result (given we process names correctly).
                // More results can theoretically be returned in case of method overloads, or when we have both signature and implementation files.
                if locations.Count() >= 1 then
                    let (location, project) = locations.First()
                    return FSharpNavigableLocation(metadataAsSource, location, project) :> IFSharpNavigableLocation
                else
                    return Unchecked.defaultof<_> // returning null here, so Roslyn can fallback to default source-as-metadata implementation.
            }
            |> CancellableTask.start cancellationToken
