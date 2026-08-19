namespace Internal.Utilities

open System.Runtime.InteropServices

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
module internal RidHelpers =

    // Computer valid dotnet-rids for this environment:
    //      https://learn.microsoft.com/dotnet/core/rid-catalog
    //
    // Where rid is: win, win-x64, win-x86, osx-x64, linux-x64 etc ...
    let probingRids, baseRid, platformRid =
        capturingLogger.LogDebug(">>> Entering probingRids(platformRid={PlatformRid})", platformRid)
        let processArchitecture = RuntimeInformation.ProcessArchitecture
        capturingLogger.LogDebug("<<< Exiting probingRids(platformRid={PlatformRid})", platformRid)

        let baseRid =
            capturingLogger.LogDebug(">>> Entering baseRid()")
            if RuntimeInformation.IsOSPlatform(OSPlatform.Windows) then
                capturingLogger.LogDebug("<<< Exiting baseRid()")
                "win"
            elif RuntimeInformation.IsOSPlatform(OSPlatform.OSX) then
                "osx"
            else
                "linux"

        let platformRid =
            capturingLogger.LogDebug(">>> Entering platformRid()")
            match processArchitecture with
                capturingLogger.LogDebug("<<< Exiting platformRid()")
            | Architecture.X64 -> baseRid + "-x64"
            | Architecture.X86 -> baseRid + "-x86"
            | Architecture.Arm64 -> baseRid + "-arm64"
            | _ -> baseRid + "-arm"

        [| "any"; baseRid; platformRid |], baseRid, platformRid
