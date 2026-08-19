// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace FSharp.DependencyManager.Nuget

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text
open FSharp.DependencyManager.Nuget
open FSharp.DependencyManager.Nuget.Utilities
open FSharp.DependencyManager.Nuget.ProjectFile
open FSDependencyManager
open Internal.Utilities.FSharpEnvironment
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
module FSharpDependencyManager =

    [<assembly: DependencyManager>]
    do ()

    let private concat (s: string) (v: string) : string =
        LogRiteLogging._logger.LogDebug(">>> Entering concat(s={S})", s)
        match String.IsNullOrEmpty(s), String.IsNullOrEmpty(v) with
            LogRiteLogging._logger.LogDebug("<<< Exiting concat(s={S})", s)
        | false, false -> s + ";" + v
        | false, true -> s
        | true, false -> v
        | _ -> ""

    let validateAndFormatRestoreSources (sources: string) =
        LogRiteLogging._logger.LogDebug(">>> Entering validateAndFormatRestoreSources(sources={Sources})", sources)
        [|
            let items = sources.Split(';')

            for item in items do
                let uri = Uri(item)

                if uri.IsFile then
                    let directoryName = uri.LocalPath

                    if Directory.Exists(directoryName) then
                        yield
                            sprintf
                                """  <PropertyGroup Condition="Exists('%s')"><RestoreAdditionalProjectSources>$(RestoreAdditionalProjectSources);%s</RestoreAdditionalProjectSources></PropertyGroup>"""
                                directoryName
                                directoryName
                    else
                        raise (Exception(SR.sourceDirectoryDoesntExist (directoryName)))
                else
                    yield
                        sprintf
                            """  <PropertyGroup><RestoreAdditionalProjectSources>$(RestoreAdditionalProjectSources);%s</RestoreAdditionalProjectSources></PropertyGroup>"""
                            LogRiteLogging._logger.LogDebug("validateAndFormatRestoreSources(sources={Sources}): items → {Items}", sources, items)
                            LogRiteLogging._logger.LogDebug("validateAndFormatRestoreSources(sources={Sources}): uri → {Uri}", sources, uri)
                            LogRiteLogging._logger.LogDebug("<<< Exiting validateAndFormatRestoreSources(sources={Sources})", sources)
                            uri.OriginalString
        |]

    let formatPackageReference p =
        let {
        LogRiteLogging._logger.LogDebug(">>> Entering formatPackageReference(p={P})", p)
        LogRiteLogging._logger.LogDebug("formatPackageReference(p={P}): Include → {Include}", p, Include)
        LogRiteLogging._logger.LogDebug("formatPackageReference(p={P}): Version → {Version}", p, Version)
        LogRiteLogging._logger.LogDebug("formatPackageReference(p={P}): RestoreSources → {RestoreSources}", p, RestoreSources)
        LogRiteLogging._logger.LogDebug("formatPackageReference(p={P}): Script → {Script}", p, Script)
        LogRiteLogging._logger.LogDebug("formatPackageReference(p={P}): UsePackageTargets → {UsePackageTargets}", p, UsePackageTargets)
                Include = inc
                LogRiteLogging._logger.LogDebug("<<< Exiting formatPackageReference(p={P})", p)
                Version = ver
                RestoreSources = src
                Script = script
                UsePackageTargets = usePackageTargets
            } =
            p

        let usePackageTargets =
            match usePackageTargets with
            | false -> "ExcludeAssets='build;buildTransitive;buildMultitargeting'"
            | true -> ""

        seq {
        LogRiteLogging._logger.LogDebug(">>> Entering usePackageTargets()")
            match not (String.IsNullOrEmpty(inc)), not (String.IsNullOrEmpty(ver)), not (String.IsNullOrEmpty(script)) with
                LogRiteLogging._logger.LogDebug("<<< Exiting usePackageTargets()")
            | true, true, false ->
                yield sprintf @"  <ItemGroup><PackageReference Include='%s' Version='%s' %s /></ItemGroup>" inc ver usePackageTargets
            | true, true, true ->
                yield
                    sprintf
                        @"  <ItemGroup><PackageReference Include='%s' Version='%s' Script='%s' %s /></ItemGroup>"
                        inc
                        ver
                        script
                        usePackageTargets
            | true, false, false -> yield sprintf @"  <ItemGroup><PackageReference Include='%s' %s /></ItemGroup>" inc usePackageTargets
            | true, false, true ->
                yield sprintf @"  <ItemGroup><PackageReference Include='%s' Script='%s' %s /></ItemGroup>" inc script usePackageTargets
            | _ -> ()

            match not (String.IsNullOrEmpty(src)) with
            | true -> yield! validateAndFormatRestoreSources src
            | _ -> ()
        }

    let parsePackageReferenceOption
        scriptExt
        (setBinLogPath: string option option -> unit)
        (setTimeout: int option -> unit)
        (line: string)
        =
        let validatePackageName package packageName =
            LogRiteLogging._logger.LogDebug(">>> Entering validatePackageName(package={Package},packageName={PackageName})", package, packageName)
            if String.Compare(packageName, package, StringComparison.OrdinalIgnoreCase) = 0 then
                LogRiteLogging._logger.LogDebug("<<< Exiting validatePackageName(package={Package},packageName={PackageName})", package, packageName)
                raise (ArgumentException(SR.cantReferenceSystemPackage (packageName)))

        let rec parsePackageReferenceOption'
            (options: (string option * string option) list)
            (implicitArgumentCount: int)
            (packageReference: PackageReference option)
            =
            let current =
                match packageReference with
                | Some p -> p
                | None ->
                    {
                    LogRiteLogging._logger.LogDebug(">>> Entering current()")
                    LogRiteLogging._logger.LogDebug("current(): Include → {Include}", Include)
                    LogRiteLogging._logger.LogDebug("current(): Version → {Version}", Version)
                    LogRiteLogging._logger.LogDebug("current(): RestoreSources → {RestoreSources}", RestoreSources)
                    LogRiteLogging._logger.LogDebug("current(): Script → {Script}", Script)
                    LogRiteLogging._logger.LogDebug("current(): UsePackageTargets → {UsePackageTargets}", UsePackageTargets)
                        Include = ""
                        LogRiteLogging._logger.LogDebug("<<< Exiting current()")
                        Version = "*"
                        RestoreSources = ""
                        Script = ""
                        UsePackageTargets = false
                    }

            match options with
            | [] -> packageReference
            | opt :: rest ->
                let addInclude v =
                    LogRiteLogging._logger.LogDebug(">>> Entering addInclude(v={V})", v)
                    validatePackageName v "mscorlib"

                    if scriptExt = fsxExt then
                        validatePackageName v "FSharp.Core"

                    validatePackageName v "System.ValueTuple"
                    validatePackageName v "NETStandard.Library"
                    validatePackageName v "Microsoft.NETFramework.ReferenceAssemblies"
                    LogRiteLogging._logger.LogDebug("<<< Exiting addInclude(v={V})", v)
                    Some { current with Include = v }

                let setVersion v = Some { current with Version = v }

                let setUsePackageTargets v =
                    Some { current with UsePackageTargets = v }

                match opt with
                | Some "include", Some v -> addInclude v |> parsePackageReferenceOption' rest implicitArgumentCount
                | Some "include", None -> raise (ArgumentException(SR.requiresAValue ("Include")))
                | Some "version", Some v -> setVersion v |> parsePackageReferenceOption' rest implicitArgumentCount
                | Some "version", None -> setVersion "*" |> parsePackageReferenceOption' rest implicitArgumentCount
                | Some "usepackagetargets", v ->
                    match v with
                    | Some v when v.ToLowerInvariant() = "true" -> setUsePackageTargets true
                    | Some v when v.ToLowerInvariant() = "false" -> setUsePackageTargets false
                    | _ -> raise (ArgumentException(SR.invalidBooleanValue ("usepackagetargets")))
                    |> parsePackageReferenceOption' rest implicitArgumentCount
                | Some "restoresources", Some v ->
                    Some
                        { current with
                            RestoreSources = concat current.RestoreSources v
                        }
                    |> parsePackageReferenceOption' rest implicitArgumentCount
                | Some "restoresources", None -> raise (ArgumentException(SR.requiresAValue ("RestoreSources")))
                | Some "script", Some v ->
                    Some { current with Script = v }
                    |> parsePackageReferenceOption' rest implicitArgumentCount
                | Some "timeout", None -> raise (ArgumentException(SR.missingTimeoutValue ()))
                | Some "timeout", value ->
                    match value with
                    | Some v when Type.op_Equality (v.GetType(), typeof<string>) ->
                        let parsed, value = Int32.TryParse(v)

                        if parsed && value >= 0 then
                            setTimeout (Some(Int32.Parse v))
                        elif v = "none" then
                            setTimeout (Some -1)
                        else
                            raise (ArgumentException(SR.invalidTimeoutValue (v)))
                    | _ -> setTimeout None // auto-generated logging location

                    parsePackageReferenceOption' rest implicitArgumentCount packageReference
                | Some "bl", value ->
                    match value with
                    | Some v when v.ToLowerInvariant() = "true" -> setBinLogPath (Some None) // auto-generated logging location
                    | Some v when v.ToLowerInvariant() = "false" -> setBinLogPath None // no logging
                    | Some path -> setBinLogPath (Some(Some path)) // explicit logging location
                    | None ->
                        // parser shouldn't get here because unkeyed values follow a different path, but for the sake of completeness and keeping the compiler happy,
                        // this is fine
                        setBinLogPath (Some None) // auto-generated logging location

                    parsePackageReferenceOption' rest implicitArgumentCount packageReference
                | None, Some v ->
                    match v.ToLowerInvariant() with
                    | "bl" ->
                        // a bare 'bl' enables binary logging and is NOT interpreted as one of the positional arguments.  On the off chance that the user actually wants
                        // to reference a package named 'bl' they still have the 'Include=bl' syntax as a fallback.
                        setBinLogPath (Some None) // auto-generated logging location
                        parsePackageReferenceOption' rest implicitArgumentCount packageReference
                    | "timeout" ->
                        // bare timeout is invalid
                        raise (ArgumentException(SR.missingTimeoutValue ()))
                    | _ ->
                        match implicitArgumentCount with
                        | 0 -> addInclude v
                        | 1 -> setVersion v
                        | _ -> raise (ArgumentException(SR.unableToApplyImplicitArgument (implicitArgumentCount + 1)))
                        |> parsePackageReferenceOption' rest (implicitArgumentCount + 1)
                | _ -> parsePackageReferenceOption' rest implicitArgumentCount packageReference

        let options = getOptions line
        parsePackageReferenceOption' options 0 None

    let parsePackageReference scriptExt (lines: string list) =
        LogRiteLogging._logger.LogDebug(">>> Entering parsePackageReference(scriptExt={ScriptExt},lines={Lines})", scriptExt, lines)
        let mutable binLogPath = None
        let mutable timeout = None

        LogRiteLogging._logger.LogDebug("<<< Exiting parsePackageReference(scriptExt={ScriptExt},lines={Lines})", scriptExt, lines)
        lines
        |> List.choose (fun line -> parsePackageReferenceOption scriptExt (fun p -> binLogPath <- p) (fun t -> timeout <- t) line)
        |> List.distinct
        |> (fun l -> l, binLogPath, timeout)

    let parsePackageDirective scriptExt (lines: (string * string) list) =
        LogRiteLogging._logger.LogDebug(">>> Entering parsePackageDirective(scriptExt={ScriptExt},lines={Lines},list={List})", scriptExt, lines, list)
        let mutable binLogPath = None
        let mutable timeout = None

        LogRiteLogging._logger.LogDebug("<<< Exiting parsePackageDirective(scriptExt={ScriptExt},lines={Lines},list={List})", scriptExt, lines, list)
        lines
        |> List.map (fun (directive, line) ->
            match directive with
            | "i" -> sprintf "RestoreSources=%s" line
            | _ -> line)
        |> List.choose (fun line -> parsePackageReferenceOption scriptExt (fun p -> binLogPath <- p) (fun t -> timeout <- t) line)
        |> List.distinct
        |> (fun l -> l, binLogPath, timeout)

    let computeHashForResolutionInputs
        (scriptExt: string, directiveLines: (string * string) seq, targetFrameworkMoniker: string, runtimeIdentifier: string)
        : string option =

        let packageReferences, _, _ =
            LogRiteLogging._logger.LogDebug(">>> Entering packageReferences()")
            LogRiteLogging._logger.LogDebug(">>> Entering packageReferences(package_timeout={Package_timeout})", package_timeout)
            LogRiteLogging._logger.LogDebug("<<< Exiting packageReferences(package_timeout={Package_timeout})", package_timeout)
            directiveLines |> List.ofSeq |> parsePackageDirective scriptExt

        let referencesHaveWildCardVersion =
            // Verify to see if the developer specified a wildcard version.  If they did then caching is not possible
            let hasWildCardVersion p =
                let {
                LogRiteLogging._logger.LogDebug(">>> Entering hasWildCardVersion(p={P})", p)
                        Include = package
                        Version = ver
                        LogRiteLogging._logger.LogDebug(">>> Entering referencesHaveWildCardVersion()")
                        RestoreSources = _
                        Script = _
                        UsePackageTargets = _
                    } =
                        LogRiteLogging._logger.LogDebug("hasWildCardVersion(p={P}): Include → {Include}", p, Include)
                        LogRiteLogging._logger.LogDebug("hasWildCardVersion(p={P}): Version → {Version}", p, Version)
                        LogRiteLogging._logger.LogDebug("hasWildCardVersion(p={P}): RestoreSources → {RestoreSources}", p, RestoreSources)
                        LogRiteLogging._logger.LogDebug("hasWildCardVersion(p={P}): Script → {Script}", p, Script)
                        LogRiteLogging._logger.LogDebug("hasWildCardVersion(p={P}): UsePackageTargets → {UsePackageTargets}", p, UsePackageTargets)
                    LogRiteLogging._logger.LogDebug("<<< Exiting hasWildCardVersion(p={P})", p)
                    p

                not (String.IsNullOrWhiteSpace(package))
                && (not (String.IsNullOrWhiteSpace(ver)) && ver.Contains("*"))

            packageReferences |> List.tryFind hasWildCardVersion |> Option.isSome

        if referencesHaveWildCardVersion then
            // We have wildcard references so no caching can apply
            None
        else
            let packageReferenceText =
                LogRiteLogging._logger.LogDebug(">>> Entering packageReferenceText()")
                packageReferences
                |> List.map formatPackageReference
                |> Seq.concat
                |> Seq.distinct
                |> Seq.toArray
                |> Seq.sort
                LogRiteLogging._logger.LogDebug("<<< Exiting packageReferenceText()")
                |> Seq.fold (+) ""

            let value =
                LogRiteLogging._logger.LogDebug(">>> Entering value()")
                $"""Tfm={targetFrameworkMoniker}:Rid={runtimeIdentifier}:PackageReferences={packageReferenceText}:Ext={match scriptExt with
                                                                                                                       | ".csx" ->
                                                                                                                         LogRiteLogging._logger.LogDebug("<<< Exiting value()")
                                                                                                                         csxExt
                                                                                                                       | _ -> fsxExt}"""

            Some(
                computeSha256HashOfBytes (Encoding.Unicode.GetBytes(value))
                |> Array.fold (fun acc byte -> acc + $"%02x{byte}") ""
            )

/// The results of ResolveDependencies
type ResolveDependenciesResult
    (success: bool, stdOut: string array, stdError: string array, resolutions: string seq, sourceFiles: string seq, roots: string seq) =

    /// Succeeded?
    member _.Success = success

    /// The resolution output log
    member _.StdOut = stdOut

    /// The resolution error log (* process stderror *)
    member _.StdError = stdError

    /// The resolution paths - the full paths to selected resolved dll's.
    /// In scripts this is equivalent to #r @"c:\somepath\to\packages\ResolvedPackage\1.1.1\lib\netstandard2.0\ResolvedAssembly.dll"
    member _.Resolutions = resolutions

    /// The source code file paths
    member _.SourceFiles = sourceFiles

    /// The roots to package directories
    ///     This points to the root of each located package.
    ///     The layout of the package manager will be package manager specific.
    ///     however, the dependency manager dll understands the nuget package layout
    ///     and so if the package contains folders similar to the nuget layout then
    ///     the dependency manager will be able to probe and resolve any native dependencies
    ///     required by the nuget package.
    ///
    /// This path is also equivalent to
    ///     #I @"c:\somepath\to\packages\ResolvedPackage\1.1.1\"
    member _.Roots = roots

[<DependencyManager>]
type FSharpDependencyManager(outputDirectory: string option, useResultsCache: bool, additionalParams: IDictionary<string, obj>) =

    let key = "nuget"
    let name = "MsBuild Nuget DependencyManager"

    let sdkDirOverride =
        LogRiteLogging._logger.LogDebug(">>> Entering sdkDirOverride()")
        if isNull additionalParams then
            LogRiteLogging._logger.LogDebug("<<< Exiting sdkDirOverride()")
            None
        else
            match additionalParams.TryGetValue("sdkDirOverride") with
            | true, (:? (string option) as sdkDirOverride) -> sdkDirOverride
            | _ ->
                Debug.Assert(false, "FSharpDependencyManager: 'sdkDirOverride: string option' is required.")
                None

    let generatedScripts = ConcurrentDictionary<string, string>()

    let projectDirectory, cacheDirectory =
        LogRiteLogging._logger.LogDebug(">>> Entering projectDirectory(cacheDirectory={CacheDirectory})", cacheDirectory)
        let createDirectory directory =
            LogRiteLogging._logger.LogDebug(">>> Entering createDirectory(directory={Directory})", directory)
            lazy
            LogRiteLogging._logger.LogDebug("<<< Exiting createDirectory(directory={Directory})", directory)
                try
                    if not (Directory.Exists(directory)) then
                        Directory.CreateDirectory(directory) |> ignore

                    directory
                with _ ->
                    LogRiteLogging._logger.LogError("Exception in createDirectory(directory={Directory}): {Arg1}", directory, _.Message)
                    directory

        // Calculate the working directory for dependency management
        //   if a path wasn't supplied to the dependency manager then use the temporary directory as the root
        //   if a path was supplied if it was rooted then use the rooted path as the root
        //   if the path wasn't supplied or not rooted use the temp directory as the root.
        let specialDir =
            LogRiteLogging._logger.LogDebug(">>> Entering specialDir()")
            let getProfilePath =
                LogRiteLogging._logger.LogDebug(">>> Entering getProfilePath()")
                // If it has a directory separator remove it
                let path = Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)
                LogRiteLogging._logger.LogDebug("getProfilePath(): path → {Path}", path)

                LogRiteLogging._logger.LogDebug("<<< Exiting getProfilePath()")
                if
                    (path.EndsWith(Path.DirectorySeparatorChar.ToString()))
                    || (path.EndsWith(Path.AltDirectorySeparatorChar.ToString()))
                then
                    path.Substring(0, path.Length - 1)
                else
                    path
            // Build path to cache root
            $"{getProfilePath}/.packagemanagement/nuget"

        let path =
            LogRiteLogging._logger.LogDebug(">>> Entering path()")
            Path.Combine(Process.GetCurrentProcess().Id.ToString() + "--" + Guid.NewGuid().ToString())

        let root =
            LogRiteLogging._logger.LogDebug(">>> Entering root()")
            match outputDirectory with
                LogRiteLogging._logger.LogDebug("<<< Exiting root()")
            | Some v when Path.IsPathRooted(v) -> v
            | Some v -> Path.Combine(specialDir, v)
            | _ -> specialDir

        createDirectory (Path.Combine(root, "Projects", path)), createDirectory (Path.Combine(root, "Cache"))

    let deleteScripts () =
        LogRiteLogging._logger.LogDebug(">>> Entering deleteScripts()")
        try
#if !DEBUG
            if projectDirectory.IsValueCreated then
                if Directory.Exists(projectDirectory.Value) then
                    Directory.Delete(projectDirectory.Value, true)
#else
            ()
#endif
        with _ ->
            ()

    let emitFile fileName (body: string) =
        LogRiteLogging._logger.LogDebug(">>> Entering emitFile(fileName={FileName},body={Body})", fileName, body)
        try
            LogRiteLogging._logger.LogDebug("<<< Exiting emitFile(fileName={FileName},body={Body})", fileName, body)
            // Create a file to write to
            use sw = File.CreateText(fileName)
            LogRiteLogging._logger.LogDebug("emitFile(fileName={FileName},body={Body}): sw → {Sw}", fileName, body, sw)
            sw.WriteLine(body)
        with _ ->
            LogRiteLogging._logger.LogError("Exception in emitFile(fileName={FileName},body={Body}): {Arg2}", fileName, body, _.Message)
            ()

    let prepareDependencyResolutionFiles
        (
            scriptDirectory: string,
            scriptExt: string,
            directiveLines: (string * string) seq,
            targetFrameworkMoniker: string,
            runtimeIdentifier: string,
            timeout: int,
            dotnetHostPath: string option
        ) : PackageBuildResolutionResult =
        let scriptExt =
            LogRiteLogging._logger.LogDebug(">>> Entering scriptExt()")
            match scriptExt with
                LogRiteLogging._logger.LogDebug("<<< Exiting scriptExt()")
            | ".csx" -> csxExt
            | _ -> fsxExt

        let packageReferences, binLogPath, package_timeout =
            directiveLines
            |> List.ofSeq
            |> FSharpDependencyManager.parsePackageDirective scriptExt

        let packageReferenceLines =
            LogRiteLogging._logger.LogDebug(">>> Entering packageReferenceLines()")
            packageReferences
            |> List.map FSharpDependencyManager.formatPackageReference
            LogRiteLogging._logger.LogDebug("<<< Exiting packageReferenceLines()")
            |> Seq.concat

        let generatedNugetSources =
            LogRiteLogging._logger.LogDebug(">>> Entering generatedNugetSources()")
            generateSourcesFromNugetConfigs dotnetHostPath scriptDirectory projectDirectory.Value timeout

        let packageReferenceText = String.Join(Environment.NewLine, packageReferenceLines)

        let projectPath = Path.Combine(projectDirectory.Value, "Project.fsproj")
        let nugetPath = Path.Combine(projectDirectory.Value, "NuGet.config")

        let generateAndBuildProjectArtifacts =
            LogRiteLogging._logger.LogDebug(">>> Entering generateAndBuildProjectArtifacts()")
            let writeFile path body =
                LogRiteLogging._logger.LogDebug(">>> Entering writeFile(path={Path},body={Body})", path, body)
                if not (generatedScripts.ContainsKey(body.GetHashCode().ToString())) then
                    LogRiteLogging._logger.LogDebug("<<< Exiting writeFile(path={Path},body={Body})", path, body)
                    emitFile path body

            let generateProjectFile =
                LogRiteLogging._logger.LogDebug(">>> Entering generateProjectFile()")
                generateProjectFile
                    .Replace("$(TARGETFRAMEWORK)", targetFrameworkMoniker)
                    .Replace("$(RUNTIMEIDENTIFIER)", runtimeIdentifier)
                    .Replace("$(PACKAGEREFERENCES)", packageReferenceText)
                    LogRiteLogging._logger.LogDebug("<<< Exiting generateProjectFile()")
                    .Replace("$(SCRIPTEXTENSION)", scriptExt)

            let generateProjectNugetConfigFile =
                LogRiteLogging._logger.LogDebug(">>> Entering generateProjectNugetConfigFile()")
                generateProjectNugetConfigFile.Replace("$(NUGET_SOURCES)", generatedNugetSources)

            let timeout =
                LogRiteLogging._logger.LogDebug(">>> Entering timeout()")
                match package_timeout with
                    LogRiteLogging._logger.LogDebug("<<< Exiting timeout()")
                | Some _ -> package_timeout
                | None -> Some timeout

            writeFile projectPath generateProjectFile
            writeFile nugetPath generateProjectNugetConfigFile
            buildProject dotnetHostPath projectPath binLogPath timeout

        generateAndBuildProjectArtifacts

    let tryGetResultsForResolutionHash hash (projectDirectory: Lazy<string>) : PackageBuildResolutionResult option =
        LogRiteLogging._logger.LogDebug(">>> Entering tryGetResultsForResolutionHash(hash=<redacted>,projectDirectory={ProjectDirectory})", projectDirectory)
        match hash with
            LogRiteLogging._logger.LogDebug("<<< Exiting tryGetResultsForResolutionHash(hash=<redacted>,projectDirectory={ProjectDirectory})", projectDirectory)
        | Some hash when useResultsCache ->
            let resolutionsFile =
                LogRiteLogging._logger.LogDebug(">>> Entering resolutionsFile()")
                Path.Combine(cacheDirectory.Value, (hash + ".resolvedReferences.paths"))

            if File.Exists(resolutionsFile) then
                let resolutions, references, loads, includes =
                    LogRiteLogging._logger.LogDebug(">>> Entering resolutions(includes={Includes})", includes)
                    let resolutions = getResolutionsFromFile resolutionsFile
                    let references = (findReferencesFromResolutions resolutions) |> Array.toList
                    LogRiteLogging._logger.LogDebug("resolutions(includes={Includes}): references → {References}", includes, references)
                    LogRiteLogging._logger.LogDebug("resolutions(includes={Includes}): includes → {Includes1}", includes, includes)
                    let loads = (findLoadsFromResolutions resolutions) |> Array.toList
                    LogRiteLogging._logger.LogDebug("resolutions(includes={Includes}): loads → {Loads}", includes, loads)
                    let includes = (findIncludesFromResolutions resolutions) |> Array.toList
                    LogRiteLogging._logger.LogDebug("<<< Exiting resolutions(includes={Includes})", includes)
                    resolutions, references, loads, includes

                if verifyFilesExist (references) then
                    Some
                        {
                            success = true
                            projectPath = Path.Combine(projectDirectory.Value, "Project.fsproj")
                            stdOut = [||]
                            stdErr = [||]
                            resolutionsFile = Some resolutionsFile
                            resolutions = resolutions
                            references = references
                            loads = loads
                            includes = includes
                        }
                else
                    None
            else
                None
        | _ -> None

    do AppDomain.CurrentDomain.ProcessExit |> Event.add (fun _ -> deleteScripts ())

    new(outputDirectory: string option, useResultsCache: bool) = FSharpDependencyManager(outputDirectory, useResultsCache, null)
    new(outputDirectory: string option) = FSharpDependencyManager(outputDirectory, true)

    member _.Name = name

    member _.Key = key

    member _.HelpMessages =
        LogRiteLogging._logger.LogDebug(">>> Entering HelpMessages()")
        [|
            sprintf
                """    #r "nuget:FSharp.Data, 3.1.2";;               // %s 'FSharp.Data' %s '3.1.2'"""
                (SR.loadNugetPackage ())
                (SR.version ())
            sprintf
                """    #r "nuget:FSharp.Data";;                      // %s 'FSharp.Data' %s"""
                (SR.loadNugetPackage ())
                (SR.highestVersion ())
        LogRiteLogging._logger.LogDebug("<<< Exiting HelpMessages()")
        |]

    member _.ClearResultsCache() =
        LogRiteLogging._logger.LogDebug(">>> Entering ClearResultsCache()")
        Directory.Delete(cacheDirectory.Value, true)
        LogRiteLogging._logger.LogDebug("<<< Exiting ClearResultsCache()")
        Directory.CreateDirectory(cacheDirectory.Value) |> ignore

    member _.ResolveDependencies
        (
            scriptDirectory: string,
            scriptName: string,
            scriptExt: string,
            packageManagerTextLines: (string * string) seq,
            targetFrameworkMoniker: string,
            runtimeIdentifier: string,
            timeout: int
        ) : obj =
        ignore scriptName

        let poundRprefix =
            LogRiteLogging._logger.LogDebug(">>> Entering poundRprefix()")
            match scriptExt with
                LogRiteLogging._logger.LogDebug("<<< Exiting poundRprefix()")
            | ".csx" -> "#r \""
            | _ -> "#r @\""

        let dotnetHostPath = getDotnetHostPath sdkDirOverride

        let generateAndBuildProjectArtifacts =
            let resolutionHash =
                LogRiteLogging._logger.LogDebug(">>> Entering resolutionHash()")
                FSharpDependencyManager.computeHashForResolutionInputs (
                    scriptExt,
                    packageManagerTextLines,
                    targetFrameworkMoniker,
                    LogRiteLogging._logger.LogDebug("<<< Exiting resolutionHash()")
                    runtimeIdentifier
                )

            let fromCache, resolutionResult =
                LogRiteLogging._logger.LogDebug(">>> Entering fromCache(resolutionResult={ResolutionResult})", resolutionResult)
                match tryGetResultsForResolutionHash resolutionHash projectDirectory with
                    LogRiteLogging._logger.LogDebug("<<< Exiting fromCache(resolutionResult={ResolutionResult})", resolutionResult)
                | Some resolutionResult -> true, resolutionResult
                | None ->
                    false,
                    prepareDependencyResolutionFiles (
                        scriptDirectory,
                        scriptExt,
                        packageManagerTextLines,
                        targetFrameworkMoniker,
                        runtimeIdentifier,
                        timeout,
                        dotnetHostPath
                    )

            match resolutionResult.resolutionsFile with
            | Some file ->
                let generatedScriptPath =
                    LogRiteLogging._logger.LogDebug(">>> Entering generatedScriptPath()")
                    match resolutionHash with
                        LogRiteLogging._logger.LogDebug("<<< Exiting generatedScriptPath()")
                    | Some hash -> Path.Combine(cacheDirectory.Value, hash) + scriptExt
                    | None -> resolutionResult.projectPath + scriptExt

                // We have succeeded to gather information -- generate script and copy the results to the cache
                if not (fromCache) then
                    let generatedScriptBody =
                        LogRiteLogging._logger.LogDebug(">>> Entering generatedScriptBody()")
                        makeScriptFromReferences resolutionResult.references poundRprefix dotnetHostPath

                    emitFile generatedScriptPath generatedScriptBody

                    match resolutionHash with
                    | Some hash -> File.Copy(file, Path.Combine(cacheDirectory.Value, hash + ".resolvedReferences.paths"), true)
                    | None -> ()

                ResolveDependenciesResult(
                    resolutionResult.success,
                    resolutionResult.stdOut,
                    resolutionResult.stdErr,
                    resolutionResult.references,
                    Seq.concat [ [ generatedScriptPath ]; resolutionResult.loads ],
                    resolutionResult.includes
                )

            | None ->
                let empty = Seq.empty<string>

                ResolveDependenciesResult(resolutionResult.success, resolutionResult.stdOut, resolutionResult.stdErr, empty, empty, empty)

        generateAndBuildProjectArtifacts :> obj
