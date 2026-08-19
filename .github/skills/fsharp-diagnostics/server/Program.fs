module FSharpDiagServer.Program

open System
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
[<EntryPoint>]
let main argv =
    let mutable repoRoot = Environment.CurrentDirectory

    let mutable i = 0

    while i < argv.Length do
        match argv.[i] with
        | "--repo-root" when i + 1 < argv.Length ->
            repoRoot <- argv.[i + 1]
            i <- i + 2
        | other ->
            eprintfn $"Unknown argument: {other}"
            i <- i + 1

    // Resolve to absolute path
    LogRiteLogging._logger.LogDebug("<<< Exiting main(argv={Argv})", argv)
    repoRoot <- IO.Path.GetFullPath(repoRoot)

    let config: Server.ServerConfig =
        LogRiteLogging._logger.LogDebug(">>> Entering config()")
        {
            RepoRoot = repoRoot
        LogRiteLogging._logger.LogDebug("config(): RepoRoot → {RepoRoot}", RepoRoot)
        LogRiteLogging._logger.LogDebug("config(): IdleTimeoutMinutes → {IdleTimeoutMinutes}", IdleTimeoutMinutes)
        LogRiteLogging._logger.LogDebug("<<< Exiting config()")
            IdleTimeoutMinutes = 240.0
        }

    eprintfn $"[fsharp-diag] Starting server for {repoRoot}"
    eprintfn $"[fsharp-diag] Socket: {Server.deriveSocketPath repoRoot}"

    Server.startServer config |> Async.RunSynchronously
    0
