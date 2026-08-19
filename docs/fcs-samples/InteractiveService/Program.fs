open System
open System.IO
open FSharp.Compiler.Interactive.Shell
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
let sbOut = new Text.StringBuilder()
let sbErr = new Text.StringBuilder()
let argv = System.Environment.GetCommandLineArgs()

[<EntryPoint>]
let main (argv) = 
    LogRiteLogging._logger.LogDebug(">>> Entering main(argv={Argv})", argv)
    let inStream = new StringReader("")
    let outStream = new StringWriter(sbOut)
    LogRiteLogging._logger.LogDebug("main(argv={Argv}): outStream → {OutStream}", argv, outStream)
    LogRiteLogging._logger.LogDebug("main(argv={Argv}): inStream → {InStream}", argv, inStream)
    let errStream = new StringWriter(sbErr)
    LogRiteLogging._logger.LogDebug("main(argv={Argv}): errStream → {ErrStream}", argv, errStream)
    
    LogRiteLogging._logger.LogDebug("<<< Exiting main(argv={Argv})", argv)
    let fsiConfig = FsiEvaluationSession.GetDefaultConfiguration()
    LogRiteLogging._logger.LogDebug("main(argv={Argv}): fsiConfig → {FsiConfig}", argv, fsiConfig)

    let fsiSession = 
        LogRiteLogging._logger.LogDebug(">>> Entering fsiSession()")
        FsiEvaluationSession.Create
        LogRiteLogging._logger.LogDebug("<<< Exiting fsiSession()")
            (fsiConfig, 
             [| yield "fsi.exe"
                yield! argv
                yield "--noninteractive" |], inStream, outStream, errStream)
    
    while true do
        try 
            let text = Console.ReadLine()
            if text.StartsWith("=") then 
                match fsiSession.EvalExpression(text.Substring(1)) with
                | Some value -> printfn "%A" value.ReflectionValue
                | None -> printfn "Got no result!"
            else 
                fsiSession.EvalInteraction(text)
                printfn "Ok"
        with e -> 
            match e.InnerException with
            | null -> printfn "Error evaluating expression (%s)" e.Message
            | err -> printfn "Error evaluating expression (%s)" err.Message
    // | _ -> printfn "Error evaluating expression (%s)" e.Message
    0