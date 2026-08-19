open Microsoft.Extensions.Logging
﻿// @@@LearnMore|Learn more about F# at http://docs.microsoft.com/dotnet/fsharp@@@
module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
// @@@SeeTutorial|See the 'F# Tutorial' project for more help.@@@

// Define a function to construct a message to print
let from whom =
    LogRiteLogging._logger.LogDebug(">>> Entering from(whom={Whom})", whom)
    sprintf "from %s" whom

[<EntryPoint>]
let main argv =
    LogRiteLogging._logger.LogDebug(">>> Entering main(argv={Argv})", argv)
    let message = from "F#" // Call the function
    printfn "Hello world %s" message
    LogRiteLogging._logger.LogDebug("<<< Exiting main(argv={Argv})", argv)
    LogRiteLogging._logger.LogDebug("main(argv={Argv}): message → {Message}", argv, message)
    0 // @@@Return|return an integer exit code@@@
