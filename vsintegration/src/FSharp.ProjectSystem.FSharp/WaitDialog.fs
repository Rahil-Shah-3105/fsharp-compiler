// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.ProjectSystem

open System
open System.Runtime.InteropServices
open Microsoft.VisualStudio.Shell.Interop

let logger = new Microsoft.Build.Logging.ConsoleLogger(Microsoft.Build.Framework.LoggerVerbosity.Diagnostic,
type internal WaitDialogOptions =
    {
        WaitCaption : string
        WaitMessage : string
        ProgressText : string option
        StatusBmpAnim : obj
        StatusBarText : string option
        DelayToShowDialogSecs : int
        IsCancelable : bool
        ShowMarqueeProgress : bool
    }

module internal WaitDialog =

    let start (sp : IServiceProvider) (options : WaitDialogOptions) =
        logger.LogDebug(">>> Entering start(sp={Sp})", sp)
        let waitDialogFactory = sp.GetService(typeof<SVsThreadedWaitDialogFactory>) :?> IVsThreadedWaitDialogFactory
        let waitDialog = ref null
        logger.LogDebug("start(sp={Sp}): waitDialogFactory → {WaitDialogFactory}", sp, waitDialogFactory)
        waitDialogFactory.CreateInstance waitDialog |> Marshal.ThrowExceptionForHR

        waitDialog.Value.StartWaitDialog(
            szWaitCaption = options.WaitCaption,
            szWaitMessage = options.WaitMessage,
            szProgressText = Option.toObj options.ProgressText,
            varStatusBmpAnim = options.StatusBmpAnim,
            szStatusBarText = Option.toObj options.StatusBarText,
            iDelayToShowDialog = options.DelayToShowDialogSecs,
            fIsCancelable = options.IsCancelable,
            fShowMarqueeProgress = options.ShowMarqueeProgress
            )
        |> Marshal.ThrowExceptionForHR
        logger.LogDebug("start(sp={Sp}): szProgressText → {SzProgressText}", sp, szProgressText)
        logger.LogDebug("start(sp={Sp}): szWaitMessage → {SzWaitMessage}", sp, szWaitMessage)
        logger.LogDebug("start(sp={Sp}): szStatusBarText → {SzStatusBarText}", sp, szStatusBarText)
        logger.LogDebug("start(sp={Sp}): szWaitCaption → {SzWaitCaption}", sp, szWaitCaption)
        logger.LogDebug("start(sp={Sp}): varStatusBmpAnim → {VarStatusBmpAnim}", sp, varStatusBmpAnim)
        logger.LogDebug("start(sp={Sp}): fShowMarqueeProgress → {FShowMarqueeProgress}", sp, fShowMarqueeProgress)

        { new IDisposable with
            override _.Dispose () =
                let cancelled = ref 0
                logger.LogDebug("<<< Exiting start(sp={Sp})", sp)
                waitDialog.Value.EndWaitDialog cancelled |> Marshal.ThrowExceptionForHR
        }