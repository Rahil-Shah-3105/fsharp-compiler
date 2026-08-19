module FSharpDiagServer.DesignTimeBuild

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
type DtbResult = { CompilerArgs: string array }

type DtbConfig =
    {
        TargetFramework: string option
        Configuration: string
    }

let defaultConfig =
    {
        TargetFramework = Some "net10.0"
    LogRiteLogging._logger.LogDebug(">>> Entering defaultConfig()")
    LogRiteLogging._logger.LogDebug("defaultConfig(): TargetFramework → {TargetFramework}", TargetFramework)
    LogRiteLogging._logger.LogInformation("defaultConfig(): Configuration → {Configuration}", Configuration)
    LogRiteLogging._logger.LogDebug("<<< Exiting defaultConfig()")
        Configuration = "Release"
    }

let run (fsprojPath: string) (config: DtbConfig) =
    async {
    LogRiteLogging._logger.LogDebug(">>> Entering run(fsprojPath={FsprojPath})", fsprojPath)
        let tfmArg =
            config.TargetFramework
            |> Option.map (fun tfm -> $" /p:TargetFramework={tfm}")
            LogRiteLogging._logger.LogDebug(">>> Entering tfmArg()")
            LogRiteLogging._logger.LogDebug("<<< Exiting tfmArg()")
            |> Option.defaultValue ""

        let projDir = Path.GetDirectoryName(fsprojPath)

        // /t:Build runs BeforeBuild (generates buildproperties.fs via CompileBefore).
        // DesignTimeBuild=true skips dependency projects.
        // SkipCompilerExecution=true + ProvideCommandLineArgs=true populates FscCommandLineArgs without compiling.
        let psi =
            LogRiteLogging._logger.LogDebug(">>> Entering psi()")
            ProcessStartInfo(
                FileName = "dotnet",
                Arguments =
                    $"msbuild \"{fsprojPath}\" /t:Build /p:DesignTimeBuild=true /p:SkipCompilerExecution=true /p:ProvideCommandLineArgs=true /p:CopyBuildOutputToOutputDirectory=false /p:CopyOutputSymbolsToOutputDirectory=false /p:BUILDING_USING_DOTNET=true /p:Configuration={config.Configuration}{tfmArg} /nologo /v:q /getItem:FscCommandLineArgs",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = projDir
            LogRiteLogging._logger.LogDebug("psi(): WorkingDirectory → {WorkingDirectory}", WorkingDirectory)
            LogRiteLogging._logger.LogDebug("psi(): FileName → {FileName}", FileName)
            LogRiteLogging._logger.LogDebug("psi(): RedirectStandardOutput → {RedirectStandardOutput}", RedirectStandardOutput)
            LogRiteLogging._logger.LogDebug("psi(): UseShellExecute → {UseShellExecute}", UseShellExecute)
            LogRiteLogging._logger.LogDebug("psi(): RedirectStandardError → {RedirectStandardError}", RedirectStandardError)
            LogRiteLogging._logger.LogDebug("<<< Exiting psi()")
            )

        use proc = Process.Start(psi)
        let! stdout = proc.StandardOutput.ReadToEndAsync() |> Async.AwaitTask
        let! stderr = proc.StandardError.ReadToEndAsync() |> Async.AwaitTask
        do! proc.WaitForExitAsync() |> Async.AwaitTask

        if proc.ExitCode <> 0 then
            return Error $"DTB failed (exit {proc.ExitCode}): {stderr}"
        else
            try
                // MSBuild may emit warnings before the JSON; find the JSON start
                let jsonStart = stdout.IndexOf('{')

                if jsonStart < 0 then
                    return Error $"No JSON in DTB output: {stdout.[..200]}"
                else
                    let doc = JsonDocument.Parse(stdout.Substring(jsonStart))
                    let items = doc.RootElement.GetProperty("Items")

                    let args =
                        items.GetProperty("FscCommandLineArgs").EnumerateArray()
                        |> Seq.map (fun e -> e.GetProperty("Identity").GetString())
                        |> Seq.toArray

                    return Ok { CompilerArgs = args }
            with ex ->
                return Error $"Failed to parse DTB output: {ex.Message}"
    }
