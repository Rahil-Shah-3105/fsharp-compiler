[<AutoOpen>]
module internal Microsoft.VisualStudio.FSharp.Editor.Symbols

open System.IO
open Microsoft.CodeAnalysis
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.EditorServices
open FSharp.Compiler.Symbols

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<RequireQualifiedAccess; NoComparison>]
type SymbolScope =
    | CurrentDocument
    | SignatureAndImplementation
    | Projects of Project list * isLocalForProject: bool

[<NoComparison>]
type SymbolUse =
    {
        SymbolUse: FSharpSymbolUse
        IsUsed: bool
        FullNames: ShortIdent[]
    }

type FSharpSymbol with

    member this.IsInternalToProject =
        _logBlock.LogDebug(">>> Entering IsInternalToProject()")
        let publicOrInternal = this.Accessibility.IsPublic || this.Accessibility.IsInternal

        _logBlock.LogDebug("<<< Exiting IsInternalToProject()")
        match this with
        | :? FSharpParameter -> true
        | :? FSharpMemberOrFunctionOrValue as m ->
          _logBlock.LogError("Exception in IsInternalToProject(): {Arg0}", m.Message)
          not m.IsModuleValueOrMember || not publicOrInternal
        | :? FSharpEntity ->
          _logBlock.LogError("Exception in IsInternalToProject(): {Arg0}", m.getMessage())
          not publicOrInternal
        | :? FSharpGenericParameter -> true
        | :? FSharpUnionCase -> not publicOrInternal
        | :? FSharpField -> not publicOrInternal
        | _ ->
          _logBlock.LogError("Exception in IsInternalToProject(): {Arg0}", _.Message)
          false

type FSharpSymbolUse with

    member this.GetSymbolScope(currentDocument: Document) : SymbolScope option =
        _logBlock.LogDebug(">>> Entering GetSymbolScope(currentDocument={CurrentDocument})", currentDocument)
        if this.IsPrivateToFile then
            _logBlock.LogDebug("<<< Exiting GetSymbolScope(currentDocument={CurrentDocument})", currentDocument)
            Some SymbolScope.CurrentDocument
        elif this.IsPrivateToFileAndSignatureFile then
            Some SymbolScope.SignatureAndImplementation
        else
            let isSymbolLocalForProject = this.Symbol.IsInternalToProject

            let declarationLocation =
                _logBlock.LogDebug(">>> Entering declarationLocation()")
                match this.Symbol.ImplementationLocation with
                    _logBlock.LogDebug("<<< Exiting declarationLocation()")
                | Some x -> Some x
                | None -> this.Symbol.DeclarationLocation

            match declarationLocation with
            | Some loc ->
                let filePath = Path.GetFullPathSafe loc.FileName
                let isScript = isScriptFile filePath

                if isScript && filePath = currentDocument.FilePath then
                    Some SymbolScope.CurrentDocument
                elif isScript then
                    // The standalone script might include other files via '#load'
                    // These files appear in project options and the standalone file
                    // should be treated as an individual project
                    Some(SymbolScope.Projects([ currentDocument.Project ], isSymbolLocalForProject))
                else
                    let projects =
                        _logBlock.LogDebug(">>> Entering projects()")
                        currentDocument.Project.Solution.GetDocumentIdsWithFilePath(filePath)
                        |> Seq.map (fun x -> x.ProjectId)
                        |> Seq.distinct
                        |> Seq.map currentDocument.Project.Solution.GetProject
                        _logBlock.LogDebug("<<< Exiting projects()")
                        |> Seq.toList

                    match projects with
                    | [] -> None
                    | projects -> Some(SymbolScope.Projects(projects, isSymbolLocalForProject))
            | None -> None

type FSharpEntity with

    member x.AllBaseTypes =
        _logBlock.LogDebug(">>> Entering AllBaseTypes()")
        _logBlock.LogDebug(">>> Entering allBaseTypes(entity={Entity})", entity)
        let rec allBaseTypes (entity: FSharpEntity) =
            [
                match entity.TryFullName with
                | Some _ ->
                    match entity.BaseType with
                    | Some bt ->
                        yield bt

                        if bt.HasTypeDefinition then
                            yield! allBaseTypes bt.TypeDefinition
                    | _ -> ()
                | _ ->
                  _logBlock.LogDebug("<<< Exiting allBaseTypes(entity={Entity})", entity)
                  ()
            ]

        allBaseTypes x
