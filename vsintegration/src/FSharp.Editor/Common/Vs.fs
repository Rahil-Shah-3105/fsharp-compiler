// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Runtime.InteropServices
open Microsoft.VisualStudio
open Microsoft.VisualStudio.Editor
open Microsoft.VisualStudio.Shell.Interop
open Microsoft.VisualStudio.TextManager.Interop

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
/// Helper methods for interoperating with COM
module internal Com =
    let ThrowOnFailure0 (hr) =
        _logBlock.LogDebug(">>> Entering ThrowOnFailure0(hr={Hr})", hr)
        ErrorHandler.ThrowOnFailure(hr) |> ignore

    let ThrowOnFailure1 (hr, res) =
        _logBlock.LogDebug(">>> Entering ThrowOnFailure1(hr={Hr},res={Res})", hr, res)
        ErrorHandler.ThrowOnFailure(hr) |> ignore
        _logBlock.LogDebug("<<< Exiting ThrowOnFailure1(hr={Hr},res={Res})", hr, res)
        res

    let ThrowOnFailure2 (hr, res1, res2) =
        _logBlock.LogDebug(">>> Entering ThrowOnFailure2(hr={Hr},res1={Res1},res2={Res2})", hr, res1, res2)
        ErrorHandler.ThrowOnFailure(hr) |> ignore
        _logBlock.LogDebug("<<< Exiting ThrowOnFailure2(hr={Hr},res1={Res1},res2={Res2})", hr, res1, res2)
        res1, res2

    let ThrowOnFailure3 (hr, res1, res2, res3) =
        _logBlock.LogDebug(">>> Entering ThrowOnFailure3(hr={Hr},res1={Res1},res2={Res2},res3={Res3})", hr, res1, res2, res3)
        ErrorHandler.ThrowOnFailure(hr) |> ignore
        _logBlock.LogDebug("<<< Exiting ThrowOnFailure3(hr={Hr},res1={Res1},res2={Res2},res3={Res3})", hr, res1, res2, res3)
        res1, res2, res3

    let ThrowOnFailure4 (hr, res1, res2, res3, res4) =
        _logBlock.LogDebug(">>> Entering ThrowOnFailure4(hr={Hr},res1={Res1},res2={Res2},res3={Res3},res4={Res4})", hr, res1, res2, res3, res4)
        ErrorHandler.ThrowOnFailure(hr) |> ignore
        _logBlock.LogDebug("<<< Exiting ThrowOnFailure4(hr={Hr},res1={Res1},res2={Res2},res3={Res3},res4={Res4})", hr, res1, res2, res3, res4)
        res1, res2, res3, res4

    let Succeeded hr =
        _logBlock.LogDebug(">>> Entering Succeeded(hr={Hr})", hr)
        // REVIEW: Not the correct check for succeeded
        _logBlock.LogDebug("<<< Exiting Succeeded(hr={Hr})", hr)
        hr = VSConstants.S_OK

module internal VsUserData =

    let vsBufferMoniker = Guid("978A8E17-4DF8-432A-9623-D530A26452BC")

    // This is the file name of the buffer.
    let GetBufferMoniker (ud: IVsUserData) : string =
        _logBlock.LogDebug(">>> Entering GetBufferMoniker(ud={Ud})", ud)
        downcast Com.ThrowOnFailure1(ud.GetData(ref vsBufferMoniker))

module internal VsTextLines =
    /// Get the length of the given line.
    let LengthOfLine (buffer: IVsTextBuffer) (line: int) : int =
        _logBlock.LogDebug(">>> Entering LengthOfLine(buffer={Buffer})", buffer)
        Com.ThrowOnFailure1(buffer.GetLengthOfLine(line))

    /// Get the text for a particular line.
    let LineText (buffer: IVsTextLines) line =
        _logBlock.LogDebug(">>> Entering LineText(buffer={Buffer})", buffer)
        Com.ThrowOnFailure1(buffer.GetLineText(line, 0, line, LengthOfLine buffer line))

    /// Get the color state
    let TextColorState (buffer: IVsTextLines) : IVsTextColorState = unbox (box (buffer))

    /// Get the file name of the given buffer (via IVsUserData). Not all buffers have a file. This will be an exception.
    let GetFilename (buffer: IVsTextLines) =
        _logBlock.LogDebug(">>> Entering GetFilename(buffer={Buffer})", buffer)
        let ud = (box buffer) :?> IVsUserData
        _logBlock.LogDebug("<<< Exiting GetFilename(buffer={Buffer})", buffer)
        _logBlock.LogDebug("GetFilename(buffer={Buffer}): ud → {Ud}", buffer, ud)
        VsUserData.GetBufferMoniker(ud)

    /// Get the string contents of a given buffer (the current snapshot).
    let GetFileContents (buffer: IVsTextBuffer, editorAdaptersFactoryService: IVsEditorAdaptersFactoryService) =
        _logBlock.LogDebug(">>> Entering GetFileContents(buffer={Buffer},editorAdaptersFactoryService={EditorAdaptersFactoryService})", buffer, editorAdaptersFactoryService)
        let dataBuffer = editorAdaptersFactoryService.GetDataBuffer(buffer)
        _logBlock.LogDebug("<<< Exiting GetFileContents(buffer={Buffer},editorAdaptersFactoryService={EditorAdaptersFactoryService})", buffer, editorAdaptersFactoryService)
        _logBlock.LogDebug("GetFileContents(buffer={Buffer},editorAdaptersFactoryService={EditorAdaptersFactoryService}): dataBuffer → {DataBuffer}", buffer, editorAdaptersFactoryService, dataBuffer)
        dataBuffer.CurrentSnapshot.GetText()

module internal VsRunningDocumentTable =
    let FindDocumentWithoutLocking (rdt: IVsRunningDocumentTable, url: string) : (IVsHierarchy * IVsTextLines) option =
        _logBlock.LogDebug(">>> Entering FindDocumentWithoutLocking(rdt={Rdt},url={Url})", rdt, url)
        let (hr: int, hier: IVsHierarchy, _itemid: uint32, unkData: IntPtr, _cookie: uint32) =
            _logBlock.LogDebug("<<< Exiting FindDocumentWithoutLocking(rdt={Rdt},url={Url})", rdt, url)
            rdt.FindAndLockDocument(uint32 _VSRDTFLAGS.RDT_NoLock, url)

        try
            if Com.Succeeded(hr) then
                let bufferObject =
                    _logBlock.LogDebug(">>> Entering bufferObject()")
                    if unkData = IntPtr.Zero then
                        _logBlock.LogDebug("<<< Exiting bufferObject()")
                        null
                    else
                        Marshal.GetObjectForIUnknown(unkData)

                let buffer =
                    _logBlock.LogDebug(">>> Entering buffer()")
                    match bufferObject with
                        _logBlock.LogDebug("<<< Exiting buffer()")
                    | :? IVsTextLines as tl ->
                      _logBlock.LogError("Exception in buffer(): {Arg0}", tl.getMessage())
                      tl
                    | _ -> null

                Some(hier, buffer)
            else
                None
        finally
            if IntPtr.Zero <> unkData then
                Marshal.Release(unkData) |> ignore

[<AutoOpen>]
module internal ServiceProviderExtensions =
    type internal System.IServiceProvider with

        member sp.GetService<'S, 'T>() = sp.GetService(typeof<'S>) :?> 'T

        member sp.TextManager = sp.GetService<SVsTextManager, IVsTextManager>()

        member sp.RunningDocumentTable =
            sp.GetService<SVsRunningDocumentTable, IVsRunningDocumentTable>()

        member sp.XMLMemberIndexService =
            sp.GetService<SVsXMLMemberIndexService, IVsXMLMemberIndexService>()
