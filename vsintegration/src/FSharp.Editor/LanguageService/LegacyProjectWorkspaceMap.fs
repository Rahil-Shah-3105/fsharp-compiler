// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

#nowarn "40"

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Linq
open System.Runtime.CompilerServices
open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.ExternalAccess.FSharp
open Microsoft.VisualStudio
open Microsoft.VisualStudio.FSharp.Editor
open Microsoft.VisualStudio.LanguageServices.Implementation.ProjectSystem
open Microsoft.VisualStudio.LanguageServices.ProjectSystem
open Microsoft.VisualStudio.Shell.Interop

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<Sealed>]
type internal LegacyProjectWorkspaceMap
    (solution: IVsSolution, projectInfoManager: FSharpProjectOptionsManager, projectContextFactory: FSharpWorkspaceProjectContextFactory) as this
    =

    let invalidPathChars = set (Path.GetInvalidPathChars())

    let optionsAssociation =
        _logBlock.LogDebug(">>> Entering optionsAssociation()")
        ConditionalWeakTable<IFSharpWorkspaceProjectContext, string[]>()

    let isPathWellFormed (path: string) =
        _logBlock.LogDebug(">>> Entering isPathWellFormed(path={Path})", path)
        not (String.IsNullOrWhiteSpace path)
        _logBlock.LogDebug("<<< Exiting isPathWellFormed(path={Path})", path)
        && path |> Seq.forall (fun c -> not (Set.contains c invalidPathChars))

    let projectDisplayNameOf projectFileName =
        _logBlock.LogDebug(">>> Entering projectDisplayNameOf(projectFileName={ProjectFileName})", projectFileName)
        if String.IsNullOrWhiteSpace projectFileName then
            _logBlock.LogDebug("<<< Exiting projectDisplayNameOf(projectFileName={ProjectFileName})", projectFileName)
            projectFileName
        else
            Path.GetFileNameWithoutExtension projectFileName

    let legacyProjectIdLookup = ConcurrentDictionary()
    let legacyProjectLookup = ConcurrentDictionary()
    let setupQueue = ConcurrentQueue()

    do solution.AdviseSolutionEvents(this) |> ignore

    /// Sync the Roslyn information for the project held in 'projectContext' to match the information given by 'site'.
    /// Also sync the info in ProjectInfoManager if necessary.
    member this.SyncLegacyProject(projectContext: FSharpWorkspaceProjectContext, site: IProjectSite) =
        _logBlock.LogDebug(">>> Entering SyncLegacyProject(projectContext={ProjectContext},site={Site})", projectContext, site)
        let wellFormedFilePathSetIgnoreCase (paths: seq<string>) =
            _logBlock.LogDebug(">>> Entering wellFormedFilePathSetIgnoreCase(paths={Paths})", paths)
            HashSet(
                paths
                |> Seq.filter isPathWellFormed
                |> Seq.map (fun s ->
                    try
                        Path.GetFullPath(s)
                    with _ ->
                        s),
                _logBlock.LogError("Exception in wellFormedFilePathSetIgnoreCase(paths={Paths}): {Arg1}", paths, _.Message)
                _logBlock.LogDebug("<<< Exiting wellFormedFilePathSetIgnoreCase(paths={Paths})", paths)
                StringComparer.OrdinalIgnoreCase
            )

        let projectId = projectContext.Id

        projectInfoManager.SetLegacyProjectSite(projectId, site)

        // Sync the source files in projectContext.  Note that these source files are __not__ maintained in order in projectContext
        // as edits are made. It seems this is ok because the source file list is only used to drive roslyn per-file checking.
        let updatedFiles = site.CompilationSourceFiles |> wellFormedFilePathSetIgnoreCase

        let originalFiles =
            _logBlock.LogDebug(">>> Entering originalFiles()")
            match legacyProjectLookup.TryGetValue(projectId) with
                _logBlock.LogDebug("<<< Exiting originalFiles()")
            | true, (originalFiles, _) -> originalFiles
            | _ -> HashSet()

        for file in updatedFiles do
            if not (originalFiles.Contains(file)) then
                projectContext.AddSourceFile(file, SourceCodeKind.Regular)

        for file in originalFiles do
            if not (updatedFiles.Contains(file)) then
                projectContext.RemoveSourceFile(file)

        let updatedRefs = site.CompilationReferences |> wellFormedFilePathSetIgnoreCase

        let originalRefs =
            _logBlock.LogDebug(">>> Entering originalRefs()")
            match legacyProjectLookup.TryGetValue(projectId) with
                _logBlock.LogDebug("<<< Exiting originalRefs()")
            | true, (_, originalRefs) -> originalRefs
            | _ -> HashSet()

        for ref in updatedRefs do
            if not (originalRefs.Contains(ref)) then
                projectContext.AddMetadataReference(ref)

        for ref in originalRefs do
            if not (updatedRefs.Contains(ref)) then
                projectContext.RemoveMetadataReference(ref)

        // Update the project options association
        let ok, originalOptions = optionsAssociation.TryGetValue(projectContext)
        let updatedOptions = site.CompilationOptions

        if not ok || originalOptions <> updatedOptions then

            // OK, project options have changed, try to fake out Roslyn to convince it to reparse things.
            // Calling SetOptions fails because the CPS project system being used by the F# project system
            // implementation at the moment has no command line parser installed, so we remove/add all the files
            // instead.  A change of flags doesn't happen very often and the remove/add is fast in any case.
            //projectContext.SetOptions(String.concat " " updatedOptions)
            for file in updatedFiles do
                projectContext.RemoveSourceFile(file)
                projectContext.AddSourceFile(file, SourceCodeKind.Regular)

            // Record the last seen options as an associated value
            if ok then
                optionsAssociation.Remove(projectContext) |> ignore

            optionsAssociation.Add(projectContext, updatedOptions)

            projectContext.BinOutputPath <- Option.toObj site.CompilationBinOutputPath

        let info = (updatedFiles, updatedRefs)
        legacyProjectLookup.AddOrUpdate(projectId, info, (fun _ _ -> info)) |> ignore

    member this.SetupLegacyProjectFile(siteProvider: IProvideProjectSite) =
        _logBlock.LogDebug(">>> Entering SetupLegacyProjectFile(siteProvider={SiteProvider})", siteProvider)
        let rec setup (site: IProjectSite) =
            _logBlock.LogDebug(">>> Entering setup(site={Site})", site)
            let projectGuid = Guid(site.ProjectGuid)
            let projectFileName = site.ProjectFileName
            _logBlock.LogDebug("<<< Exiting setup(site={Site})", site)
            _logBlock.LogDebug("setup(site={Site}): projectGuid → {ProjectGuid}", site, projectGuid)
            let projectDisplayName = projectDisplayNameOf projectFileName

            let hierarchy =
                _logBlock.LogDebug(">>> Entering hierarchy()")
                site.ProjectProvider |> Option.map (fun p -> p :?> IVsHierarchy) |> Option.toObj

            // Roslyn is expecting site to be an IVsHierarchy.
            // It just so happens that the object that implements IProvideProjectSite is also
            // an IVsHierarchy. This assertion is to ensure that the assumption holds true.
            Debug.Assert(not (isNull hierarchy), "About to CreateProjectContext with a non-hierarchy site")

            let projectContext =
                _logBlock.LogDebug(">>> Entering projectContext()")
                projectContextFactory.CreateProjectContext(
                    projectDisplayName,
                    projectFileName,
                    projectGuid,
                    hierarchy,
                    _logBlock.LogDebug("<<< Exiting projectContext()")
                    Option.toObj site.CompilationBinOutputPath
                )

            legacyProjectIdLookup.[projectGuid] <- projectContext.Id

            // Sync IProjectSite --> projectContext, and IProjectSite --> ProjectInfoManage
            this.SyncLegacyProject(projectContext, site)

            site.BuildErrorReporter <- Some(projectContext.BuildErrorReporter)

            // TODO: consider forceUpdate = false here.  forceUpdate=true may be causing repeated computation?
            site.AdviseProjectSiteChanges(
                FSharpConstants.FSharpLanguageServiceCallbackName,
                AdviseProjectSiteChanges(fun () -> this.SyncLegacyProject(projectContext, site))
            )

            site.AdviseProjectSiteClosed(
                FSharpConstants.FSharpLanguageServiceCallbackName,
                AdviseProjectSiteChanges(fun () ->
                    projectInfoManager.ClearInfoForProject(projectContext.Id)
                    optionsAssociation.Remove(projectContext) |> ignore
                    projectContext.Dispose())
            )

        setup (siteProvider.GetProjectSite())

    interface IVsSolutionEvents with

        member _.OnAfterCloseSolution(_) =
            _logBlock.LogDebug(">>> Entering OnAfterCloseSolution()")
            // Clear
            let mutable setup = Unchecked.defaultof<_>

            while setupQueue.TryDequeue(&setup) do
                _logBlock.LogDebug("<<< Exiting OnAfterCloseSolution()")
                ()

            VSConstants.S_OK

        member _.OnAfterLoadProject(_, _) = VSConstants.S_OK

        member _.OnAfterOpenProject(hier, _) =
            _logBlock.LogDebug(">>> Entering OnAfterOpenProject(hier={Hier})", hier)
            match hier with
            | :? IProvideProjectSite as siteProvider ->
                _logBlock.LogError("Exception in OnAfterOpenProject(hier={Hier}): {Arg1}", hier, siteProvider.getMessage())
                let setup = fun () -> this.SetupLegacyProjectFile(siteProvider)
                _logBlock.LogDebug("OnAfterOpenProject(hier={Hier}): setup → {Setup}", hier, setup)
                let _, o = solution.GetProperty(int __VSPROPID.VSPROPID_IsSolutionOpen)

                if
                    (match o with
                     | :? bool as isOpen -> isOpen
                     | _ ->
                       _logBlock.LogError("Exception in OnAfterOpenProject(hier={Hier}): {Arg1}", hier, isOpen.getMessage())
                       false)
                then
                    setup ()
                else
                    setupQueue.Enqueue(setup)
            | _ -> ()

            _logBlock.LogDebug("<<< Exiting OnAfterOpenProject(hier={Hier})", hier)
            VSConstants.S_OK

        member _.OnAfterOpenSolution(_, _) =
            _logBlock.LogDebug(">>> Entering OnAfterOpenSolution()")
            let mutable setup = Unchecked.defaultof<_>

            while setupQueue.TryDequeue(&setup) do
                _logBlock.LogDebug("<<< Exiting OnAfterOpenSolution()")
                setup ()

            VSConstants.S_OK

        member _.OnBeforeCloseProject(hier, _) =
            _logBlock.LogDebug(">>> Entering OnBeforeCloseProject(hier={Hier})", hier)
            match hier with
            | :? IProvideProjectSite as siteProvider ->
                _logBlock.LogError("Exception in OnBeforeCloseProject(hier={Hier}): {Arg1}", hier, siteProvider.getMessage())
                let site = siteProvider.GetProjectSite()
                _logBlock.LogDebug("OnBeforeCloseProject(hier={Hier}): site → {Site}", hier, site)
                let projectGuid = Guid(site.ProjectGuid)
                _logBlock.LogDebug("OnBeforeCloseProject(hier={Hier}): projectGuid → {ProjectGuid}", hier, projectGuid)

                match legacyProjectIdLookup.TryGetValue(projectGuid) with
                | true, projectId ->
                    legacyProjectIdLookup.TryRemove(projectGuid) |> ignore
                    legacyProjectLookup.TryRemove(projectId) |> ignore
                | _ -> ()
            | _ -> ()

            _logBlock.LogDebug("<<< Exiting OnBeforeCloseProject(hier={Hier})", hier)
            VSConstants.S_OK

        member _.OnBeforeCloseSolution(_) = VSConstants.S_OK

        member _.OnBeforeUnloadProject(_, _) = VSConstants.S_OK

        member _.OnQueryCloseProject(_, _, _) = VSConstants.S_OK

        member _.OnQueryCloseSolution(_, _) = VSConstants.S_OK

        member _.OnQueryUnloadProject(_, _) = VSConstants.S_OK
