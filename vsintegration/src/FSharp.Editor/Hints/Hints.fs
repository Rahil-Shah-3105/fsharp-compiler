// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open Microsoft.CodeAnalysis
open FSharp.Compiler.Text
open Microsoft.VisualStudio.FSharp.Editor.CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module Hints =

    [<RequireQualifiedAccess>]
    type HintKind =
        | TypeHint
        | ParameterNameHint
        | ReturnTypeHint

    let allHintKinds =
        _logBlock.LogDebug(">>> Entering allHintKinds()")
        Set [ HintKind.TypeHint; HintKind.ParameterNameHint; HintKind.ReturnTypeHint ]

    // Relatively convenient for testing
    type NativeHint =
        {
            Kind: HintKind
            Range: range
            Parts: TaggedText list
            GetTooltip: Document -> CancellableTask<TaggedText list>
        }

    let inline serialize kind =
        _logBlock.LogDebug(">>> Entering inline(serialize={Serialize},kind={Kind})", serialize, kind)
        match kind with
            _logBlock.LogDebug("<<< Exiting inline(serialize={Serialize},kind={Kind})", serialize, kind)
        | HintKind.TypeHint -> "type"
        | HintKind.ParameterNameHint -> "parameterName"
        | HintKind.ReturnTypeHint -> "returnType"
