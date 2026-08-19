module FSharpDiagServer.DiagnosticsFormatter

open FSharp.Compiler.Diagnostics
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
let private formatOne (getLines: string -> string[]) (d: FSharpDiagnostic) =
    LogRiteLogging._logger.LogDebug(">>> Entering formatOne(getLines={GetLines})", getLines)
    let sev =
        LogRiteLogging._logger.LogDebug(">>> Entering sev()")
        match d.Severity with
            LogRiteLogging._logger.LogDebug("<<< Exiting sev()")
        | FSharpDiagnosticSeverity.Error -> "ERROR"
        | _ -> "WARNING"

    let lines = getLines d.Range.FileName

    let src =
        LogRiteLogging._logger.LogDebug(">>> Entering src()")
        if d.StartLine >= 1 && d.StartLine <= lines.Length then
            LogRiteLogging._logger.LogDebug("<<< Exiting src()")
            $" | {lines.[d.StartLine - 1].Trim()}"
        else
            ""

    $"{sev} {d.ErrorNumberText} ({d.StartLine},{d.Start.Column}-{d.EndLine},{d.End.Column}) {d.Message.Replace('\n', ' ').Replace('\r', ' ')}{src}"

let private withLineReader f =
    LogRiteLogging._logger.LogDebug(">>> Entering withLineReader(f={F})", f)
    let cache = System.Collections.Generic.Dictionary<string, string[]>()
    LogRiteLogging._logger.LogDebug("<<< Exiting withLineReader(f={F})", f)
    LogRiteLogging._logger.LogDebug("withLineReader(f={F}): cache → {Cache}", f, cache)

    let getLines path =
        LogRiteLogging._logger.LogDebug(">>> Entering getLines(path={Path})", path)
        match cache.TryGetValue(path) with
            LogRiteLogging._logger.LogDebug("<<< Exiting getLines(path={Path})", path)
        | true, l -> l
        | _ ->
            let l =
                LogRiteLogging._logger.LogDebug(">>> Entering l()")
                try
                    LogRiteLogging._logger.LogDebug("<<< Exiting l()")
                    System.IO.File.ReadAllLines(path)
                with _ ->
                    LogRiteLogging._logger.LogError("Exception in l(): {Arg0}", _.Message)
                    [||] in

            cache.[path] <- l
            l

    f getLines

let private relevant (diags: FSharpDiagnostic array) =
    LogRiteLogging._logger.LogDebug(">>> Entering relevant(diags={Diags})", diags)
    diags
    |> Array.filter (fun d ->
        d.Severity = FSharpDiagnosticSeverity.Error
        LogRiteLogging._logger.LogDebug("relevant(diags={Diags}): d.Severity → {Arg1}", diags, d.Severity)
        LogRiteLogging._logger.LogDebug("<<< Exiting relevant(diags={Diags})", diags)
        || d.Severity = FSharpDiagnosticSeverity.Warning)

let formatFile (diags: FSharpDiagnostic array) =
    LogRiteLogging._logger.LogDebug(">>> Entering formatFile(diags={Diags})", diags)
    let diags = relevant diags

    LogRiteLogging._logger.LogDebug("<<< Exiting formatFile(diags={Diags})", diags)
    if diags.Length = 0 then
        "OK"
    else
        withLineReader (fun getLines -> diags |> Array.map (formatOne getLines) |> String.concat "\n")

let formatProject (repoRoot: string) (diags: FSharpDiagnostic array) =
    LogRiteLogging._logger.LogDebug(">>> Entering formatProject(repoRoot={RepoRoot})", repoRoot)
    let diags = relevant diags

    LogRiteLogging._logger.LogDebug("<<< Exiting formatProject(repoRoot={RepoRoot})", repoRoot)
    if diags.Length = 0 then
        "OK"
    else
        let root = repoRoot.TrimEnd('/') + "/"
        LogRiteLogging._logger.LogWarning("formatProject(repoRoot={RepoRoot}): root → {Root}", repoRoot, root)

        let rel (path: string) =
            LogRiteLogging._logger.LogDebug(">>> Entering rel(path={Path})", path)
            if path.StartsWith(root) then
                LogRiteLogging._logger.LogDebug("<<< Exiting rel(path={Path})", path)
                path.Substring(root.Length)
            else
                path

        withLineReader (fun getLines ->
            diags
            |> Array.groupBy (fun d -> d.Range.FileName)
            |> Array.collect (fun (f, ds) -> Array.append [| $"--- {rel f}" |] (ds |> Array.map (formatOne getLines)))
            |> String.concat "\n")
