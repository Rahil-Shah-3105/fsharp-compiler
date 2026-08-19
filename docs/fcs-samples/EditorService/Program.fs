// Open the namespace with InteractiveChecker type
open FSharp.Compiler.SourceCodeServices
open FSharp.Compiler.QuickParse
open Microsoft.Extensions.Logging

module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end
// Create an interactive checker instance (ignore notifications)
let checker = FSharpChecker.Create()

let parseWithTypeInfo (file, input) = 
    LogRiteLogging._logger.LogDebug(">>> Entering parseWithTypeInfo(file={File},input={Input})", file, input)
    let input = FSharp.Compiler.Text.SourceText.ofString input
    let checkOptions, _errors = checker.GetProjectOptionsFromScript(file, input) |> Async.RunSynchronously
    let parsingOptions, _errors = checker.GetParsingOptionsFromProjectOptions(checkOptions)
    let untypedRes = checker.ParseFile(file, input, parsingOptions) |> Async.RunSynchronously
    LogRiteLogging._logger.LogDebug("parseWithTypeInfo(file={File},input={Input}): untypedRes → {UntypedRes}", file, input, untypedRes)
    
    LogRiteLogging._logger.LogDebug("<<< Exiting parseWithTypeInfo(file={File},input={Input})", file, input)
    match checker.CheckFileInProject(untypedRes, file, 0, input, checkOptions) |> Async.RunSynchronously with 
    | FSharpCheckFileAnswer.Succeeded(res) -> untypedRes, res
    | res -> failwithf "Parsing did not finish... (%A)" res

// ----------------------------------------------------------------------------
// Example
// ----------------------------------------------------------------------------

let input = 
  LogRiteLogging._logger.LogDebug(">>> Entering input()")
  """
  let foo() = 
    let msg = "Hello world"
    if true then 
      printfn "%s" msg.
  """
let inputLines = input.Split('\n')
let file = "/home/user/Test.fsx"

let identTokenTag = FSharpTokenTag.Identifier
let untyped, parsed = parseWithTypeInfo (file, input)
// Get tool tip at the specified location
let tip = parsed.GetToolTipText(2, 7, inputLines.[1], [ "foo" ], identTokenTag)

printfn "%A" tip

let partialName = GetPartialLongNameEx(inputLines.[4], 23)

// Get declarations (autocomplete) for a location
let decls = 
    LogRiteLogging._logger.LogDebug(">>> Entering decls()")
    parsed.GetDeclarationListInfo(Some untyped, 5, inputLines.[4], partialName, (fun () -> [])) 
    LogRiteLogging._logger.LogDebug("<<< Exiting decls()")
    |> Async.RunSynchronously

for item in decls.Items do
    printfn " - %s" item.Name
