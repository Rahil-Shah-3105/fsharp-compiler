module FSharp.Compiler.LanguageServer.Executable

open System
open StreamJsonRpc

[<EntryPoint>]
let main _argv =
    logger.LogDebug(">>> Entering main(_argv={_argv})", _argv)

    let jsonRpc = new JsonRpc(Console.OpenStandardOutput(), Console.OpenStandardInput())
    logger.LogDebug("main(_argv={_argv}): jsonRpc → {JsonRpc}", _argv, jsonRpc)

    let _s = new FSharpLanguageServer(jsonRpc, (LspLogger Console.Out.Write))
    logger.LogDebug("main(_argv={_argv}): _s → {_s}", _argv, _s)

    jsonRpc.StartListening()

    async {
        while true do
            do! Async.Sleep 1000
    }
    |> Async.RunSynchronously

    logger.LogDebug("<<< Exiting main(_argv={_argv})", _argv)
    0
