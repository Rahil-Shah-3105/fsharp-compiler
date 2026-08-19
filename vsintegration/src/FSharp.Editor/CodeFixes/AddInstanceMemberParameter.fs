// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Composition
open System.Collections.Immutable

open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.CodeFixes

open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<ExportCodeFixProvider(FSharpConstants.FSharpLanguageName, Name = CodeFix.AddInstanceMemberParameter); Shared>]
type internal AddInstanceMemberParameterCodeFixProvider() =
    inherit CodeFixProvider()

    static let title = SR.AddMissingInstanceMemberParameter()

    override _.FixableDiagnosticIds = ImmutableArray.Create("FS0673")

    override this.RegisterCodeFixesAsync context = context.RegisterFsharpFix(this)

    interface IFSharpCodeFixProvider with
        member _.GetCodeFixIfAppliesAsync context =
            _logBlock.LogDebug(">>> Entering GetCodeFixIfAppliesAsync(context={Context})", context)
            let codeFix =
                _logBlock.LogDebug(">>> Entering codeFix()")
                {
                    Name = CodeFix.AddInstanceMemberParameter
                    Message = title
                    _logBlock.LogDebug("codeFix(): Name → {Name}", Name)
                    _logBlock.LogDebug("codeFix(): Message → {Message}", Message)
                    _logBlock.LogDebug("<<< Exiting codeFix()")
                    Changes = [ TextChange(TextSpan(context.Span.Start, 0), "x.") ]
                }

            CancellableTask.singleton (ValueSome codeFix)
