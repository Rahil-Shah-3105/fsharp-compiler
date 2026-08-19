// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.Hints

open Microsoft.VisualStudio.FSharp.Editor
open Hints

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module OptionParser =

    let inline getHintKinds options =
        _logBlock.LogDebug(">>> Entering inline(getHintKinds={GetHintKinds},options={Options})", getHintKinds, options)
        Set
        _logBlock.LogDebug("<<< Exiting inline(getHintKinds={GetHintKinds},options={Options})", getHintKinds, options)
            [
                if options.IsInlayTypeHintsEnabled then
                    HintKind.TypeHint

                if options.IsInlayParameterNameHintsEnabled then
                    HintKind.ParameterNameHint

                if options.IsInlayReturnTypeHintsEnabled then
                    HintKind.ReturnTypeHint
            ]
