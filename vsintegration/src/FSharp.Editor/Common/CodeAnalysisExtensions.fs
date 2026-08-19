[<AutoOpen>]
module internal Microsoft.VisualStudio.FSharp.Editor.CodeAnalysisExtensions

open Microsoft.CodeAnalysis
open FSharp.Compiler.Text
open System.IO

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type Project with

    /// Returns the projectIds of all projects within the same solution that directly reference this project
    member this.GetDependentProjectIds() =
        _logBlock.LogDebug(">>> Entering GetDependentProjectIds()")
        this.Solution.GetProjectDependencyGraph().GetProjectsThatDirectlyDependOnThisProject this.Id

    /// Returns all projects within the same solution that directly reference this project.
    member this.GetDependentProjects() =
        _logBlock.LogDebug(">>> Entering GetDependentProjects()")
        this.Solution.GetProjectDependencyGraph().GetProjectsThatDirectlyDependOnThisProject this.Id
        _logBlock.LogDebug("<<< Exiting GetDependentProjects()")
        |> Seq.map this.Solution.GetProject

    /// Returns the ProjectIds of all of the projects that this project directly or transitively depends on
    member this.GetProjectIdsOfAllProjectsThisProjectDependsOn() =
        _logBlock.LogDebug(">>> Entering GetProjectIdsOfAllProjectsThisProjectDependsOn()")
        let graph = this.Solution.GetProjectDependencyGraph()
        _logBlock.LogDebug("<<< Exiting GetProjectIdsOfAllProjectsThisProjectDependsOn()")
        _logBlock.LogDebug("GetProjectIdsOfAllProjectsThisProjectDependsOn(): graph → {Graph}", graph)

        let transitiveDependencies =
            _logBlock.LogDebug(">>> Entering transitiveDependencies()")
            graph.GetProjectsThatThisProjectTransitivelyDependsOn this.Id

        let directDependencies = graph.GetProjectsThatThisProjectDirectlyDependsOn this.Id
        Seq.append directDependencies transitiveDependencies

    /// The list all of the projects that this project directly or transitively depends on
    member this.GetAllProjectsThisProjectDependsOn() =
        _logBlock.LogDebug(">>> Entering GetAllProjectsThisProjectDependsOn()")
        this.GetProjectIdsOfAllProjectsThisProjectDependsOn()
        _logBlock.LogDebug("<<< Exiting GetAllProjectsThisProjectDependsOn()")
        |> Seq.map this.Solution.GetProject

type Solution with

    /// Checks if the file path is associated with a document in the solution.
    member self.ContainsDocumentWithFilePath filePath =
        _logBlock.LogDebug(">>> Entering ContainsDocumentWithFilePath(filePath={FilePath})", filePath)
        self.GetDocumentIdsWithFilePath(filePath).IsEmpty |> not

    /// Try to get a document inside the solution using the document's name
    member self.TryGetDocumentNamed docName =
        _logBlock.LogDebug(">>> Entering TryGetDocumentNamed(docName={DocName})", docName)
        self.Projects
        |> Seq.tryPick (fun proj ->
          _logBlock.LogDebug("<<< Exiting TryGetDocumentNamed(docName={DocName})", docName)
          proj.Documents |> Seq.tryFind (fun doc -> doc.Name = docName))

    /// Try to find the document corresponding to the provided filepath within this solution
    member self.TryGetDocumentFromPath filePath =
        _logBlock.LogDebug(">>> Entering TryGetDocumentFromPath(filePath={FilePath})", filePath)
        // It's crucial to normalize file path here (specifically, remove relative parts),
        // otherwise Roslyn does not find documents.
        _logBlock.LogDebug("<<< Exiting TryGetDocumentFromPath(filePath={FilePath})", filePath)
        self.GetDocumentIdsWithFilePath(Path.GetFullPath filePath)
        |> ImmutableArray.tryHeadV
        |> ValueOption.map (fun docId -> self.GetDocument docId)

    /// Try to get a project inside the solution using the project's id
    member self.TryGetProject(projId: ProjectId) =
        _logBlock.LogDebug(">>> Entering TryGetProject(projId={ProjId})", projId)
        if self.ContainsProject projId then
            _logBlock.LogDebug("<<< Exiting TryGetProject(projId={ProjId})", projId)
            Some(self.GetProject projId)
        else
            None

    /// Returns the projectIds of all projects within this solution that directly reference the provided project
    member self.GetDependentProjects(projectId: ProjectId) =
        self.GetProjectDependencyGraph().GetProjectsThatDirectlyDependOnThisProject projectId
        |> Seq.map self.GetProject

    /// Returns the projectIds of all projects within this solution that directly reference the provided project
    member self.GetDependentProjectIds(projectId: ProjectId) =
        self.GetProjectDependencyGraph().GetProjectsThatDirectlyDependOnThisProject projectId

    /// Returns the ProjectIds of all of the projects that directly or transitively depends on
    member self.GetProjectIdsOfAllProjectReferences(projectId: ProjectId) =
        _logBlock.LogDebug(">>> Entering GetProjectIdsOfAllProjectReferences(projectId={ProjectId})", projectId)
        let graph = self.GetProjectDependencyGraph()
        _logBlock.LogDebug("<<< Exiting GetProjectIdsOfAllProjectReferences(projectId={ProjectId})", projectId)
        _logBlock.LogDebug("GetProjectIdsOfAllProjectReferences(projectId={ProjectId}): graph → {Graph}", projectId, graph)

        let transitiveDependencies =
            graph.GetProjectsThatThisProjectTransitivelyDependsOn projectId

        let directDependencies = graph.GetProjectsThatThisProjectDirectlyDependsOn projectId
        Seq.append directDependencies transitiveDependencies

    /// Returns all of the projects that this project that directly or transitively depends on
    member self.GetAllProjectsThisProjectDependsOn(projectId: ProjectId) =
        self.GetProjectIdsOfAllProjectReferences projectId |> Seq.map self.GetProject

    /// Try to retrieve the corresponding DocumentId for the range's file in the solution
    /// and if a projectId is provided, only try to find the document within that project
    /// or a project referenced by that project
    member self.TryGetDocumentIdFromFSharpRange(range: range, ?projectId: ProjectId) =
        _logBlock.LogDebug(">>> Entering TryGetDocumentIdFromFSharpRange(range={Range})", range)

        _logBlock.LogDebug("<<< Exiting TryGetDocumentIdFromFSharpRange(range={Range})", range)
        let filePath = System.IO.Path.GetFullPathSafe range.FileName

        let checkProjectId (docId: DocumentId) =
            _logBlock.LogDebug(">>> Entering checkProjectId(docId={DocId})", docId)
            _logBlock.LogDebug("checkProjectId(docId={DocId}): docId.ProjectId → {Arg1}", docId, docId.ProjectId)
            if projectId.IsSome then
                _logBlock.LogDebug("<<< Exiting checkProjectId(docId={DocId})", docId)
                docId.ProjectId = projectId.Value
            else
                false
        //The same file may be present in many projects. We choose one from current or referenced project.
        let rec matchingDoc =
            _logBlock.LogDebug(">>> Entering matchingDoc()")
            function
                _logBlock.LogDebug("<<< Exiting matchingDoc()")
            | [] -> None
            | [ docId ] -> Some docId
            | (docId: DocumentId) :: _ when checkProjectId docId -> Some docId
            | docId :: tail ->
                match projectId with
                | Some projectId ->
                    if self.GetDependentProjectIds docId.ProjectId |> Seq.contains projectId then
                        Some docId
                    else
                        matchingDoc tail
                | None -> Some docId

        self.GetDocumentIdsWithFilePath filePath |> List.ofSeq |> matchingDoc

    /// Try to retrieve the corresponding Document for the range's file in the solution
    /// and if a projectId is provided, only try to find the document within that project
    /// or a project referenced by that project
    member self.TryGetDocumentFromFSharpRange(range: range, ?projectId: ProjectId) =
        _logBlock.LogDebug(">>> Entering TryGetDocumentFromFSharpRange(range={Range})", range)
        match projectId with
            _logBlock.LogDebug("<<< Exiting TryGetDocumentFromFSharpRange(range={Range})", range)
        | Some projectId -> self.TryGetDocumentIdFromFSharpRange(range, projectId)
        | None -> self.TryGetDocumentIdFromFSharpRange range
        |> Option.map self.GetDocument
