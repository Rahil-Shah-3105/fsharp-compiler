// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.ComponentModel.Composition
open System.Windows.Media

open Microsoft.VisualStudio
open Microsoft.VisualStudio.Editor
open Microsoft.VisualStudio.PlatformUI
open Microsoft.VisualStudio.Shell
open Microsoft.VisualStudio.Shell.Interop
open Microsoft.VisualStudio.Language.StandardClassification
open Microsoft.VisualStudio.Text.Classification
open Microsoft.VisualStudio.Utilities
open Microsoft.CodeAnalysis.Classification

open FSharp.Compiler.EditorServices

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<RequireQualifiedAccess>]
module internal FSharpClassificationTypes =
    [<Literal>]
    let Function = "FSharp.Function"

    [<Literal>]
    let MutableVar = "FSharp.MutableVar"

    [<Literal>]
    let DisposableType = "FSharp.DisposableType"

    [<Literal>]
    let Printf = "FSharp.Printf"

    [<Literal>]
    let DisposableLocalValue = "FSharp.DisposableLocalValue"

    [<Literal>]
    let DisposableTopLevelValue = "FSharp.DisposableTopLevelValue"

    let getClassificationTypeName =
        _logBlock.LogDebug(">>> Entering getClassificationTypeName()")
        function
            _logBlock.LogDebug("<<< Exiting getClassificationTypeName()")
        | SemanticClassificationType.MutableRecordField
        | SemanticClassificationType.MutableVar -> MutableVar
        | SemanticClassificationType.DisposableType -> DisposableType
        | SemanticClassificationType.Namespace -> ClassificationTypeNames.NamespaceName
        | SemanticClassificationType.Printf -> Printf
        | SemanticClassificationType.Exception
        | SemanticClassificationType.Module
        | SemanticClassificationType.Type
        | SemanticClassificationType.TypeDef
        | SemanticClassificationType.ConstructorForReferenceType
        | SemanticClassificationType.ReferenceType -> ClassificationTypeNames.ClassName
        | SemanticClassificationType.ConstructorForValueType
        | SemanticClassificationType.ValueType -> ClassificationTypeNames.StructName
        | SemanticClassificationType.ComputationExpression
        | SemanticClassificationType.IntrinsicFunction -> ClassificationTypeNames.Keyword
        | SemanticClassificationType.UnionCase
        | SemanticClassificationType.Enumeration -> ClassificationTypeNames.EnumName
        | SemanticClassificationType.Field
        | SemanticClassificationType.UnionCaseField -> ClassificationTypeNames.FieldName
        | SemanticClassificationType.Interface -> ClassificationTypeNames.InterfaceName
        | SemanticClassificationType.TypeArgument -> ClassificationTypeNames.TypeParameterName
        | SemanticClassificationType.Operator -> ClassificationTypeNames.Operator
        | SemanticClassificationType.Function -> Function
        | SemanticClassificationType.Method -> ClassificationTypeNames.MethodName
        | SemanticClassificationType.ExtensionMethod -> ClassificationTypeNames.ExtensionMethodName
        | SemanticClassificationType.Literal -> ClassificationTypeNames.ConstantName
        | SemanticClassificationType.Property
        | SemanticClassificationType.RecordFieldAsFunction
        | SemanticClassificationType.RecordField -> ClassificationTypeNames.PropertyName // TODO - maybe pick something that isn't white by default like Property?
        | SemanticClassificationType.NamedArgument -> ClassificationTypeNames.LabelName
        | SemanticClassificationType.Event -> ClassificationTypeNames.EventName
        | SemanticClassificationType.Delegate -> ClassificationTypeNames.DelegateName
        | SemanticClassificationType.DisposableTopLevelValue -> DisposableTopLevelValue
        | SemanticClassificationType.Value -> ClassificationTypeNames.Identifier
        | SemanticClassificationType.DisposableLocalValue -> DisposableLocalValue
        | SemanticClassificationType.LocalValue -> ClassificationTypeNames.LocalName
        | SemanticClassificationType.Plaintext -> ClassificationTypeNames.Text
        | _ -> failwith "Compiler Bug: Unknown classification type"

module internal ClassificationDefinitions =

    [<Export>]
    [<Export(typeof<ISetThemeColors>)>]
    type internal ThemeColors
        [<ImportingConstructor>]
        (
            classificationformatMapService: IClassificationFormatMapService,
            classificationTypeRegistry: IClassificationTypeRegistryService,
            [<Import(typeof<SVsServiceProvider>)>] serviceProvider: IServiceProvider
        ) =

        let mutable isDarkBackground = false

        let customColorData =
            [
                {|
                    ClassificationName = FSharpClassificationTypes.MutableVar
                    LightThemeColor = Color.FromRgb(160uy, 128uy, 0uy)
                    DarkThemeColor = Color.FromRgb(255uy, 210uy, 28uy)
                |}
                {|
                    ClassificationName = FSharpClassificationTypes.DisposableLocalValue
                _logBlock.LogDebug(">>> Entering customColorData()")
                _logBlock.LogDebug("customColorData(): ClassificationName → {ClassificationName}", ClassificationName)
                _logBlock.LogDebug("customColorData(): LightThemeColor → {LightThemeColor}", LightThemeColor)
                _logBlock.LogDebug("customColorData(): DarkThemeColor → {DarkThemeColor}", DarkThemeColor)
                    LightThemeColor = Color.FromRgb(31uy, 55uy, 127uy)
                    DarkThemeColor = Color.FromRgb(156uy, 220uy, 254uy)
                |}
                {|
                _logBlock.LogDebug("<<< Exiting customColorData()")
                    ClassificationName = FSharpClassificationTypes.DisposableTopLevelValue
                    LightThemeColor = Colors.Black
                    DarkThemeColor = Color.FromRgb(220uy, 220uy, 220uy)
                |}
                {|
                    ClassificationName = FSharpClassificationTypes.DisposableType
                    LightThemeColor = Color.FromRgb(43uy, 145uy, 175uy)
                    DarkThemeColor = Color.FromRgb(78uy, 220uy, 176uy)
                |}
                {|
                    ClassificationName = FSharpClassificationTypes.Function
                    LightThemeColor = Color.FromRgb(116uy, 83uy, 31uy)
                    DarkThemeColor = Color.FromRgb(220uy, 220uy, 170uy)
                |}
                {|
                    ClassificationName = FSharpClassificationTypes.Printf
                    LightThemeColor = Color.FromRgb(43uy, 145uy, 175uy)
                    DarkThemeColor = Color.FromRgb(78uy, 220uy, 176uy)
                |}
            ]

        let setIsDarkBackground () =
            _logBlock.LogDebug(">>> Entering setIsDarkBackground()")
            isDarkBackground <- VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey).GetBrightness() < 0.5f

        let setColors _ =
            _logBlock.LogDebug(">>> Entering setColors()")

            _logBlock.LogDebug("<<< Exiting setColors()")
            setIsDarkBackground ()

            let fontAndColorStorage =
                _logBlock.LogDebug(">>> Entering fontAndColorStorage()")
                serviceProvider.GetService(typeof<SVsFontAndColorStorage>) :?> IVsFontAndColorStorage

            let fontAndColorCacheManager =
                _logBlock.LogDebug(">>> Entering fontAndColorCacheManager()")
                serviceProvider.GetService(typeof<SVsFontAndColorCacheManager>) :?> IVsFontAndColorCacheManager

            fontAndColorCacheManager.CheckCache(ref DefGuidList.guidTextEditorFontCategory)
            |> ignore

            fontAndColorStorage.OpenCategory(ref DefGuidList.guidTextEditorFontCategory, uint32 __FCSTORAGEFLAGS.FCSF_READONLY)
            |> ignore

            let formatMap =
                _logBlock.LogDebug(">>> Entering formatMap()")
                classificationformatMapService.GetClassificationFormatMap(category = "text")

            try
                formatMap.BeginBatchUpdate()

                for item in customColorData do
                    // we don't touch the changes made by the user
                    if
                        fontAndColorStorage.GetItem(item.ClassificationName, Array.zeroCreate 1)
                        <> VSConstants.S_OK
                    then
                        let ict = classificationTypeRegistry.GetClassificationType(item.ClassificationName)
                        let oldProps = formatMap.GetTextProperties(ict)

                        let newProps =
                            _logBlock.LogDebug(">>> Entering newProps()")
                            if isDarkBackground then
                                _logBlock.LogDebug("<<< Exiting newProps()")
                                oldProps.SetForeground item.DarkThemeColor
                            else
                                oldProps.SetForeground item.LightThemeColor

                        formatMap.SetTextProperties(ict, newProps)

                fontAndColorStorage.CloseCategory() |> ignore
            finally
                formatMap.EndBatchUpdate()

        let handler = ThemeChangedEventHandler setColors

        do VSColorTheme.add_ThemeChanged handler

        do setIsDarkBackground ()

        member _.GetColor(ctype) =
            _logBlock.LogDebug(">>> Entering GetColor(ctype={Ctype})", ctype)
            match customColorData |> List.tryFindV (fun item -> item.ClassificationName = ctype) with
                _logBlock.LogDebug("<<< Exiting GetColor(ctype={Ctype})", ctype)
            | ValueSome item ->
                let light, dark = item.LightThemeColor, item.DarkThemeColor
                if isDarkBackground then Nullable dark else Nullable light
            | ValueNone -> Nullable()

        interface ISetThemeColors with
            member _.SetColors() = setColors ()

        interface IDisposable with
            member _.Dispose() =
                _logBlock.LogDebug(">>> Entering Dispose()")
                VSColorTheme.remove_ThemeChanged handler

    [<Export; Name(FSharpClassificationTypes.MutableVar); BaseDefinition(PredefinedClassificationTypeNames.FormalLanguage)>]
    let FSharpMutableVarClassificationType: ClassificationTypeDefinition = null

    [<Export; Name(FSharpClassificationTypes.DisposableType); BaseDefinition(PredefinedClassificationTypeNames.FormalLanguage)>]
    let FSharpDisposableClassificationType: ClassificationTypeDefinition = null

    [<Export; Name(FSharpClassificationTypes.DisposableLocalValue); BaseDefinition(PredefinedClassificationTypeNames.FormalLanguage)>]
    let FSharpDisposableLocalValueClassificationType: ClassificationTypeDefinition =
        _logBlock.LogDebug(">>> Entering FSharpDisposableLocalValueClassificationType(ClassificationTypeDefinition={ClassificationTypeDefinition})", ClassificationTypeDefinition)
        null

    [<Export; Name(FSharpClassificationTypes.DisposableTopLevelValue); BaseDefinition(PredefinedClassificationTypeNames.FormalLanguage)>]
    let FSharpDisposableTopLevelValueClassificationType: ClassificationTypeDefinition =
        _logBlock.LogDebug(">>> Entering FSharpDisposableTopLevelValueClassificationType(ClassificationTypeDefinition={ClassificationTypeDefinition})", ClassificationTypeDefinition)
        null

    [<Export; Name(FSharpClassificationTypes.Function); BaseDefinition(PredefinedClassificationTypeNames.FormalLanguage)>]
    let FSharpFunctionClassificationType: ClassificationTypeDefinition = null

    [<Export; Name(FSharpClassificationTypes.Printf); BaseDefinition(PredefinedClassificationTypeNames.FormalLanguage)>]
    let FSharpPrintfClassificationType: ClassificationTypeDefinition = null

    [<Export(typeof<EditorFormatDefinition>)>]
    [<ClassificationType(ClassificationTypeNames = FSharpClassificationTypes.Function)>]
    [<Name(FSharpClassificationTypes.Function)>]
    [<UserVisible(true)>]
    [<Order(After = PredefinedClassificationTypeNames.Keyword)>]
    type internal FSharpFunctionTypeFormat [<ImportingConstructor>] (theme: ThemeColors) as self =
        inherit ClassificationFormatDefinition()

        do
            self.DisplayName <- SR.FSharpFunctionsClassificationType()
            self.ForegroundColor <- theme.GetColor FSharpClassificationTypes.Function

    [<Export(typeof<EditorFormatDefinition>)>]
    [<ClassificationType(ClassificationTypeNames = FSharpClassificationTypes.MutableVar)>]
    [<Name(FSharpClassificationTypes.MutableVar)>]
    [<UserVisible(true)>]
    [<Order(After = PredefinedClassificationTypeNames.Keyword)>]
    type internal FSharpMutableVarTypeFormat [<ImportingConstructor>] (theme: ThemeColors) as self =
        inherit ClassificationFormatDefinition()

        do
            self.DisplayName <- SR.FSharpMutableVarsClassificationType()
            self.ForegroundColor <- theme.GetColor FSharpClassificationTypes.MutableVar

    [<Export(typeof<EditorFormatDefinition>)>]
    [<ClassificationType(ClassificationTypeNames = FSharpClassificationTypes.Printf)>]
    [<Name(FSharpClassificationTypes.Printf)>]
    [<UserVisible(true)>]
    [<Order(After = PredefinedClassificationTypeNames.String)>]
    type internal FSharpPrintfTypeFormat [<ImportingConstructor>] (theme: ThemeColors) as self =
        inherit ClassificationFormatDefinition()

        do
            self.DisplayName <- SR.FSharpPrintfFormatClassificationType()
            self.ForegroundColor <- theme.GetColor FSharpClassificationTypes.Printf

    [<Export(typeof<EditorFormatDefinition>)>]
    [<ClassificationType(ClassificationTypeNames = FSharpClassificationTypes.DisposableType)>]
    [<Name(FSharpClassificationTypes.DisposableType)>]
    [<UserVisible(true)>]
    [<Order(After = PredefinedClassificationTypeNames.Keyword)>]
    type internal FSharpDisposableFormat [<ImportingConstructor>] (theme: ThemeColors) as self =
        inherit ClassificationFormatDefinition()

        do
            self.DisplayName <- SR.FSharpDisposableTypesClassificationType()
            self.ForegroundColor <- theme.GetColor FSharpClassificationTypes.DisposableType

    [<Export(typeof<EditorFormatDefinition>)>]
    [<ClassificationType(ClassificationTypeNames = FSharpClassificationTypes.DisposableLocalValue)>]
    [<Name(FSharpClassificationTypes.DisposableLocalValue)>]
    [<UserVisible(true)>]
    [<Order(After = PredefinedClassificationTypeNames.Keyword)>]
    type internal FSharpDisposableLocalValueFormat [<ImportingConstructor>] (theme: ThemeColors) as self =
        inherit ClassificationFormatDefinition()

        do
            self.DisplayName <- SR.FSharpDisposableLocalValuesClassificationType()
            self.ForegroundColor <- theme.GetColor FSharpClassificationTypes.DisposableLocalValue

    [<Export(typeof<EditorFormatDefinition>)>]
    [<ClassificationType(ClassificationTypeNames = FSharpClassificationTypes.DisposableTopLevelValue)>]
    [<Name(FSharpClassificationTypes.DisposableTopLevelValue)>]
    [<UserVisible(true)>]
    [<Order(After = PredefinedClassificationTypeNames.Keyword)>]
    type internal FSharpDisposableTopLevelValueFormat [<ImportingConstructor>] (theme: ThemeColors) as self =
        inherit ClassificationFormatDefinition()

        do
            self.DisplayName <- SR.FSharpDisposableTopLevelValuesClassificationType()
            self.ForegroundColor <- theme.GetColor FSharpClassificationTypes.DisposableTopLevelValue
