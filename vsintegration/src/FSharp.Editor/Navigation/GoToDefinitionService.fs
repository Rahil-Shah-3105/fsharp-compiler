// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Threading

open FSharp.Compiler.Text.Range

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Editor
open CancellableTasks
open System.Collections.Generic

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<Export(typeof<IFSharpGoToDefinitionService>)>]
[<Export(typeof<FSharpGoToDefinitionService>)>]
type internal FSharpGoToDefinitionService [<ImportingConstructor>] (metadataAsSource: FSharpMetadataAsSourceService) =

    interface IFSharpGoToDefinitionService with
        /// Invoked with Peek Definition.
        member _.FindDefinitionsAsync(document: Document, position: int, _cancellationToken: CancellationToken) =
            cancellableTask {
            _logBlock.LogDebug(">>> Entering FindDefinitionsAsync(document={Document},position={Position},_cancellationToken=<redacted>)", document, position)
                let navigation = FSharpNavigation(metadataAsSource, document, rangeStartup)
                let! res = navigation.FindDefinitionsAsync(position)
                _logBlock.LogDebug("<<< Exiting FindDefinitionsAsync(document={Document},position={Position},_cancellationToken=<redacted>)", document, position)
                return (res :> IEnumerable<_>)
            }
            |> CancellableTask.startWithoutCancellation

        /// Invoked with Go to Definition.
        /// Try to navigate to the definition of the symbol at the symbolRange in the originDocument
        member _.TryGoToDefinition(document: Document, position: int, cancellationToken: CancellationToken) =
            _logBlock.LogDebug(">>> Entering TryGoToDefinition(document={Document},position={Position},cancellationToken=<redacted>)", document, position)
            let navigation = FSharpNavigation(metadataAsSource, document, rangeStartup)
            _logBlock.LogDebug("<<< Exiting TryGoToDefinition(document={Document},position={Position},cancellationToken=<redacted>)", document, position)
            _logBlock.LogDebug("TryGoToDefinition(document={Document},position={Position},cancellationToken=<redacted>): navigation → {Navigation}", document, position, navigation)
            navigation.TryGoToDefinition(position, cancellationToken)
