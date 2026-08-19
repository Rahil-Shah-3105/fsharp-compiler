/// Minimal binary reader for baseline PE and portable PDB metadata.
module internal FSharp.Compiler.CodeGen.ILBaselineReader

open System
open System.Collections.Immutable
open System.IO
open System.Reflection.PortableExecutable
open System.Text

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
type MetadataHeapSizes =
    {
        StringHeapSize: int
        UserStringHeapSize: int
        BlobHeapSize: int
        GuidHeapSize: int
    }

type MetadataSnapshot =
    {
        HeapSizes: MetadataHeapSizes
        TableRowCounts: int[]
        GuidHeapStart: int
    }

type PortablePdbMetadata =
    {
        ContentId: byte[]
        TableRowCounts: int[]
        EntryPointToken: int option
    }

let private readUInt16 (bytes: byte[]) (offset: int) =
    capturingLogger.LogDebug(">>> Entering readUInt16(bytes={Bytes})", bytes)
    uint16 bytes[offset] ||| (uint16 bytes[offset + 1] <<< 8)

let private readInt32 (bytes: byte[]) (offset: int) =
    capturingLogger.LogDebug(">>> Entering readInt32(bytes={Bytes})", bytes)
    int bytes[offset]
    ||| (int bytes[offset + 1] <<< 8)
    ||| (int bytes[offset + 2] <<< 16)
    capturingLogger.LogDebug("<<< Exiting readInt32(bytes={Bytes})", bytes)
    ||| (int bytes[offset + 3] <<< 24)

/// Reads an unsigned 64-bit little-endian value without sign-extending either half.
let internal readUInt64 (bytes: byte[]) (offset: int) =
    capturingLogger.LogDebug(">>> Entering readUInt64(bytes={Bytes})", bytes)
    uint64 (uint32 (readInt32 bytes offset))
    capturingLogger.LogDebug("<<< Exiting readUInt64(bytes={Bytes})", bytes)
    ||| (uint64 (uint32 (readInt32 bytes (offset + 4))) <<< 32)

[<Literal>]
let private tableCount = 64

module private TableIndices =
    let Module = 0
    let TypeRef = 1
    let TypeDef = 2
    let FieldPtr = 3
    let Field = 4
    let MethodPtr = 5
    let MethodDef = 6
    let ParamPtr = 7
    let Param = 8
    let InterfaceImpl = 9
    let MemberRef = 10
    let Constant = 11
    let FieldMarshal = 13
    let DeclSecurity = 14
    let ClassLayout = 15
    let FieldLayout = 16
    let StandAloneSig = 17
    let EventMap = 18
    let EventPtr = 19
    let Event = 20
    let PropertyMap = 21
    let PropertyPtr = 22
    let Property = 23
    let MethodSemantics = 24
    let MethodImpl = 25
    let ModuleRef = 26
    let TypeSpec = 27
    let ImplMap = 28
    let FieldRVA = 29
    let Assembly = 32
    let AssemblyRef = 35
    let File = 38
    let ExportedType = 39
    let ManifestResource = 40
    let NestedClass = 41
    let GenericParam = 42
    let MethodSpec = 43
    let GenericParamConstraint = 44

type private StreamHeader =
    { Offset: int; Size: int; Name: string }

let private tryRvaToOffset (bytes: byte[]) (coffHeader: int) (optionalHeader: int) (sizeOfOptionalHeader: int) (rva: int) =
    capturingLogger.LogDebug(">>> Entering tryRvaToOffset(bytes={Bytes})", bytes)
    let numberOfSections = int (readUInt16 bytes (coffHeader + 2))
    capturingLogger.LogDebug("<<< Exiting tryRvaToOffset(bytes={Bytes})", bytes)
    capturingLogger.LogDebug("tryRvaToOffset(bytes={Bytes}): numberOfSections → {NumberOfSections}", bytes, numberOfSections)
    let sectionHeadersStart = optionalHeader + sizeOfOptionalHeader

    let rec loop sectionIndex =
        capturingLogger.LogDebug(">>> Entering loop(sectionIndex={SectionIndex})", sectionIndex)
        if sectionIndex >= numberOfSections then
            capturingLogger.LogDebug("<<< Exiting loop(sectionIndex={SectionIndex})", sectionIndex)
            None
        else
            let sectionOffset = sectionHeadersStart + sectionIndex * 40

            if sectionOffset + 40 > bytes.Length then
                None
            else
                let virtualSize = readInt32 bytes (sectionOffset + 8)
                capturingLogger.LogDebug("loop(sectionIndex={SectionIndex}): virtualSize → {VirtualSize}", sectionIndex, virtualSize)
                let virtualAddress = readInt32 bytes (sectionOffset + 12)
                capturingLogger.LogDebug("loop(sectionIndex={SectionIndex}): virtualAddress → {VirtualAddress}", sectionIndex, virtualAddress)
                let rawSize = readInt32 bytes (sectionOffset + 16)
                capturingLogger.LogDebug("loop(sectionIndex={SectionIndex}): rawSize → {RawSize}", sectionIndex, rawSize)
                let pointerToRawData = readInt32 bytes (sectionOffset + 20)
                capturingLogger.LogDebug("loop(sectionIndex={SectionIndex}): pointerToRawData → {PointerToRawData}", sectionIndex, pointerToRawData)
                let span = max virtualSize rawSize

                if rva >= virtualAddress && rva < virtualAddress + span then
                    Some(rva - virtualAddress + pointerToRawData)
                else
                    loop (sectionIndex + 1)

    loop 0

let private findMetadataRoot (bytes: byte[]) : int option =
    capturingLogger.LogDebug(">>> Entering findMetadataRoot(bytes={Bytes})", bytes)
    try
        capturingLogger.LogDebug("<<< Exiting findMetadataRoot(bytes={Bytes})", bytes)
        if bytes.Length < 64 || bytes[0] <> 0x4Duy || bytes[1] <> 0x5Auy then
            None
        else
            let peOffset = readInt32 bytes 0x3C

            if peOffset < 0 || peOffset + 24 > bytes.Length then
                None
            elif
                bytes[peOffset] <> 0x50uy
                || bytes[peOffset + 1] <> 0x45uy
                || bytes[peOffset + 2] <> 0uy
                || bytes[peOffset + 3] <> 0uy
            then
                None
            else
                let coffHeader = peOffset + 4
                let sizeOfOptionalHeader = int (readUInt16 bytes (coffHeader + 16))
                capturingLogger.LogDebug("findMetadataRoot(bytes={Bytes}): sizeOfOptionalHeader → {SizeOfOptionalHeader}", bytes, sizeOfOptionalHeader)
                let optionalHeader = coffHeader + 20
                let magic = readUInt16 bytes optionalHeader

                let dataDirectoryStart =
                    capturingLogger.LogDebug(">>> Entering dataDirectoryStart()")
                    if magic = 0x20Bus then
                        capturingLogger.LogDebug("<<< Exiting dataDirectoryStart()")
                        optionalHeader + 112
                    else
                        optionalHeader + 96

                let cliDirectory = dataDirectoryStart + 14 * 8

                if cliDirectory + 8 > bytes.Length then
                    None
                else
                    let cliHeaderRva = readInt32 bytes cliDirectory

                    if cliHeaderRva = 0 then
                        None
                    else
                        match tryRvaToOffset bytes coffHeader optionalHeader sizeOfOptionalHeader cliHeaderRva with
                        | None -> None
                        | Some cliHeaderOffset when cliHeaderOffset + 12 > bytes.Length -> None
                        | Some cliHeaderOffset ->
                            let metadataRva = readInt32 bytes (cliHeaderOffset + 8)
                            tryRvaToOffset bytes coffHeader optionalHeader sizeOfOptionalHeader metadataRva
    with
    | :? IndexOutOfRangeException
    | :? ArgumentOutOfRangeException -> None

let private parseStreamHeaders (bytes: byte[]) (metadataRoot: int) : StreamHeader list =
    capturingLogger.LogDebug(">>> Entering parseStreamHeaders(bytes={Bytes})", bytes)
    let signature = readInt32 bytes metadataRoot

    capturingLogger.LogDebug("<<< Exiting parseStreamHeaders(bytes={Bytes})", bytes)
    if signature <> 0x424A5342 then
        []
    else
        let versionLength = readInt32 bytes (metadataRoot + 12)
        capturingLogger.LogDebug("parseStreamHeaders(bytes={Bytes}): versionLength → {VersionLength}", bytes, versionLength)
        let paddedVersionLength = (versionLength + 3) &&& ~~~3
        capturingLogger.LogDebug("parseStreamHeaders(bytes={Bytes}): paddedVersionLength → {PaddedVersionLength}", bytes, paddedVersionLength)
        let streamsOffset = metadataRoot + 16 + paddedVersionLength
        let numberOfStreams = int (readUInt16 bytes (streamsOffset + 2))
        capturingLogger.LogDebug("parseStreamHeaders(bytes={Bytes}): numberOfStreams → {NumberOfStreams}", bytes, numberOfStreams)
        let mutable currentOffset = streamsOffset + 4
        let headers = ResizeArray<StreamHeader>()
        capturingLogger.LogDebug("parseStreamHeaders(bytes={Bytes}): headers → {Headers}", bytes, headers)

        for _ in 1..numberOfStreams do
            let offset = readInt32 bytes currentOffset
            let size = readInt32 bytes (currentOffset + 4)
            capturingLogger.LogDebug("parseStreamHeaders(bytes={Bytes}): size → {Size}", bytes, size)
            let mutable nameEnd = currentOffset + 8

            while nameEnd < bytes.Length && bytes[nameEnd] <> 0uy do
                nameEnd <- nameEnd + 1

            if nameEnd >= bytes.Length then
                invalidArg (nameof bytes) "invalid metadata stream header"

            let name =
                capturingLogger.LogDebug(">>> Entering name()")
                Encoding.ASCII.GetString(bytes, currentOffset + 8, nameEnd - currentOffset - 8)

            let paddedNameLength = ((nameEnd - currentOffset - 8 + 1) + 3) &&& ~~~3

            headers.Add(
                {
                    Offset = metadataRoot + offset
                    Size = size
                    Name = name
                }
            )

            currentOffset <- currentOffset + 8 + paddedNameLength

        headers |> Seq.toList

let private findStream (headers: StreamHeader list) (name: string) =
    capturingLogger.LogDebug(">>> Entering findStream(headers={Headers})", headers)
    headers |> List.tryFind (fun header -> header.Name = name)

let private parseTablesStream (bytes: byte[]) (tablesStream: StreamHeader) =
    capturingLogger.LogDebug(">>> Entering parseTablesStream(bytes={Bytes})", bytes)
    let offset = tablesStream.Offset
    let heapSizes = bytes[offset + 6]
    let valid = readUInt64 bytes (offset + 8)
    capturingLogger.LogDebug("parseTablesStream(bytes={Bytes}): valid → {Valid}", bytes, valid)
    let rowCounts = Array.zeroCreate tableCount
    let mutable rowCountOffset = offset + 24

    for i in 0..63 do
        if (valid &&& (1UL <<< i)) <> 0UL then
            let rowCount = readInt32 bytes rowCountOffset

            if rowCount < 0 then
                invalidArg (nameof bytes) "metadata table row counts must be non-negative"

            rowCounts[i] <- rowCount
            capturingLogger.LogDebug("<<< Exiting parseTablesStream(bytes={Bytes})", bytes)
            rowCountOffset <- rowCountOffset + 4

    heapSizes, rowCounts, offset, valid

/// Computes the first table-row offset from the table header's valid-table mask.
let internal tableDataStart tablesOffset (valid: uint64) =
    capturingLogger.LogDebug(">>> Entering tableDataStart(tablesOffset={TablesOffset},valid={Valid})", tablesOffset, valid)
    let mutable remaining = valid
    let mutable presentTableCount = 0

    while remaining <> 0UL do
        presentTableCount <- presentTableCount + 1
        capturingLogger.LogDebug("<<< Exiting tableDataStart(tablesOffset={TablesOffset},valid={Valid})", tablesOffset, valid)
        remaining <- remaining &&& (remaining - 1UL)

    tablesOffset + 24 + (presentTableCount * 4)

let metadataSnapshotFromBytes (bytes: byte[]) : MetadataSnapshot option =
    capturingLogger.LogDebug(">>> Entering metadataSnapshotFromBytes(bytes={Bytes})", bytes)
    try
        capturingLogger.LogDebug("<<< Exiting metadataSnapshotFromBytes(bytes={Bytes})", bytes)
        match findMetadataRoot bytes with
        | None -> None
        | Some metadataRoot ->
            let streamHeaders = parseStreamHeaders bytes metadataRoot
            let stringsStream = findStream streamHeaders "#Strings"
            capturingLogger.LogDebug("metadataSnapshotFromBytes(bytes={Bytes}): stringsStream → {StringsStream}", bytes, stringsStream)
            let userStringsStream = findStream streamHeaders "#US"
            capturingLogger.LogDebug("metadataSnapshotFromBytes(bytes={Bytes}): userStringsStream → {UserStringsStream}", bytes, userStringsStream)
            let blobStream = findStream streamHeaders "#Blob"
            capturingLogger.LogDebug("metadataSnapshotFromBytes(bytes={Bytes}): blobStream → {BlobStream}", bytes, blobStream)
            let guidStream = findStream streamHeaders "#GUID"
            capturingLogger.LogDebug("metadataSnapshotFromBytes(bytes={Bytes}): guidStream → {GuidStream}", bytes, guidStream)

            let tablesStream =
                findStream streamHeaders "#~" |> Option.orElse (findStream streamHeaders "#-")

            match tablesStream with
            | None -> None
            | Some tables ->
                let _, rowCounts, _, _ = parseTablesStream bytes tables

                let trimmedStringHeapSize =
                    capturingLogger.LogDebug(">>> Entering trimmedStringHeapSize()")
                    match stringsStream with
                        capturingLogger.LogDebug("<<< Exiting trimmedStringHeapSize()")
                    | None -> 0
                    | Some stream ->
                        if stream.Size = 0 then
                            0
                        else
                            let last = stream.Offset + stream.Size - 1
                            let mutable i = last

                            while i >= stream.Offset && bytes[i] = 0uy do
                                i <- i - 1

                            if i = last then stream.Size else i - stream.Offset + 2

                let heapSizes =
                    capturingLogger.LogDebug(">>> Entering heapSizes()")
                    {
                        StringHeapSize = trimmedStringHeapSize
                        UserStringHeapSize =
                            userStringsStream
                            |> Option.map (fun stream -> stream.Size)
                            |> Option.defaultValue 0
                        BlobHeapSize = blobStream |> Option.map (fun stream -> stream.Size) |> Option.defaultValue 0
                        capturingLogger.LogDebug("heapSizes(): StringHeapSize → {StringHeapSize}", StringHeapSize)
                        capturingLogger.LogDebug("heapSizes(): GuidHeapSize → {GuidHeapSize}", GuidHeapSize)
                        capturingLogger.LogDebug("heapSizes(): BlobHeapSize → {BlobHeapSize}", BlobHeapSize)
                        capturingLogger.LogDebug("<<< Exiting heapSizes()")
                        GuidHeapSize = guidStream |> Option.map (fun stream -> stream.Size) |> Option.defaultValue 0
                    }

                Some
                    {
                        HeapSizes = heapSizes
                        TableRowCounts = rowCounts
                        GuidHeapStart = heapSizes.GuidHeapSize
                    }
    with
    | :? IndexOutOfRangeException
    | :? ArgumentOutOfRangeException -> None

let private readGuidFromBytes (bytes: byte[]) (guidIndex: int) =
    capturingLogger.LogDebug(">>> Entering readGuidFromBytes(bytes={Bytes})", bytes)
    if guidIndex <= 0 then
        capturingLogger.LogDebug("<<< Exiting readGuidFromBytes(bytes={Bytes})", bytes)
        None
    else
        match findMetadataRoot bytes with
        | None -> None
        | Some metadataRoot ->
            let streamHeaders = parseStreamHeaders bytes metadataRoot

            match findStream streamHeaders "#GUID" with
            | None -> None
            | Some guidStream ->
                let offset = guidStream.Offset + (guidIndex - 1) * 16
                capturingLogger.LogDebug("readGuidFromBytes(bytes={Bytes}): offset → {Offset}", bytes, offset)
                let streamEnd = int64 guidStream.Offset + int64 guidStream.Size
                let guidEnd = int64 offset + 16L

                if
                    guidStream.Offset < 0
                    || guidStream.Size < 0
                    || streamEnd > int64 bytes.Length
                    || offset < guidStream.Offset
                    || guidEnd > streamEnd
                then
                    None
                else
                    Some(Guid(bytes[offset .. offset + 15]))

/// Reads the portable CodeView content ID embedded in a PE debug directory.
let readCodeViewContentIdFromBytes (bytes: byte[]) : byte[] option =
    capturingLogger.LogDebug(">>> Entering readCodeViewContentIdFromBytes(bytes={Bytes})", bytes)
    capturingLogger.LogDebug("readCodeViewContentIdFromBytes(bytes={Bytes}): peReader → {PeReader}", bytes, peReader)
    try
        capturingLogger.LogDebug("<<< Exiting readCodeViewContentIdFromBytes(bytes={Bytes})", bytes)
        use peReader = new PEReader(ImmutableArray.CreateRange bytes)

        peReader.ReadDebugDirectory()
        |> Seq.tryFind (fun entry -> entry.IsPortableCodeView)
        |> Option.map (fun entry ->
            let data = peReader.ReadCodeViewDebugDirectoryData entry
            let contentId = Array.zeroCreate<byte> 20
            data.Guid.ToByteArray().CopyTo(contentId, 0)
            BitConverter.GetBytes(entry.Stamp).CopyTo(contentId, 16)
            capturingLogger.LogDebug("readCodeViewContentIdFromBytes(bytes={Bytes}): data → {Data}", bytes, data)
            contentId)
    with
        capturingLogger.LogError("Exception in readCodeViewContentIdFromBytes(bytes={Bytes}): {Arg1}", bytes, None.Message)
    | :? BadImageFormatException
    | :? IOException
    | :? InvalidOperationException -> None

/// Parsed metadata context for reading table rows.
/// Internal (not private): tiny reader members can get cross-module inlined in Release
/// builds, and inlined code referencing a module-private type fails CLR visibility
/// checks at runtime.
type internal MetadataContext =
    {
        Bytes: byte[]
        HeapSizes: byte
        RowCounts: int[]
        TablesStart: int
        StringIndexSize: int
        GuidIndexSize: int
        BlobIndexSize: int
        StringsStreamOffset: int
        StringsStreamSize: int
        BlobStreamOffset: int
    }

let private tableIndexSize (rowCounts: int[]) tableIndex =
    capturingLogger.LogDebug(">>> Entering tableIndexSize(rowCounts={RowCounts})", rowCounts)
    if rowCounts[tableIndex] <= 65535 then 2 else 4

let private codedIndexSize (rowCounts: int[]) (tableIndices: int[]) tagBits =
    capturingLogger.LogDebug(">>> Entering codedIndexSize(rowCounts={RowCounts})", rowCounts)
    let maxRows =
        capturingLogger.LogDebug(">>> Entering maxRows()")
        tableIndices
        |> Array.map (fun tableIndex ->
          capturingLogger.LogDebug("<<< Exiting maxRows()")
          if tableIndex < tableCount then rowCounts[tableIndex] else 0)
        |> Array.max

    let maxValue = (maxRows <<< tagBits) ||| ((1 <<< tagBits) - 1)
    if maxValue <= 65535 then 2 else 4

let private resolutionScopeSize rowCounts =
    capturingLogger.LogDebug(">>> Entering resolutionScopeSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize
    capturingLogger.LogDebug("<<< Exiting resolutionScopeSize(rowCounts={RowCounts})", rowCounts)
        rowCounts
        [|
            TableIndices.Module
            TableIndices.ModuleRef
            TableIndices.AssemblyRef
            TableIndices.TypeRef
        |]
        2

let private typeDefOrRefSize rowCounts =
    capturingLogger.LogDebug(">>> Entering typeDefOrRefSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.TypeDef; TableIndices.TypeRef; TableIndices.TypeSpec |] 2

let private hasConstantSize rowCounts =
    capturingLogger.LogDebug(">>> Entering hasConstantSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.Field; TableIndices.Param; TableIndices.Property |] 2

let private hasCustomAttributeSize rowCounts =
    capturingLogger.LogDebug(">>> Entering hasCustomAttributeSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize
    capturingLogger.LogDebug("<<< Exiting hasCustomAttributeSize(rowCounts={RowCounts})", rowCounts)
        rowCounts
        [|
            TableIndices.MethodDef
            TableIndices.Field
            TableIndices.TypeRef
            TableIndices.TypeDef
            TableIndices.Param
            TableIndices.InterfaceImpl
            TableIndices.MemberRef
            TableIndices.Module
            TableIndices.DeclSecurity
            TableIndices.Property
            TableIndices.Event
            TableIndices.StandAloneSig
            TableIndices.ModuleRef
            TableIndices.TypeSpec
            TableIndices.Assembly
            TableIndices.AssemblyRef
            TableIndices.File
            TableIndices.ExportedType
            TableIndices.ManifestResource
            TableIndices.GenericParam
            TableIndices.GenericParamConstraint
            TableIndices.MethodSpec
        |]
        5

let private hasFieldMarshalSize rowCounts =
    capturingLogger.LogDebug(">>> Entering hasFieldMarshalSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.Field; TableIndices.Param |] 1

let private hasDeclSecuritySize rowCounts =
    capturingLogger.LogDebug(">>> Entering hasDeclSecuritySize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.TypeDef; TableIndices.MethodDef; TableIndices.Assembly |] 2

let private memberRefParentSize rowCounts =
    capturingLogger.LogDebug(">>> Entering memberRefParentSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize
    capturingLogger.LogDebug("<<< Exiting memberRefParentSize(rowCounts={RowCounts})", rowCounts)
        rowCounts
        [|
            TableIndices.TypeDef
            TableIndices.TypeRef
            TableIndices.ModuleRef
            TableIndices.MethodDef
            TableIndices.TypeSpec
        |]
        3

let private hasSemanticsSize rowCounts =
    capturingLogger.LogDebug(">>> Entering hasSemanticsSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.Event; TableIndices.Property |] 1

let private methodDefOrRefSize rowCounts =
    capturingLogger.LogDebug(">>> Entering methodDefOrRefSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.MethodDef; TableIndices.MemberRef |] 1

let private memberForwardedSize rowCounts =
    capturingLogger.LogDebug(">>> Entering memberForwardedSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.Field; TableIndices.MethodDef |] 1

let private implementationSize rowCounts =
    capturingLogger.LogDebug(">>> Entering implementationSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.File; TableIndices.AssemblyRef; TableIndices.ExportedType |] 2

let private customAttributeTypeSize rowCounts =
    capturingLogger.LogDebug(">>> Entering customAttributeTypeSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| 0; 0; TableIndices.MethodDef; TableIndices.MemberRef; 0 |] 3

let private typeOrMethodDefSize rowCounts =
    capturingLogger.LogDebug(">>> Entering typeOrMethodDefSize(rowCounts={RowCounts})", rowCounts)
    codedIndexSize rowCounts [| TableIndices.TypeDef; TableIndices.MethodDef |] 1

let private calculateTableRowSizes (ctx: MetadataContext) =
    capturingLogger.LogDebug(">>> Entering calculateTableRowSizes(ctx={Ctx})", ctx)
    let rowCounts = ctx.RowCounts
    let strIdx = ctx.StringIndexSize
    let guidIdx = ctx.GuidIndexSize
    let blobIdx = ctx.BlobIndexSize
    let sizes = Array.zeroCreate tableCount

    sizes[0] <- 2 + strIdx + guidIdx + guidIdx + guidIdx
    sizes[1] <- resolutionScopeSize rowCounts + strIdx + strIdx

    sizes[2] <-
        4
        + strIdx
        + strIdx
        + typeDefOrRefSize rowCounts
        + tableIndexSize rowCounts TableIndices.Field
        + tableIndexSize rowCounts TableIndices.MethodDef

    sizes[4] <- 2 + strIdx + blobIdx
    sizes[6] <- 4 + 2 + 2 + strIdx + blobIdx + tableIndexSize rowCounts TableIndices.Param
    sizes[8] <- 2 + 2 + strIdx
    sizes[9] <- tableIndexSize rowCounts TableIndices.TypeDef + typeDefOrRefSize rowCounts
    sizes[10] <- memberRefParentSize rowCounts + strIdx + blobIdx
    sizes[11] <- 2 + hasConstantSize rowCounts + blobIdx
    sizes[12] <- hasCustomAttributeSize rowCounts + customAttributeTypeSize rowCounts + blobIdx
    sizes[13] <- hasFieldMarshalSize rowCounts + blobIdx
    sizes[14] <- 2 + hasDeclSecuritySize rowCounts + blobIdx
    sizes[15] <- 2 + 4 + tableIndexSize rowCounts TableIndices.TypeDef
    sizes[16] <- 4 + tableIndexSize rowCounts TableIndices.Field
    sizes[17] <- blobIdx

    sizes[18] <-
        tableIndexSize rowCounts TableIndices.TypeDef
        + tableIndexSize rowCounts TableIndices.Event

    sizes[20] <- 2 + strIdx + typeDefOrRefSize rowCounts

    sizes[21] <-
        tableIndexSize rowCounts TableIndices.TypeDef
        + tableIndexSize rowCounts TableIndices.Property

    sizes[23] <- 2 + strIdx + blobIdx
    sizes[24] <- 2 + tableIndexSize rowCounts TableIndices.MethodDef + hasSemanticsSize rowCounts

    sizes[25] <-
        tableIndexSize rowCounts TableIndices.TypeDef
        + methodDefOrRefSize rowCounts
        + methodDefOrRefSize rowCounts

    sizes[26] <- strIdx
    sizes[27] <- blobIdx

    sizes[28] <-
        2
        + memberForwardedSize rowCounts
        + strIdx
        + tableIndexSize rowCounts TableIndices.ModuleRef

    sizes[29] <- 4 + tableIndexSize rowCounts TableIndices.Field
    sizes[32] <- 4 + 2 + 2 + 2 + 2 + 4 + blobIdx + strIdx + strIdx
    sizes[35] <- 2 + 2 + 2 + 2 + 4 + blobIdx + strIdx + strIdx + blobIdx
    sizes[38] <- 4 + strIdx + blobIdx
    sizes[39] <- 4 + 4 + strIdx + strIdx + implementationSize rowCounts
    sizes[40] <- 4 + 4 + strIdx + implementationSize rowCounts

    sizes[41] <-
        tableIndexSize rowCounts TableIndices.TypeDef
        + tableIndexSize rowCounts TableIndices.TypeDef

    sizes[42] <- 2 + 2 + typeOrMethodDefSize rowCounts + strIdx
    sizes[43] <- methodDefOrRefSize rowCounts + blobIdx
    sizes[44] <- tableIndexSize rowCounts TableIndices.GenericParam + typeDefOrRefSize rowCounts
    capturingLogger.LogDebug("<<< Exiting calculateTableRowSizes(ctx={Ctx})", ctx)
    sizes

let private calculateTableOffsets (ctx: MetadataContext) (rowSizes: int[]) =
    capturingLogger.LogDebug(">>> Entering calculateTableOffsets(ctx={Ctx})", ctx)
    let offsets = Array.zeroCreate tableCount
    let mutable currentOffset = ctx.TablesStart

    for i in 0 .. tableCount - 1 do
        offsets[i] <- currentOffset
        capturingLogger.LogDebug("<<< Exiting calculateTableOffsets(ctx={Ctx})", ctx)
        currentOffset <- currentOffset + rowSizes[i] * ctx.RowCounts[i]

    offsets

let private readHeapIndex (bytes: byte[]) offset indexSize =
    capturingLogger.LogDebug(">>> Entering readHeapIndex(bytes={Bytes})", bytes)
    if indexSize = 2 then
        capturingLogger.LogDebug("<<< Exiting readHeapIndex(bytes={Bytes})", bytes)
        int (readUInt16 bytes offset)
    else
        readInt32 bytes offset

let private createMetadataContext (bytes: byte[]) =
    capturingLogger.LogDebug(">>> Entering createMetadataContext(bytes={Bytes})", bytes)
    match findMetadataRoot bytes with
        capturingLogger.LogDebug("<<< Exiting createMetadataContext(bytes={Bytes})", bytes)
    | None -> None
    | Some metadataRoot ->
        let streamHeaders = parseStreamHeaders bytes metadataRoot

        let tablesStream =
            findStream streamHeaders "#~" |> Option.orElse (findStream streamHeaders "#-")

        match tablesStream with
        | None -> None
        | Some stream ->
            let heapSizes, rowCounts, tablesOffset, valid = parseTablesStream bytes stream

            let pointerTables =
                capturingLogger.LogDebug(">>> Entering pointerTables()")
                [|
                    TableIndices.FieldPtr
                    TableIndices.MethodPtr
                    TableIndices.ParamPtr
                    TableIndices.EventPtr
                    capturingLogger.LogDebug("<<< Exiting pointerTables()")
                    TableIndices.PropertyPtr
                |]

            // The #- stream permits pointer-table indirection. This reader consumes the
            // definition tables directly, so accepting a non-empty pointer table would
            // associate members with the wrong declaring type.
            if
                stream.Name = "#-"
                && pointerTables |> Array.exists (fun table -> rowCounts[table] <> 0)
            then
                None
            else
                let stringsBig = (heapSizes &&& 0x01uy) <> 0uy
                let guidsBig = (heapSizes &&& 0x02uy) <> 0uy
                let blobsBig = (heapSizes &&& 0x04uy) <> 0uy

                let stringsStream =
                    capturingLogger.LogDebug(">>> Entering stringsStream()")
                    streamHeaders |> List.tryFind (fun header -> header.Name = "#Strings")

                Some
                    {
                        Bytes = bytes
                        HeapSizes = heapSizes
                        RowCounts = rowCounts
                        TablesStart = tableDataStart tablesOffset valid
                        StringIndexSize = if stringsBig then 4 else 2
                        GuidIndexSize = if guidsBig then 4 else 2
                        BlobIndexSize = if blobsBig then 4 else 2
                        StringsStreamOffset =
                            stringsStream
                            |> Option.map (fun header -> header.Offset)
                            |> Option.defaultValue 0
                        StringsStreamSize = stringsStream |> Option.map (fun header -> header.Size) |> Option.defaultValue 0
                        BlobStreamOffset =
                            streamHeaders
                            |> List.tryFind (fun h -> h.Name = "#Blob")
                            |> Option.map (fun h -> h.Offset)
                            |> Option.defaultValue 0
                    }

let private readStringFromHeap (ctx: MetadataContext) offset =
    capturingLogger.LogDebug(">>> Entering readStringFromHeap(ctx={Ctx})", ctx)
    if offset = 0 then
        capturingLogger.LogDebug("<<< Exiting readStringFromHeap(ctx={Ctx})", ctx)
        ""
    else
        let streamStart = int64 ctx.StringsStreamOffset
        let streamSize = int64 ctx.StringsStreamSize
        let streamEnd = streamStart + streamSize
        let stringStart = streamStart + int64 offset

        // Metadata indices are scoped to #Strings, not to the containing PE image.
        // Failing before decoding prevents malformed offsets from reading an adjacent heap.
        if
            offset < 0
            || streamStart < 0L
            || streamSize < 0L
            || streamEnd > int64 ctx.Bytes.Length
            || stringStart < streamStart
            || stringStart >= streamEnd
        then
            raise (BadImageFormatException("String heap index is outside the #Strings stream."))

        let start = int stringStart
        let streamEnd = int streamEnd
        let mutable endPos = start

        while endPos < streamEnd && ctx.Bytes[endPos] <> 0uy do
            endPos <- endPos + 1

        if endPos = streamEnd then
            raise (BadImageFormatException("String heap value is not terminated inside the #Strings stream."))

        Encoding.UTF8.GetString(ctx.Bytes, start, endPos - start)

let private readBlobFromHeap (ctx: MetadataContext) offset =
    capturingLogger.LogDebug(">>> Entering readBlobFromHeap(ctx={Ctx})", ctx)
    if offset <= 0 then
        capturingLogger.LogDebug("<<< Exiting readBlobFromHeap(ctx={Ctx})", ctx)
        Array.empty
    else
        let start = ctx.BlobStreamOffset + offset
        let b0 = int ctx.Bytes[start]

        let length, headerSize =
            capturingLogger.LogDebug(">>> Entering length(headerSize={HeaderSize})", headerSize)
            if b0 &&& 0x80 = 0 then
                capturingLogger.LogDebug("<<< Exiting length(headerSize={HeaderSize})", headerSize)
                b0, 1
            elif b0 &&& 0xC0 = 0x80 then
                ((b0 &&& 0x3F) <<< 8) ||| int ctx.Bytes[start + 1], 2
            else
                (((b0 &&& 0x1F) <<< 24)
                 ||| (int ctx.Bytes[start + 1] <<< 16)
                 ||| (int ctx.Bytes[start + 2] <<< 8)
                 ||| int ctx.Bytes[start + 3]),
                4

        if length = 0 then
            Array.empty
        else
            ctx.Bytes[start + headerSize .. start + headerSize + length - 1]

type TypeDefRowData =
    {
        Flags: int
        NameOffset: int
        NamespaceOffset: int
        Extends: int
        FieldList: int
        MethodList: int
    }

type FieldRowData =
    {
        Flags: int
        NameOffset: int
        SignatureOffset: int
    }

type MethodDefRowData =
    {
        RVA: int
        ImplFlags: int
        Flags: int
        NameOffset: int
        SignatureOffset: int
        ParamList: int
    }

type PropertyMapRowData = { Parent: int; PropertyList: int }

type PropertyRowData =
    {
        Flags: int
        NameOffset: int
        SignatureOffset: int
    }

type EventMapRowData = { Parent: int; EventList: int }

type EventRowData =
    {
        Flags: int
        NameOffset: int
        EventType: int
    }

type ModuleRowData =
    {
        Generation: int
        NameOffset: int
        MvidIndex: int
        EncIdIndex: int
        EncBaseIdIndex: int
    }

let private rowOffset (ctx: MetadataContext) (rowSizes: int[]) (tableOffsets: int[]) tableIndex rowId =
    capturingLogger.LogDebug(">>> Entering rowOffset(ctx={Ctx})", ctx)
    if rowId < 1 || rowId > ctx.RowCounts[tableIndex] then
        capturingLogger.LogDebug("<<< Exiting rowOffset(ctx={Ctx})", ctx)
        None
    else
        Some(tableOffsets[tableIndex] + (rowId - 1) * rowSizes[tableIndex])

let private readTypeDefRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.TypeDef rowId
    |> Option.map (fun offset ->
        let extendsOffset = offset + 4 + ctx.StringIndexSize + ctx.StringIndexSize

        {
            Flags = readInt32 ctx.Bytes offset
            NameOffset = readHeapIndex ctx.Bytes (offset + 4) ctx.StringIndexSize
            NamespaceOffset = readHeapIndex ctx.Bytes (offset + 4 + ctx.StringIndexSize) ctx.StringIndexSize
            Extends = readHeapIndex ctx.Bytes extendsOffset (typeDefOrRefSize ctx.RowCounts)
            FieldList =
                readHeapIndex ctx.Bytes (extendsOffset + typeDefOrRefSize ctx.RowCounts) (tableIndexSize ctx.RowCounts TableIndices.Field)
            MethodList =
                readHeapIndex
                    ctx.Bytes
                    (extendsOffset
                     + typeDefOrRefSize ctx.RowCounts
                     + tableIndexSize ctx.RowCounts TableIndices.Field)
                    capturingLogger.LogDebug("<<< Exiting readTypeDefRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
                    (tableIndexSize ctx.RowCounts TableIndices.MethodDef)
        })

let private readFieldRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.Field rowId
    |> Option.map (fun offset ->
        {
            Flags = int (readUInt16 ctx.Bytes offset)
            NameOffset = readHeapIndex ctx.Bytes (offset + 2) ctx.StringIndexSize
            capturingLogger.LogDebug("<<< Exiting readFieldRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
            SignatureOffset = readHeapIndex ctx.Bytes (offset + 2 + ctx.StringIndexSize) ctx.BlobIndexSize
        })

let private readMethodDefRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.MethodDef rowId
    |> Option.map (fun offset ->
        {
            RVA = readInt32 ctx.Bytes offset
            ImplFlags = int (readUInt16 ctx.Bytes (offset + 4))
            Flags = int (readUInt16 ctx.Bytes (offset + 6))
            NameOffset = readHeapIndex ctx.Bytes (offset + 8) ctx.StringIndexSize
            SignatureOffset = readHeapIndex ctx.Bytes (offset + 8 + ctx.StringIndexSize) ctx.BlobIndexSize
            ParamList =
                readHeapIndex
                    ctx.Bytes
                    (offset + 8 + ctx.StringIndexSize + ctx.BlobIndexSize)
                    capturingLogger.LogDebug("<<< Exiting readMethodDefRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
                    (tableIndexSize ctx.RowCounts TableIndices.Param)
        })

let private readPropertyMapRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.PropertyMap rowId
    |> Option.map (fun offset ->
        {
            Parent = readHeapIndex ctx.Bytes offset (tableIndexSize ctx.RowCounts TableIndices.TypeDef)
            PropertyList =
                readHeapIndex
                    ctx.Bytes
                    (offset + tableIndexSize ctx.RowCounts TableIndices.TypeDef)
                    capturingLogger.LogDebug("<<< Exiting readPropertyMapRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
                    (tableIndexSize ctx.RowCounts TableIndices.Property)
        })

let private readPropertyRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.Property rowId
    |> Option.map (fun offset ->
        {
            Flags = int (readUInt16 ctx.Bytes offset)
            NameOffset = readHeapIndex ctx.Bytes (offset + 2) ctx.StringIndexSize
            capturingLogger.LogDebug("<<< Exiting readPropertyRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
            SignatureOffset = readHeapIndex ctx.Bytes (offset + 2 + ctx.StringIndexSize) ctx.BlobIndexSize
        })

let private readEventMapRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.EventMap rowId
    |> Option.map (fun offset ->
        {
            Parent = readHeapIndex ctx.Bytes offset (tableIndexSize ctx.RowCounts TableIndices.TypeDef)
            EventList =
                readHeapIndex
                    ctx.Bytes
                    (offset + tableIndexSize ctx.RowCounts TableIndices.TypeDef)
                    capturingLogger.LogDebug("<<< Exiting readEventMapRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
                    (tableIndexSize ctx.RowCounts TableIndices.Event)
        })

let private readEventRow ctx rowSizes tableOffsets rowId =
    rowOffset ctx rowSizes tableOffsets TableIndices.Event rowId
    |> Option.map (fun offset ->
        {
            Flags = int (readUInt16 ctx.Bytes offset)
            NameOffset = readHeapIndex ctx.Bytes (offset + 2) ctx.StringIndexSize
            capturingLogger.LogDebug("<<< Exiting readEventRow(ctx={Ctx},rowSizes={RowSizes},tableOffsets={TableOffsets},rowId={RowId})", ctx, rowSizes, tableOffsets, rowId)
            EventType = readHeapIndex ctx.Bytes (offset + 2 + ctx.StringIndexSize) (typeDefOrRefSize ctx.RowCounts)
        })

let private readModuleRow (ctx: MetadataContext) (tableOffsets: int[]) =
    if ctx.RowCounts[TableIndices.Module] < 1 then
        None
    else
        let offset = tableOffsets[TableIndices.Module]

        Some
            {
            capturingLogger.LogDebug(">>> Entering readModuleRow(ctx={Ctx})", ctx)
            capturingLogger.LogDebug("readModuleRow(ctx={Ctx}): Generation → {Generation}", ctx, Generation)
            capturingLogger.LogDebug("readModuleRow(ctx={Ctx}): NameOffset → {NameOffset}", ctx, NameOffset)
            capturingLogger.LogDebug("readModuleRow(ctx={Ctx}): MvidIndex → {MvidIndex}", ctx, MvidIndex)
            capturingLogger.LogDebug("readModuleRow(ctx={Ctx}): EncIdIndex → {EncIdIndex}", ctx, EncIdIndex)
                Generation = int (readUInt16 ctx.Bytes offset)
                capturingLogger.LogDebug("<<< Exiting readModuleRow(ctx={Ctx})", ctx)
                NameOffset = readHeapIndex ctx.Bytes (offset + 2) ctx.StringIndexSize
                MvidIndex = readHeapIndex ctx.Bytes (offset + 2 + ctx.StringIndexSize) ctx.GuidIndexSize
                EncIdIndex = readHeapIndex ctx.Bytes (offset + 2 + ctx.StringIndexSize + ctx.GuidIndexSize) ctx.GuidIndexSize
                EncBaseIdIndex =
                    readHeapIndex ctx.Bytes (offset + 2 + ctx.StringIndexSize + ctx.GuidIndexSize + ctx.GuidIndexSize) ctx.GuidIndexSize
            }

type BaselineMetadataReader private (ctx: MetadataContext, rowSizes: int[], tableOffsets: int[]) =

    static member Create(bytes: byte[]) =
        try
            match createMetadataContext bytes with
            | None -> None
            | Some ctx ->
                let rowSizes = calculateTableRowSizes ctx
                let tableOffsets = calculateTableOffsets ctx rowSizes
                Some(BaselineMetadataReader(ctx, rowSizes, tableOffsets))
        with
        | :? IndexOutOfRangeException
        | :? ArgumentOutOfRangeException -> None

    member _.RowCounts = ctx.RowCounts

    member _.TypeDefCount = ctx.RowCounts[TableIndices.TypeDef]

    member _.FieldCount = ctx.RowCounts[TableIndices.Field]

    member _.MethodDefCount = ctx.RowCounts[TableIndices.MethodDef]

    member _.PropertyMapCount = ctx.RowCounts[TableIndices.PropertyMap]

    member _.PropertyCount = ctx.RowCounts[TableIndices.Property]

    member _.EventMapCount = ctx.RowCounts[TableIndices.EventMap]

    member _.EventCount = ctx.RowCounts[TableIndices.Event]

    member _.GetModule() = readModuleRow ctx tableOffsets

    member _.GetTypeDef(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetTypeDef(rowId={RowId})", rowId)
        readTypeDefRow ctx rowSizes tableOffsets rowId

    member _.GetField(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetField(rowId={RowId})", rowId)
        readFieldRow ctx rowSizes tableOffsets rowId

    member _.GetMethodDef(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetMethodDef(rowId={RowId})", rowId)
        readMethodDefRow ctx rowSizes tableOffsets rowId

    member _.GetPropertyMap(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetPropertyMap(rowId={RowId})", rowId)
        readPropertyMapRow ctx rowSizes tableOffsets rowId

    member _.GetProperty(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetProperty(rowId={RowId})", rowId)
        readPropertyRow ctx rowSizes tableOffsets rowId

    member _.GetEventMap(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetEventMap(rowId={RowId})", rowId)
        readEventMapRow ctx rowSizes tableOffsets rowId

    member _.GetEvent(rowId: int) =
        capturingLogger.LogDebug(">>> Entering GetEvent(rowId={RowId})", rowId)
        readEventRow ctx rowSizes tableOffsets rowId

    member _.GetString(offset: int) = readStringFromHeap ctx offset

    member _.GetBlob(offset: int) = readBlobFromHeap ctx offset

    member this.GetTypeFieldRange(typeRowId: int) =
        capturingLogger.LogDebug(">>> Entering GetTypeFieldRange(typeRowId={TypeRowId})", typeRowId)
        match this.GetTypeDef typeRowId with
            capturingLogger.LogDebug("<<< Exiting GetTypeFieldRange(typeRowId={TypeRowId})", typeRowId)
        | None -> None
        | Some typeDef ->
            let firstField = typeDef.FieldList

            let lastField =
                capturingLogger.LogDebug(">>> Entering lastField()")
                if typeRowId < ctx.RowCounts[TableIndices.TypeDef] then
                    capturingLogger.LogDebug("<<< Exiting lastField()")
                    match this.GetTypeDef(typeRowId + 1) with
                    | Some next -> next.FieldList - 1
                    | None -> ctx.RowCounts[TableIndices.Field]
                else
                    ctx.RowCounts[TableIndices.Field]

            if firstField <= 0 || firstField > lastField then
                None
            else
                Some(firstField, lastField)

    member this.GetTypeMethodRange(typeRowId: int) =
        capturingLogger.LogDebug(">>> Entering GetTypeMethodRange(typeRowId={TypeRowId})", typeRowId)
        match this.GetTypeDef typeRowId with
            capturingLogger.LogDebug("<<< Exiting GetTypeMethodRange(typeRowId={TypeRowId})", typeRowId)
        | None -> None
        | Some typeDef ->
            let firstMethod = typeDef.MethodList

            let lastMethod =
                capturingLogger.LogDebug(">>> Entering lastMethod()")
                if typeRowId < ctx.RowCounts[TableIndices.TypeDef] then
                    capturingLogger.LogDebug("<<< Exiting lastMethod()")
                    match this.GetTypeDef(typeRowId + 1) with
                    | Some next -> next.MethodList - 1
                    | None -> ctx.RowCounts[TableIndices.MethodDef]
                else
                    ctx.RowCounts[TableIndices.MethodDef]

            if firstMethod <= 0 || firstMethod > lastMethod then
                None
            else
                Some(firstMethod, lastMethod)

    member this.GetPropertyMapRange(propertyMapRowId: int) =
        capturingLogger.LogDebug(">>> Entering GetPropertyMapRange(propertyMapRowId={PropertyMapRowId})", propertyMapRowId)
        match this.GetPropertyMap propertyMapRowId with
            capturingLogger.LogDebug("<<< Exiting GetPropertyMapRange(propertyMapRowId={PropertyMapRowId})", propertyMapRowId)
        | None -> None
        | Some map ->
            let firstProperty = map.PropertyList

            let lastProperty =
                capturingLogger.LogDebug(">>> Entering lastProperty()")
                if propertyMapRowId < ctx.RowCounts[TableIndices.PropertyMap] then
                    capturingLogger.LogDebug("<<< Exiting lastProperty()")
                    match this.GetPropertyMap(propertyMapRowId + 1) with
                    | Some next -> next.PropertyList - 1
                    | None -> ctx.RowCounts[TableIndices.Property]
                else
                    ctx.RowCounts[TableIndices.Property]

            if firstProperty <= 0 || firstProperty > lastProperty then
                None
            else
                Some(map.Parent, firstProperty, lastProperty)

    member this.GetEventMapRange(eventMapRowId: int) =
        capturingLogger.LogDebug(">>> Entering GetEventMapRange(eventMapRowId={EventMapRowId})", eventMapRowId)
        match this.GetEventMap eventMapRowId with
            capturingLogger.LogDebug("<<< Exiting GetEventMapRange(eventMapRowId={EventMapRowId})", eventMapRowId)
        | None -> None
        | Some map ->
            let firstEvent = map.EventList

            let lastEvent =
                capturingLogger.LogDebug(">>> Entering lastEvent()")
                if eventMapRowId < ctx.RowCounts[TableIndices.EventMap] then
                    capturingLogger.LogDebug("<<< Exiting lastEvent()")
                    match this.GetEventMap(eventMapRowId + 1) with
                    | Some next -> next.EventList - 1
                    | None -> ctx.RowCounts[TableIndices.Event]
                else
                    ctx.RowCounts[TableIndices.Event]

            if firstEvent <= 0 || firstEvent > lastEvent then
                None
            else
                Some(map.Parent, firstEvent, lastEvent)

let readModuleMvidFromBytes (bytes: byte[]) : Guid option =
    capturingLogger.LogDebug(">>> Entering readModuleMvidFromBytes(bytes={Bytes})", bytes)
    try
        capturingLogger.LogDebug("<<< Exiting readModuleMvidFromBytes(bytes={Bytes})", bytes)
        match BaselineMetadataReader.Create bytes with
        | None -> None
        | Some reader -> reader.GetModule() |> Option.bind (fun m -> readGuidFromBytes bytes m.MvidIndex)
    with
        capturingLogger.LogError("Exception in readModuleMvidFromBytes(bytes={Bytes}): {Arg1}", bytes, None.Message)
    | :? IndexOutOfRangeException
    | :? ArgumentOutOfRangeException -> None

let private parsePdbStream (bytes: byte[]) (pdbStream: StreamHeader) =
    capturingLogger.LogDebug(">>> Entering parsePdbStream(bytes={Bytes})", bytes)
    if pdbStream.Size < 24 then
        capturingLogger.LogDebug("<<< Exiting parsePdbStream(bytes={Bytes})", bytes)
        None
    else
        let entryPointToken = readInt32 bytes (pdbStream.Offset + 20)
        capturingLogger.LogDebug("parsePdbStream(bytes={Bytes}): entryPointToken → {EntryPointToken}", bytes, entryPointToken)
        if entryPointToken = 0 then None else Some entryPointToken

let private parsePdbTablesStream (bytes: byte[]) (tablesStream: StreamHeader) =
    capturingLogger.LogDebug(">>> Entering parsePdbTablesStream(bytes={Bytes})", bytes)
    let offset = tablesStream.Offset
    let valid = readUInt64 bytes (offset + 8)
    capturingLogger.LogDebug("parsePdbTablesStream(bytes={Bytes}): valid → {Valid}", bytes, valid)
    let pdbRowCounts = Array.zeroCreate 8
    let mutable rowCountOffset = offset + 24

    for i in 0..63 do
        if (valid &&& (1UL <<< i)) <> 0UL then
            let count = readInt32 bytes rowCountOffset
            capturingLogger.LogDebug("parsePdbTablesStream(bytes={Bytes}): count → {Count}", bytes, count)

            if i >= 0x30 && i <= 0x37 then
                pdbRowCounts[i - 0x30] <- count

            capturingLogger.LogDebug("<<< Exiting parsePdbTablesStream(bytes={Bytes})", bytes)
            rowCountOffset <- rowCountOffset + 4

    pdbRowCounts

let readPortablePdbMetadata (pdbBytes: byte[]) =
    capturingLogger.LogDebug(">>> Entering readPortablePdbMetadata(pdbBytes={PdbBytes})", pdbBytes)
    if pdbBytes.Length < 4 then
        capturingLogger.LogDebug("<<< Exiting readPortablePdbMetadata(pdbBytes={PdbBytes})", pdbBytes)
        None
    else
        try
            if readInt32 pdbBytes 0 <> 0x424A5342 then
                None
            else
                let streamHeaders = parseStreamHeaders pdbBytes 0

                let tablesStream =
                    capturingLogger.LogDebug(">>> Entering tablesStream()")
                    findStream streamHeaders "#~" |> Option.orElse (findStream streamHeaders "#-")

                let pdbStream = findStream streamHeaders "#Pdb"

                Option.map2
                    (fun stream pdb ->
                        {
                            capturingLogger.LogDebug(">>> Entering tablesStream()")
                            ContentId = pdbBytes[pdb.Offset .. pdb.Offset + 19]
                            TableRowCounts = parsePdbTablesStream pdbBytes stream
                            EntryPointToken = parsePdbStream pdbBytes pdb
                        })
                    tablesStream
                    (pdbStream |> Option.filter (fun stream -> stream.Size >= 24))
        with
        | :? IndexOutOfRangeException
        | :? ArgumentOutOfRangeException -> None
