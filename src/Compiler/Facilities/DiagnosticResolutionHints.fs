// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

/// Functions to format error message details
module internal FSharp.Compiler.DiagnosticResolutionHints

open Internal.Utilities
open Internal.Utilities.Library
open System.Collections
open System.Collections.Generic

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
let maxSuggestions = 5

let minThresholdForSuggestions = 0.7

let highConfidenceThreshold = 0.85

let minStringLengthForSuggestion = 3

/// We report a candidate if its edit distance is <= the threshold.
/// The threshold is set to about a quarter of the number of characters.
let IsInEditDistanceProximity idText suggestion =
    capturingLogger.LogDebug(">>> Entering IsInEditDistanceProximity(idText={IdText},suggestion={Suggestion})", idText, suggestion)
    let editDistance = EditDistance.CalculateEditDistance(idText, suggestion)
    capturingLogger.LogDebug("<<< Exiting IsInEditDistanceProximity(idText={IdText},suggestion={Suggestion})", idText, suggestion)
    capturingLogger.LogDebug("IsInEditDistanceProximity(idText={IdText},suggestion={Suggestion}): editDistance → {EditDistance}", idText, suggestion, editDistance)

    let threshold =
        capturingLogger.LogDebug(">>> Entering threshold()")
        match idText.Length with
            capturingLogger.LogDebug("<<< Exiting threshold()")
        | x when x < 5 -> 1
        | x when x < 7 -> 2
        | x -> x / 4 + 1

    editDistance <= threshold

/// Demangles a suggestion
let DemangleOperator (nm: string) =
    capturingLogger.LogDebug(">>> Entering DemangleOperator(nm={Nm})", nm)
    if nm.StartsWithOrdinal("( ") && nm.EndsWithOrdinal(" )") then
        capturingLogger.LogDebug("<<< Exiting DemangleOperator(nm={Nm})", nm)
        nm[2 .. nm.Length - 3]
    else
        nm

type SuggestionBufferEnumerator(tail: int, data: KeyValuePair<float, string>[]) =
    let mutable current = data.Length

    interface IEnumerator<string> with
        member _.Current =
            capturingLogger.LogDebug(">>> Entering Current()")
            let kvpr = &data[current]
            capturingLogger.LogDebug("<<< Exiting Current()")
            kvpr.Value

    interface IEnumerator with
        member _.Current = box data[current].Value

        member _.MoveNext() =
            capturingLogger.LogDebug(">>> Entering MoveNext()")
            current <- current - 1
            capturingLogger.LogDebug("<<< Exiting MoveNext()")
            current > tail || (current = tail && data[current] <> Unchecked.defaultof<_>)

        member _.Reset() = current <- data.Length

    interface System.IDisposable with
        member _.Dispose() = ()

type SuggestionBuffer(idText: string) =
    let data = Array.zeroCreate<KeyValuePair<float, string>> maxSuggestions
    let mutable tail = maxSuggestions - 1
    let uppercaseText = idText.ToUpperInvariant()
    let dotIdText = "." + idText
    let mutable disableSuggestions = idText.Length < minStringLengthForSuggestion

    let insert (k, v) =
        capturingLogger.LogDebug(">>> Entering insert(k={K},v={V})", k, v)
        let mutable pos = tail

        while pos < maxSuggestions && (let kv = &data[pos] in kv.Key < k) do
            capturingLogger.LogDebug("<<< Exiting insert(k={K},v={V})", k, v)
            pos <- pos + 1

        if pos > 0 then
            if pos >= maxSuggestions || (let kv = &data[pos] in k <> kv.Key || v <> kv.Value) then
                if tail < pos - 1 then
                    for i = tail to pos - 2 do
                        data[i] <- data[i + 1]

                data[pos - 1] <- KeyValuePair(k, v)

                if tail > 0 then
                    tail <- tail - 1

    member _.Add(suggestion: string) =
        capturingLogger.LogDebug(">>> Entering Add(suggestion={Suggestion})", suggestion)
        if not disableSuggestions then
            capturingLogger.LogDebug("<<< Exiting Add(suggestion={Suggestion})", suggestion)
            if suggestion = idText then // some other parse error happened
                disableSuggestions <- true

            // Because beginning a name with _ is used both to indicate an unused
            // value as well as to formally squelch the associated compiler
            // error/warning (FS1182), we remove such names from the suggestions,
            // both to prevent accidental usages as well as to encourage good taste
            if
                suggestion.Length >= minStringLengthForSuggestion
                && not (suggestion.StartsWithOrdinal "_")
            then
                let suggestion: string = DemangleOperator suggestion
                let suggestedText = suggestion.ToUpperInvariant()
                capturingLogger.LogDebug("Add(suggestion={Suggestion}): suggestedText → {SuggestedText}", suggestion, suggestedText)
                let similarity = EditDistance.JaroWinklerDistance uppercaseText suggestedText

                if
                    similarity >= highConfidenceThreshold
                    || suggestion.EndsWithOrdinal dotIdText
                    || (similarity >= minThresholdForSuggestions
                        && IsInEditDistanceProximity uppercaseText suggestedText)
                then
                    insert (similarity, suggestion)

    member _.Disabled = disableSuggestions

    member _.IsEmpty = disableSuggestions || (tail = maxSuggestions - 1)

    interface IEnumerable<string> with
        member this.GetEnumerator() =
            if this.IsEmpty then
                Seq.empty.GetEnumerator()
            else
                new SuggestionBufferEnumerator(tail, data) :> IEnumerator<string>

    interface IEnumerable with
        member this.GetEnumerator() =
            capturingLogger.LogDebug(">>> Entering GetEnumerator()")
            if this.IsEmpty then
                capturingLogger.LogDebug("<<< Exiting GetEnumerator()")
                Seq.empty.GetEnumerator() :> IEnumerator
            else
                new SuggestionBufferEnumerator(tail, data) :> IEnumerator
