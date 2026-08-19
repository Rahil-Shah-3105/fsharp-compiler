[<AutoOpen>]
module internal Microsoft.VisualStudio.FSharp.Editor.WorkspaceExtensions

open System
open System.Runtime.CompilerServices

open Microsoft.CodeAnalysis
open Microsoft.VisualStudio.FSharp.Editor

open FSharp.Compiler
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.CodeAnalysis.ProjectSnapshot
open FSharp.Compiler.Symbols
open FSharp.Compiler.BuildGraph

open CancellableTasks

open System.IO

open Internal.Utilities.Collections
open Newtonsoft.Json
open Newtonsoft.Json.Linq
open System.Text.Json.Nodes

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
#nowarn "57" // Experimental stuff

[<RequireQualifiedAccess>]
module internal ProjectCache =

    /// This is a cache to maintain FSharpParsingOptions and FSharpProjectOptions per Roslyn Project.
    /// The Roslyn Project is held weakly meaning when it is cleaned up by the GC, the FSharParsingOptions and FSharpProjectOptions will be cleaned up by the GC.
    /// At some point, this will be the main caching mechanism for FCS projects instead of FCS itself.
    let Projects =
        _logBlock.LogDebug(">>> Entering Projects()")
        ConditionalWeakTable<Project, FSharpChecker * FSharpProjectOptionsManager * FSharpParsingOptions * FSharpProjectOptions>()

module internal SolutionConfigCache =

    type FSharpExtensionConfig =
        {
            GetDiagnosticsFrom: string
            GetSemanticHighlightingFrom: string
        }

        static member Old = "old"
        static member Lsp = "lsp"
        static member Both = "both"

        static member Default =
            {
                GetDiagnosticsFrom = FSharpExtensionConfig.Both
                GetSemanticHighlightingFrom = FSharpExtensionConfig.Both
            }

        member this.ShouldProduceDiagnostics() =
            _logBlock.LogDebug(">>> Entering ShouldProduceDiagnostics()")
            Set.contains this.GetDiagnosticsFrom (set [ FSharpExtensionConfig.Old; FSharpExtensionConfig.Both ])

        member this.ShouldProduceSemanticHighlighting() =
            _logBlock.LogDebug(">>> Entering ShouldProduceSemanticHighlighting()")
            Set.contains this.GetSemanticHighlightingFrom (set [ FSharpExtensionConfig.Old; FSharpExtensionConfig.Both ])

    let readFSharpExtensionConfig (solutionPath: string) =
        _logBlock.LogDebug(">>> Entering readFSharpExtensionConfig(solutionPath={SolutionPath})", solutionPath)
        if String.IsNullOrEmpty(solutionPath) then
            _logBlock.LogDebug("<<< Exiting readFSharpExtensionConfig(solutionPath={SolutionPath})", solutionPath)
            System.Diagnostics.Trace.TraceWarning("Solution path is null or empty. Using default config.")
            FSharpExtensionConfig.Default
        else
            let configFilePath =
                _logBlock.LogDebug(">>> Entering configFilePath()")
                Path.Combine(solutionPath, "extensibility.settings.VisualStudio.json")

            if File.Exists configFilePath then
                try
                    let json = File.ReadAllText configFilePath
                    let jObject = JObject.Parse json

                    {
                        GetDiagnosticsFrom = jObject["fsharp.getDiagnosticsFrom"].ToString().ToLower()
                        GetSemanticHighlightingFrom = jObject["fsharp.getSemanticHighlightingFrom"].ToString().ToLower()
                    }
                with ex ->
                    System.Diagnostics.Trace.TraceError($"Error reading FSharpExtensionConfig from {configFilePath}", ex)
                    FSharpExtensionConfig.Default
            else
                System.Diagnostics.Trace.TraceInformation(
                    $"extensibility.settings.VisualStudio.json not found in {solutionPath}. Using default config."
                )

                FSharpExtensionConfig.Default

    let ExtensionConfig = ConditionalWeakTable<Solution, FSharpExtensionConfig>()

type Solution with

    /// Get the instance of IFSharpWorkspaceService.
    member internal this.GetFSharpWorkspaceService() =
        this.Workspace.Services.GetRequiredService<IFSharpWorkspaceService>()

    member internal this.GetFSharpExtensionConfig() =
        _logBlock.LogDebug(">>> Entering internal()")
        SolutionConfigCache.ExtensionConfig.GetValue(
            this,
            ConditionalWeakTable<_, _>.CreateValueCallback(fun _ ->
                SolutionConfigCache.readFSharpExtensionConfig (Path.GetDirectoryName this.FilePath))
        _logBlock.LogDebug("<<< Exiting internal()")
        )

module internal FSharpProjectSnapshotSerialization =

    let serializeFileSnapshot (snapshot: FSharpFileSnapshot) =
        _logBlock.LogDebug(">>> Entering serializeFileSnapshot(snapshot={Snapshot})", snapshot)
        let output = JObject()
        output.Add("FileName", snapshot.FileName)
        _logBlock.LogDebug("serializeFileSnapshot(snapshot={Snapshot}): output → {Output}", snapshot, output)
        output.Add("Version", snapshot.Version)
        _logBlock.LogDebug("<<< Exiting serializeFileSnapshot(snapshot={Snapshot})", snapshot)
        output

    let serializeReferenceOnDisk (reference: ReferenceOnDisk) =
        _logBlock.LogDebug(">>> Entering serializeReferenceOnDisk(reference={Reference})", reference)
        let output = JObject()
        output.Add("Path", reference.Path)
        _logBlock.LogDebug("serializeReferenceOnDisk(reference={Reference}): output → {Output}", reference, output)
        output.Add("LastModified", reference.LastModified)
        _logBlock.LogDebug("<<< Exiting serializeReferenceOnDisk(reference={Reference})", reference)
        output

    let rec serializeReferencedProject (reference: FSharpReferencedProjectSnapshot) =
        _logBlock.LogDebug(">>> Entering serializeReferencedProject(reference={Reference})", reference)
        let output = JObject()

        _logBlock.LogDebug("serializeReferencedProject(reference={Reference}): output → {Output}", reference, output)
        match reference with
        | FSharpReference(projectOutputFile, snapshot) ->
            output.Add("projectOutputFile", projectOutputFile)
            output.Add("snapshot", serializeSnapshot snapshot)
        | _ -> ()

        _logBlock.LogDebug("<<< Exiting serializeReferencedProject(reference={Reference})", reference)
        output

    and serializeSnapshot (snapshot: FSharpProjectSnapshot) =

        let output = JObject()
        let snapshot = snapshot.ProjectSnapshot

        output.Add("ProjectFileName", snapshot.ProjectFileName)
        output.Add("ProjectId", (snapshot.ProjectId |> Option.defaultValue null |> JToken.FromObject))
        output.Add("SourceFiles", snapshot.SourceFiles |> Seq.map serializeFileSnapshot |> JArray)
        output.Add("ReferencesOnDisk", snapshot.ReferencesOnDisk |> Seq.map serializeReferenceOnDisk |> JArray)
        output.Add("OtherOptions", JArray(snapshot.OtherOptions))
        output.Add("ReferencedProjects", snapshot.ReferencedProjects |> Seq.map serializeReferencedProject |> JArray)
        output.Add("IsIncompleteTypeCheckEnvironment", snapshot.IsIncompleteTypeCheckEnvironment)
        output.Add("UseScriptResolutionRules", snapshot.UseScriptResolutionRules)
        output.Add("LoadTime", snapshot.LoadTime)
        // output.Add("UnresolvedReferences", snapshot.UnresolvedReferences)
        output.Add(
            "OriginalLoadReferences",
            snapshot.OriginalLoadReferences
            |> Seq.map (fun (r: Text.range, a, b) -> JArray(r.FileName, r.Start, r.End, a, b))
            |> JArray
        )

        output.Add("Stamp", (snapshot.Stamp |> (Option.defaultValue 0) |> JToken.FromObject))

        output

    let dumpToJson (snapshot) =
        _logBlock.LogDebug(">>> Entering dumpToJson(snapshot={Snapshot})", snapshot)

        let jObject = serializeSnapshot snapshot

        let json = jObject.ToString(Formatting.Indented)
        _logBlock.LogDebug("dumpToJson(snapshot={Snapshot}): json → {Json}", snapshot, json)

        _logBlock.LogDebug("<<< Exiting dumpToJson(snapshot={Snapshot})", snapshot)
        json

open FSharpProjectSnapshotSerialization
open System.Collections.Concurrent

[<AutoOpen>]
module private CheckerExtensions =

    let snapshotCache = AsyncMemoize(1000, 500, "SnapshotCache")

    let latestSnapshots = ConcurrentDictionary<_, _>()

    let exist xs = xs |> Seq.isEmpty |> not

    let getFSharpOptionsForProject (this: Project) =
        if not this.IsFSharp then
            raise (OperationCanceledException("Project is not a FSharp project."))
        else
            match ProjectCache.Projects.TryGetValue(this) with
            | true, result -> CancellableTask.singleton result
            | _ ->
                cancellableTask {

                _logBlock.LogDebug(">>> Entering getFSharpOptionsForProject(this={This})", this)
                    let! ct = CancellableTask.getCancellationToken ()
                    _logBlock.LogDebug("<<< Exiting getFSharpOptionsForProject(this={This})", this)

                    let service = this.Solution.GetFSharpWorkspaceService()
                    _logBlock.LogDebug("getFSharpOptionsForProject(this={This}): service → {Service}", this, service)
                    let projectOptionsManager = service.FSharpProjectOptionsManager

                    match! projectOptionsManager.TryGetOptionsByProject(this, ct) with
                    | ValueNone -> return raise (OperationCanceledException("FSharp project options not found."))
                    | ValueSome(parsingOptions, projectOptions) ->
                        let result =
                            _logBlock.LogDebug(">>> Entering result()")
                            (service.Checker, projectOptionsManager, parsingOptions, projectOptions)

                        return ProjectCache.Projects.GetValue(this, ConditionalWeakTable<_, _>.CreateValueCallback(fun _ -> result))
                }

    let documentToSnapshot (document: Document) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering result()")
            let! version = document.GetTextVersionAsync()
            _logBlock.LogDebug(">>> Entering documentToSnapshot(document={Document})", document)

            _logBlock.LogDebug("<<< Exiting documentToSnapshot(document={Document})", document)
            let getSource () =
                task {
                    let! sourceText = document.GetTextAsync()
                _logBlock.LogDebug(">>> Entering getSource()")
                _logBlock.LogDebug("<<< Exiting getSource()")
                    return sourceText.ToFSharpSourceText()
                }

            return FSharpFileSnapshot(FileName = document.FilePath, Version = version.ToString(), GetSource = getSource)
        }

    let getReferencedProjectVersions (project: Project) =
        _logBlock.LogDebug(">>> Entering getReferencedProjectVersions(project={Project})", project)
        project.GetAllProjectsThisProjectDependsOn()
        |> Seq.map (fun r ct -> r.GetDependentSemanticVersionAsync(ct))
        |> CancellableTask.whenAll
        _logBlock.LogDebug("<<< Exiting getReferencedProjectVersions(project={Project})", project)
        |> CancellableTask.map (Seq.map (fun x -> x.ToString()) >> Set)

    let getOnDiskReferences (options: FSharpProjectOptions) =
        options.OtherOptions
        |> Seq.filter (fun x -> x.StartsWith("-r:"))
        |> Seq.map (fun x ->
            let path = x.Substring(3)

            {
            _logBlock.LogDebug(">>> Entering getOnDiskReferences(options={Options})", options)
            _logBlock.LogDebug("getOnDiskReferences(options={Options}): Path → {Path}", options, Path)
            _logBlock.LogDebug("getOnDiskReferences(options={Options}): LastModified → {LastModified}", options, LastModified)
                Path = path
                _logBlock.LogDebug("<<< Exiting getOnDiskReferences(options={Options})", options)
                LastModified = System.IO.File.GetLastWriteTimeUtc path
            })
        |> Seq.toList

    let createProjectSnapshot (snapshotAccumulatorOpt) (project: Project) (options: FSharpProjectOptions option) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering createProjectSnapshot()")

            let! options =
                match options with
                | Some options -> CancellableTask.singleton options
                | None ->
                    cancellableTask {
                        let! _, _, _, options = getFSharpOptionsForProject project
                        return options
                    }

            let! projectVersion = project.GetDependentSemanticVersionAsync()

            let! referenceVersions = getReferencedProjectVersions project

            let updatedSnapshot =
                _logBlock.LogDebug(">>> Entering updatedSnapshot()")
                match project.IsTransparentCompilerSnapshotReuseEnabled, latestSnapshots.TryGetValue project.Id with
                    _logBlock.LogDebug("<<< Exiting updatedSnapshot()")
                | true, (true, (_, _, oldReferenceVersions, _, _)) when referenceVersions <> oldReferenceVersions ->
                    System.Diagnostics.Trace.TraceWarning "Reference versions changed"
                    None

                | true, (true, (_, _, _, _, oldSnapshot: FSharpProjectSnapshot)) when
                    oldSnapshot.ProjectSnapshot.ReferencesOnDisk <> (getOnDiskReferences options)
                    ->
                    System.Diagnostics.Trace.TraceWarning "References on disk changed"
                    None

                | true, (true, (_, oldProjectVersion, _, _, oldSnapshot: FSharpProjectSnapshot)) when projectVersion = oldProjectVersion ->
                    Some(CancellableTask.singleton oldSnapshot)

                | true, (true, (oldProject, _oldProjectVersion, _oldReferencesVersion, oldOptions, oldSnapshot: FSharpProjectSnapshot)) when
                    FSharpProjectOptions.AreSameForChecking(options, oldOptions)
                    ->

                    let changes = project.GetChanges(oldProject)
                    _logBlock.LogDebug("updatedSnapshot(): changes → {Changes}", changes)

                    if
                        changes.GetAddedDocuments() |> exist
                        || changes.GetRemovedDocuments() |> exist
                        || changes.GetAddedMetadataReferences() |> exist
                        || changes.GetRemovedMetadataReferences() |> exist
                        || changes.GetAddedProjectReferences() |> exist
                        || changes.GetRemovedProjectReferences() |> exist
                    then
                        // if any of that happened, we create it from scratch
                        System.Diagnostics.Trace.TraceWarning "Project change not covered by options - suspicious"
                        None

                    else
                        // we build it from the previous one

                        let changedDocuments = changes.GetChangedDocuments() |> Seq.toList
                        _logBlock.LogDebug("updatedSnapshot(): changedDocuments → {ChangedDocuments}", changedDocuments)

                        System.Diagnostics.Trace.TraceInformation
                            $"Incremental update of FSharpProjectSnapshot ({oldSnapshot.Label}) - {changedDocuments.Length} changed documents"

                        if changedDocuments.Length = 0 then
                            // this is suspicious
                            let _breakpoint = "here"
                            _logBlock.LogDebug("updatedSnapshot(): _breakpoint → {_breakpoint}", _breakpoint)
                            ()

                        changedDocuments
                        |> Seq.map (project.GetDocument >> documentToSnapshot)
                        |> CancellableTask.whenAll
                        |> CancellableTask.map (Array.toList >> oldSnapshot.Replace)
                        |> Some

                | _ -> None

            let! newSnapshot =

                match updatedSnapshot with
                | Some snapshot -> snapshot
                | _ ->
                    cancellableTask {

                        let solution = project.Solution

                        let projects =
                            solution.Projects
                            |> Seq.map (fun p ->
                              _logBlock.LogDebug(">>> Entering projects()")
                              _logBlock.LogDebug("<<< Exiting projects()")
                              p.FilePath, p.Documents |> Seq.map (fun d -> d.FilePath, d) |> Map)
                            |> Map

                        let getFileSnapshot (options: FSharpProjectOptions) path =
                            async {
                            _logBlock.LogDebug(">>> Entering getFileSnapshot(options={Options})", options)
                                let project = projects.TryFind options.ProjectFileName

                                _logBlock.LogDebug("<<< Exiting getFileSnapshot(options={Options})", options)
                                if project.IsNone then
                                    System.Diagnostics.Trace.TraceError(
                                        "Could not find project {0} in solution {1}",
                                        options.ProjectFileName,
                                        solution.FilePath
                                    )

                                let documentOpt = project |> Option.bind (Map.tryFind path)
                                _logBlock.LogDebug("getFileSnapshot(options={Options}): documentOpt → {DocumentOpt}", options, documentOpt)

                                let! version, getSource =
                                    match documentOpt with
                                    | Some document ->
                                        async {

                                            let! version = document.GetTextVersionAsync() |> Async.AwaitTask

                                            let getSource () =
                                                task {
                                                _logBlock.LogDebug(">>> Entering getSource()")
                                                    let! sourceText = document.GetTextAsync()
                                                    _logBlock.LogDebug("<<< Exiting getSource()")
                                                    return sourceText.ToFSharpSourceText()
                                                }

                                            return version.ToString(), getSource

                                        }
                                    | None ->
                                        // This happens with files that are read from /obj

                                        // Fall back to file system
                                        let version = System.IO.File.GetLastWriteTimeUtc(path)

                                        let getSource () =
                                            task { return System.IO.File.ReadAllText(path) |> FSharp.Compiler.Text.SourceTextNew.ofString }

                                        async.Return(version.ToString(), getSource)

                                return FSharpFileSnapshot(FileName = path, Version = version, GetSource = getSource)
                            }

                        let! snapshot =
                            FSharpProjectSnapshot.FromOptions(options, getFileSnapshot, ?snapshotAccumulator = snapshotAccumulatorOpt)

                        System.Diagnostics.Trace.TraceInformation $"Created new FSharpProjectSnapshot ({snapshot.Label})"

                        return snapshot
                    }

            let latestSnapshotData =
                _logBlock.LogDebug(">>> Entering latestSnapshotData()")
                project, projectVersion, referenceVersions, options, newSnapshot

            latestSnapshots.AddOrUpdate(project.Id, latestSnapshotData, (fun _ _ -> latestSnapshotData))
            |> ignore

            return newSnapshot
        _logBlock.LogDebug("<<< Exiting createProjectSnapshot()")
        }

    let getOrCreateSnapshotForProject (project: Project) options snapshotAccumulatorOpt =
        _logBlock.LogDebug(">>> Entering getOrCreateSnapshotForProject(project={Project})", project)

        let key =
            { new ICacheKey<_, _> with
                member _.GetKey() = project.Id
                member _.GetVersion() = project
                _logBlock.LogDebug(">>> Entering key()")
                _logBlock.LogDebug("<<< Exiting key()")
                member _.GetLabel() = project.FilePath
            }

        snapshotCache.Get(
            key,
            async {
                let! ct = Async.CancellationToken

                return!
                    createProjectSnapshot snapshotAccumulatorOpt project options ct
                    |> Async.AwaitTask
            }
        )

    let getProjectSnapshotForDocument (document: Document, options: FSharpProjectOptions) =
        _logBlock.LogDebug(">>> Entering getProjectSnapshotForDocument(document={Document},options={Options})", document, options)
        getOrCreateSnapshotForProject document.Project (Some options) None

    type FSharpChecker with

        /// Parse the source text from the Roslyn document.
        member checker.ParseDocument(document: Document, parsingOptions: FSharpParsingOptions, userOpName: string) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering ParseDocument(document={Document},parsingOptions={ParsingOptions},userOpName={UserOpName})", document, parsingOptions, userOpName)
                let! ct = CancellableTask.getCancellationToken ()
                let! sourceText = document.GetTextAsync(ct)

                return! checker.ParseFile(document.FilePath, sourceText.ToFSharpSourceText(), parsingOptions, userOpName = userOpName)
            }

        member checker.ParseDocumentUsingTransparentCompiler(document: Document, options: FSharpProjectOptions, userOpName: string) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering ParseDocumentUsingTransparentCompiler(document={Document},options={Options},userOpName={UserOpName})", document, options, userOpName)
                let! projectSnapshot = getProjectSnapshotForDocument (document, options)
                return! checker.ParseFile(document.FilePath, projectSnapshot, userOpName = userOpName)
            }

        member checker.ParseAndCheckDocumentUsingTransparentCompiler
            (document: Document, options: FSharpProjectOptions, userOpName: string)
            =
            cancellableTask {

                checker.TransparentCompiler.SetCacheSizeFactor(document.Project.TransparentCompilerCacheFactor)

                let! projectSnapshot = getProjectSnapshotForDocument (document, options)

                let! (parseResults, checkFileAnswer) = checker.ParseAndCheckFileInProject(document.FilePath, projectSnapshot, userOpName)

                return
                    match checkFileAnswer with
                    | FSharpCheckFileAnswer.Aborted -> None
                    | FSharpCheckFileAnswer.Succeeded(checkFileResults) -> Some(parseResults, checkFileResults)
            }

        /// Parse and check the source text from the Roslyn document with possible stale results.
        member checker.ParseAndCheckDocumentWithPossibleStaleResults
            (document: Document, options: FSharpProjectOptions, allowStaleResults: bool, userOpName: string)
            =
            cancellableTask {
                let! ct = CancellableTask.getCancellationToken ()

                let! sourceText = document.GetTextAsync(ct)
                let! textVersion = document.GetTextVersionAsync(ct)

                let filePath = document.FilePath
                let textVersionHash = textVersion.GetHashCode()

                let parseAndCheckFile =
                    cancellableTask {
                    _logBlock.LogDebug(">>> Entering parseAndCheckFile()")
                        let! (parseResults, checkFileAnswer) =
                            checker.ParseAndCheckFileInProject(
                                filePath,
                                textVersionHash,
                                sourceText.ToFSharpSourceText(),
                                options,
                                userOpName = userOpName
                            _logBlock.LogDebug("parseAndCheckFile(): userOpName → {UserOpName}", userOpName)
                            )

                        return
                            match checkFileAnswer with
                            | FSharpCheckFileAnswer.Aborted -> None
                            | FSharpCheckFileAnswer.Succeeded(checkFileResults) ->
                              _logBlock.LogDebug("<<< Exiting parseAndCheckFile()")
                              Some(parseResults, checkFileResults)
                    }

                let tryGetFreshResultsWithTimeout () =
                    cancellableTask {
                    _logBlock.LogDebug(">>> Entering tryGetFreshResultsWithTimeout()")
                        let! worker =
                            _logBlock.LogDebug("<<< Exiting tryGetFreshResultsWithTimeout()")
                            Async.StartChild(
                                async {
                                    try
                                        return! parseAndCheckFile
                                    with _ ->
                                        _logBlock.LogError("Exception in tryGetFreshResultsWithTimeout(): {Arg0}", _.Message)
                                        _logBlock.LogDebug("tryGetFreshResultsWithTimeout(): millisecondsTimeout → {MillisecondsTimeout}", millisecondsTimeout)
                                        return None
                                },
                                millisecondsTimeout = document.Project.FSharpTimeUntilStaleCompletion
                            )

                        try
                            return! worker
                        with :? TimeoutException ->
                            return None // worker is cancelled at this point, we cannot return it and wait its completion anymore
                    }

                if allowStaleResults then
                    let! freshResults = tryGetFreshResultsWithTimeout ()

                    let! results =
                        match freshResults with
                        | Some x -> CancellableTask.singleton (Some x)
                        | None ->
                            cancellableTask {
                                match checker.TryGetRecentCheckResultsForFile(filePath, options, userOpName = userOpName) with
                                | Some(parseResults, checkFileResults, _) -> return Some(parseResults, checkFileResults)
                                | None -> return! parseAndCheckFile
                            }

                    return results
                else
                    return! parseAndCheckFile
            }

        /// Parse and check the source text from the Roslyn document.
        member checker.ParseAndCheckDocument
            (document: Document, options: FSharpProjectOptions, userOpName: string, ?allowStaleResults: bool)
            =
            cancellableTask {

                if checker.UsesTransparentCompiler then
                    return! checker.ParseAndCheckDocumentUsingTransparentCompiler(document, options, userOpName)
                else
                    let allowStaleResults =
                        _logBlock.LogDebug(">>> Entering allowStaleResults()")
                        match allowStaleResults with
                            _logBlock.LogDebug("<<< Exiting allowStaleResults()")
                        | Some b -> b
                        | _ -> document.Project.IsFSharpStaleCompletionResultsEnabled

                    return!
                        checker.ParseAndCheckDocumentWithPossibleStaleResults(document, options, allowStaleResults, userOpName = userOpName)
            }

type Document with

    /// Get the FSharpParsingOptions and FSharpProjectOptions from the F# project that is associated with the given F# document.
    member this.GetFSharpCompilationOptionsAsync(userOpName) =
        if not this.Project.IsFSharp then
            raise (OperationCanceledException("Document is not a FSharp document."))
        else
            match ProjectCache.Projects.TryGetValue(this.Project) with
            | true, result -> CancellableTask.singleton result
            | _ ->
                cancellableTask {
                _logBlock.LogDebug(">>> Entering GetFSharpCompilationOptionsAsync(userOpName={UserOpName})", userOpName)
                    let service = this.Project.Solution.GetFSharpWorkspaceService()
                    _logBlock.LogDebug("<<< Exiting GetFSharpCompilationOptionsAsync(userOpName={UserOpName})", userOpName)
                    _logBlock.LogDebug("GetFSharpCompilationOptionsAsync(userOpName={UserOpName}): service → {Service}", userOpName, service)
                    let projectOptionsManager = service.FSharpProjectOptionsManager
                    let! ct = CancellableTask.getCancellationToken ()

                    match! projectOptionsManager.TryGetOptionsForDocumentOrProject(this, ct, userOpName) with
                    | ValueNone -> return raise (OperationCanceledException("FSharp project options not found."))
                    | ValueSome(parsingOptions, projectOptions) ->
                        let result =
                            (service.Checker, projectOptionsManager, parsingOptions, projectOptions)

                        return ProjectCache.Projects.GetValue(this.Project, ConditionalWeakTable<_, _>.CreateValueCallback(fun _ -> result))
                }

    /// Get the compilation defines and language version from F# project that is associated with the given F# document.
    member this.GetFsharpParsingOptionsAsync(userOpName) =
        async {
        _logBlock.LogDebug(">>> Entering GetFsharpParsingOptionsAsync(userOpName={UserOpName})", userOpName)
            let! _, _, parsingOptions, _ = this.GetFSharpCompilationOptionsAsync(userOpName)

            return CompilerEnvironment.GetConditionalDefinesForEditing parsingOptions, parsingOptions.LangVersionText
        }

    /// Get the instance of the FSharpChecker from the workspace by the given F# document.
    member this.GetFSharpChecker() =
        _logBlock.LogDebug(">>> Entering GetFSharpChecker()")
        let workspaceService = this.Project.Solution.GetFSharpWorkspaceService()
        _logBlock.LogDebug("<<< Exiting GetFSharpChecker()")
        _logBlock.LogDebug("GetFSharpChecker(): workspaceService → {WorkspaceService}", workspaceService)
        workspaceService.Checker

    /// Get the instance of the FSharpMetadataAsSourceService from the workspace by the given F# document.
    member this.GetFSharpMetadataAsSource() =
        _logBlock.LogDebug(">>> Entering GetFSharpMetadataAsSource()")
        let workspaceService = this.Project.Solution.GetFSharpWorkspaceService()
        _logBlock.LogDebug("<<< Exiting GetFSharpMetadataAsSource()")
        _logBlock.LogDebug("GetFSharpMetadataAsSource(): workspaceService → {WorkspaceService}", workspaceService)
        workspaceService.MetadataAsSource

    /// A non-async call that quickly gets FSharpParsingOptions of the given F# document.
    /// This tries to get the FSharpParsingOptions by looking at an internal cache; if it doesn't exist in the cache it will create an inaccurate but usable form of the FSharpParsingOptions.
    member this.GetFSharpQuickParsingOptions() =
        _logBlock.LogDebug(">>> Entering GetFSharpQuickParsingOptions()")
        let workspaceService = this.Project.Solution.GetFSharpWorkspaceService()
        _logBlock.LogDebug("<<< Exiting GetFSharpQuickParsingOptions()")
        _logBlock.LogDebug("GetFSharpQuickParsingOptions(): workspaceService → {WorkspaceService}", workspaceService)
        workspaceService.FSharpProjectOptionsManager.TryGetQuickParsingOptionsForEditingDocumentOrProject(this.Id, this.FilePath)

    /// A non-async call that quickly gets the defines and F# language version of the given F# document.
    /// This tries to get the data by looking at an internal cache; if it doesn't exist in the cache it will create an inaccurate but usable form of the defines and the language version.
    member this.GetFsharpParsingOptions() =
        _logBlock.LogDebug(">>> Entering GetFsharpParsingOptions()")
        let workspaceService = this.Project.Solution.GetFSharpWorkspaceService()
        _logBlock.LogDebug("<<< Exiting GetFsharpParsingOptions()")
        _logBlock.LogDebug("GetFsharpParsingOptions(): workspaceService → {WorkspaceService}", workspaceService)
        workspaceService.FSharpProjectOptionsManager.GetCompilationDefinesAndLangVersionForEditingDocument(this)

    /// A non-async call that quickly gets the defines of the given F# document.
    /// This tries to get the defines by looking at an internal cache; if it doesn't exist in the cache it will create an inaccurate but usable form of the defines.
    member this.GetFSharpQuickDefines() =
        match this.GetFsharpParsingOptions() with
        | defines, _ -> defines

    /// Parses the given F# document.
    member this.GetFSharpParseResultsAsync(userOpName) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering GetFSharpQuickDefines()")
            let! checker, _, parsingOptions, options = this.GetFSharpCompilationOptionsAsync(userOpName)
            _logBlock.LogDebug(">>> Entering GetFSharpParseResultsAsync(userOpName={UserOpName})", userOpName)

            _logBlock.LogDebug("<<< Exiting GetFSharpQuickDefines()")
            if this.Project.UseTransparentCompiler then
                return! checker.ParseDocumentUsingTransparentCompiler(this, options, userOpName)
            else
                return! checker.ParseDocument(this, parsingOptions, userOpName)
        }

    /// Parses and checks the given F# document.
    member this.GetFSharpParseAndCheckResultsAsync(userOpName) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering GetFSharpParseAndCheckResultsAsync(userOpName={UserOpName})", userOpName)
            let! checker, _, _, projectOptions = this.GetFSharpCompilationOptionsAsync(userOpName)
            _logBlock.LogDebug("<<< Exiting GetFSharpParseAndCheckResultsAsync(userOpName={UserOpName})", userOpName)

            match! checker.ParseAndCheckDocument(this, projectOptions, userOpName, allowStaleResults = false) with
            | Some results -> return results
            | _ -> return raise (OperationCanceledException("Unable to get FSharp parse and check results."))
        }

    /// Get the semantic classifications of the given F# document.
    member this.GetFSharpSemanticClassificationAsync(userOpName) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering GetFSharpSemanticClassificationAsync(userOpName={UserOpName})", userOpName)
            let! checker, _, _, projectOptions = this.GetFSharpCompilationOptionsAsync(userOpName)

            let! result =
                if this.Project.UseTransparentCompiler then
                    async {
                        let! projectSnapshot = getProjectSnapshotForDocument (this, projectOptions)
                        return! checker.GetBackgroundSemanticClassificationForFile(this.FilePath, projectSnapshot)
                    }
                else
                    checker.GetBackgroundSemanticClassificationForFile(this.FilePath, projectOptions)

            return
                result
                |> Option.defaultWith (fun _ -> raise (OperationCanceledException("Unable to get FSharp semantic classification.")))
        }

    /// Find F# references in the given F# document.
    member inline this.FindFSharpReferencesAsync(symbol, projectSnapshot: FSharpProjectSnapshot, [<InlineIfLambda>] onFound, userOpName) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering inline(projectSnapshot={ProjectSnapshot},userOpName={UserOpName})", projectSnapshot, userOpName)
            let! checker, _, _, projectOptions = this.GetFSharpCompilationOptionsAsync(userOpName)
            _logBlock.LogDebug("<<< Exiting inline(projectSnapshot={ProjectSnapshot},userOpName={UserOpName})", projectSnapshot, userOpName)

            let! symbolUses =

                if this.Project.UseTransparentCompiler then
                    checker.FindBackgroundReferencesInFile(this.FilePath, projectSnapshot, symbol)
                else
                    checker.FindBackgroundReferencesInFile(
                        this.FilePath,
                        projectOptions,
                        symbol,
                        canInvalidateProject = false,
                        fastCheck = this.Project.IsFastFindReferencesEnabled
                    _logBlock.LogDebug("inline(projectSnapshot={ProjectSnapshot},userOpName={UserOpName}): canInvalidateProject → {CanInvalidateProject}", projectSnapshot, userOpName, canInvalidateProject)
                    _logBlock.LogDebug("inline(projectSnapshot={ProjectSnapshot},userOpName={UserOpName}): fastCheck → {FastCheck}", projectSnapshot, userOpName, fastCheck)
                    )

            do!
                symbolUses
                |> Seq.map onFound
                |> CancellableTask.whenAll
                |> CancellableTask.ignore
        }

    /// Try to find a F# lexer/token symbol of the given F# document and position.
    member this.TryFindFSharpLexerSymbolAsync(position, lookupKind, wholeActivePattern, allowStringToken, userOpName) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering TryFindFSharpLexerSymbolAsync(position={Position},lookupKind={LookupKind},wholeActivePattern={WholeActivePattern},allowStringToken=<redacted>,userOpName={UserOpName})", position, lookupKind, wholeActivePattern, userOpName)
            let! defines, langVersion = this.GetFsharpParsingOptionsAsync(userOpName)
            let! ct = CancellableTask.getCancellationToken ()
            let! sourceText = this.GetTextAsync(ct)

            return
                Tokenizer.getSymbolAtPosition (
                    this.Id,
                    sourceText,
                    position,
                    this.FilePath,
                    defines,
                    lookupKind,
                    wholeActivePattern,
                    allowStringToken,
                    Some langVersion,
                    ct
                )
        }

type Project with

    /// Find F# references in the given project.
    member this.FindFSharpReferencesAsync(symbol: FSharpSymbol, projectSnapshot, onFound, userOpName) =
        cancellableTask {
        _logBlock.LogDebug(">>> Entering FindFSharpReferencesAsync(symbol={Symbol},projectSnapshot={ProjectSnapshot},onFound={OnFound},userOpName={UserOpName})", symbol, projectSnapshot, onFound, userOpName)

            let declarationLocation =
                _logBlock.LogDebug(">>> Entering declarationLocation()")
                symbol.SignatureLocation
                |> Option.map Some
                _logBlock.LogDebug("<<< Exiting declarationLocation()")
                |> Option.defaultValue symbol.DeclarationLocation

            let declarationDocument =
                declarationLocation |> Option.bind this.Solution.TryGetDocumentFromFSharpRange

            // Can we skip documents, which are above current, since they can't contain symbols from current one.
            let! canSkipDocuments =
                match declarationDocument with
                | Some document when this.IsFastFindReferencesEnabled && document.Project = this ->
                    cancellableTask {
                    _logBlock.LogDebug(">>> Entering declarationDocument()")
                        let! _, _, _, options = document.GetFSharpCompilationOptionsAsync(userOpName)

                        let signatureFile =
                            _logBlock.LogDebug(">>> Entering signatureFile()")
                            if not (document.FilePath |> isSignatureFile) then
                                _logBlock.LogDebug("<<< Exiting signatureFile()")
                                document.FilePath + "i"
                            else
                                null

                        return

                            options.SourceFiles
                            |> Seq.takeWhile ((<>) document.FilePath)
                            |> Seq.filter ((<>) signatureFile)
                            |> Set
                    }
                | _ -> CancellableTask.singleton Set.empty

            let documents =
                _logBlock.LogDebug(">>> Entering documents()")
                this.Documents
                |> Seq.filter (fun document ->
                  _logBlock.LogDebug("<<< Exiting documents()")
                  isFSharpSourceFile document.FilePath)
                |> Seq.filter (fun document -> not (canSkipDocuments.Contains document.FilePath))

            if this.IsFastFindReferencesEnabled then
                do!
                    documents
                    |> Seq.map (fun doc ->
                        doc.FindFSharpReferencesAsync(symbol, projectSnapshot, (fun range -> onFound doc range), userOpName))
                    |> CancellableTask.whenAll
            else
                for doc in documents do
                    do! doc.FindFSharpReferencesAsync(symbol, projectSnapshot, (onFound doc), userOpName)
        _logBlock.LogDebug("<<< Exiting FindFSharpReferencesAsync(symbol={Symbol},projectSnapshot={ProjectSnapshot},onFound={OnFound},userOpName={UserOpName})", symbol, projectSnapshot, onFound, userOpName)
        }

    member this.GetFSharpCompilationOptionsAsync() = this |> getFSharpOptionsForProject

    member this.GetFSharpProjectSnapshot(?snapshotAccumulator) =
        cancellableTask { return! getOrCreateSnapshotForProject this None snapshotAccumulator }
