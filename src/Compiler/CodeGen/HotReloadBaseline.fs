module internal FSharp.Compiler.HotReloadBaseline

open System
open System.Collections.Generic
open System.Collections.Immutable

open FSharp.Compiler.AbstractIL.EncMethodDebugInformation
open FSharp.Compiler.AbstractIL.IL
open FSharp.Compiler.CodeGen
open FSharp.Compiler.CompilerGeneratedNameMapState
open FSharp.Compiler.GeneratedNames
open FSharp.Compiler.Syntax.PrettyNaming

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
[<RequireQualifiedAccess>]
type SynthesizedNameSnapshotSource =
    | Recorded
    | Reconstructed

type PortablePdbSnapshot =
    {
        Bytes: byte[]
        TableRowCounts: ImmutableArray<int>
        EntryPointToken: int option
    }

type TypeDefinitionKey =
    {
        RowId: int
        Namespace: string
        Name: string
    }

type MethodDefinitionKey =
    {
        DeclaringType: TypeDefinitionKey
        Name: string
        Signature: byte list
    }

type FieldDefinitionKey =
    {
        DeclaringType: TypeDefinitionKey
        Name: string
        Signature: byte list
    }

type PropertyDefinitionKey =
    {
        DeclaringType: TypeDefinitionKey
        Name: string
        Signature: byte list
    }

type EventDefinitionKey =
    {
        DeclaringType: TypeDefinitionKey
        Name: string
        EventType: int
    }

type BaselineTokenMaps =
    {
        TypeTokens: Map<TypeDefinitionKey, int>
        MethodTokens: Map<MethodDefinitionKey, int>
        FieldTokens: Map<FieldDefinitionKey, int>
        PropertyTokens: Map<PropertyDefinitionKey, int>
        EventTokens: Map<EventDefinitionKey, int>
    }

type FSharpEmitBaseline =
    {
        ModuleId: Guid
        Metadata: ILBaselineReader.MetadataSnapshot
        PortablePdb: PortablePdbSnapshot option
        TokenMaps: BaselineTokenMaps
        SynthesizedNameSnapshot: Map<string, string[]>
        SynthesizedNameSnapshotSource: SynthesizedNameSnapshotSource
        EncMethodDebugInfos: Map<int, EncMethodDebugInformation>
        EncClosureNames: Map<int, Map<int list, string>>
    }

let private typeDefToken rowId = (0x02 <<< 24) ||| rowId
let private fieldToken rowId = (0x04 <<< 24) ||| rowId
let private methodDefToken rowId = (0x06 <<< 24) ||| rowId
let private eventToken rowId = (0x14 <<< 24) ||| rowId
let private propertyToken rowId = (0x17 <<< 24) ||| rowId

let private typeFullName (key: TypeDefinitionKey) =
    capturingLogger.LogDebug(">>> Entering typeFullName(key={Key})", key)
    if String.IsNullOrEmpty key.Namespace then
        capturingLogger.LogDebug("<<< Exiting typeFullName(key={Key})", key)
        key.Name
    else
        key.Namespace + "." + key.Name

let private signatureList (bytes: byte[]) = bytes |> Array.toList

let private buildTypeKeys (reader: ILBaselineReader.BaselineMetadataReader) =
    capturingLogger.LogDebug(">>> Entering buildTypeKeys(reader={Reader})", reader)
    [
        for rowId in 1 .. reader.TypeDefCount do
            match reader.GetTypeDef rowId with
            | Some row ->
                yield
                    rowId,
                    {
                        RowId = rowId
                        Namespace = reader.GetString row.NamespaceOffset
                        Name = reader.GetString row.NameOffset
                    }
            | None -> ()
    ]
    capturingLogger.LogDebug("buildTypeKeys(reader={Reader}): Name → {Name}", reader, Name)
    capturingLogger.LogDebug("buildTypeKeys(reader={Reader}): Namespace → {Namespace}", reader, Namespace)
    capturingLogger.LogDebug("buildTypeKeys(reader={Reader}): RowId → {RowId}", reader, RowId)
    capturingLogger.LogDebug("<<< Exiting buildTypeKeys(reader={Reader})", reader)
    |> Map.ofList

let private emptyTokenMaps =
    {
        TypeTokens = Map.empty
    capturingLogger.LogDebug(">>> Entering emptyTokenMaps()")
        MethodTokens = Map.empty
        FieldTokens = Map.empty
        PropertyTokens = Map.empty
        capturingLogger.LogDebug("emptyTokenMaps(): TypeTokens → {TypeTokens}", TypeTokens)
        capturingLogger.LogDebug("emptyTokenMaps(): FieldTokens → {FieldTokens}", FieldTokens)
        capturingLogger.LogDebug("emptyTokenMaps(): EventTokens → {EventTokens}", EventTokens)
        capturingLogger.LogDebug("emptyTokenMaps(): PropertyTokens → {PropertyTokens}", PropertyTokens)
        capturingLogger.LogDebug("emptyTokenMaps(): MethodTokens → {MethodTokens}", MethodTokens)
        capturingLogger.LogDebug("<<< Exiting emptyTokenMaps()")
        EventTokens = Map.empty
    }

let private buildTokenMaps (reader: ILBaselineReader.BaselineMetadataReader) =
    let typeKeys = buildTypeKeys reader

    let typeTokens: Map<TypeDefinitionKey, int> =
        typeKeys
        capturingLogger.LogDebug(">>> Entering buildTokenMaps(reader={Reader})", reader)
        |> Map.toSeq
        capturingLogger.LogDebug("<<< Exiting buildTokenMaps(reader={Reader})", reader)
        |> Seq.map (fun (rowId, key) ->
          capturingLogger.LogDebug(">>> Entering typeTokens()")
          capturingLogger.LogDebug("<<< Exiting typeTokens()")
          key, typeDefToken rowId)
        |> Map.ofSeq

    let methodTokens: Map<MethodDefinitionKey, int> =
        seq {
        capturingLogger.LogDebug(">>> Entering methodTokens()")
            for KeyValue(typeRowId, typeKey) in typeKeys do
                match reader.GetTypeMethodRange typeRowId with
                | None ->
                  capturingLogger.LogDebug("<<< Exiting methodTokens()")
                  ()
                | Some(firstMethod, lastMethod) ->
                    for methodRowId in firstMethod..lastMethod do
                        match reader.GetMethodDef methodRowId with
                        | None -> ()
                        | Some methodDef ->
                            let key: MethodDefinitionKey =
                                capturingLogger.LogDebug(">>> Entering key(MethodDefinitionKey={MethodDefinitionKey})", MethodDefinitionKey)
                                {
                                    DeclaringType = typeKey
                                    Name = reader.GetString methodDef.NameOffset
                                    capturingLogger.LogDebug("key(MethodDefinitionKey={MethodDefinitionKey}): Name → {Name}", MethodDefinitionKey, Name)
                                    capturingLogger.LogDebug("key(MethodDefinitionKey={MethodDefinitionKey}): Signature → {Signature}", MethodDefinitionKey, Signature)
                                    capturingLogger.LogDebug("key(MethodDefinitionKey={MethodDefinitionKey}): DeclaringType → {DeclaringType}", MethodDefinitionKey, DeclaringType)
                                    capturingLogger.LogDebug("<<< Exiting key(MethodDefinitionKey={MethodDefinitionKey})", MethodDefinitionKey)
                                    capturingLogger.LogDebug(">>> Entering key(FieldDefinitionKey={FieldDefinitionKey})", FieldDefinitionKey)
                                    Signature = reader.GetBlob methodDef.SignatureOffset |> signatureList
                                }

                            yield key, methodDefToken methodRowId
        }
        capturingLogger.LogDebug("<<< Exiting key(MethodDefinitionKey={MethodDefinitionKey})", MethodDefinitionKey)
        |> Map.ofSeq

    let fieldTokens: Map<FieldDefinitionKey, int> =
        seq {
        capturingLogger.LogDebug(">>> Entering fieldTokens()")
            for KeyValue(typeRowId, typeKey) in typeKeys do
                capturingLogger.LogDebug("<<< Exiting fieldTokens()")
                match reader.GetTypeFieldRange typeRowId with
                | None -> ()
                | Some(firstField, lastField) ->
                    for fieldRowId in firstField..lastField do
                        match reader.GetField fieldRowId with
                        | None -> ()
                        | Some fieldDef ->
                            let key: FieldDefinitionKey =
                                {
                                    DeclaringType = typeKey
                                    Name = reader.GetString fieldDef.NameOffset
                                    capturingLogger.LogDebug("key(FieldDefinitionKey={FieldDefinitionKey}): Signature → {Signature}", FieldDefinitionKey, Signature)
                                    capturingLogger.LogDebug("key(FieldDefinitionKey={FieldDefinitionKey}): DeclaringType → {DeclaringType}", FieldDefinitionKey, DeclaringType)
                                    capturingLogger.LogDebug("key(FieldDefinitionKey={FieldDefinitionKey}): Name → {Name}", FieldDefinitionKey, Name)
                                    capturingLogger.LogDebug("<<< Exiting key(FieldDefinitionKey={FieldDefinitionKey})", FieldDefinitionKey)
                                    capturingLogger.LogDebug(">>> Entering key(PropertyDefinitionKey={PropertyDefinitionKey})", PropertyDefinitionKey)
                                    Signature = reader.GetBlob fieldDef.SignatureOffset |> signatureList
                                }

                            yield key, fieldToken fieldRowId
        }
        capturingLogger.LogDebug("<<< Exiting key(FieldDefinitionKey={FieldDefinitionKey})", FieldDefinitionKey)
        |> Map.ofSeq

    let propertyTokens: Map<PropertyDefinitionKey, int> =
        seq {
        capturingLogger.LogDebug(">>> Entering propertyTokens()")
            for propertyMapRowId in 1 .. reader.PropertyMapCount do
                capturingLogger.LogDebug("<<< Exiting propertyTokens()")
                match reader.GetPropertyMapRange propertyMapRowId with
                | Some(parentTypeRowId, firstProperty, lastProperty) ->
                    match Map.tryFind parentTypeRowId typeKeys with
                    | None -> ()
                    | Some typeKey ->
                        for propertyRowId in firstProperty..lastProperty do
                            match reader.GetProperty propertyRowId with
                            | None -> ()
                            | Some propertyDef ->
                                let key: PropertyDefinitionKey =
                                    capturingLogger.LogDebug(">>> Entering key(PropertyDefinitionKey={PropertyDefinitionKey})", PropertyDefinitionKey)
                                    {
                                        DeclaringType = typeKey
                                        Name = reader.GetString propertyDef.NameOffset
                                        capturingLogger.LogDebug("key(PropertyDefinitionKey={PropertyDefinitionKey}): Signature → {Signature}", PropertyDefinitionKey, Signature)
                                        capturingLogger.LogDebug("key(PropertyDefinitionKey={PropertyDefinitionKey}): Name → {Name}", PropertyDefinitionKey, Name)
                                        capturingLogger.LogDebug("key(PropertyDefinitionKey={PropertyDefinitionKey}): DeclaringType → {DeclaringType}", PropertyDefinitionKey, DeclaringType)
                                        Signature = reader.GetBlob propertyDef.SignatureOffset |> signatureList
                                    }

                                yield key, propertyToken propertyRowId
                | None -> ()
        }
        |> Map.ofSeq

    let eventTokens: Map<EventDefinitionKey, int> =
        seq {
        capturingLogger.LogDebug(">>> Entering eventTokens()")
            for eventMapRowId in 1 .. reader.EventMapCount do
                capturingLogger.LogDebug("<<< Exiting eventTokens()")
                match reader.GetEventMapRange eventMapRowId with
                | Some(parentTypeRowId, firstEvent, lastEvent) ->
                    match Map.tryFind parentTypeRowId typeKeys with
                    | None -> ()
                    | Some typeKey ->
                        for eventRowId in firstEvent..lastEvent do
                            match reader.GetEvent eventRowId with
                            | None -> ()
                            | Some eventDef ->
                                let key: EventDefinitionKey =
                                    {
                                        DeclaringType = typeKey
                                        Name = reader.GetString eventDef.NameOffset
                                        capturingLogger.LogDebug("key(EventDefinitionKey={EventDefinitionKey}): Name → {Name}", EventDefinitionKey, Name)
                                        capturingLogger.LogDebug("key(EventDefinitionKey={EventDefinitionKey}): EventType → {EventType}", EventDefinitionKey, EventType)
                                        capturingLogger.LogDebug("key(EventDefinitionKey={EventDefinitionKey}): DeclaringType → {DeclaringType}", EventDefinitionKey, DeclaringType)
                                        EventType = eventDef.EventType
                                    }

                                yield key, eventToken eventRowId
                | None -> ()
        }
        |> Map.ofSeq

    {
        TypeTokens = typeTokens
        MethodTokens = methodTokens
        FieldTokens = fieldTokens
        PropertyTokens = propertyTokens
        EventTokens = eventTokens
    }

let private addSynthesizedName (buckets: Dictionary<string, ResizeArray<string>>) (name: string) =
    capturingLogger.LogDebug(">>> Entering addSynthesizedName(buckets={Buckets})", buckets)
    if not (String.IsNullOrWhiteSpace name) && IsCompilerGeneratedName name then
        capturingLogger.LogDebug("<<< Exiting addSynthesizedName(buckets={Buckets})", buckets)
        let basicName = GetBasicNameOfPossibleCompilerGeneratedName name
        let mapKey = SynthesizedNameMapKey basicName

        if not (String.IsNullOrWhiteSpace mapKey) then
            let bucket =
                capturingLogger.LogDebug(">>> Entering bucket()")
                match buckets.TryGetValue mapKey with
                    capturingLogger.LogDebug("<<< Exiting bucket()")
                | true, existing -> existing
                | _ ->
                    let created = ResizeArray<string>()
                    capturingLogger.LogDebug("bucket(): created → {Created}", created)
                    buckets[mapKey] <- created
                    created

            if not (bucket.Contains name) then
                bucket.Add name

let private snapshotFromBuckets (buckets: Dictionary<string, ResizeArray<string>>) =
    capturingLogger.LogDebug(">>> Entering snapshotFromBuckets(buckets={Buckets})", buckets)
    buckets
    |> Seq.map (fun (KeyValue(key, bucket)) ->
      capturingLogger.LogDebug("<<< Exiting snapshotFromBuckets(buckets={Buckets})", buckets)
      key, bucket.ToArray())
    |> Map.ofSeq

let internal collectSynthesizedNameSnapshot (ilModule: ILModuleDef) =
    capturingLogger.LogDebug(">>> Entering collectSynthesizedNameSnapshot(ilModule={IlModule})", ilModule)
    let buckets = Dictionary<string, ResizeArray<string>>(StringComparer.Ordinal)
    capturingLogger.LogDebug("<<< Exiting collectSynthesizedNameSnapshot(ilModule={IlModule})", ilModule)
    capturingLogger.LogDebug("collectSynthesizedNameSnapshot(ilModule={IlModule}): buckets → {Buckets}", ilModule, buckets)

    let rec collectTypeDef (typeDef: ILTypeDef) =
        capturingLogger.LogDebug(">>> Entering collectTypeDef(typeDef={TypeDef})", typeDef)
        addSynthesizedName buckets typeDef.Name

        typeDef.Fields.AsList()
        |> List.iter (fun fieldDef -> addSynthesizedName buckets fieldDef.Name)

        typeDef.Methods.AsList()
        |> List.iter (fun methodDef -> addSynthesizedName buckets methodDef.Name)

        typeDef.Properties.AsList()
        |> List.iter (fun propertyDef -> addSynthesizedName buckets propertyDef.Name)

        typeDef.Events.AsList()
        |> List.iter (fun eventDef -> addSynthesizedName buckets eventDef.Name)

        capturingLogger.LogDebug("<<< Exiting collectTypeDef(typeDef={TypeDef})", typeDef)
        typeDef.NestedTypes.AsList() |> List.iter collectTypeDef

    ilModule.TypeDefs.AsList() |> List.iter collectTypeDef
    snapshotFromBuckets buckets

let internal collectRecordedSynthesizedNameSnapshot (_compilerGlobalState: obj) (map: ICompilerGeneratedNameMap) = map.Snapshot

let private collectSynthesizedNameSnapshotFromTokens (tokenMaps: BaselineTokenMaps) =
    capturingLogger.LogDebug(">>> Entering collectSynthesizedNameSnapshotFromTokens(tokenMaps=<redacted>)")
    let buckets = Dictionary<string, ResizeArray<string>>(StringComparer.Ordinal)

    capturingLogger.LogDebug("collectSynthesizedNameSnapshotFromTokens(tokenMaps=<redacted>): buckets → {Buckets}", buckets)
    for KeyValue(typeKey, _) in tokenMaps.TypeTokens do
        addSynthesizedName buckets typeKey.Name

    for KeyValue(methodKey, _) in tokenMaps.MethodTokens do
        addSynthesizedName buckets methodKey.Name

    for KeyValue(fieldKey, _) in tokenMaps.FieldTokens do
        addSynthesizedName buckets fieldKey.Name

    for KeyValue(propertyKey, _) in tokenMaps.PropertyTokens do
        addSynthesizedName buckets propertyKey.Name

    for KeyValue(eventKey, _) in tokenMaps.EventTokens do
        capturingLogger.LogDebug("<<< Exiting collectSynthesizedNameSnapshotFromTokens(tokenMaps=<redacted>)")
        addSynthesizedName buckets eventKey.Name

    snapshotFromBuckets buckets

let private formatOccurrenceChainKey (ordinalChain: int list) =
    capturingLogger.LogDebug(">>> Entering formatOccurrenceChainKey(ordinalChain={OrdinalChain})", ordinalChain)
    ordinalChain |> List.map string |> String.concat "_"

let private formatGenerationSuffixedClosureName baseName generation ordinalChain =
    capturingLogger.LogDebug(">>> Entering formatGenerationSuffixedClosureName(baseName={BaseName},generation={Generation},ordinalChain={OrdinalChain})", baseName, generation, ordinalChain)
    CompilerGeneratedNameSuffix baseName $"hotreload#g{generation}_o{formatOccurrenceChainKey ordinalChain}"

let private cleanUpGeneratedTypeName (name: string) =
    capturingLogger.LogDebug(">>> Entering cleanUpGeneratedTypeName(name={Name})", name)
    if name.IndexOfAny IllegalCharactersInTypeAndNamespaceNames = -1 then
        capturingLogger.LogDebug("<<< Exiting cleanUpGeneratedTypeName(name={Name})", name)
        name
    else
        (name, IllegalCharactersInTypeAndNamespaceNames)
        ||> Array.fold (fun acc c -> acc.Replace(string c, "-"))

let private typeDefSimpleNames (tokenMaps: BaselineTokenMaps) =
    capturingLogger.LogDebug(">>> Entering typeDefSimpleNames(tokenMaps=<redacted>)")
    tokenMaps.TypeTokens
    |> Map.toSeq
    |> Seq.map (fun (key, _) ->
      capturingLogger.LogDebug("<<< Exiting typeDefSimpleNames(tokenMaps=<redacted>)")
      key.Name)
    |> Set.ofSeq

let private methodNamesByToken (methodTokens: Map<MethodDefinitionKey, int>) =
    capturingLogger.LogDebug(">>> Entering methodNamesByToken(methodTokens=<redacted>)")
    methodTokens
    |> Map.toSeq
    |> Seq.map (fun (key, token) ->
      capturingLogger.LogDebug("<<< Exiting methodNamesByToken(methodTokens=<redacted>)")
      token, key.Name)
    |> Map.ofSeq

let deriveEncClosureNamesFromEncDebugInfos
    (encMethodDebugInfos: Map<int, EncMethodDebugInformation>)
    (methodNamesByToken: Map<int, string>)
    (typeDefSimpleNames: Set<string>)
    : Map<int, Map<int list, string>> =

    if Map.isEmpty encMethodDebugInfos then
        Map.empty
    else
        let hasMidSessionClosureNames =
            capturingLogger.LogDebug(">>> Entering hasMidSessionClosureNames()")
            typeDefSimpleNames
            |> Set.exists (fun name ->
                match TryGetHotReloadNameGeneration name with
                | Some generation ->
                  capturingLogger.LogDebug("<<< Exiting hasMidSessionClosureNames()")
                  generation >= 1
                | None -> false)

        if hasMidSessionClosureNames then
            Map.empty
        else
            let hasReplayNamedTypeDef nameBase =
                capturingLogger.LogDebug(">>> Entering hasReplayNamedTypeDef(nameBase={NameBase})", nameBase)
                let prefix = nameBase + "@hotreload"

                typeDefSimpleNames
                |> Set.exists (fun name ->
                    name.StartsWith(prefix, StringComparison.Ordinal)
                    capturingLogger.LogDebug("hasReplayNamedTypeDef(nameBase={NameBase}): prefix → {Prefix}", nameBase, prefix)
                    capturingLogger.LogDebug("<<< Exiting hasReplayNamedTypeDef(nameBase={NameBase})", nameBase)
                    && not (IsHotReloadGenerationSuffixedName name))

            let derivedRows =
                capturingLogger.LogDebug(">>> Entering derivedRows()")
                encMethodDebugInfos
                |> Map.toList
                |> List.choose (fun (methodToken, info) ->
                    match info.Closures, Map.tryFind methodToken methodNamesByToken with
                    | [], _
                    | _, None -> None
                    | closures, Some methodName ->
                        let nameBase = cleanUpGeneratedTypeName methodName

                        let rows =
                            closures
                            |> List.choose (fun closure ->
                                let chain = decodeOccurrenceKey closure.SyntaxOffset
                                let name = formatGenerationSuffixedClosureName nameBase 0 chain

                                if Set.contains name typeDefSimpleNames then
                                    Some(chain, name)
                                else
                                    None)

                        Some(methodToken, nameBase, rows))

            let hasReplayOnlyCdiMethod =
                capturingLogger.LogDebug(">>> Entering hasReplayOnlyCdiMethod()")
                derivedRows
                capturingLogger.LogDebug("<<< Exiting hasReplayOnlyCdiMethod()")
                |> List.exists (fun (_, nameBase, rows) -> List.isEmpty rows && hasReplayNamedTypeDef nameBase)

            if hasReplayOnlyCdiMethod then
                Map.empty
            else
                derivedRows
                |> List.choose (fun (methodToken, _, rows) ->
                    match rows with
                    | [] -> None
                    | _ -> Some(methodToken, Map.ofList rows))
                |> Map.ofList

let private toPortablePdbSnapshot (expectedContentId: byte[]) (pdbBytes: byte[]) =
    ILBaselineReader.readPortablePdbMetadata pdbBytes
    |> Option.filter (fun metadata -> metadata.ContentId.AsSpan().SequenceEqual(expectedContentId))
    |> Option.map (fun metadata ->
        {
            capturingLogger.LogDebug(">>> Entering toPortablePdbSnapshot(expectedContentId={ExpectedContentId})", expectedContentId)
            capturingLogger.LogDebug("toPortablePdbSnapshot(expectedContentId={ExpectedContentId}): Bytes → {Bytes}", expectedContentId, Bytes)
            capturingLogger.LogDebug("toPortablePdbSnapshot(expectedContentId={ExpectedContentId}): TableRowCounts → {TableRowCounts}", expectedContentId, TableRowCounts)
            capturingLogger.LogDebug("toPortablePdbSnapshot(expectedContentId={ExpectedContentId}): EntryPointToken → {EntryPointToken}", expectedContentId, EntryPointToken)
            Bytes = Array.copy pdbBytes
            capturingLogger.LogDebug("<<< Exiting toPortablePdbSnapshot(expectedContentId={ExpectedContentId})", expectedContentId)
            TableRowCounts = ImmutableArray.CreateRange metadata.TableRowCounts
            EntryPointToken = metadata.EntryPointToken
        })

let private createCore moduleId metadata portablePdb tokenMaps =
    let reconstructedSynthesizedNames =
        capturingLogger.LogDebug(">>> Entering reconstructedSynthesizedNames()")
        collectSynthesizedNameSnapshotFromTokens tokenMaps

    let synthesizedNames, synthesizedNameSnapshotSource =
        capturingLogger.LogDebug(">>> Entering synthesizedNames(synthesizedNameSnapshotSource={SynthesizedNameSnapshotSource})", synthesizedNameSnapshotSource)
        match
        capturingLogger.LogDebug("<<< Exiting synthesizedNames(synthesizedNameSnapshotSource={SynthesizedNameSnapshotSource})", synthesizedNameSnapshotSource)
            portablePdb
            |> Option.bind (fun snapshot -> readSynthesizedNameSnapshotFromPortablePdb snapshot.Bytes)
        with
        | Some recordedSnapshot ->
          capturingLogger.LogError("Exception in synthesizedNames(synthesizedNameSnapshotSource={SynthesizedNameSnapshotSource}): {Arg1}", synthesizedNameSnapshotSource, None.Message)
          recordedSnapshot, SynthesizedNameSnapshotSource.Recorded
        | None -> reconstructedSynthesizedNames, SynthesizedNameSnapshotSource.Reconstructed

    let encMethodDebugInfos =
        portablePdb
        |> Option.map (fun snapshot ->
          capturingLogger.LogDebug(">>> Entering encMethodDebugInfos()")
          capturingLogger.LogDebug("<<< Exiting encMethodDebugInfos()")
          readEncMethodDebugInfoFromPortablePdb snapshot.Bytes)
        |> Option.defaultValue Map.empty

    {
        ModuleId = moduleId
        Metadata = metadata
        PortablePdb = portablePdb
        TokenMaps = tokenMaps
        SynthesizedNameSnapshot = synthesizedNames
        SynthesizedNameSnapshotSource = synthesizedNameSnapshotSource
        EncMethodDebugInfos = encMethodDebugInfos
        EncClosureNames =
            deriveEncClosureNamesFromEncDebugInfos
                encMethodDebugInfos
                (methodNamesByToken tokenMaps.MethodTokens)
                (typeDefSimpleNames tokenMaps)
    }

let tryReadFromAssemblyAndPdbBytes (assemblyBytes: byte[]) (portablePdbBytes: byte[] option) =
    capturingLogger.LogDebug(">>> Entering tryReadFromAssemblyAndPdbBytes(assemblyBytes={AssemblyBytes})", assemblyBytes)
    try
        capturingLogger.LogDebug("<<< Exiting tryReadFromAssemblyAndPdbBytes(assemblyBytes={AssemblyBytes})", assemblyBytes)
        match
            ILBaselineReader.metadataSnapshotFromBytes assemblyBytes,
            ILBaselineReader.BaselineMetadataReader.Create assemblyBytes,
            ILBaselineReader.readModuleMvidFromBytes assemblyBytes
        with
        | Some metadata, Some reader, Some moduleId when moduleId <> Guid.Empty ->
            capturingLogger.LogError("Exception in tryReadFromAssemblyAndPdbBytes(assemblyBytes={AssemblyBytes}): {Arg1}", assemblyBytes, None.Message)
            let portablePdb =
                capturingLogger.LogDebug(">>> Entering portablePdb()")
                match ILBaselineReader.readCodeViewContentIdFromBytes assemblyBytes with
                    capturingLogger.LogDebug("<<< Exiting portablePdb()")
                | Some expectedContentId -> portablePdbBytes |> Option.bind (toPortablePdbSnapshot expectedContentId)
                | None -> None

            Some(createCore moduleId metadata portablePdb (buildTokenMaps reader))
        | _ -> None
    with
    | :? BadImageFormatException
    | :? IO.IOException
    | :? ArgumentException
    | :? IndexOutOfRangeException
    | :? InvalidOperationException
    | :? OverflowException -> None

let readFromAssemblyAndPdbBytes (assemblyBytes: byte[]) (portablePdbBytes: byte[] option) =
    capturingLogger.LogDebug(">>> Entering readFromAssemblyAndPdbBytes(assemblyBytes={AssemblyBytes})", assemblyBytes)
    match tryReadFromAssemblyAndPdbBytes assemblyBytes portablePdbBytes with
        capturingLogger.LogDebug("<<< Exiting readFromAssemblyAndPdbBytes(assemblyBytes={AssemblyBytes})", assemblyBytes)
    | Some baseline -> baseline
    | None -> invalidArg (nameof assemblyBytes) "assembly bytes do not contain readable CLI metadata"

let metadataSnapshotFromBytes = ILBaselineReader.metadataSnapshotFromBytes

let readModuleMvid = ILBaselineReader.readModuleMvidFromBytes
