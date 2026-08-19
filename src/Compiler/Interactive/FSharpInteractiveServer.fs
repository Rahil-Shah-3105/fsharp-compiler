// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.
namespace FSharp.Compiler.Interactive

open System
open System.Text
open System.IO
open System.IO.Pipes

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
module CtrlBreakHandlers =

    let interruptCommand = "Interactive-CtrlCNotificationCommand-Interrupt"

    let lineInterruptCommand =
        capturingLogger.LogDebug(">>> Entering lineInterruptCommand()")
        Encoding.UTF8.GetBytes(interruptCommand + Environment.NewLine)

    let connectionTimeout = 1000

    [<AbstractClass>]
    type public CtrlBreakService(channelName: string) =

        abstract Interrupt: unit -> unit

        // Exceptions percolate to callsite, IO exceptions must be handled by caller
        // Should be run on a new thread
        member this.Run() : unit =
            capturingLogger.LogDebug(">>> Entering Run()")
            let service = new NamedPipeServerStream(channelName, PipeDirection.In)

            capturingLogger.LogDebug("Run(): service → {Service}", service)
            // Wait for a client to connect
            service.WaitForConnection()
            use stream = new StreamReader(service)
            capturingLogger.LogDebug("Run(): stream → {Stream}", stream)

            capturingLogger.LogDebug("<<< Exiting Run()")
            try
                while not stream.EndOfStream do
                    let line = stream.ReadLine()
                    capturingLogger.LogDebug("Run(): line → {Line}", line)

                    if line = interruptCommand then
                        this.Interrupt()
            finally
                stream.Close()
                service.Close()

    type public CtrlBreakClient(channelName: string) =

        let mutable service: NamedPipeClientStream option =
            capturingLogger.LogDebug(">>> Entering mutable(service={Service},NamedPipeClientStream={NamedPipeClientStream},option={Option})", service, NamedPipeClientStream, option)
            Some(new NamedPipeClientStream(".", channelName, PipeDirection.Out))

        member this.Interrupt() =
            capturingLogger.LogDebug(">>> Entering Interrupt()")
            match service with
                capturingLogger.LogDebug("<<< Exiting Interrupt()")
            | None -> ()
            | Some client ->
                try
                    if not client.IsConnected then
                        client.Connect(connectionTimeout)
                with _ ->
                    capturingLogger.LogError("Exception in Interrupt(): {Arg0}", _.Message)
                    ()

                client.Write(lineInterruptCommand, 0, lineInterruptCommand.Length)
                client.Flush()

        interface IDisposable with
            member _.Dispose() =
                capturingLogger.LogDebug(">>> Entering Dispose()")
                match service with
                    capturingLogger.LogDebug("<<< Exiting Dispose()")
                | None -> ()
                | Some client ->
                    client.Dispose()
                    service <- None
