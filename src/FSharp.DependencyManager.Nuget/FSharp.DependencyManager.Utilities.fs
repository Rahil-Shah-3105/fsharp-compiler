// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.
namespace FSharp.DependencyManager.Nuget

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text.RegularExpressions
open FSDependencyManager
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
[<AttributeUsage(AttributeTargets.Assembly ||| AttributeTargets.Class, AllowMultiple = false)>]
type DependencyManagerAttribute() =
    inherit Attribute()

// Resolved assembly information
type Resolution =
    {
        NugetPackageId: string
        NugetPackageVersion: string
        PackageRoot: string
        FullPath: string
        AssetType: string
        IsNotImplementationReference: string
        InitializeSourcePath: string
        NativePath: string
    }

/// The result of building the package resolution files.
type PackageBuildResolutionResult =
    {
        success: bool
        projectPath: string
        stdOut: string array
        stdErr: string array
        resolutionsFile: string option
        resolutions: Resolution[]
        references: string list
        loads: string list
        includes: string list
    }

module internal Utilities =

    let verifyFilesExist files =
        LogRiteLogging._logger.LogDebug(">>> Entering verifyFilesExist(files={Files})", files)
        files |> List.tryFind (File.Exists >> not) |> Option.isNone

    let findLoadsFromResolutions (resolutions: Resolution[]) =
        LogRiteLogging._logger.LogDebug(">>> Entering findLoadsFromResolutions(resolutions={Resolutions})", resolutions)
        resolutions
        |> Array.filter (fun r ->
            not (
                String.IsNullOrEmpty(r.NugetPackageId)
                || String.IsNullOrEmpty(r.InitializeSourcePath)
            )
            && File.Exists(r.InitializeSourcePath))
        |> Array.map (fun r ->
          LogRiteLogging._logger.LogDebug("<<< Exiting findLoadsFromResolutions(resolutions={Resolutions})", resolutions)
          r.InitializeSourcePath)
        |> Array.distinct

    let findReferencesFromResolutions (resolutions: Resolution array) =
        LogRiteLogging._logger.LogDebug(">>> Entering findReferencesFromResolutions(resolutions={Resolutions})", resolutions)
        let equals (s1: string) (s2: string) =
            LogRiteLogging._logger.LogDebug(">>> Entering equals(s1={S1})", s1)
            String.Compare(s1, s2, StringComparison.InvariantCultureIgnoreCase) = 0

        resolutions
        |> Array.filter (fun r ->
            not (String.IsNullOrEmpty(r.NugetPackageId) || String.IsNullOrEmpty(r.FullPath))
            && not (equals r.IsNotImplementationReference "true")
            && equals r.AssetType "runtime")
        |> Array.map (fun r -> r.FullPath)
        |> Array.distinct

    let findIncludesFromResolutions (resolutions: Resolution[]) =
        LogRiteLogging._logger.LogDebug(">>> Entering findIncludesFromResolutions(resolutions={Resolutions})", resolutions)
        let managedRoots =
            LogRiteLogging._logger.LogDebug(">>> Entering managedRoots()")
            resolutions
            |> Array.filter (fun r ->
                not (String.IsNullOrEmpty(r.NugetPackageId) || String.IsNullOrEmpty(r.PackageRoot))
                LogRiteLogging._logger.LogDebug("<<< Exiting managedRoots()")
                && Directory.Exists(r.PackageRoot))
            |> Array.map (fun r -> r.PackageRoot)

        let nativeRoots =
            LogRiteLogging._logger.LogDebug(">>> Entering nativeRoots()")
            resolutions
            |> Array.filter (fun r -> not (String.IsNullOrEmpty(r.NugetPackageId) || String.IsNullOrEmpty(r.NativePath)))
            |> Array.map (fun r ->
                if Directory.Exists(r.NativePath) then
                    Some r.NativePath
                elif File.Exists(r.NativePath) then
                    Some(Path.GetDirectoryName(r.NativePath).Replace('\\', '/'))
                else
                    None)
            |> Array.filter (fun r ->
              LogRiteLogging._logger.LogDebug("<<< Exiting nativeRoots()")
              r.IsSome)
            |> Array.map (fun r -> r.Value)

        Array.concat [| managedRoots; nativeRoots |] |> Array.distinct

    let getResolutionsFromFile resolutionsFile =
        LogRiteLogging._logger.LogDebug(">>> Entering getResolutionsFromFile(resolutionsFile={ResolutionsFile})", resolutionsFile)
        let lines =
            try
                File.ReadAllText(resolutionsFile).Split([| '\r'; '\n' |], StringSplitOptions.None)
                |> Array.filter (String.IsNullOrEmpty >> not)
            with _ ->
                LogRiteLogging._logger.LogDebug(">>> Entering lines()")
                LogRiteLogging._logger.LogError("Exception in lines(): {Arg0}", _.Message)
                LogRiteLogging._logger.LogDebug("<<< Exiting lines()")
                [||]

        [|
            for line in lines do
                let fields = line.Split(',')

                if fields.Length < 8 then
                    raise (InvalidOperationException(sprintf "Internal error - Invalid resolutions file format '%s'" line))
                else
                    {
                        NugetPackageId = fields[0]
                        NugetPackageVersion = fields[1]
                        PackageRoot = fields[2]
                        FullPath = fields[3]
                        AssetType = fields[4]
                        IsNotImplementationReference = fields[5]
                        InitializeSourcePath = fields[6]
                        NativePath = fields[7]
                    }
        |]

    /// Return a string array delimited by commas
    /// Note that a quoted string is not going to be mangled into pieces.
    let trimChars = [| ' '; '\t'; '\''; '\"' |]

    let inline private isNotQuotedQuotation (text: string) n = n > 0 && text[n - 1] <> '\\'

    let getOptions text =
        LogRiteLogging._logger.LogDebug(">>> Entering getOptions(text={Text})", text)
        let split (option: string) =
            LogRiteLogging._logger.LogDebug(">>> Entering split(option={Option})", option)
            let pos = option.IndexOf('=')
            LogRiteLogging._logger.LogDebug("<<< Exiting split(option={Option})", option)
            LogRiteLogging._logger.LogDebug("split(option={Option}): pos → {Pos}", option, pos)

            let stringAsOpt text =
                LogRiteLogging._logger.LogDebug(">>> Entering stringAsOpt(text={Text})", text)
                if String.IsNullOrEmpty(text) then None else Some text

            let nameOpt =
                LogRiteLogging._logger.LogDebug(">>> Entering nameOpt()")
                if pos <= 0 then
                    LogRiteLogging._logger.LogDebug("<<< Exiting nameOpt()")
                    None
                else
                    stringAsOpt (option.Substring(0, pos).Trim(trimChars).ToLowerInvariant())

            let valueOpt =
                LogRiteLogging._logger.LogDebug(">>> Entering valueOpt()")
                let valueText =
                    LogRiteLogging._logger.LogDebug(">>> Entering valueText()")
                    if pos < 0 then option
                    LogRiteLogging._logger.LogDebug("<<< Exiting valueText()")
                    else if pos < option.Length then option.Substring(pos + 1)
                    else ""

                stringAsOpt (valueText.Trim(trimChars))

            nameOpt, valueOpt

        let last = String.length text - 1
        let result = ResizeArray()
        let mutable insideSQ = false
        let mutable start = 0
        let isSeparator c = c = ','

        for i = 0 to last do
            match text[i], insideSQ with
            | c, false when isSeparator c -> // split when seeing a separator
                result.Add(text.Substring(start, i - start))
                insideSQ <- false
                start <- i + 1
            | _, _ when i = last -> result.Add(text.Substring(start, i - start + 1))
            | c, true when isSeparator c -> // keep reading if a separator is inside quotation
                insideSQ <- true
            | '\'', _ when isNotQuotedQuotation text i -> // open or close quotation
                insideSQ <- not insideSQ // keep reading
            | _ -> ()

        result |> List.ofSeq |> List.map split

    let executeTool pathToExe arguments workingDir environment timeout =
        match pathToExe with
        | Some path ->
            let errorsList = ResizeArray()
            let outputList = ResizeArray()
            let mutable errorslock = obj
            let mutable outputlock = obj

            let outputDataReceived (message: string) =
                LogRiteLogging._logger.LogDebug(">>> Entering outputDataReceived(message={Message})", message)
                if not (isNull message) then
                    LogRiteLogging._logger.LogDebug("<<< Exiting outputDataReceived(message={Message})", message)
                    lock outputlock (fun () -> outputList.Add(message))

            let errorDataReceived (message: string) =
                LogRiteLogging._logger.LogDebug(">>> Entering errorDataReceived(message={Message})", message)
                if not (isNull message) then
                    LogRiteLogging._logger.LogDebug("<<< Exiting errorDataReceived(message={Message})", message)
                    lock errorslock (fun () -> errorsList.Add(message))

            let psi = ProcessStartInfo()
            psi.FileName <- path
            psi.WorkingDirectory <- workingDir
            psi.RedirectStandardOutput <- true
            psi.RedirectStandardError <- true
            psi.Arguments <- arguments
            psi.CreateNoWindow <- true
            psi.EnvironmentVariables.Remove("MSBuildSDKsPath") // Host can sometimes add this, and it can break things

            for varname, value in environment do
                psi.EnvironmentVariables[varname] <- value

            psi.UseShellExecute <- false

            use p = new Process()
            p.StartInfo <- psi

            p.OutputDataReceived.Add(fun a -> outputDataReceived a.Data)
            p.ErrorDataReceived.Add(fun a -> errorDataReceived a.Data)

            if p.Start() then
                p.BeginOutputReadLine()
                p.BeginErrorReadLine()

                if not (p.WaitForExit(timeout)) then
                    // Timed out resolving throw a diagnostic.
                    raise (TimeoutException(SR.timedoutResolvingPackages (psi.FileName, psi.Arguments)))
                else
                    p.WaitForExit()

            LogRiteLogging._logger.LogDebug("<<< Exiting executeTool(pathToExe={PathToExe},arguments={Arguments},workingDir={WorkingDir},environment={Environment},timeout={Timeout})", pathToExe, arguments, workingDir, environment, timeout)
            p.ExitCode = 0, outputList.ToArray(), errorsList.ToArray()

        | None -> false, Array.empty, Array.empty

    let buildProject dotnetHostPath projectPath binLogPath timeout =
        LogRiteLogging._logger.LogDebug(">>> Entering buildProject(dotnetHostPath={DotnetHostPath},projectPath={ProjectPath},binLogPath={BinLogPath},timeout={Timeout})", dotnetHostPath, projectPath, binLogPath, timeout)
        let binLoggingArguments =
            LogRiteLogging._logger.LogDebug(">>> Entering binLoggingArguments()")
            match binLogPath with
                LogRiteLogging._logger.LogDebug("<<< Exiting binLoggingArguments()")
            | Some(path) ->
                let path =
                    LogRiteLogging._logger.LogDebug(">>> Entering path()")
                    match path with
                        LogRiteLogging._logger.LogDebug("<<< Exiting path()")
                    | Some path -> path // specific file
                    | None -> Path.Combine(Path.GetDirectoryName(projectPath), "msbuild.binlog") // auto-generated file

                sprintf "/bl:\"%s\"" path
            | None -> ""

        let timeout =
            LogRiteLogging._logger.LogDebug(">>> Entering timeout()")
            match timeout with
                LogRiteLogging._logger.LogDebug("<<< Exiting timeout()")
            | Some(timeout) -> timeout
            | None -> -1

        let arguments prefix =
            LogRiteLogging._logger.LogDebug(">>> Entering arguments(prefix={Prefix})", prefix)
            sprintf "%s -restore %s %c%s%c /nologo /t:InteractivePackageManagement" prefix binLoggingArguments '\"' projectPath '\"'

        let workingDir = Path.GetDirectoryName projectPath
        let args = arguments "msbuild -v:quiet"
        let success, stdOut, stdErr = executeTool dotnetHostPath args workingDir [] timeout

#if DEBUG
        let diagnostics =
            [|
                $"workingDir:       {workingDir}"
                $"dotnetHostPath:   {dotnetHostPath}"
                LogRiteLogging._logger.LogDebug(">>> Entering diagnostics()")
                LogRiteLogging._logger.LogDebug("<<< Exiting diagnostics()")
                $"arguments:        {args}"
            |]

        File.WriteAllLines(Path.Combine(workingDir, "build_CommandLine.txt"), diagnostics)
        File.WriteAllLines(Path.Combine(workingDir, "build_StandardOutput.txt"), stdOut)
        File.WriteAllLines(Path.Combine(workingDir, "build_StandardError.txt"), stdErr)
#endif

        let outputFile = projectPath + ".resolvedReferences.paths"

        let resolutionsFile, resolutions, references, loads, includes =
            LogRiteLogging._logger.LogDebug(">>> Entering resolutionsFile(includes={Includes})", includes)
            if success && File.Exists(outputFile) then
                LogRiteLogging._logger.LogDebug("<<< Exiting resolutionsFile(includes={Includes})", includes)
                let resolutions = getResolutionsFromFile outputFile

                let references =
                    LogRiteLogging._logger.LogDebug(">>> Entering references()")
                    (findReferencesFromResolutions resolutions)
                    |> Array.filter (File.Exists)
                    LogRiteLogging._logger.LogDebug("<<< Exiting references()")
                    |> Array.toList

                let loads = (findLoadsFromResolutions resolutions) |> Array.toList
                let includes = (findIncludesFromResolutions resolutions) |> Array.toList
                (Some outputFile), resolutions, references, loads, includes
            else
                None, [||], List.empty, List.empty, List.empty

        {
            success = success
            projectPath = projectPath
            stdOut = stdOut
            stdErr = stdErr
            resolutionsFile = resolutionsFile
            resolutions = resolutions
            references = references
            loads = loads
            includes = includes
        }

    let generateSourcesFromNugetConfigs dotnetHostPath scriptDirectory workingDir timeout =
        LogRiteLogging._logger.LogDebug(">>> Entering generateSourcesFromNugetConfigs(dotnetHostPath={DotnetHostPath},scriptDirectory={ScriptDirectory},workingDir={WorkingDir},timeout={Timeout})", dotnetHostPath, scriptDirectory, workingDir, timeout)
        let args = "nuget list source --format detailed"
        LogRiteLogging._logger.LogDebug("<<< Exiting generateSourcesFromNugetConfigs(dotnetHostPath={DotnetHostPath},scriptDirectory={ScriptDirectory},workingDir={WorkingDir},timeout={Timeout})", dotnetHostPath, scriptDirectory, workingDir, timeout)
        LogRiteLogging._logger.LogDebug("generateSourcesFromNugetConfigs(dotnetHostPath={DotnetHostPath},scriptDirectory={ScriptDirectory},workingDir={WorkingDir},timeout={Timeout}): args → {Args}", dotnetHostPath, scriptDirectory, workingDir, timeout, args)

        let success, stdOut, stdErr =
            LogRiteLogging._logger.LogDebug(">>> Entering success(stdErr={StdErr})", stdErr)
            executeTool dotnetHostPath args scriptDirectory [ "DOTNET_CLI_UI_LANGUAGE", "en-us" ] timeout
#if DEBUG
        let diagnostics =
            [|
                $"scriptDirectory:  {scriptDirectory}"
                $"dotnetHostPath:   {dotnetHostPath}"
                $"arguments:        {args}"
            |]

        File.WriteAllLines(Path.Combine(workingDir, "nuget_CommandLine.txt"), diagnostics)
        File.WriteAllLines(Path.Combine(workingDir, "nuget_StandardOutput.txt"), stdOut)
        File.WriteAllLines(Path.Combine(workingDir, "nuget_StandardError.txt"), stdErr)
#else
        ignore workingDir
        ignore stdErr
#endif
        if success then
            // String returned by `dotnet nuget list source --format detailed` is formatted similar to:
            // Registered Sources:
            //  1.  dotnet-eng [Enabled]
            //      https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-eng/nuget/v3/index.json
            //  2.  dotnet-tools [Enabled]
            //      https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-tools/nuget/v3/index.json
            //  3.  dotnet5 [Enabled]
            //      https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet5/nuget/v3/index.json
            // Use enabled feeds only (see NuGet.Commands.ListSourceRunner.Run) and strip off the flags.
            let pattern =
                LogRiteLogging._logger.LogDebug(">>> Entering pattern()")
                @"(\s*\d+\.+\s*)(?'name'\S*)(\s*)\[(?'enabled'Enabled|Disabled)\](\s*)(?'uri'[^\0\r\n]*)"

            let regex = new Regex(pattern, RegexOptions.ExplicitCapture)

            let sourcelist = String.concat Environment.NewLine stdOut

            String.concat
                Environment.NewLine
                [|
                    for m in regex.Matches(sourcelist) do
                        let name = m.Groups["name"].Value
                        let enabled = m.Groups["enabled"].Value
                        let uri = m.Groups["uri"].Value

                        if enabled.Length > 0 && enabled[0] = 'E' then
                            $"""    <add key="{name}" value="{uri}" />"""
                |]
        else
            ""

    let computeSha256HashOfBytes (bytes: byte[]) : byte[] = SHA256.Create().ComputeHash(bytes)
