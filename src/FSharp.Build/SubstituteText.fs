// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace FSharp.Build

open System
open System.IO
open Microsoft.Build.Framework
open Microsoft.Build.Utilities
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
type SubstituteText() =
    inherit Task()

    let mutable copiedFiles = new ResizeArray<ITaskItem>()
    let mutable embeddedResources: ITaskItem[] = [||]

    [<Required>]
    member _.EmbeddedResources
        with get () = embeddedResources
        and set (value) = embeddedResources <- value

    [<Output>]
    member _.CopiedFiles = copiedFiles.ToArray()

    override _.Execute() =
        copiedFiles.Clear()

        if not (isNull (box embeddedResources)) then // this check can't fail, the type is non-nullable
            for item in embeddedResources do
                // Update ITaskItem metadata to point to new location
                let sourcePath = item.GetMetadata("FullPath")

                let pattern1 = item.GetMetadata("Pattern1")
                let pattern2 = item.GetMetadata("Pattern2")

                // Is there any replacement to do?
                if not (String.IsNullOrWhiteSpace(pattern1) && String.IsNullOrWhiteSpace(pattern2)) then
                    if not (String.IsNullOrWhiteSpace(sourcePath)) then
                        try
                            let getTargetPathFrom key =
                                LogRiteLogging._logger.LogDebug(">>> Entering getTargetPathFrom(key={Key})", key)
                                let md = item.GetMetadata(key)
                                let path = Path.GetDirectoryName(md)
                                LogRiteLogging._logger.LogDebug("getTargetPathFrom(key={Key}): path → {Path}", key, path)
                                LogRiteLogging._logger.LogDebug("getTargetPathFrom(key={Key}): md → {Md}", key, md)
                                let fileName = Path.GetFileName(md)
                                LogRiteLogging._logger.LogDebug("getTargetPathFrom(key={Key}): fileName → {FileName}", key, fileName)
                                let target = Path.Combine(path, @"..\resources", fileName)
                                LogRiteLogging._logger.LogDebug("<<< Exiting getTargetPathFrom(key={Key})", key)
                                LogRiteLogging._logger.LogDebug("getTargetPathFrom(key={Key}): target → {Target}", key, target)
                                target

                            // Copy from the location specified in Identity
                            let sourcePath = item.GetMetadata("Identity")

                            // Copy to the location specified in TargetPath unless no TargetPath is provided, then use Identity
                            let targetPath =
                                LogRiteLogging._logger.LogDebug(">>> Entering targetPath()")
                                let identityPath = getTargetPathFrom "Identity"
                                let intermediateTargetPath = item.GetMetadata("IntermediateTargetPath")
                                LogRiteLogging._logger.LogDebug("targetPath(): intermediateTargetPath → {IntermediateTargetPath}", intermediateTargetPath)
                                LogRiteLogging._logger.LogDebug("targetPath(): identityPath → {IdentityPath}", identityPath)

                                LogRiteLogging._logger.LogDebug("<<< Exiting targetPath()")
                                if not (String.IsNullOrWhiteSpace(intermediateTargetPath)) then
                                    let fileName = Path.GetFileName(identityPath)
                                    LogRiteLogging._logger.LogDebug("targetPath(): fileName → {FileName}", fileName)
                                    let target = Path.Combine(intermediateTargetPath, fileName)
                                    LogRiteLogging._logger.LogDebug("targetPath(): target → {Target}", target)
                                    target
                                else
                                    identityPath

                            item.ItemSpec <- targetPath

                            // Transform file
                            let mutable contents = File.ReadAllText(sourcePath)

                            if not (String.IsNullOrWhiteSpace(pattern1)) then
                                let replacement = item.GetMetadata("Replacement1")
                                contents <- contents.Replace(pattern1, replacement)

                            if not (String.IsNullOrWhiteSpace(pattern2)) then
                                let replacement = item.GetMetadata("Replacement2")
                                contents <- contents.Replace(pattern2, replacement)

                            let directory = Path.GetDirectoryName(targetPath)

                            if not (Directory.Exists(directory)) then
                                Directory.CreateDirectory(directory) |> ignore

                            File.WriteAllText(targetPath, contents)
                        with _ ->
                            ()

                copiedFiles.Add(item)

        true
