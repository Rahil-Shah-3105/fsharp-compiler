// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

open System
open System.Diagnostics
open System.IO
open System.Reflection
open System.Reflection.PortableExecutable
open System.Text.RegularExpressions
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
module AssemblyCheck =

    let private versionZero = Version(0, 0, 0, 0)
    let private versionOne = Version(1, 0, 0, 0)
    let private commitHashPattern = new Regex(@"Commit Hash: (<developer build>)|([0-9a-fA-F]{40})", RegexOptions.Compiled)
    let private devVersionPattern = new Regex(@"-(ci|dev)", RegexOptions.Compiled)
    let skipVerifyEmbeddedPdb =
        LogRiteLogging._logger.LogDebug(">>> Entering skipVerifyEmbeddedPdb()")
        let thisDir = Assembly.GetExecutingAssembly().Location
        let lines = File.ReadAllLines(Path.Combine(Path.GetDirectoryName(thisDir), "SkipVerifyEmbeddedPdb.txt"))
        LogRiteLogging._logger.LogDebug("skipVerifyEmbeddedPdb(): lines → {Lines}", lines)
        LogRiteLogging._logger.LogDebug("skipVerifyEmbeddedPdb(): thisDir → {ThisDir}", thisDir)
        let hs = Collections.Generic.HashSet()
        LogRiteLogging._logger.LogDebug("skipVerifyEmbeddedPdb(): hs → {Hs}", hs)
        for line in lines do
            LogRiteLogging._logger.LogDebug("<<< Exiting skipVerifyEmbeddedPdb()")
            hs.Add(line.ToUpperInvariant()) |>ignore
        hs

    let verifyEmbeddedPdb (filename:string)  =
        LogRiteLogging._logger.LogDebug(">>> Entering verifyEmbeddedPdb(filename={Filename})", filename)
        let isManagedDll =
            LogRiteLogging._logger.LogDebug(">>> Entering isManagedDll()")
            try
                LogRiteLogging._logger.LogDebug("<<< Exiting isManagedDll()")
                // Is il assembly? throws if not
                let _ = AssemblyName.GetAssemblyName(filename).Version
                LogRiteLogging._logger.LogDebug("isManagedDll(): _ → {_}", _)
                true
            with
            | :? System.BadImageFormatException -> false       // uninterested in embedded pdbs for native dlls

        if isManagedDll then
            if skipVerifyEmbeddedPdb.Contains(Path.GetFileName(filename).ToUpperInvariant()) then
                true
            else
                use fileStream = File.OpenRead(filename)
                let reader = new PEReader(fileStream)
                let mutable hasEmbeddedPdb = false

                try
                    for entry in reader.ReadDebugDirectory() do
                        match entry.Type with
                        | DebugDirectoryEntryType.CodeView ->
                            let _ = reader.ReadCodeViewDebugDirectoryData(entry)
                            ()

                        | DebugDirectoryEntryType.EmbeddedPortablePdb ->
                            let _ = reader.ReadEmbeddedPortablePdbDebugDirectoryData(entry)
                            hasEmbeddedPdb <- true
                            ()

                        | DebugDirectoryEntryType.PdbChecksum ->
                            let _ = reader.ReadPdbChecksumDebugDirectoryData(entry)
                            ()

                        | _ -> ()
                with
                | e -> printfn "Error validating assembly %s\nMessage: %s" filename (e.ToString())

                hasEmbeddedPdb
        else
            true

    let verifyAssemblies (binariesPath:string) =
        LogRiteLogging._logger.LogDebug(">>> Entering verifyAssemblies(binariesPath={BinariesPath})", binariesPath)

        // When building in the VMR, the package cache directory is under artifacts and should not be scanned.
        LogRiteLogging._logger.LogDebug("<<< Exiting verifyAssemblies(binariesPath={BinariesPath})", binariesPath)
        let vmrPackageCacheDirectory = $"{Path.DirectorySeparatorChar}package-cache{Path.DirectorySeparatorChar}"
        LogRiteLogging._logger.LogDebug("verifyAssemblies(binariesPath={BinariesPath}): vmrPackageCacheDirectory → {VmrPackageCacheDirectory}", binariesPath, vmrPackageCacheDirectory)

        let excludedAssemblies =
            LogRiteLogging._logger.LogDebug(">>> Entering excludedAssemblies()")
            [ ] |> Set.ofList

        let maybeNativeExe =
            LogRiteLogging._logger.LogDebug(">>> Entering maybeNativeExe()")
            [ "fsi.exe"
            LogRiteLogging._logger.LogDebug("<<< Exiting maybeNativeExe()")
              "fsc.exe" ] |> Set.ofList

        let fsharpAssemblies =
            LogRiteLogging._logger.LogDebug(">>> Entering fsharpAssemblies()")
            [ "FSharp*.dll"
              "fsc.exe"
              "fsc.dll"
              "fsi*.exe"
              "fsi*.dll" ]
            |> List.map (fun p -> Directory.EnumerateFiles(binariesPath, p, SearchOption.AllDirectories))
            |> Seq.concat
            |> List.ofSeq
            LogRiteLogging._logger.LogDebug("<<< Exiting fsharpAssemblies()")
            |> List.filter (fun p -> (Set.contains (Path.GetFileName(p)) excludedAssemblies) |> not)

        let fsharpExecutingWithEmbeddedPdbs =
            LogRiteLogging._logger.LogDebug(">>> Entering fsharpExecutingWithEmbeddedPdbs()")
            fsharpAssemblies
            |> List.filter (fun p -> not (p.Contains($"{Path.DirectorySeparatorChar}Proto{Path.DirectorySeparatorChar}") ||
                            p.Contains($"{Path.DirectorySeparatorChar}Bootstrap{Path.DirectorySeparatorChar}") ||
                            p.Contains(".resources.") ||
                            p.Contains($"{Path.DirectorySeparatorChar}FSharpSdk{Path.DirectorySeparatorChar}") ||
                            p.Contains($"{Path.DirectorySeparatorChar}tmp{Path.DirectorySeparatorChar}") ||
                            p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                            LogRiteLogging._logger.LogDebug("<<< Exiting fsharpExecutingWithEmbeddedPdbs()")
                            p.Contains(vmrPackageCacheDirectory)))

        // verify that all assemblies have a version number other than 0.0.0.0 or 1.0.0.0
        let failedVersionCheck =
            LogRiteLogging._logger.LogDebug(">>> Entering failedVersionCheck()")
            fsharpAssemblies
            |> List.filter (fun a ->
                try
                    let assemblyVersion = AssemblyName.GetAssemblyName(a).Version
                    assemblyVersion = versionZero || assemblyVersion = versionOne
                with | :? System.BadImageFormatException ->
                    // fsc.exe and fsi.exe are il on the desktop and native on the coreclr
                    LogRiteLogging._logger.LogDebug("failedVersionCheck(): assemblyVersion → {AssemblyVersion}", assemblyVersion)
                    LogRiteLogging._logger.LogError("Exception in failedVersionCheck(): {Arg0}", e.Message)
                    LogRiteLogging._logger.LogDebug("<<< Exiting failedVersionCheck()")
                    Set.contains (Path.GetFileName(a)) maybeNativeExe |> not)

        if failedVersionCheck.Length > 0 then
            printfn "The following assemblies had a version of %A or %A" versionZero versionOne
            printfn "%s" <| String.Join(Environment.NewLine, failedVersionCheck)
        else
            printfn "All shipping assemblies had an appropriate version number."

        // verify that all assemblies have a commit hash
        let failedCommitHash =
            LogRiteLogging._logger.LogDebug(">>> Entering failedCommitHash()")
            fsharpAssemblies
            |> List.filter (fun p -> not (p.Contains($"{Path.DirectorySeparatorChar}FSharpSdk{Path.DirectorySeparatorChar}") ||
                                          p.Contains(vmrPackageCacheDirectory)))
            |> List.filter (fun a ->
                let fileProductVersion = FileVersionInfo.GetVersionInfo(a).ProductVersion
                LogRiteLogging._logger.LogDebug("failedCommitHash(): fileProductVersion → {FileProductVersion}", fileProductVersion)
                LogRiteLogging._logger.LogDebug("<<< Exiting failedCommitHash()")
                not (commitHashPattern.IsMatch(fileProductVersion) || devVersionPattern.IsMatch(fileProductVersion)))

        if failedCommitHash.Length > 0 then
            printfn "The following assemblies don't have a commit hash set"
            printfn "%s%s" (String.Join(Environment.NewLine, failedCommitHash)) Environment.NewLine
        else
            printfn "All shipping assemblies had an appropriate commit hash."

        // verify that all assemblies have an embedded pdb
        let failedVerifyEmbeddedPdb =
            LogRiteLogging._logger.LogDebug(">>> Entering failedVerifyEmbeddedPdb()")
            fsharpExecutingWithEmbeddedPdbs
            LogRiteLogging._logger.LogDebug("<<< Exiting failedVerifyEmbeddedPdb()")
            |> List.filter (fun a -> not (verifyEmbeddedPdb a))

        if failedVerifyEmbeddedPdb.Length > 0 then
            printfn "The following assemblies don't have an embedded pdb"
            printfn "%s%s" (String.Join(Environment.NewLine, failedVerifyEmbeddedPdb)) Environment.NewLine
        else
            printfn "All shipping assemblies had an embedded PDB."

        // return code is the number of failures
        failedVersionCheck.Length + failedCommitHash.Length + failedVerifyEmbeddedPdb.Length 


[<EntryPoint>]
let main (argv:string array) =
    LogRiteLogging._logger.LogDebug(">>> Entering main(argv={Argv})", argv)
    if argv.Length <> 1 then
        LogRiteLogging._logger.LogDebug("<<< Exiting main(argv={Argv})", argv)
        printfn "Usage: dotnet AssemblyCheck.dll -- path/to/binaries"
        1
    else
        AssemblyCheck.verifyAssemblies argv.[0]
