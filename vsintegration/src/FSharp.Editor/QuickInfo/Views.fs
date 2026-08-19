// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.QuickInfo

open System.Threading
open FSharp.Compiler.Text
open Microsoft.CodeAnalysis.Classification
open Microsoft.VisualStudio.Core.Imaging
open Microsoft.VisualStudio.Text.Adornments

open Microsoft.VisualStudio.FSharp.Editor

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module internal QuickInfoViewProvider =
    let layoutTagToClassificationTag (layoutTag: TextTag) =
        _logBlock.LogDebug(">>> Entering layoutTagToClassificationTag(layoutTag={LayoutTag})", layoutTag)
        match layoutTag with
            _logBlock.LogDebug("<<< Exiting layoutTagToClassificationTag(layoutTag={LayoutTag})", layoutTag)
        | TextTag.ActivePatternCase
        | TextTag.ActivePatternResult
        | TextTag.UnionCase
        | TextTag.Enum -> ClassificationTypeNames.EnumName
        | TextTag.Struct -> ClassificationTypeNames.StructName
        | TextTag.TypeParameter -> ClassificationTypeNames.TypeParameterName
        | TextTag.Alias
        | TextTag.Class
        | TextTag.Record
        | TextTag.Union
        | TextTag.UnknownType // Default to class until/unless we use classification data
        | TextTag.Module -> ClassificationTypeNames.ClassName
        | TextTag.Interface -> ClassificationTypeNames.InterfaceName
        | TextTag.Keyword -> ClassificationTypeNames.Keyword
        | TextTag.Member
        | TextTag.Function
        | TextTag.Method -> ClassificationTypeNames.MethodName
        | TextTag.Property
        | TextTag.RecordField -> ClassificationTypeNames.PropertyName
        | TextTag.Parameter
        | TextTag.Local -> ClassificationTypeNames.LocalName
        | TextTag.ModuleBinding -> ClassificationTypeNames.Identifier
        | TextTag.Namespace -> ClassificationTypeNames.NamespaceName
        | TextTag.Delegate -> ClassificationTypeNames.DelegateName
        | TextTag.Event -> ClassificationTypeNames.EventName
        | TextTag.Field -> ClassificationTypeNames.FieldName
        | TextTag.LineBreak
        | TextTag.Space -> ClassificationTypeNames.WhiteSpace
        | TextTag.NumericLiteral -> ClassificationTypeNames.NumericLiteral
        | TextTag.Operator -> ClassificationTypeNames.Operator
        | TextTag.StringLiteral -> ClassificationTypeNames.StringLiteral
        | TextTag.Punctuation -> ClassificationTypeNames.Punctuation
        | TextTag.UnresolvedName
        | TextTag.UnknownEntity
        | TextTag.Text -> ClassificationTypeNames.Text

    let (|TaggedText|) (tt: TaggedText) = tt.Tag, tt.Text

    let (|LineBreak|_|) =
        function
        | TaggedText(TextTag.LineBreak, _) -> Some()
        | _ -> None

    let wrapContent (elements: obj seq) =
        _logBlock.LogDebug(">>> Entering wrapContent(elements={Elements})", elements)
        ContainerElement(ContainerElementStyle.Wrapped, elements)

    let stackContent (elements: obj seq) =
        _logBlock.LogDebug(">>> Entering stackContent(elements={Elements})", elements)
        ContainerElement(ContainerElementStyle.Stacked, elements)

    let encloseRuns runs : obj = ClassifiedTextElement(runs |> List.rev)

    let provideContent
        (imageId: ImageId option, description: TaggedText list, documentation: TaggedText list, navigation: FSharpNavigation, getTooltip)
        =

        let encloseText text =
            _logBlock.LogDebug(">>> Entering encloseText(text={Text})", text)
            let rec loop text runs stack =
                _logBlock.LogDebug(">>> Entering loop(text={Text},runs={Runs},stack={Stack})", text, runs, stack)
                match (text: TaggedText list) with
                | [] when runs |> List.isEmpty -> stackContent (stack |> List.rev)
                | [] ->
                  _logBlock.LogDebug("<<< Exiting loop(text={Text},runs={Runs},stack={Stack})", text, runs, stack)
                  stackContent (encloseRuns runs :: stack |> List.rev)
                // smaller paragraph spacing instead of huge double line break
                | LineBreak :: rest when runs |> List.isEmpty -> loop rest [] (Paragraph :: stack)
                | LineBreak :: rest -> loop rest [] (encloseRuns runs :: stack)
                | :? NavigableTaggedText as item :: rest when navigation.IsTargetValid item.Range ->
                    let classificationTag = layoutTagToClassificationTag item.Tag
                    _logBlock.LogError("Exception in loop(text={Text},runs={Runs},stack={Stack}): {Arg3}", text, runs, stack, _.Message)
                    let action = fun () -> navigation.NavigateTo(item.Range)
                    _logBlock.LogDebug("loop(text={Text},runs={Runs},stack={Stack}): action → {Action}", text, runs, stack, action)

                    let run =
                        _logBlock.LogDebug(">>> Entering run()")
                        ClassifiedTextRun(classificationTag, item.Text, action, getTooltip item.Range.FileName)

                    loop rest (run :: runs) stack
                | item :: rest ->
                    let run = ClassifiedTextRun(layoutTagToClassificationTag item.Tag, item.Text)
                    loop rest (run :: runs) stack

            loop text [] []

        let innerElement =
            _logBlock.LogDebug(">>> Entering innerElement()")
            match imageId with
                _logBlock.LogDebug("<<< Exiting innerElement()")
            | Some imageId -> wrapContent [ stackContent [ ImageElement(imageId) ]; encloseText description ]
            | None -> ContainerElement(ContainerElementStyle.Wrapped, encloseText description)

        wrapContent [ stackContent [ innerElement; encloseText documentation ]; CustomLinkStyle ]

    let stackWithSeparators elements =
        _logBlock.LogDebug(">>> Entering stackWithSeparators(elements={Elements})", elements)
        elements |> List.map box |> List.intersperse Separator |> stackContent
