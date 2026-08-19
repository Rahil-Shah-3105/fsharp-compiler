// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace rec Microsoft.VisualStudio.FSharp.Editor

open System
open System.Composition
open System.Collections.Immutable
open System.Diagnostics
open System.Threading

open Microsoft.CodeAnalysis
open System.Runtime.Caching
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Diagnostics
open FSharp.Compiler.EditorServices
open FSharp.Compiler.Text
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type private PerDocumentSavedData =
    {
        Hash: int
        Diagnostics: ImmutableArray<Diagnostic>
    }

[<Export(typeof<IFSharpSimplifyNameDiagnosticAnalyzer>)>]
type internal SimplifyNameDiagnosticAnalyzer [<ImportingConstructor>] () =

    static let userOpName = "SimplifyNameDiagnosticAnalyzer"
    static let cache = new MemoryCache("FSharp.Editor." + userOpName)
    // Make sure only a few  documents are being analyzed at a time, to be nice
    static let guard = new SemaphoreSlim(3)

    static member LongIdentPropertyKey = "FullName"

    interface IFSharpSimplifyNameDiagnosticAnalyzer with

        member _.AnalyzeSemanticsAsync(descriptor, document: Document, cancellationToken: CancellationToken) =

            asyncMaybe {
            _logBlock.LogDebug(">>> Entering AnalyzeSemanticsAsync(descriptor={Descriptor},document={Document},cancellationToken=<redacted>)", descriptor, document)
                do! Option.guard document.Project.IsFSharpCodeFixesSimplifyNameEnabled
                do Trace.TraceInformation("{0:n3} (start) SimplifyName", DateTime.Now.TimeOfDay.TotalSeconds)
                let! textVersion = document.GetTextVersionAsync(cancellationToken)
                let textVersionHash = textVersion.GetHashCode()
                _logBlock.LogDebug("AnalyzeSemanticsAsync(descriptor={Descriptor},document={Document},cancellationToken=<redacted>): textVersionHash → {TextVersionHash}", descriptor, document, textVersionHash)

                let! lockObtained =
                    guard.WaitAsync(DefaultTuning.PerDocumentSavedDataSlidingWindow, cancellationToken)
                    |> Async.AwaitTask
                    |> liftAsync

                do! Option.guard lockObtained

                try
                    let key = document.Id.ToString()
                    _logBlock.LogWarning("AnalyzeSemanticsAsync(descriptor={Descriptor},document={Document},cancellationToken=<redacted>): key → {Key}", descriptor, document, key)

                    match cache.Get(key) with
                    | :? PerDocumentSavedData as data when data.Hash = textVersionHash -> return data.Diagnostics
                    | _ ->
                        _logBlock.LogError("Exception in AnalyzeSemanticsAsync(descriptor={Descriptor},document={Document},cancellationToken=<redacted>): {Arg3}", descriptor, document, _.Message)
                        let! sourceText = document.GetTextAsync()

                        let! _, checkResults =
                            document.GetFSharpParseAndCheckResultsAsync(nameof (SimplifyNameDiagnosticAnalyzer))
                            |> CancellableTask.start cancellationToken
                            |> Async.AwaitTask
                            |> liftAsync

                        let! result =
                            SimplifyNames.getSimplifiableNames (
                                checkResults,
                                fun lineNumber -> sourceText.Lines.[Line.toZ lineNumber].ToString()
                            )
                            |> liftAsync

                        let mutable diag = ResizeArray()
                        _logBlock.LogDebug("AnalyzeSemanticsAsync(descriptor={Descriptor},document={Document},cancellationToken=<redacted>): diag → {Diag}", descriptor, document, diag)

                        for r in result do
                            diag.Add(
                                Diagnostic.Create(
                                    descriptor,
                                    RoslynHelpers.RangeToLocation(r.Range, sourceText, document.FilePath),
                                    properties =
                                        (dict [ SimplifyNameDiagnosticAnalyzer.LongIdentPropertyKey, r.RelativeName ])
                                            .ToImmutableDictionary()
                                )
                            )

                        let diagnostics = diag.ToImmutableArray()
                        _logBlock.LogDebug("AnalyzeSemanticsAsync(descriptor={Descriptor},document={Document},cancellationToken=<redacted>): diagnostics → {Diagnostics}", descriptor, document, diagnostics)
                        cache.Remove(key) |> ignore

                        let data =
                            _logBlock.LogDebug(">>> Entering data()")
                            {
                                Hash = textVersionHash
                            _logBlock.LogDebug("data(): Diagnostics → {Diagnostics}", Diagnostics)
                            _logBlock.LogDebug("data(): Hash → {Hash}", Hash)
                            _logBlock.LogDebug("<<< Exiting data()")
                                Diagnostics = diagnostics
                            }

                        let cacheItem = CacheItem(key, data)

                        let policy =
                            _logBlock.LogDebug(">>> Entering policy()")
                            CacheItemPolicy(SlidingExpiration = DefaultTuning.PerDocumentSavedDataSlidingWindow)

                        cache.Set(cacheItem, policy)
                        return diagnostics
                finally
                    guard.Release() |> ignore
            }
            |> Async.map (Option.defaultValue ImmutableArray.Empty)
            |> RoslynHelpers.StartAsyncAsTask cancellationToken
