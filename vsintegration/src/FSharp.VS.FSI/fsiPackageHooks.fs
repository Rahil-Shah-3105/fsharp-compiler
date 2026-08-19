// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Interactive

open System
open System.ComponentModel.Design
open Microsoft.VisualStudio
open Microsoft.VisualStudio.Shell.Interop
open Microsoft.VisualStudio.Shell
open Microsoft.VisualStudio.TextManager.Interop
open Util
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
module internal Hooks =
    let fsiServiceCreatorCallback(package:Package) = 
        LogRiteLogging._logger.LogDebug(">>> Entering fsiServiceCreatorCallback(package={Package})", package)
        new ServiceCreatorCallback(fun container typ ->
            if typ = typeof<FsiLanguageService> then
                let service = new FsiLanguageService()
                service.SetSite(box package)
                box service
            else
                LogRiteLogging._logger.LogDebug("fsiServiceCreatorCallback(package={Package}): service → {Service}", package, service)
                LogRiteLogging._logger.LogDebug("<<< Exiting fsiServiceCreatorCallback(package={Package})", package)
                null
        )

    // This should be called from the Package ctor, to do unsited initialisation.
    let fsiConsoleWindowPackageCtorUnsited (this:Package) =        
        LogRiteLogging._logger.LogDebug(">>> Entering fsiConsoleWindowPackageCtorUnsited(this={This})", this)

        // This seems an alternative to the boiler plate proffering above. Gives delayed creation?
        let callback  = fsiServiceCreatorCallback(this)
        let container = this :> IServiceContainer
        container.AddService(typeof<FsiLanguageService>, callback, true)       
        LogRiteLogging._logger.LogDebug("<<< Exiting fsiConsoleWindowPackageCtorUnsited(this={This})", this)
        ()

    // Show the ToolWindow, e.g. as a result of the Menu button click.
    let ShowToolWindow (this:Package) (sender:obj) (e:EventArgs) =
        LogRiteLogging._logger.LogDebug(">>> Entering ShowToolWindow(this={This})", this)
        try
            LogRiteLogging._logger.LogDebug("<<< Exiting ShowToolWindow(this={This})", this)
            // Get the instance number 0 of this tool window.
            // The window is single instance so this instance will be the only one.
            // The last flag is set to true so that if the tool window does not exists it will be created.
            let window = this.FindToolWindow(typeof<FsiToolWindow>, 0, true)
            LogRiteLogging._logger.LogDebug("ShowToolWindow(this={This}): window → {Window}", this, window)
            if null = window || null = window.Frame then
                raise (new NotSupportedException(VFSIstrings.SR.cannotCreateToolWindow()))
            let windowFrame = window.Frame :?> IVsWindowFrame
            windowFrame.Show() |> throwOnFailure0            
        with e2 ->
            LogRiteLogging._logger.LogError("Exception in ShowToolWindow(this={This}): {Arg1}", this, e2.Message)
            (System.Windows.Forms.MessageBox.Show(e2.ToString()) |> ignore)

    let private queryFSIToolWindow tryOpen (this:Package) (f:FsiToolWindow -> 't) (defaultValue:'t) =
        LogRiteLogging._logger.LogDebug(">>> Entering queryFSIToolWindow(tryOpen={TryOpen},this={This},f={F},defaultValue={DefaultValue})", tryOpen, this, f, defaultValue)
        try            
            LogRiteLogging._logger.LogDebug("<<< Exiting queryFSIToolWindow(tryOpen={TryOpen},this={This},f={F},defaultValue={DefaultValue})", tryOpen, this, f, defaultValue)
            let window = this.FindToolWindow(typeof<FsiToolWindow>, 0, true)
            LogRiteLogging._logger.LogDebug("queryFSIToolWindow(tryOpen={TryOpen},this={This},f={F},defaultValue={DefaultValue}): window → {Window}", tryOpen, this, f, defaultValue, window)
            let windowFrame = window.Frame :?> IVsWindowFrame
            if tryOpen && windowFrame.IsVisible() <> VSConstants.S_OK then
                windowFrame.Show() |> throwOnFailure0
            match window with
            | :? FsiToolWindow as window -> f window
            | _ ->
              LogRiteLogging._logger.LogError("Exception in queryFSIToolWindow(tryOpen={TryOpen},this={This},f={F},defaultValue={DefaultValue}): {Arg4}", tryOpen, this, f, defaultValue, window.getMessage())
              defaultValue
        with e ->
            LogRiteLogging._logger.LogError("Exception in queryFSIToolWindow(tryOpen={TryOpen},this={This},f={F},defaultValue={DefaultValue}): {Arg4}", tryOpen, this, f, defaultValue, e.Message)
            (System.Windows.Forms.MessageBox.Show(VFSIstrings.SR.exceptionRaisedWhenRequestingToolWindow(e.ToString())) |> ignore)
            defaultValue

    let private withFSIToolWindow (this:Package) f =
        LogRiteLogging._logger.LogDebug(">>> Entering withFSIToolWindow(this={This})", this)
        queryFSIToolWindow true this f ()

    let OnMLSend (this:Package) (action : FsiEditorSendAction) (sender:obj) (e:EventArgs) =
        LogRiteLogging._logger.LogDebug(">>> Entering OnMLSend(this={This})", this)
        withFSIToolWindow this (fun window ->
            match action with
            | ExecuteSelection -> window.MLSendSelection(sender, e)
            | ExecuteLine -> window.MLSendLine(sender, e)
            | DebugSelection ->
              LogRiteLogging._logger.LogDebug("<<< Exiting OnMLSend(this={This})", this)
              window.MLDebugSelection(sender, e)
        )

    let AddReferencesToFSI (this:Package) references =
        LogRiteLogging._logger.LogDebug(">>> Entering AddReferencesToFSI(this={This})", this)
        withFSIToolWindow this (fun window -> window.AddReferences references)

    let GetDebuggerState (this:Package) =
        LogRiteLogging._logger.LogDebug(">>> Entering GetDebuggerState(this={This})", this)
        queryFSIToolWindow false this (fun window -> window.GetDebuggerState()) FsiDebuggerState.AttachedNotToFSI

    // FxCop request this function not be public
    let private supportWhenFSharpDocument (sender:obj) (e:EventArgs) =    
        LogRiteLogging._logger.LogDebug(">>> Entering supportWhenFSharpDocument(sender={Sender})", sender)
        let command = sender :?> OleMenuCommand       
        LogRiteLogging._logger.LogDebug("<<< Exiting supportWhenFSharpDocument(sender={Sender})", sender)
        if command <> null then                        
            let looksLikeFSharp,haveSelection = 
                LogRiteLogging._logger.LogDebug(">>> Entering looksLikeFSharp()")
                try // catch all exceptions from this block
                    LogRiteLogging._logger.LogDebug("<<< Exiting looksLikeFSharp()")
                    let providerGlobal   = Package.GetGlobalService(typeof<IOleServiceProvider>) :?> IOleServiceProvider
                    let provider         = new ServiceProvider(providerGlobal) :> System.IServiceProvider                    
                    let selectionMonitor = provider.GetService(typeof<IVsMonitorSelection>) :?> IVsMonitorSelection                    
                    LogRiteLogging._logger.LogDebug("looksLikeFSharp(): selectionMonitor → {SelectionMonitor}", selectionMonitor)
                    // 
                    // Gets the currently selected Document Frame and projects out the DocView as a CodeWindow.
                    // This has TextLines and a LanguageService guid.
                    // Is this the fsharp language service guid? (the source file one, not the FSI one).
                    let docFrame   = selectionMonitor.GetCurrentElementValue(uint32 Constants.SEID_DocumentFrame) |> throwOnFailure1
                    let docFrame   = docFrame :?> IVsWindowFrame
                    let docView    = docFrame.GetProperty(int __VSFPROPID.VSFPROPID_DocView) |> throwOnFailure1
                    let codeWindow = docView :?> IVsCodeWindow
                    // Does the CodeWindow have an F# language service?
                    let looksLikeFSharp = 
                        let textLines  = codeWindow.GetBuffer() |> throwOnFailure1                    
                        let langGuid   = textLines.GetLanguageServiceID() |> throwOnFailure1
                        langGuid = Guids.guidFsharpLanguageService
                    // Is there a selection? (only relevant if it looks like F#)
                    let haveFSharpSelection =
                    LogRiteLogging._logger.LogDebug(">>> Entering haveFSharpSelection()")
                        looksLikeFSharp &&
                           (// do not proceed and get selection unless it's F#...
                            let textView   = codeWindow.GetPrimaryView() |> throwOnFailure1
                            let res,text   = textView.GetSelectedText()                    
                            LogRiteLogging._logger.LogDebug("haveFSharpSelection(): res → {Res}", res)
                            LogRiteLogging._logger.LogDebug("<<< Exiting haveFSharpSelection()")
                            res = VSConstants.S_OK && text <> "")
                    looksLikeFSharp,haveFSharpSelection                         
                with
                    e -> false,false
                    
            command.Supported  <- true
            command.Visible    <- looksLikeFSharp
            command.Enabled    <- true

    let mutable private hasBeenInitialized = false

    // This should be called from the Package.Initialize() override, to do sited initialisation.
    let fsiConsoleWindowPackageInitializeSited (this:Package) (commandService : OleMenuCommandService) =
        LogRiteLogging._logger.LogDebug(">>> Entering fsiConsoleWindowPackageInitializeSited(this={This})", this)
        if not hasBeenInitialized then
            LogRiteLogging._logger.LogDebug("<<< Exiting fsiConsoleWindowPackageInitializeSited(this={This})", this)
            hasBeenInitialized <- true
            if null <> commandService then

                // Create the command for the tool window
                let id  = new CommandID(Guids.guidFsiPackageCmdSet,int32 Guids.cmdIDLaunchFsiToolWindow)
                let cmd = new MenuCommand(new EventHandler(ShowToolWindow this), id)
                LogRiteLogging._logger.LogDebug("fsiConsoleWindowPackageInitializeSited(this={This}): cmd → {Cmd}", this, cmd)
                commandService.AddCommand(cmd)
