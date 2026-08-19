// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor.QuickInfo

open System.ComponentModel.Composition
open System.Windows
open System.Windows.Controls

open Microsoft.VisualStudio.Text.Adornments
open Microsoft.VisualStudio.Utilities

open Microsoft.VisualStudio.FSharp

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type internal FSharpStyle =
    | Separator
    | Paragraph
    | CustomLinkStyle

    // Render as strings for cross platform look.
    override this.ToString() =
        match this with
        | Separator -> Editor.XmlDocumentation.separatorText
        | Paragraph -> System.Environment.NewLine
        | CustomLinkStyle -> ""

// Provide nicer look for the QuickInfo on Windows.
[<Export(typeof<IViewElementFactory>)>]
[<Name("FSharpStyle to UIElement")>]
[<TypeConversion(typeof<FSharpStyle>, typeof<UIElement>)>]
type internal WpfFSharpStyleFactory [<ImportingConstructor>] (settings: Editor.EditorOptions) =
    let linkStyleUpdater () =
        _logBlock.LogDebug(">>> Entering linkStyleUpdater()")
        let key =
            _logBlock.LogDebug(">>> Entering key()")
            if settings.QuickInfo.DisplayLinks then
                _logBlock.LogDebug("<<< Exiting key()")
                $"{settings.QuickInfo.UnderlineStyle.ToString().ToLower()}_underline"
            else
                "no_underline"

        let style = UIResources.NavStyles().Resources[key] :?> Style

        // Some assumptions are made here about the shape of QuickInfo visual tree rendered by VS.
        // If some future VS update were to render QuickInfo with different WPF elements
        // the links will still work, just without their custom styling.
        let rec styleLinks (element: DependencyObject) =
            _logBlock.LogDebug(">>> Entering styleLinks(element={Element})", element)
            match element with
                _logBlock.LogDebug("<<< Exiting styleLinks(element={Element})", element)
            | :? TextBlock as t ->
                for run in t.Inlines do
                    _logBlock.LogError("Exception in styleLinks(element={Element}): {Arg1}", element, t.getMessage())
                    if run :? Documents.Hyperlink then
                        run.Style <- style
            | :? Panel as p ->
                for e in p.Children do
                    _logBlock.LogError("Exception in styleLinks(element={Element}): {Arg1}", element, p.getMessage())
                    styleLinks e
            | _ -> ()

        // Return an invisible FrameworkElement which will traverse it's siblings
        // to find HyperLinks and update their style, when inserted into the visual tree.
        { new FrameworkElement() with
            override this.OnVisualParentChanged _ = styleLinks this.Parent
        }

    interface IViewElementFactory with
        member _.CreateViewElement(_, model: obj) =
            _logBlock.LogDebug(">>> Entering CreateViewElement(model={Model})", model)
            match model with
                _logBlock.LogDebug("<<< Exiting CreateViewElement(model={Model})", model)
            | :? FSharpStyle as fSharpStyle ->
                _logBlock.LogError("Exception in CreateViewElement(model={Model}): {Arg1}", model, fSharpStyle.getMessage())
                match fSharpStyle with
                | CustomLinkStyle -> linkStyleUpdater ()
                | Separator -> Controls.Separator(Opacity = 0.3, Margin = Thickness(0, 8, 0, 8))
                | Paragraph -> Controls.Separator(Opacity = 0)
                |> box
                :?> _
            | _ -> failwith $"Invalid type conversion.  Supported conversion is {typeof<FSharpStyle>.Name} to {typeof<UIElement>.Name}."
