namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeRefactorings
open Microsoft.CodeAnalysis.CodeActions
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeRefactoringProvider(FSharpConstants.FSharpLanguageName, Name = "AddReturnType"); Shared>]
type internal AddReturnType [<ImportingConstructor>] () =
    inherit CodeRefactoringProvider()

    static member isValidMethodWithoutTypeAnnotation
        (symbolUse: FSharpSymbolUse)
        (parseFileResults: FSharpParseFileResults)
        (funcOrValue: FSharpMemberOrFunctionOrValue)
        =
        let typeAnnotationRange =
            _logBlock.LogDebug(">>> Entering typeAnnotationRange()")
            parseFileResults.TryRangeOfReturnTypeHint(symbolUse.Range.Start, false)

        let res =
            _logBlock.LogDebug(">>> Entering res()")
            funcOrValue.CompiledName = funcOrValue.DisplayName
            && funcOrValue.IsFunction
            && not (parseFileResults.IsBindingALambdaAtPosition symbolUse.Range.Start)
            && not (funcOrValue.ReturnParameter.Type.IsUnresolved)
            && not (parseFileResults.IsTypeAnnotationGivenAtPosition symbolUse.Range.Start)
            _logBlock.LogDebug("res(): funcOrValue.CompiledName → {Arg0}", funcOrValue.CompiledName)
            _logBlock.LogDebug("<<< Exiting res()")
            && not typeAnnotationRange.IsNone

        match (res, typeAnnotationRange) with
        | (true, Some tr) -> Some(funcOrValue, tr)
        | (_, _) -> None

    static member refactor
        (context: CodeRefactoringContext)
        (memberFunc: FSharpMemberOrFunctionOrValue, typeRange: Range, symbolUse: FSharpSymbolUse)
        =
        let title = SR.AddReturnTypeAnnotation()

        let getChangedText (sourceText: SourceText) =
            _logBlock.LogDebug(">>> Entering getChangedText(sourceText={SourceText})", sourceText)
            let returnType = memberFunc.ReturnParameter.Type
            _logBlock.LogDebug("<<< Exiting getChangedText(sourceText={SourceText})", sourceText)

            let inferredType =
                _logBlock.LogDebug(">>> Entering inferredType()")
                let res = returnType.Format symbolUse.DisplayContext

                _logBlock.LogDebug("<<< Exiting inferredType()")
                if returnType.HasTypeDefinition then
                    res
                else
                    $"({res})".Replace(" ", "")

            let textSpan = RoslynHelpers.FSharpRangeToTextSpan(sourceText, typeRange)
            let textChange = TextChange(textSpan, $": {inferredType} ")
            sourceText.WithChanges(textChange)

        let codeActionFunc =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering codeActionFunc()")
                let! cancellationToken = CancellableTask.getCancellationToken ()
                let! sourceText = context.Document.GetTextAsync(cancellationToken)
                let changedText = getChangedText sourceText

                let newDocument = context.Document.WithText(changedText)
                _logBlock.LogDebug("codeActionFunc(): newDocument → {NewDocument}", newDocument)
                _logBlock.LogDebug("<<< Exiting codeActionFunc()")
                return newDocument
            }

        let codeAction = CodeAction.Create(title, codeActionFunc, title)

        do context.RegisterRefactoring(codeAction)

    static member ofFSharpMemberOrFunctionOrValue(symbol: FSharpSymbol) =
        match symbol with
        | :? FSharpMemberOrFunctionOrValue as v -> Some v
        | _ -> None

    override _.ComputeRefactoringsAsync context =
        cancellableTask {
            try
                let document = context.Document
                let position = context.Span.Start
                let! sourceText = document.GetTextAsync()
                let textLine = sourceText.Lines.GetLineFromPosition position
                let textLinePos = sourceText.Lines.GetLinePosition position
                let fcsTextLineNumber = Line.fromZ textLinePos.Line

                let! lexerSymbol =
                    document.TryFindFSharpLexerSymbolAsync(position, SymbolLookupKind.Greedy, false, false, nameof (AddReturnType))

                let! (parseFileResults, checkFileResults) = document.GetFSharpParseAndCheckResultsAsync(nameof (AddReturnType))

                let symbolUseOpt =
                    _logBlock.LogDebug(">>> Entering symbolUseOpt()")
                    lexerSymbol
                    |> Option.bind (fun lexer ->
                        checkFileResults.GetSymbolUseAtLocation(
                            fcsTextLineNumber,
                            lexer.Ident.idRange.EndColumn,
                            textLine.ToString(),
                            _logBlock.LogDebug("<<< Exiting symbolUseOpt()")
                            lexer.FullIsland
                        ))

                let memberFuncOpt =
                    _logBlock.LogDebug(">>> Entering memberFuncOpt()")
                    symbolUseOpt
                    _logBlock.LogDebug("<<< Exiting memberFuncOpt()")
                    |> Option.bind (fun sym -> sym.Symbol |> AddReturnType.ofFSharpMemberOrFunctionOrValue)

                match (symbolUseOpt, memberFuncOpt) with
                | (Some symbolUse, Some memberFunc) ->
                    let isValidMethod =
                        _logBlock.LogDebug(">>> Entering isValidMethod()")
                        memberFunc
                        _logBlock.LogDebug("<<< Exiting isValidMethod()")
                        |> AddReturnType.isValidMethodWithoutTypeAnnotation symbolUse parseFileResults

                    match isValidMethod with
                    | Some(memberFunc, typeRange) -> do AddReturnType.refactor context (memberFunc, typeRange, symbolUse)
                    | None -> ()
                | _ -> ()

                return ()
            with _ ->
                // File is not part of the project yet, or project options are not ready.
                // This can happen when files are added/copied before the project system updates.
                // Just return without offering any refactorings.
                return ()
        }
        |> CancellableTask.startAsTask context.CancellationToken
