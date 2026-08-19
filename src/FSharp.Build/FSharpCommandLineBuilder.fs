// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace FSharp.Build

open System
open System.Text
open Microsoft.Build.Framework
open Microsoft.Build.Utilities
open Internal.Utilities
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
[<assembly: System.Runtime.InteropServices.ComVisible(false)>]
[<assembly: System.CLSCompliant(true)>]
do ()

type FSharpCommandLineBuilder() =

    // In addition to generating a command-line that will be handed to cmd.exe, we also generate
    // an array of individual arguments.  The former needs to be quoted (and cmd.exe will strip the
    // quotes while parsing), whereas the latter is not.  See bug 4357 for background; this helper
    // class gets us out of the business of unparsing-then-reparsing arguments.

    let builder = new CommandLineBuilder()
    let mutable args = [] // in reverse order
    let mutable srcs = [] // in reverse order

    /// Return a list of the arguments (with no quoting for the cmd.exe shell)
    member _.CapturedArguments() = List.rev args

    /// Return a list of the sources (with no quoting for the cmd.exe shell)
    member _.CapturedFilenames() = List.rev srcs

    /// Return a full command line (with quoting for the cmd.exe shell)
    override x.ToString() = builder.ToString()

    member _.AppendFileNamesIfNotNull(filenames: ITaskItem[], sep: string) =
        LogRiteLogging._logger.LogDebug(">>> Entering AppendFileNamesIfNotNull(filenames={Filenames},sep={Sep})", filenames, sep)
        builder.AppendFileNamesIfNotNull(filenames, sep)
        // do not update "args", not used
        LogRiteLogging._logger.LogDebug("<<< Exiting AppendFileNamesIfNotNull(filenames={Filenames},sep={Sep})", filenames, sep)
        for item in filenames do
            let tmp = new CommandLineBuilder()
            tmp.AppendSwitchUnquotedIfNotNull("", item.ItemSpec) // we don't want to quote the file name, this is a way to get that
            let s = tmp.ToString()
            LogRiteLogging._logger.LogDebug("AppendFileNamesIfNotNull(filenames={Filenames},sep={Sep}): s → {S}", filenames, sep, s)

            if s <> String.Empty then
                srcs <- tmp.ToString() :: srcs

    member _.AppendSwitchesIfNotNull(switch: string, values: string[], sep: string) =
        LogRiteLogging._logger.LogDebug(">>> Entering AppendSwitchesIfNotNull(switch={Switch},values={Values},sep={Sep})", switch, values, sep)
        builder.AppendSwitchIfNotNull(switch, values, sep)
        let tmp = new CommandLineBuilder()
        tmp.AppendSwitchUnquotedIfNotNull(switch, values, sep)
        let s = tmp.ToString()
        LogRiteLogging._logger.LogDebug("AppendSwitchesIfNotNull(switch={Switch},values={Values},sep={Sep}): s → {S}", switch, values, sep, s)

        LogRiteLogging._logger.LogDebug("<<< Exiting AppendSwitchesIfNotNull(switch={Switch},values={Values},sep={Sep})", switch, values, sep)
        if s <> String.Empty then
            args <- s :: args

    member _.AppendSwitchIfNotNull(switch: string, value: string | null, ?metadataNames: string[]) =
        LogRiteLogging._logger.LogDebug(">>> Entering AppendSwitchIfNotNull(switch={Switch},value={Value})", switch, value)
        let metadataNames = defaultArg metadataNames [||]
        builder.AppendSwitchIfNotNull(switch, value)
        LogRiteLogging._logger.LogDebug("AppendSwitchIfNotNull(switch={Switch},value={Value}): metadataNames → {MetadataNames}", switch, value, metadataNames)
        let tmp = new CommandLineBuilder()
        LogRiteLogging._logger.LogDebug("<<< Exiting AppendSwitchIfNotNull(switch={Switch},value={Value})", switch, value)
        tmp.AppendSwitchUnquotedIfNotNull(switch, value)

        let providedMetaData =
            LogRiteLogging._logger.LogDebug(">>> Entering providedMetaData()")
            metadataNames |> Array.filter (String.IsNullOrWhiteSpace >> not)

        if providedMetaData.Length > 0 then
            tmp.AppendTextUnquoted ","
            tmp.AppendTextUnquoted(providedMetaData |> String.concat ",")

        let s = tmp.ToString()

        if s <> String.Empty then
            args <- s :: args

    member this.AppendOptionalSwitch(switch: string, value: bool option) =
        LogRiteLogging._logger.LogDebug(">>> Entering AppendOptionalSwitch(switch={Switch},value={Value})", switch, value)
        match value with
            LogRiteLogging._logger.LogDebug("<<< Exiting AppendOptionalSwitch(switch={Switch},value={Value})", switch, value)
        | Some true -> this.AppendSwitch($"{switch}+")
        | Some false -> this.AppendSwitch($"{switch}-")
        | None -> ()

    member _.AppendSwitchUnquotedIfNotNull(switch: string, value: string | null) =
        LogRiteLogging._logger.LogDebug(">>> Entering AppendSwitchUnquotedIfNotNull(switch={Switch},value={Value})", switch, value)
        assert (switch = "") // we only call this method for "OtherFlags"
        // Unfortunately we still need to mimic what cmd.exe does, but only for "OtherFlags".
        let ParseCommandLineArgs (commandLine: string) = // returns list in reverse order
            let mutable args = []
            let mutable i = 0 // index into commandLine
            let len = commandLine.Length

            while i < len do
                // skip whitespace
                while i < len && System.Char.IsWhiteSpace(commandLine, i) do
                    i <- i + 1

                if i < len then
                    // parse an argument
                    let sb = new StringBuilder()
                    LogRiteLogging._logger.LogDebug("AppendSwitchUnquotedIfNotNull(switch={Switch},value={Value}): sb → {Sb}", switch, value, sb)
                    let mutable finished = false
                    let mutable insideQuote = false

                    while i < len && not finished do
                        match commandLine.[i] with
                        | '"' ->
                            insideQuote <- not insideQuote
                            i <- i + 1
                        | c when not insideQuote && System.Char.IsWhiteSpace(c) -> finished <- true
                        | c ->
                            sb.Append(c) |> ignore
                            i <- i + 1

                    args <- sb.ToString() :: args

            args

        builder.AppendSwitchUnquotedIfNotNull(switch, value)
        let tmp = new CommandLineBuilder()
        tmp.AppendSwitchUnquotedIfNotNull(switch, value)
        let s = tmp.ToString()
        LogRiteLogging._logger.LogDebug("AppendSwitchUnquotedIfNotNull(switch={Switch},value={Value}): s → {S}", switch, value, s)

        LogRiteLogging._logger.LogDebug("<<< Exiting AppendSwitchUnquotedIfNotNull(switch={Switch},value={Value})", switch, value)
        if s <> String.Empty then
            args <- ParseCommandLineArgs(s) @ args

    member _.AppendSwitch(switch: string) =
        LogRiteLogging._logger.LogDebug(">>> Entering AppendSwitch(switch={Switch})", switch)
        builder.AppendSwitch(switch)
        LogRiteLogging._logger.LogDebug("<<< Exiting AppendSwitch(switch={Switch})", switch)
        args <- switch :: args

    member internal x.GetCapturedArguments() =
        LogRiteLogging._logger.LogDebug(">>> Entering internal()")
        [| yield! x.CapturedArguments(); yield! x.CapturedFilenames() |]
