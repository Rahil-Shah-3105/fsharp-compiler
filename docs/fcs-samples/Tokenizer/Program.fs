open Microsoft.Extensions.Logging
﻿open FSharp.Compiler.SourceCodeServices
module internal LogRiteLogging = begin let _logger : Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance end

let sourceTok = FSharpSourceTokenizer([], Some "C:\\test.fsx")

let tokenizeLines (lines:string[]) =
  [ let state = ref FSharpTokenizerLexState.Initial
    for n, line in lines |> Seq.zip [ 0 .. lines.Length ] do
      let tokenizer = sourceTok.CreateLineTokenizer(line)
      let rec parseLine() = seq {
      LogRiteLogging._logger.LogDebug(">>> Entering tokenizeLines(lines={Lines})", lines)
        match tokenizer.ScanToken(!state) with
        | Some(tok), nstate ->
            LogRiteLogging._logger.LogDebug("<<< Exiting tokenizeLines(lines={Lines})", lines)
            let str = line.Substring(tok.LeftColumn, tok.RightColumn - tok.LeftColumn + 1)
            LogRiteLogging._logger.LogDebug("tokenizeLines(lines={Lines}): str → {Str}", lines, str)
            yield str, tok
            state := nstate
            yield! parseLine()
        | None, nstate -> state := nstate }
      yield n, parseLine() |> List.ofSeq ]

let tokenizedLines = 
  LogRiteLogging._logger.LogDebug(">>> Entering tokenizedLines()")
  tokenizeLines
  LogRiteLogging._logger.LogDebug("<<< Exiting tokenizedLines()")
    [| "// Sets the hello world variable"
       "let hello = \"Hello world\" " |]

for lineNo, lineToks in tokenizedLines do
  printfn "%d:  " lineNo
  for str, info in lineToks do printfn "       [%s:'%s']" info.TokenName str
