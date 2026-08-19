// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

/// Configurable Diagnostics channel for the Abstract IL library

module internal FSharp.Compiler.AbstractIL.Diagnostics

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
let mutable diagnosticsLog = Some stdout

let setDiagnosticsChannel s = diagnosticsLog <- s

let dflushn () =
    capturingLogger.LogDebug(">>> Entering dflushn()")
    match diagnosticsLog with
        capturingLogger.LogDebug("<<< Exiting dflushn()")
    | None -> ()
    | Some d ->
        d.WriteLine()
        d.Flush()

let dflush () =
    capturingLogger.LogDebug(">>> Entering dflush()")
    match diagnosticsLog with
        capturingLogger.LogDebug("<<< Exiting dflush()")
    | None -> ()
    | Some d -> d.Flush()

let dprintn (s: string) =
    capturingLogger.LogDebug(">>> Entering dprintn(s={S})", s)
    match diagnosticsLog with
        capturingLogger.LogDebug("<<< Exiting dprintn(s={S})", s)
    | None -> ()
    | Some d ->
        d.Write s
        d.Write "\n"
        dflush ()

let dprintf (fmt: Format<_, _, _, _>) =
    capturingLogger.LogDebug(">>> Entering dprintf(fmt={Fmt})", fmt)
    Printf.kfprintf
    capturingLogger.LogDebug("<<< Exiting dprintf(fmt={Fmt})", fmt)
        dflush
        (match diagnosticsLog with
         | None -> System.IO.TextWriter.Null
         | Some d -> d)
        fmt

let dprintfn (fmt: Format<_, _, _, _>) =
    capturingLogger.LogDebug(">>> Entering dprintfn(fmt={Fmt})", fmt)
    Printf.kfprintf
    capturingLogger.LogDebug("<<< Exiting dprintfn(fmt={Fmt})", fmt)
        dflushn
        (match diagnosticsLog with
         | None -> System.IO.TextWriter.Null
         | Some d -> d)
        fmt
