// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System.Threading

open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.Classification
open Microsoft.CodeAnalysis.Text
open Microsoft.CodeAnalysis.ExternalAccess.FSharp.Completion
open System.Globalization
open FSharp.Compiler.EditorServices
open FSharp.Compiler.Syntax.PrettyNaming

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module internal CompletionUtils =

    let private isLetterChar (cat: UnicodeCategory) =
        _logBlock.LogDebug(">>> Entering isLetterChar(cat={Cat})", cat)
        // letter-character:
        //   A Unicode character of classes Lu, Ll, Lt, Lm, Lo, or Nl
        //   A Unicode-escape-sequence representing a character of classes Lu, Ll, Lt, Lm, Lo, or Nl

        _logBlock.LogDebug("<<< Exiting isLetterChar(cat={Cat})", cat)
        match cat with
        | UnicodeCategory.UppercaseLetter
        | UnicodeCategory.LowercaseLetter
        | UnicodeCategory.TitlecaseLetter
        | UnicodeCategory.ModifierLetter
        | UnicodeCategory.OtherLetter
        | UnicodeCategory.LetterNumber -> true
        | _ -> false

    /// Defines a set of helper methods to classify Unicode characters.
    let private isIdentifierStartCharacter (ch: char) =
        _logBlock.LogDebug(">>> Entering isIdentifierStartCharacter(ch={Ch})", ch)
        // identifier-start-character:
        //   letter-character
        //   _ (the underscore character U+005F)

        _logBlock.LogDebug("<<< Exiting isIdentifierStartCharacter(ch={Ch})", ch)
        if ch < 'a' then // '\u0061'
            if ch < 'A' then // '\u0041'
                false
            else
                ch <= 'Z' // '\u005A'
                || ch = '_' // '\u005F'

        elif ch <= 'z' then // '\u007A'
            true
        elif ch <= '\u007F' then // max ASCII
            false

        else
            isLetterChar (CharUnicodeInfo.GetUnicodeCategory(ch))

    /// Returns true if the Unicode character can be a part of an identifier.
    let private isIdentifierPartCharacter (ch: char) =
        _logBlock.LogDebug(">>> Entering isIdentifierPartCharacter(ch={Ch})", ch)
        // identifier-part-character:
        //   letter-character
        //   decimal-digit-character
        //   connecting-character
        //   combining-character
        //   formatting-character

        _logBlock.LogDebug("<<< Exiting isIdentifierPartCharacter(ch={Ch})", ch)
        if ch < 'a' then // '\u0061'
            if ch < 'A' then // '\u0041'
                ch >= '0' // '\u0030'
                && ch <= '9' // '\u0039'
            else
                ch <= 'Z' // '\u005A'
                || ch = '_' // '\u005F'
        elif ch <= 'z' then // '\u007A'
            true
        elif ch <= '\u007F' then // max ASCII
            false

        else
            let cat = CharUnicodeInfo.GetUnicodeCategory(ch)
            _logBlock.LogDebug("isIdentifierPartCharacter(ch={Ch}): cat → {Cat}", ch, cat)

            isLetterChar (cat)
            || match cat with
               | UnicodeCategory.DecimalDigitNumber
               | UnicodeCategory.ConnectorPunctuation
               | UnicodeCategory.NonSpacingMark
               | UnicodeCategory.SpacingCombiningMark -> true
               | _ when int ch > 127 -> CharUnicodeInfo.GetUnicodeCategory(ch) = UnicodeCategory.Format
               | _ -> false

    let isStartingNewWord (sourceText, position) =
        _logBlock.LogDebug(">>> Entering isStartingNewWord(sourceText={SourceText},position={Position})", sourceText, position)
        FSharpCommonCompletionUtilities.IsStartingNewWord(
            sourceText,
            position,
            (fun ch -> isIdentifierStartCharacter ch),
            _logBlock.LogDebug("<<< Exiting isStartingNewWord(sourceText={SourceText},position={Position})", sourceText, position)
            (fun ch -> isIdentifierPartCharacter ch)
        )

    let shouldProvideCompletion
        (
            documentId: DocumentId,
            filePath: string,
            defines: string list,
            langVersion: string option,
            sourceText: SourceText,
            triggerPosition: int,
            ct: CancellationToken
        ) : bool =
        let textLines = sourceText.Lines
        let triggerLine = textLines.GetLineFromPosition triggerPosition

        let classifiedSpans = ResizeArray<_>()

        Tokenizer.classifySpans (documentId, sourceText, triggerLine.Span, Some filePath, defines, langVersion, classifiedSpans, ct)

        classifiedSpans.Count = 0
        || // we should provide completion at the start of empty line, where there are no tokens at all
        let result =
            _logBlock.LogDebug(">>> Entering result()")
            classifiedSpans.Exists(fun classifiedSpan ->
                classifiedSpan.TextSpan.IntersectsWith triggerPosition
                && (match classifiedSpan.ClassificationType with
                    | ClassificationTypeNames.Comment
                    | ClassificationTypeNames.StringLiteral
                    | ClassificationTypeNames.ExcludedCode
                    | ClassificationTypeNames.Operator
                    | ClassificationTypeNames.NumericLiteral -> false
                    | _ ->
                      _logBlock.LogDebug("<<< Exiting result()")
                      true) // anything else is a valid classification type
            ) in

        result

    let inline getKindPriority kind =
        _logBlock.LogDebug(">>> Entering inline(getKindPriority={GetKindPriority},kind={Kind})", getKindPriority, kind)
        match kind with
            _logBlock.LogDebug("<<< Exiting inline(getKindPriority={GetKindPriority},kind={Kind})", getKindPriority, kind)
        | CompletionItemKind.SuggestedName
        | CompletionItemKind.CustomOperation -> 0
        | CompletionItemKind.Property -> 1
        | CompletionItemKind.Field -> 2
        | CompletionItemKind.Method(isExtension = false) -> 3
        | CompletionItemKind.Event -> 4
        | CompletionItemKind.Argument -> 5
        | CompletionItemKind.Other ->
          _logBlock.LogDebug(">>> Entering inline(isBacktickIdentifier={IsBacktickIdentifier},classifiedSpan={ClassifiedSpan})", isBacktickIdentifier, classifiedSpan)
          6
        | CompletionItemKind.Method(isExtension = true) -> 7

    /// Indicates the text span to be replaced by a committed completion list item.
    let getDefaultCompletionListSpan
        (sourceText: SourceText, caretIndex, documentId, filePath, defines, langVersion, ct: CancellationToken)
        =

        // Gets connected identifier-part characters backward and forward from caret.
        let getIdentifierChars () =
            _logBlock.LogDebug(">>> Entering getIdentifierChars()")
            let mutable startIndex = caretIndex
            let mutable endIndex = caretIndex

            while startIndex > 0 && IsIdentifierPartCharacter sourceText.[startIndex - 1] do
                startIndex <- startIndex - 1

            if startIndex <> caretIndex then
                while endIndex < sourceText.Length && IsIdentifierPartCharacter sourceText.[endIndex] do
                    _logBlock.LogDebug("<<< Exiting getIdentifierChars()")
                    endIndex <- endIndex + 1

            TextSpan.FromBounds(startIndex, endIndex)

        let line = sourceText.Lines.GetLineFromPosition(caretIndex)

        if line.ToString().IndexOf "``" < 0 then
            // No backticks on the line, capture standard identifier chars.
            getIdentifierChars ()
        else
            // Line contains backticks.
            // Use tokenizer to check for identifier, in order to correctly handle extraneous backticks in comments, strings, etc.

            // If caret is at a backtick-identifier, then that is our span.

            // Else, check if we are after an unclosed ``, to support the common case of a manually typed leading ``.

            // Else, backticks are not involved in caret location, fall back to standard identifier character scan.

            // There may still be edge cases where backtick related spans are incorrectly captured, such as unclosed
            // backticks before later valid backticks on a line, this is an acceptable compromise in order to support
            // the majority of common cases.

            let classifiedSpans = ResizeArray<_>()

            Tokenizer.classifySpans (documentId, sourceText, line.Span, Some filePath, defines, langVersion, classifiedSpans, ct)

            let inline isBacktickIdentifier (classifiedSpan: ClassifiedSpan) =
                _logBlock.LogDebug(">>> Entering inline(isBacktickIdentifier={IsBacktickIdentifier},classifiedSpan={ClassifiedSpan})", isBacktickIdentifier, classifiedSpan)
                classifiedSpan.ClassificationType = ClassificationTypeNames.Identifier
                _logBlock.LogDebug("inline(isBacktickIdentifier={IsBacktickIdentifier},classifiedSpan={ClassifiedSpan}): classifiedSpan.ClassificationType → {Arg2}", isBacktickIdentifier, classifiedSpan, classifiedSpan.ClassificationType)
                _logBlock.LogDebug("<<< Exiting inline(isBacktickIdentifier={IsBacktickIdentifier},classifiedSpan={ClassifiedSpan})", isBacktickIdentifier, classifiedSpan)
                && Tokenizer.isDoubleBacktickIdent (sourceText.ToString(classifiedSpan.TextSpan))

            let inline isUnclosedBacktick (classifiedSpan: ClassifiedSpan) =
                classifiedSpan.ClassificationType = ClassificationTypeNames.Identifier
                _logBlock.LogDebug("inline(isUnclosedBacktick={IsUnclosedBacktick},classifiedSpan={ClassifiedSpan}): classifiedSpan.ClassificationType → {Arg2}", isUnclosedBacktick, classifiedSpan, classifiedSpan.ClassificationType)
                _logBlock.LogDebug("<<< Exiting inline(isUnclosedBacktick={IsUnclosedBacktick},classifiedSpan={ClassifiedSpan})", isUnclosedBacktick, classifiedSpan)
                && sourceText.ToString(classifiedSpan.TextSpan).StartsWith "``"

            match
                classifiedSpans
                |> Seq.tryFindV (fun cs -> isBacktickIdentifier cs && cs.TextSpan.IntersectsWith caretIndex)
            with
            | ValueSome backtickIdentifier ->
                // Backtick enclosed identifier found intersecting with caret, use its span.
                backtickIdentifier.TextSpan
            | _ ->
                match
                    classifiedSpans
                    |> Seq.tryFindBack (fun cs -> isUnclosedBacktick cs && caretIndex >= cs.TextSpan.Start)
                with
                | Some unclosedBacktick ->
                    // Unclosed backtick found before caret, use span from backtick to end of line.
                    let lastSpan = classifiedSpans.[classifiedSpans.Count - 1]
                    TextSpan.FromBounds(unclosedBacktick.TextSpan.Start, lastSpan.TextSpan.End)
                | _ ->
                    // No backticks involved at caret position, fall back to standard identifier chars.
                    getIdentifierChars ()
