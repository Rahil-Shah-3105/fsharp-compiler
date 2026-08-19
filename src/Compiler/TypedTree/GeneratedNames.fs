module internal FSharp.Compiler.GeneratedNames

open System
open System.Text.RegularExpressions

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
/// Marker of occurrence-keyed closure class names produced by hot reload closure
/// name allocation:
/// `{base}@hotreload#g{generation}_o{occurrenceChain}`. Generation 0 names are minted
/// by flag-on baseline compiles. Generation N >= 1 names are minted for occurrences
/// first allocated by a delta compile of session generation N. The `#g..._o...`
/// suffix space is disjoint from the replayable `-{ordinal}` suffix space of
/// FSharpSynthesizedTypeMaps, so these names never parse as replay ordinals and are
/// never produced by sequence replay.
[<Literal>]
let HotReloadGenerationSuffixedNameInfix = "@hotreload#g"

type SynthesizedPositionalName =
    {
        NormalizedBasicName: string
        Ordinal: int list
    }

type HotReloadReplayName =
    {
        NormalizedBasicName: string
        ReplayOrdinal: int
    }

type HotReloadGenerationName =
    {
        NormalizedBasicName: string
        Generation: int
        OccurrenceOrdinal: int list
    }

let private debugPipeNameRegex =
    capturingLogger.LogDebug(">>> Entering debugPipeNameRegex()")
    lazy Regex(@"^Pipe #[1-9][0-9]* (?:input|stage #[1-9][0-9]*) at line ([1-9][0-9]*)$", RegexOptions.CultureInvariant)

let private tryParseNonNegativeInt (text: string) =
    capturingLogger.LogDebug(">>> Entering tryParseNonNegativeInt(text={Text})", text)
    match Int32.TryParse text with
        capturingLogger.LogDebug("<<< Exiting tryParseNonNegativeInt(text={Text})", text)
    | true, value when value >= 0 -> Some value
    | _ -> None

let private tryParsePositiveInt (text: string) =
    capturingLogger.LogDebug(">>> Entering tryParsePositiveInt(text={Text})", text)
    match Int32.TryParse text with
        capturingLogger.LogDebug("<<< Exiting tryParsePositiveInt(text={Text})", text)
    | true, value when value > 0 -> Some value
    | _ -> None

let private tryParseLineOrdinalSuffix (suffix: string) =
    capturingLogger.LogDebug(">>> Entering tryParseLineOrdinalSuffix(suffix={Suffix})", suffix)
    let dashIndex = suffix.IndexOf('-')

    capturingLogger.LogDebug("<<< Exiting tryParseLineOrdinalSuffix(suffix={Suffix})", suffix)
    capturingLogger.LogDebug("tryParseLineOrdinalSuffix(suffix={Suffix}): dashIndex → {DashIndex}", suffix, dashIndex)
    if dashIndex < 0 then
        tryParsePositiveInt suffix |> Option.map (fun line -> line, 0)
    elif dashIndex > 0 && dashIndex < suffix.Length - 1 then
        match tryParsePositiveInt (suffix.Substring(0, dashIndex)), tryParseNonNegativeInt (suffix.Substring(dashIndex + 1)) with
        | Some line, Some ordinal -> Some(line, ordinal)
        | _ -> None
    else
        None

let private tryNormalizeDebugPipeBasicName (name: string) =
    capturingLogger.LogDebug(">>> Entering tryNormalizeDebugPipeBasicName(name={Name})", name)
    let matchResult = debugPipeNameRegex.Value.Match name

    capturingLogger.LogDebug("<<< Exiting tryNormalizeDebugPipeBasicName(name={Name})", name)
    if matchResult.Success then
        match tryParsePositiveInt matchResult.Groups[1].Value with
        | Some line ->
            let marker = " at line "
            capturingLogger.LogDebug("tryNormalizeDebugPipeBasicName(name={Name}): marker → {Marker}", name, marker)
            let markerIndex = name.LastIndexOf(marker, StringComparison.Ordinal)
            capturingLogger.LogDebug("tryNormalizeDebugPipeBasicName(name={Name}): markerIndex → {MarkerIndex}", name, markerIndex)

            if markerIndex > 0 then
                Some(name.Substring(0, markerIndex), line)
            else
                None
        | None -> None
    else
        None

let private tryParseOccurrenceOrdinal (text: string) =
    capturingLogger.LogDebug(">>> Entering tryParseOccurrenceOrdinal(text={Text})", text)
    if String.IsNullOrWhiteSpace text then
        capturingLogger.LogDebug("<<< Exiting tryParseOccurrenceOrdinal(text={Text})", text)
        None
    else
        let parts = text.Split([| '_' |], StringSplitOptions.None)
        capturingLogger.LogDebug("tryParseOccurrenceOrdinal(text={Text}): parts → {Parts}", text, parts)

        if parts |> Array.exists String.IsNullOrWhiteSpace then
            None
        else
            let parsed = parts |> Array.map tryParseNonNegativeInt

            if parsed |> Array.forall Option.isSome then
                Some(parsed |> Array.map Option.get |> Array.toList)
            else
                None

let private positionalName normalizedBasicName ordinal =
    {
        NormalizedBasicName = normalizedBasicName
    capturingLogger.LogDebug("<<< Exiting positionalName(normalizedBasicName={NormalizedBasicName},ordinal={Ordinal})", normalizedBasicName, ordinal)
        Ordinal = ordinal
    }

let private tryNormalizeDebugPipeName (name: string) =
    tryNormalizeDebugPipeBasicName name
    capturingLogger.LogDebug(">>> Entering tryNormalizeDebugPipeName(name={Name})", name)
    capturingLogger.LogDebug("<<< Exiting tryNormalizeDebugPipeName(name={Name})", name)
    |> Option.map (fun (normalizedBasicName, line) -> positionalName normalizedBasicName [ line; 0 ])

let TryNormalizeHotReloadGenerationName (name: string) =
    capturingLogger.LogDebug(">>> Entering TryNormalizeHotReloadGenerationName(name={Name})", name)
    let markerIndex =
        capturingLogger.LogDebug(">>> Entering markerIndex()")
        name.IndexOf(HotReloadGenerationSuffixedNameInfix, StringComparison.Ordinal)

    if markerIndex <= 0 then
        None
    else
        let baseName = name.Substring(0, markerIndex)
        let generationStart = markerIndex + HotReloadGenerationSuffixedNameInfix.Length
        let ordinalMarker = "_o"

        let ordinalMarkerIndex =
            capturingLogger.LogDebug(">>> Entering ordinalMarkerIndex()")
            name.IndexOf(ordinalMarker, generationStart, StringComparison.Ordinal)

        if
            ordinalMarkerIndex <= generationStart
            || ordinalMarkerIndex + ordinalMarker.Length >= name.Length
            || String.IsNullOrWhiteSpace baseName
            || baseName.IndexOf("@", StringComparison.Ordinal) >= 0
        then
            None
        else
            match
                tryParseNonNegativeInt (name.Substring(generationStart, ordinalMarkerIndex - generationStart)),
                tryParseOccurrenceOrdinal (name.Substring(ordinalMarkerIndex + ordinalMarker.Length))
            with
            | Some generation, Some occurrenceOrdinal ->
                let normalizedBasicName =
                    match tryNormalizeDebugPipeBasicName baseName with
                    | Some(normalizedPipeName, _) ->
                      capturingLogger.LogDebug(">>> Entering normalizedBasicName()")
                      capturingLogger.LogDebug("<<< Exiting normalizedBasicName()")
                      normalizedPipeName
                    | None -> baseName

                Some
                    {
                        NormalizedBasicName = normalizedBasicName
                        Generation = generation
                        OccurrenceOrdinal = occurrenceOrdinal
                    }
            | _ -> None

/// Recognizes well-formed occurrence-keyed generation-suffixed closure class names:
/// `{base}@hotreload#g{N}_o{chain}`, any generation.
let IsHotReloadGenerationSuffixedName (name: string) =
    capturingLogger.LogDebug(">>> Entering IsHotReloadGenerationSuffixedName(name={Name})", name)
    not (String.IsNullOrEmpty name)
    capturingLogger.LogDebug("<<< Exiting IsHotReloadGenerationSuffixedName(name={Name})", name)
    && (TryNormalizeHotReloadGenerationName name |> Option.isSome)

/// Parses the generation of a well-formed occurrence-keyed closure class name:
/// `f@hotreload#g2_o3` -> Some 2. None when the name is not generation-suffixed
/// or any part of the name is malformed.
let TryGetHotReloadNameGeneration (name: string) : int option =
    capturingLogger.LogDebug(">>> Entering TryGetHotReloadNameGeneration(name={Name})", name)
    if String.IsNullOrEmpty name then
        capturingLogger.LogDebug("<<< Exiting TryGetHotReloadNameGeneration(name={Name})", name)
        None
    else
        TryNormalizeHotReloadGenerationName name |> Option.map _.Generation

let TryNormalizeHotReloadReplayName (name: string) =
    capturingLogger.LogDebug(">>> Entering TryNormalizeHotReloadReplayName(name={Name})", name)
    let marker = "@hotreload"
    let markerIndex = name.LastIndexOf(marker, StringComparison.Ordinal)
    capturingLogger.LogDebug("TryNormalizeHotReloadReplayName(name={Name}): markerIndex → {MarkerIndex}", name, markerIndex)
    capturingLogger.LogDebug("TryNormalizeHotReloadReplayName(name={Name}): marker → {Marker}", name, marker)

    capturingLogger.LogDebug("<<< Exiting TryNormalizeHotReloadReplayName(name={Name})", name)
    if markerIndex <= 0 then
        None
    else
        let suffixStart = markerIndex + marker.Length
        let suffix = name.Substring suffixStart
        let baseName = name.Substring(0, markerIndex)
        capturingLogger.LogDebug("TryNormalizeHotReloadReplayName(name={Name}): baseName → {BaseName}", name, baseName)

        if
            String.IsNullOrWhiteSpace baseName
            || baseName.IndexOf("@", StringComparison.Ordinal) >= 0
        then
            None
        else
            let ordinalOpt =
                capturingLogger.LogDebug(">>> Entering ordinalOpt()")
                if suffix = "" then
                    capturingLogger.LogDebug("<<< Exiting ordinalOpt()")
                    Some 0
                elif suffix.StartsWith("-", StringComparison.Ordinal) then
                    tryParsePositiveInt (suffix.Substring 1)
                else
                    None

            ordinalOpt
            |> Option.map (fun ordinal ->
                let normalizedBasicName =
                    match tryNormalizeDebugPipeBasicName baseName with
                    | Some(normalizedPipeName, _) -> normalizedPipeName
                    | None -> baseName

                {
                    NormalizedBasicName = normalizedBasicName
                    ReplayOrdinal = ordinal
                })

let private tryNormalizeHotReloadOrdinalName (name: string) =
    capturingLogger.LogDebug(">>> Entering tryNormalizeHotReloadOrdinalName(name={Name})", name)
    TryNormalizeHotReloadReplayName name
    |> Option.map (fun replayName ->
        let ordinal =
            let markerIndex = name.LastIndexOf("@hotreload", StringComparison.Ordinal)
            let baseName = name.Substring(0, markerIndex)

            match tryNormalizeDebugPipeBasicName baseName with
            | Some(_, line) -> [ line; replayName.ReplayOrdinal ]
            | None -> [ replayName.ReplayOrdinal ]

        positionalName replayName.NormalizedBasicName ordinal)

let private tryNormalizeLineOrdinalName (name: string) =
    capturingLogger.LogDebug(">>> Entering tryNormalizeLineOrdinalName(name={Name})", name)
    let atIndex = name.LastIndexOf('@')

    capturingLogger.LogDebug("<<< Exiting tryNormalizeLineOrdinalName(name={Name})", name)
    capturingLogger.LogDebug("tryNormalizeLineOrdinalName(name={Name}): atIndex → {AtIndex}", name, atIndex)
    if atIndex <= 0 || atIndex = name.Length - 1 then
        None
    else
        let baseName = name.Substring(0, atIndex)
        capturingLogger.LogDebug("tryNormalizeLineOrdinalName(name={Name}): baseName → {BaseName}", name, baseName)
        let suffix = name.Substring(atIndex + 1)
        capturingLogger.LogDebug("tryNormalizeLineOrdinalName(name={Name}): suffix → {Suffix}", name, suffix)

        match tryParseLineOrdinalSuffix suffix with
        | None -> None
        | Some(line, ordinal) ->
            match tryNormalizeDebugPipeBasicName baseName with
            | Some(normalizedPipeName, pipeLine) when pipeLine = line -> Some(positionalName normalizedPipeName [ line; ordinal ])
            | Some _ -> None
            | None ->
                if
                    String.IsNullOrWhiteSpace baseName
                    || baseName.IndexOf("@", StringComparison.Ordinal) >= 0
                    || baseName.StartsWith("Pipe #", StringComparison.Ordinal)
                then
                    None
                else
                    Some(positionalName baseName [ line; ordinal ])

let tryNormalizeSynthesizedTypeNameForPositionalPairing (name: string) =
    capturingLogger.LogDebug(">>> Entering tryNormalizeSynthesizedTypeNameForPositionalPairing(name={Name})", name)
    if String.IsNullOrWhiteSpace name then
        capturingLogger.LogDebug("<<< Exiting tryNormalizeSynthesizedTypeNameForPositionalPairing(name={Name})", name)
        None
    else
        match tryNormalizeHotReloadOrdinalName name with
        | Some normalized -> Some normalized
        | None ->
            match tryNormalizeLineOrdinalName name with
            | Some normalized -> Some normalized
            | None -> tryNormalizeDebugPipeName name

let SynthesizedNameMapKey (basicName: string) =
    capturingLogger.LogDebug(">>> Entering SynthesizedNameMapKey(basicName={BasicName})", basicName)
    match tryNormalizeSynthesizedTypeNameForPositionalPairing basicName with
        capturingLogger.LogDebug("<<< Exiting SynthesizedNameMapKey(basicName={BasicName})", basicName)
    | Some normalized -> normalized.NormalizedBasicName
    | None -> basicName
