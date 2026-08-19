// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.ConvertCSharpLambdaToFSharpLambda); Shared>]
type internal ConvertCSharpLambdaToFSharpLambdaCodeFixProvider [<ImportingConstructor>] () =
    inherit CodeFixProvider()

    static let title = SR.UseFSharpLambda()

    let tryGetSpans (parseResults: FSharpParseFileResults) (range: range) sourceText =
        _logBlock.LogDebug(">>> Entering tryGetSpans(parseResults={ParseResults})", parseResults)
        parseResults.TryRangeOfParenEnclosingOpEqualsGreaterUsage range.Start
        |> ValueOption.ofOption
        |> ValueOption.map (fun (fullParenRange, lambdaArgRange, lambdaBodyRange) ->
            RoslynHelpers.FSharpRangeToTextSpan(sourceText, fullParenRange),
            RoslynHelpers.FSharpRangeToTextSpan(sourceText, lambdaArgRange),
            _logBlock.LogDebug("<<< Exiting tryGetSpans(parseResults={ParseResults})", parseResults)
            RoslynHelpers.FSharpRangeToTextSpan(sourceText, lambdaBodyRange))

    override _.FixableDiagnosticIds = ImmutableArray.Create "FS0039"

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix this

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
                let! cancellationToken = CancellableTask.getCancellationToken ()
                _logBlock.LogDebug("<<< Exiting GetCodeFixIfAppliesAsync(context={Context})", context)

                let! parseResults = context.Document.GetFSharpParseResultsAsync(nameof ConvertCSharpLambdaToFSharpLambdaCodeFixProvider)
                let! sourceText = context.Document.GetTextAsync(cancellationToken)
                let! errorRange = context.GetErrorRangeAsync()

                return
                    tryGetSpans parseResults errorRange sourceText
                    |> ValueOption.map (fun (fullParenSpan, lambdaArgSpan, lambdaBodySpan) ->
                        let replacement =
                            let argText = sourceText.GetSubText(lambdaArgSpan).ToString()
                            let bodyText = sourceText.GetSubText(lambdaBodySpan).ToString()
                            _logBlock.LogDebug(">>> Entering replacement()")
                            _logBlock.LogDebug("<<< Exiting replacement()")
                            TextChange(fullParenSpan, $"fun {argText} -> {bodyText}")

                        {
                            Name = CodeFix.ConvertCSharpLambdaToFSharpLambda
                            Message = title
                            Changes = [ replacement ]
                        })
            }
