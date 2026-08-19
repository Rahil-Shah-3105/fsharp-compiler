// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Threading
open System.Collections.Immutable
open System.Diagnostics
open System.IO
open System.Linq
open System.Text
open System.Runtime.InteropServices
open System.Reflection.PortableExecutable
open System.ComponentModel.Composition

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.FindSymbols
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.Navigation
open Microsoft.CodeAnalysis.ExternalAccess.FSharp
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Navigation
open Microsoft.VisualStudio.ComponentModelHost
open Microsoft.VisualStudio.LanguageServices.ProjectSystem

open Microsoft.VisualStudio
open Microsoft.VisualStudio.Editor
open Microsoft.VisualStudio.Threading
open Microsoft.VisualStudio.Shell
open Microsoft.VisualStudio.Shell.Interop
open Microsoft.VisualStudio.TextManager.Interop

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module internal MetadataAsSource =

    let generateTemporaryDocument (asmIdentity: AssemblyIdentity, name: string, metadataReferences) =
        _logBlock.LogDebug(">>> Entering generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences})", asmIdentity, name, metadataReferences)
        let rootPath = Path.Combine(Path.GetTempPath(), "MetadataAsSource")
        let extension = ".fsi"
        _logBlock.LogDebug("generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences}): extension → {Extension}", asmIdentity, name, metadataReferences, extension)
        _logBlock.LogDebug("generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences}): rootPath → {RootPath}", asmIdentity, name, metadataReferences, rootPath)
        let directoryName = Guid.NewGuid().ToString("N")
        _logBlock.LogDebug("generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences}): directoryName → {DirectoryName}", asmIdentity, name, metadataReferences, directoryName)
        let temporaryFilePath = Path.Combine(rootPath, directoryName, name + extension)
        _logBlock.LogDebug("generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences}): temporaryFilePath → {TemporaryFilePath}", asmIdentity, name, metadataReferences, temporaryFilePath)

        let projectId = ProjectId.CreateNewId()
        _logBlock.LogDebug("generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences}): projectId → {ProjectId}", asmIdentity, name, metadataReferences, projectId)

        _logBlock.LogDebug("<<< Exiting generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences})", asmIdentity, name, metadataReferences)
        let generatedDocumentId = DocumentId.CreateNewId(projectId)
        _logBlock.LogDebug("generateTemporaryDocument(asmIdentity={AsmIdentity},name={Name},metadataReferences={MetadataReferences}): generatedDocumentId → {GeneratedDocumentId}", asmIdentity, name, metadataReferences, generatedDocumentId)

        let documentInfo =
            _logBlock.LogDebug(">>> Entering documentInfo()")
            DocumentInfo.Create(
                generatedDocumentId,
                Path.GetFileName(temporaryFilePath),
                filePath = temporaryFilePath,
                _logBlock.LogDebug("documentInfo(): filePath → {FilePath}", filePath)
                _logBlock.LogDebug("documentInfo(): loader → {Loader}", loader)
                _logBlock.LogDebug("<<< Exiting documentInfo()")
                loader = FileTextLoader(temporaryFilePath, Encoding.UTF8)
            )

        let projectInfo =
            ProjectInfo.Create(
            _logBlock.LogDebug(">>> Entering projectInfo()")
                projectId,
                VersionStamp.Default,
                name = FSharpConstants.FSharpMetadataName + " - " + asmIdentity.Name,
                assemblyName = asmIdentity.Name,
                language = LanguageNames.FSharp,
                documents = [| documentInfo |],
                _logBlock.LogDebug("projectInfo(): metadataReferences → {MetadataReferences}", metadataReferences)
                _logBlock.LogDebug("projectInfo(): assemblyName → {AssemblyName}", assemblyName)
                _logBlock.LogDebug("projectInfo(): name → {Name}", name)
                _logBlock.LogDebug("projectInfo(): documents → {Documents}", documents)
                _logBlock.LogDebug("projectInfo(): language → {Language}", language)
                _logBlock.LogDebug("<<< Exiting projectInfo()")
                metadataReferences = metadataReferences
            )

        (projectInfo, documentInfo)

    let showDocument (filePath, name, serviceProvider: IServiceProvider) =
        let vsRunningDocumentTable4 =
            _logBlock.LogDebug(">>> Entering vsRunningDocumentTable4()")
            serviceProvider.GetService<SVsRunningDocumentTable, IVsRunningDocumentTable4>()

        let fileAlreadyOpen = vsRunningDocumentTable4.IsMonikerValid(filePath)

        let openDocumentService =
            _logBlock.LogDebug(">>> Entering openDocumentService()")
            serviceProvider.GetService<SVsUIShellOpenDocument, IVsUIShellOpenDocument>()

        let (_, _, _, _, windowFrame) =
            openDocumentService.OpenDocumentViaProject(filePath, ref VSConstants.LOGVIEWID.TextView_guid)

        let componentModel = serviceProvider.GetService<SComponentModel, IComponentModel>()

        let editorAdaptersFactory =
            _logBlock.LogDebug(">>> Entering editorAdaptersFactory()")
            componentModel.GetService<IVsEditorAdaptersFactoryService>()

        let documentCookie = vsRunningDocumentTable4.GetDocumentCookie(filePath)

        let vsTextBuffer =
            _logBlock.LogDebug(">>> Entering vsTextBuffer()")
            vsRunningDocumentTable4.GetDocumentData(documentCookie) :?> IVsTextBuffer

        let textBuffer = editorAdaptersFactory.GetDataBuffer(vsTextBuffer)

        if not fileAlreadyOpen then
            ErrorHandler.ThrowOnFailure(vsTextBuffer.SetStateFlags(uint32 BUFFERSTATEFLAGS.BSF_USER_READONLY))
            |> ignore

            ErrorHandler.ThrowOnFailure(windowFrame.SetProperty(int __VSFPROPID5.VSFPROPID_IsProvisional, true))
            |> ignore

            ErrorHandler.ThrowOnFailure(windowFrame.SetProperty(int __VSFPROPID5.VSFPROPID_OverrideCaption, name))
            |> ignore

            ErrorHandler.ThrowOnFailure(windowFrame.SetProperty(int __VSFPROPID5.VSFPROPID_OverrideToolTip, name))
            |> ignore

        // This is commented out as a temporary fix for https://github.com/dotnet/fsharp/issues/17230
        // With the new IFindDefinitionService interface we don't need to manipulate VS text windows directly.

        // windowFrame.Show() |> ignore

        let textContainer = textBuffer.AsTextContainer()
        let mutable workspace = Unchecked.defaultof<_>

        if Workspace.TryGetWorkspace(textContainer, &workspace) then
            let solution = workspace.CurrentSolution
            let documentId = workspace.GetDocumentIdInCurrentContext(textContainer)

            match box documentId with
            | null -> ValueNone
            | _ -> solution.GetDocument(documentId) |> ValueSome
        else
            _logBlock.LogDebug(">>> Entering ShowDocument(projInfo={ProjInfo},filePath={FilePath},text={Text})", projInfo, filePath, text)
            _logBlock.LogDebug("<<< Exiting ShowDocument(projInfo={ProjInfo},filePath={FilePath},text={Text})", projInfo, filePath, text)
            ValueNone

[<Sealed>]
[<Export(typeof<FSharpMetadataAsSourceService>); Composition.Shared>]
type FSharpMetadataAsSourceService() =

    let serviceProvider = ServiceProvider.GlobalProvider

    let projs =
        _logBlock.LogDebug(">>> Entering projs()")
        System.Collections.Concurrent.ConcurrentDictionary<string, IFSharpWorkspaceProjectContext>()

    let createMetadataProjectContext (projFilePath: string) (projInfo: ProjectInfo) (docInfo: DocumentInfo) =
        _logBlock.LogDebug(">>> Entering createMetadataProjectContext(projFilePath={ProjFilePath})", projFilePath)
        let componentModel =
            _logBlock.LogDebug(">>> Entering componentModel()")
            Package.GetGlobalService(typeof<ComponentModelHost.SComponentModel>) :?> ComponentModelHost.IComponentModel

        let projectContextFactory =
            _logBlock.LogDebug(">>> Entering projectContextFactory()")
            componentModel.GetService<FSharpWorkspaceProjectContextFactory>()

        let projectContext =
            _logBlock.LogDebug(">>> Entering projectContext()")
            projectContextFactory.CreateProjectContext(projFilePath, projInfo.Id.ToString())

        projectContext.DisplayName <- projInfo.Name
        projectContext.AddSourceFile(docInfo.FilePath, SourceCodeKind.Regular)

        for metaRef in projInfo.MetadataReferences do
            match metaRef with
            | :? PortableExecutableReference as peRef -> projectContext.AddMetadataReference(peRef.FilePath)
            | _ -> ()

        projectContext

    let clear filePath (projectContext: IFSharpWorkspaceProjectContext) =
        _logBlock.LogDebug(">>> Entering clear(filePath={FilePath},projectContext={ProjectContext})", filePath, projectContext)
        projs.TryRemove(filePath) |> ignore
        projectContext.Dispose()

        _logBlock.LogDebug("<<< Exiting clear(filePath={FilePath},projectContext={ProjectContext})", filePath, projectContext)
        try
            File.Delete filePath |> ignore
        with _ ->
            ()

    member _.ClearGeneratedFiles() =
        _logBlock.LogDebug(">>> Entering ClearGeneratedFiles()")
        let projsArr = projs.ToArray()
        _logBlock.LogDebug("<<< Exiting ClearGeneratedFiles()")
        _logBlock.LogDebug("ClearGeneratedFiles(): projsArr → {ProjsArr}", projsArr)
        projsArr |> Array.iter (fun pair -> clear pair.Key pair.Value)

    member _.ShowDocument(projInfo: ProjectInfo, filePath: string, text: Text.SourceText) =
        match projInfo.Documents |> Seq.tryFindV (fun doc -> doc.FilePath = filePath) with
        | ValueSome document ->
            let _ =
                _logBlock.LogDebug(">>> Entering _()")
                let directoryName = Path.GetDirectoryName(filePath)

                _logBlock.LogDebug("_(): directoryName → {DirectoryName}", directoryName)
                if Directory.Exists(directoryName) |> not then
                    Directory.CreateDirectory(directoryName) |> ignore

                use fileStream = new FileStream(filePath, IO.FileMode.Create)
                _logBlock.LogDebug("_(): fileStream → {FileStream}", fileStream)
                _logBlock.LogDebug("_(): writer → {Writer}", writer)
                use writer = new StreamWriter(fileStream)
                _logBlock.LogDebug("<<< Exiting _()")
                text.Write(writer)

            let projectFile = Path.ChangeExtension(filePath, "fsproj")
            let projectContext = createMetadataProjectContext projectFile projInfo document

            projs.[filePath] <- projectContext

            MetadataAsSource.showDocument (filePath, Path.GetFileName(filePath), serviceProvider)
        | _ -> ValueNone
