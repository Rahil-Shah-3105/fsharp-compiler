module internal FSharp.Compiler.AbstractIL.DeltaMetadataTables

open System
open System.Collections.Generic
open System.IO
open System.Text
open Microsoft.FSharp.Collections
open FSharp.Compiler.AbstractIL.ILBinaryWriter
open FSharp.Compiler.AbstractIL.BinaryConstants
open FSharp.Compiler.AbstractIL.ILDeltaHandles
open FSharp.Compiler.AbstractIL.ILMetadataHeaps
open FSharp.Compiler.AbstractIL.IlxDeltaStreams
open FSharp.Compiler.AbstractIL.DeltaMetadataTypes

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
module Encoding = FSharp.Compiler.AbstractIL.DeltaMetadataEncoding

let traceHeapOffsets =
    capturingLogger.LogDebug(">>> Entering traceHeapOffsets()")
    lazy
    capturingLogger.LogDebug("<<< Exiting traceHeapOffsets()")
        (match Environment.GetEnvironmentVariable("FSHARP_HOTRELOAD_TRACE_HEAP_OFFSETS") with
         | null
         | "" -> false
         | value -> value = "1" || String.Equals(value, "true", StringComparison.OrdinalIgnoreCase))

/// Mirrors the AbstractIL metadata tables for the subset of rows emitted by
/// hot reload deltas. The tables are populated alongside the SRM metadata
/// builder so we can eventually serialize deltas directly via AbstractIL.
type MetadataHeapOffsets =
    {
        StringHeapStart: int
        BlobHeapStart: int
        GuidHeapStart: int
        UserStringHeapStart: int
    }

    static member Zero =
        {
            StringHeapStart = 0
            BlobHeapStart = 0
            GuidHeapStart = 0
            UserStringHeapStart = 0
        }

    static member OfHeapSizes(heapSizes: MetadataHeapSizes) =
        {
            StringHeapStart = heapSizes.StringHeapSize
            BlobHeapStart = heapSizes.BlobHeapSize
            GuidHeapStart = heapSizes.GuidHeapSize
            UserStringHeapStart = heapSizes.UserStringHeapSize
        }

let private byteArrayComparer: IEqualityComparer<byte[]> =
    capturingLogger.LogDebug(">>> Entering byteArrayComparer()")
    { new IEqualityComparer<byte[]> with
        member _.Equals(x, y) =
            match x, y with
            | null, null -> true
            | null, _
            | _, null -> false
            | x, y ->
                if obj.ReferenceEquals(x, y) then
                    true
                elif x.Length <> y.Length then
                    false
                else
                    let mutable idx = 0
                    let mutable equal = true

                    while equal && idx < x.Length do
                        if x[idx] <> y[idx] then
                            equal <- false

                        idx <- idx + 1

                    equal

        member _.GetHashCode(array: byte[]) =
            if isNull (box array) then
                0
            else
                let mutable hash = 17

                for value in array do
                    hash <- (hash * 23) + int value

                hash
    }

let private writeCompressedUnsigned (writer: BinaryWriter) (value: int) =
    capturingLogger.LogDebug(">>> Entering writeCompressedUnsigned(writer={Writer})", writer)
    if value <= 0x7F then
        capturingLogger.LogDebug("<<< Exiting writeCompressedUnsigned(writer={Writer})", writer)
        writer.Write(byte value)
    elif value <= 0x3FFF then
        let b1 = byte ((value >>> 8) ||| 0x80)
        capturingLogger.LogDebug("writeCompressedUnsigned(writer={Writer}): b1 → {B1}", writer, b1)
        let b0 = byte (value &&& 0xFF)
        capturingLogger.LogDebug("writeCompressedUnsigned(writer={Writer}): b0 → {B0}", writer, b0)
        writer.Write(b1)
        writer.Write(b0)
    elif value <= 0x1FFFFFFF then
        let b2 = byte ((value >>> 24) ||| 0xC0)
        capturingLogger.LogDebug("writeCompressedUnsigned(writer={Writer}): b2 → {B2}", writer, b2)
        let b1 = byte ((value >>> 16) &&& 0xFF)
        let b0 = byte ((value >>> 8) &&& 0xFF)
        let bLowest = byte (value &&& 0xFF)
        capturingLogger.LogDebug("writeCompressedUnsigned(writer={Writer}): bLowest → {BLowest}", writer, bLowest)
        writer.Write(b2)
        writer.Write(b1)
        writer.Write(b0)
        writer.Write(bLowest)
    else
        capturingLogger.LogDebug(">>> Entering private()")
        capturingLogger.LogDebug("<<< Exiting private()")
        capturingLogger.LogDebug("private(): ms → {Ms}", ms)
        capturingLogger.LogDebug("private(): writer → {Writer}", writer)
        invalidArg (nameof value) "Compressed integer is too large for CLI metadata."

type private RowTableBuilder() =
    let rows = ResizeArray<RowElementData[]>()

    member _.Add(elements: RowElementData[]) = rows.Add elements
    member _.Entries = rows.ToArray()
    member _.Count = rows.Count

type private StringHeapBuilder() =
    let entries = ResizeArray<string>()
    let lookup = Dictionary<string, int>(StringComparer.Ordinal)
    let utf8 = Encoding.UTF8
    let mutable bytesCache: byte[] option = None
    let mutable offsetsCache: int[] option = None

    member _.AddSharedEntry(value: string) : int =
        if String.IsNullOrEmpty value then
            0
        else
            match lookup.TryGetValue value with
            | true, index -> index
            | _ ->
                let index = entries.Count + 1
                entries.Add value
                lookup[value] <- index
                bytesCache <- None
                offsetsCache <- None
                index

    member private this.BuildIfNeeded() =
        match bytesCache, offsetsCache with
        | Some _, Some _ -> ()
        | _ ->
            use ms = new MemoryStream()
            use writer = new BinaryWriter(ms, utf8, leaveOpen = true)
            let entryOffsets = Array.zeroCreate (entries.Count + 1)
            writer.Write(byte 0)
            let mutable currentOffset = int ms.Length

            for i = 0 to entries.Count - 1 do
                let entryIndex = i + 1
                entryOffsets.[entryIndex] <- currentOffset
                let bytes = utf8.GetBytes entries.[i]
                writer.Write(bytes)
                writer.Write(byte 0)
                currentOffset <- currentOffset + bytes.Length + 1

            writer.Flush()
            bytesCache <- Some(ms.ToArray())
            offsetsCache <- Some entryOffsets

    member this.Bytes =
        this.BuildIfNeeded()
        bytesCache.Value

    member this.EntryOffsets =
        capturingLogger.LogDebug(">>> Entering EntryOffsets()")
        this.BuildIfNeeded()
        capturingLogger.LogDebug("<<< Exiting EntryOffsets()")
        offsetsCache.Value

type private ByteArrayHeapBuilder() =
    let entries = ResizeArray<byte[]>()
    let lookup = Dictionary<byte[], int>(byteArrayComparer)
    let mutable bytesCache: byte[] option = None
    let mutable offsetsCache: int[] option = None

    member _.AddSharedEntry(value: byte[]) : int =
        capturingLogger.LogDebug(">>> Entering AddSharedEntry(value={Value})", value)
        if isNull (box value) || value.Length = 0 then
            capturingLogger.LogDebug("<<< Exiting AddSharedEntry(value={Value})", value)
            0
        else
            match lookup.TryGetValue value with
            | true, index -> index
            | _ ->
                let index = entries.Count + 1
                entries.Add value
                lookup[value] <- index
                bytesCache <- None
                offsetsCache <- None
                index

    member private this.BuildIfNeeded() =
        match bytesCache, offsetsCache with
        | Some _, Some _ -> ()
        | _ ->
            use ms = new MemoryStream()
            capturingLogger.LogDebug("private(): entryOffsets → {EntryOffsets}", entryOffsets)
            use writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen = true)
            let entryOffsets = Array.zeroCreate (entries.Count + 1)
            writer.Write(byte 0)
            let mutable currentOffset = int ms.Length

            for i = 0 to entries.Count - 1 do
                let entryIndex = i + 1
                entryOffsets.[entryIndex] <- currentOffset
                let value = entries.[i]
                writeCompressedUnsigned writer value.Length

                if value.Length > 0 then
                    writer.Write(value)

                currentOffset <- int ms.Length

            writer.Flush()
            bytesCache <- Some(ms.ToArray())
            offsetsCache <- Some entryOffsets

    member this.Bytes =
        this.BuildIfNeeded()
        bytesCache.Value

    member this.EntryOffsets =
        this.BuildIfNeeded()
        offsetsCache.Value

    member _.Entries = entries |> Seq.toArray

type private UserStringHeapBuilder() =
    let entries = HashSet<int>()
    let mutable buffer: byte[] option = None
    let mutable maxLength = 1
    let mutable bytesCache: byte[] option = None

    let ensureBuffer lengthNeeded =
        capturingLogger.LogDebug(">>> Entering ensureBuffer(lengthNeeded={LengthNeeded})", lengthNeeded)
        let requiredLength = max lengthNeeded 1

        capturingLogger.LogDebug("<<< Exiting ensureBuffer(lengthNeeded={LengthNeeded})", lengthNeeded)
        match buffer with
        | Some existing when existing.Length >= requiredLength -> existing
        | Some existing ->
            let resized = Array.zeroCreate<byte> requiredLength
            Buffer.BlockCopy(existing, 0, resized, 0, existing.Length)
            buffer <- Some resized
            resized
        | None ->
            let initial = Array.zeroCreate<byte> requiredLength
            initial[0] <- 0uy
            buffer <- Some initial
            initial

    member _.AddEntry(offset: int, value: string) =
        capturingLogger.LogDebug(">>> Entering AddEntry(offset={Offset},value={Value})", offset, value)
        // Use < 0 instead of <= 0 because offset 0 is valid for delta heaps
        // (the null byte at offset 0 is only in the baseline heap, not the delta)
        capturingLogger.LogDebug("<<< Exiting AddEntry(offset={Offset},value={Value})", offset, value)
        if offset < 0 then
            ()
        elif entries.Add offset then
            let bytes = encodeUserString value
            let neededLength = offset + bytes.Length
            let storage = ensureBuffer neededLength
            Buffer.BlockCopy(bytes, 0, storage, offset, bytes.Length)
            maxLength <- max maxLength neededLength
            bytesCache <- None

    member _.NextOffset = maxLength

    member this.Bytes =
        capturingLogger.LogDebug(">>> Entering Bytes()")
        match buffer with
            capturingLogger.LogDebug("<<< Exiting Bytes()")
        | Some data ->
            match bytesCache with
            | Some cached -> cached
            | None ->
                let length = max maxLength 1

                let trimmed =
                    capturingLogger.LogDebug(">>> Entering trimmed()")
                    if data.Length = length then
                        capturingLogger.LogDebug("<<< Exiting trimmed()")
                        data
                    else
                        let slice = Array.zeroCreate<byte> length
                        Buffer.BlockCopy(data, 0, slice, 0, min data.Length length)
                        slice

                bytesCache <- Some trimmed
                trimmed
        | None ->
            let minimal = Array.zeroCreate<byte> 1
            minimal[0] <- 0uy
            minimal

type DeltaMetadataTables(?heapOffsets: MetadataHeapOffsets) =
    let heapOffsets = defaultArg heapOffsets MetadataHeapOffsets.Zero

    do
        if heapOffsets.GuidHeapStart < 0 || heapOffsets.GuidHeapStart % 16 <> 0 then
            invalidArg
                (nameof heapOffsets)
                $"GUID heap start must be a non-negative multiple of 16 bytes, but was {heapOffsets.GuidHeapStart}."

    let priorGuidEntryCount = heapOffsets.GuidHeapStart / 16
    let strings = StringHeapBuilder()
    let blobs = ByteArrayHeapBuilder()
    let guids = ByteArrayHeapBuilder()
    let userStrings = UserStringHeapBuilder()
    let userStringLookup = Dictionary<string, int>(StringComparer.Ordinal)
    let mutable stringHeapBytesCache: byte[] option = None
    let mutable blobHeapBytesCache: byte[] option = None
    let mutable guidHeapBytesCache: byte[] option = None
    let mutable userStringHeapBytesCache: byte[] option = None

    let moduleRows = RowTableBuilder()
    let typeDefRows = RowTableBuilder()
    let nestedClassRows = RowTableBuilder()
    let interfaceImplRows = RowTableBuilder()
    let methodImplRows = RowTableBuilder()
    let constantRows = RowTableBuilder()
    let fieldRows = RowTableBuilder()
    let methodRows = RowTableBuilder()
    let paramRows = RowTableBuilder()
    let typeRefRows = RowTableBuilder()
    let memberRefRows = RowTableBuilder()
    let methodSpecRows = RowTableBuilder()
    let typeSpecRows = RowTableBuilder()
    let genericParamRows = RowTableBuilder()
    let genericParamConstraintRows = RowTableBuilder()
    let assemblyRefRows = RowTableBuilder()
    let standAloneSigRows = RowTableBuilder()
    let customAttributeRows = RowTableBuilder()
    let propertyRows = RowTableBuilder()
    let eventRows = RowTableBuilder()
    let propertyMapRows = RowTableBuilder()
    let eventMapRows = RowTableBuilder()
    let methodSemanticsRows = RowTableBuilder()
    let encLogRows = RowTableBuilder()
    let encMapRows = RowTableBuilder()

    let rowElement tag value =
        capturingLogger.LogDebug(">>> Entering rowElement(tag={Tag},value={Value})", tag, value)
        {
            Tag = tag
            Value = value
            capturingLogger.LogDebug("rowElement(tag={Tag},value={Value}): IsAbsolute → {IsAbsolute}", tag, value, IsAbsolute)
            capturingLogger.LogDebug("rowElement(tag={Tag},value={Value}): Tag → {Tag1}", tag, value, Tag)
            capturingLogger.LogDebug("rowElement(tag={Tag},value={Value}): Value → {Value1}", tag, value, Value)
            capturingLogger.LogDebug("<<< Exiting rowElement(tag={Tag},value={Value})", tag, value)
            IsAbsolute = false
        }

    let rowElementAbsolute tag value =
        {
            Tag = tag
        capturingLogger.LogDebug(">>> Entering rowElementAbsolute(tag={Tag},value={Value})", tag, value)
            Value = value
            capturingLogger.LogDebug("rowElementAbsolute(tag={Tag},value={Value}): Value → {Value1}", tag, value, Value)
            capturingLogger.LogDebug("rowElementAbsolute(tag={Tag},value={Value}): IsAbsolute → {IsAbsolute}", tag, value, IsAbsolute)
            capturingLogger.LogDebug("rowElementAbsolute(tag={Tag},value={Value}): Tag → {Tag1}", tag, value, Tag)
            capturingLogger.LogDebug("<<< Exiting rowElementAbsolute(tag={Tag},value={Value})", tag, value)
            IsAbsolute = true
        }

    let rowElementUShort (value: uint16) =
        capturingLogger.LogDebug(">>> Entering rowElementUShort(value={Value})", value)
        rowElement Encoding.RowElementTags.UShort (int value)

    let rowElementULong (value: int) =
        capturingLogger.LogDebug(">>> Entering rowElementULong(value={Value})", value)
        rowElement Encoding.RowElementTags.ULong value

    let rowElementString value =
        capturingLogger.LogDebug(">>> Entering rowElementString(value={Value})", value)
        rowElement Encoding.RowElementTags.String value

    let rowElementBlob value =
        capturingLogger.LogDebug(">>> Entering rowElementBlob(value={Value})", value)
        rowElement Encoding.RowElementTags.Blob value

    let rowElementStringAbsolute value =
        capturingLogger.LogDebug(">>> Entering rowElementStringAbsolute(value={Value})", value)
        rowElementAbsolute Encoding.RowElementTags.String value

    let rowElementBlobAbsolute value =
        capturingLogger.LogDebug(">>> Entering rowElementBlobAbsolute(value={Value})", value)
        rowElementAbsolute Encoding.RowElementTags.Blob value

    let rowElementGuidAbsolute value =
        capturingLogger.LogDebug(">>> Entering rowElementGuidAbsolute(value={Value})", value)
        rowElementAbsolute Encoding.RowElementTags.Guid value

    let rowElementSimpleIndex table value =
        capturingLogger.LogDebug(">>> Entering rowElementSimpleIndex(table={Table},value={Value})", table, value)
        rowElement (Encoding.RowElementTags.SimpleIndex table) value

    let rowElementTypeDefOrRef tag value =
        capturingLogger.LogDebug(">>> Entering rowElementTypeDefOrRef(tag={Tag},value={Value})", tag, value)
        rowElement (Encoding.RowElementTags.TypeDefOrRefOrSpec tag) value

    let rowElementHasSemantics tag value =
        capturingLogger.LogDebug(">>> Entering rowElementHasSemantics(tag={Tag},value={Value})", tag, value)
        rowElement (Encoding.RowElementTags.HasSemantics tag) value

    let rowElementMethodDefOrRef (methodRef: MethodDefOrRef) =
        capturingLogger.LogDebug(">>> Entering rowElementMethodDefOrRef(methodRef={MethodRef})", methodRef)
        rowElement (Encoding.RowElementTags.MethodDefOrRef(mkMethodDefOrRefTag methodRef.CodedTag)) methodRef.RowId

    let rowElementTypeOrMethodDef (owner: TypeOrMethodDef) =
        capturingLogger.LogDebug(">>> Entering rowElementTypeOrMethodDef(owner={Owner})", owner)
        rowElement (Encoding.RowElementTags.TypeOrMethodDef(mkTypeOrMethodDefTag owner.CodedTag)) owner.RowId

    let rowElementResolutionScope (scope: ResolutionScope) =
        capturingLogger.LogDebug(">>> Entering rowElementResolutionScope(scope={Scope})", scope)
        rowElement (Encoding.RowElementTags.ResolutionScopeMin + scope.CodedTag) scope.RowId

    let rowElementMemberRefParent (parent: MemberRefParent) =
        capturingLogger.LogDebug(">>> Entering rowElementMemberRefParent(parent={Parent})", parent)
        rowElement (Encoding.RowElementTags.MemberRefParentMin + parent.CodedTag) parent.RowId

    /// HasCustomAttribute coded index per ECMA-335 II.24.2.6.
    /// Uses the HasCustomAttribute DU from ILDeltaHandles.
    let rowElementHasCustomAttribute (parent: HasCustomAttribute) =
        capturingLogger.LogDebug(">>> Entering rowElementHasCustomAttribute(parent={Parent})", parent)
        rowElement (Encoding.RowElementTags.HasCustomAttributeMin + parent.CodedTag) parent.RowId

    /// HasConstant coded index per ECMA-335 II.24.2.6 (Field=0, Param=1, Property=2).
    /// Uses the HasConstant DU from ILDeltaHandles.
    let rowElementHasConstant (parent: HasConstant) =
        capturingLogger.LogDebug(">>> Entering rowElementHasConstant(parent={Parent})", parent)
        let tag =
            capturingLogger.LogDebug(">>> Entering tag()")
            match parent with
                capturingLogger.LogDebug("<<< Exiting tag()")
            | HC_Field _ -> 0
            | HC_Param _ -> 1
            | HC_Property _ -> 2

        rowElement (Encoding.RowElementTags.HasConstantMin + tag) parent.RowId

    /// CustomAttributeType coded index per ECMA-335 II.24.2.6.
    /// Uses the CustomAttributeType DU from ILDeltaHandles.
    let rowElementCustomAttributeType (ctor: CustomAttributeType) =
        capturingLogger.LogDebug(">>> Entering rowElementCustomAttributeType(ctor={Ctor})", ctor)
        let tag = mkILCustomAttributeTypeTag ctor.CodedTag
        capturingLogger.LogDebug("<<< Exiting rowElementCustomAttributeType(ctor={Ctor})", ctor)
        rowElement (Encoding.RowElementTags.CustomAttributeType tag) ctor.RowId

    let addStringValue (value: string) =
        capturingLogger.LogDebug(">>> Entering addStringValue(value={Value})", value)
        if String.IsNullOrEmpty value then
            capturingLogger.LogDebug("<<< Exiting addStringValue(value={Value})", value)
            0
        else
            strings.AddSharedEntry value

    let addUserStringValue (value: string) =
        capturingLogger.LogDebug(">>> Entering addUserStringValue(value={Value})", value)
        if String.IsNullOrEmpty value then
            capturingLogger.LogDebug("<<< Exiting addUserStringValue(value={Value})", value)
            0
        else
            match userStringLookup.TryGetValue value with
            | true, offset -> offset
            | _ ->
                // #US tokens store offsets, so allocate a new literal at the next free delta-local offset
                // and translate it back to the absolute heap offset expected by IL operands.
                let relativeOffset = userStrings.NextOffset
                let absoluteOffset = heapOffsets.UserStringHeapStart + relativeOffset
                userStrings.AddEntry(relativeOffset, value)
                userStringLookup[value] <- absoluteOffset
                userStringHeapBytesCache <- None
                absoluteOffset

    let addExistingStringOffset (offsetOpt: StringOffset option) (value: string) : int * bool =
        capturingLogger.LogDebug(">>> Entering addExistingStringOffset(offsetOpt={OffsetOpt})", offsetOpt)
        match offsetOpt with
            capturingLogger.LogDebug("<<< Exiting addExistingStringOffset(offsetOpt={OffsetOpt})", offsetOpt)
        | Some(StringOffset offset) -> offset, true
        | None ->
            let idx = addStringValue value
            idx, false

    let addExistingStringOffsetOption (offsetOpt: StringOffset option) (valueOpt: string option) : int * bool =
        capturingLogger.LogDebug(">>> Entering addExistingStringOffsetOption(offsetOpt={OffsetOpt})", offsetOpt)
        match offsetOpt with
            capturingLogger.LogDebug("<<< Exiting addExistingStringOffsetOption(offsetOpt={OffsetOpt})", offsetOpt)
        | Some(StringOffset offset) -> offset, true
        | None ->
            match valueOpt with
            | Some v when not (String.IsNullOrEmpty v) -> strings.AddSharedEntry v, false
            | _ -> 0, false

    let addBlobBytes (bytes: byte[]) =
        capturingLogger.LogDebug(">>> Entering addBlobBytes(bytes={Bytes})", bytes)
        if obj.ReferenceEquals(bytes, null) || bytes.Length = 0 then
            capturingLogger.LogDebug("<<< Exiting addBlobBytes(bytes={Bytes})", bytes)
            0
        else
            blobs.AddSharedEntry bytes

    let addExistingBlobOffset (offsetOpt: BlobOffset option) (value: byte[]) : int * bool =
        capturingLogger.LogDebug(">>> Entering addExistingBlobOffset(offsetOpt={OffsetOpt})", offsetOpt)
        match offsetOpt with
            capturingLogger.LogDebug("<<< Exiting addExistingBlobOffset(offsetOpt={OffsetOpt})", offsetOpt)
        | Some(BlobOffset offset) -> offset, true
        | None ->
            let idx = addBlobBytes value
            idx, false

    /// Force-adds a GUID to this generation and returns its 1-based index in the
    /// cumulative GUID heap address space used by metadata handles.
    let forceAddGuidValue (value: Guid) =
        capturingLogger.LogDebug(">>> Entering forceAddGuidValue(value={Value})", value)
        priorGuidEntryCount + guids.AddSharedEntry(value.ToByteArray())

    let stringElement (token, isAbsolute) =
        capturingLogger.LogDebug(">>> Entering stringElement(token=<redacted>,isAbsolute={IsAbsolute})", isAbsolute)
        if isAbsolute then
            capturingLogger.LogDebug("<<< Exiting stringElement(token=<redacted>,isAbsolute={IsAbsolute})", isAbsolute)
            rowElementStringAbsolute token
        else
            rowElementString token

    let blobElement (token, isAbsolute) =
        capturingLogger.LogDebug(">>> Entering blobElement(token=<redacted>,isAbsolute={IsAbsolute})", isAbsolute)
        if isAbsolute then
            capturingLogger.LogDebug("<<< Exiting blobElement(token=<redacted>,isAbsolute={IsAbsolute})", isAbsolute)
            rowElementBlobAbsolute token
        else
            rowElementBlob token

    let encodeTypeDefOrRef (typeRef: TypeDefOrRef) =
        capturingLogger.LogDebug(">>> Entering encodeTypeDefOrRef(typeRef={TypeRef})", typeRef)
        match typeRef with
            capturingLogger.LogDebug("<<< Exiting encodeTypeDefOrRef(typeRef={TypeRef})", typeRef)
        | TDR_TypeDef(TypeDefHandle rowId) -> tdor_TypeDef, rowId
        | TDR_TypeRef(TypeRefHandle rowId) -> tdor_TypeRef, rowId
        | TDR_TypeSpec(TypeSpecHandle rowId) -> tdor_TypeSpec, rowId

    let buildStringHeapBytes () = strings.Bytes

    let buildBlobHeapBytes () = blobs.Bytes

    let buildGuidHeapBytes () =
        use ms = new MemoryStream()
        capturingLogger.LogDebug("buildGuidHeapBytes(): ms → {Ms}", ms)
        capturingLogger.LogDebug("buildGuidHeapBytes(): writer → {Writer}", writer)
        use writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen = true)

        // Roslyn zero-fills each delta #GUID stream through the prior cumulative heap
        // size, then appends this generation's entries. Module handles are cumulative,
        // so the zero prefix keeps handle N at byte offset (N - 1) * 16 in the stream.
        if heapOffsets.GuidHeapStart > 0 then
            writer.Write(Array.zeroCreate<byte> heapOffsets.GuidHeapStart)

        for entry in guids.Entries do
            if entry.Length = 16 then
                writer.Write(entry)
            else
                capturingLogger.LogDebug("<<< Exiting buildGuidHeapBytes()")
                invalidArg "entry" "GUID entries must be 16 bytes."

        if Environment.GetEnvironmentVariable("FSHARP_HOTRELOAD_TRACE_METADATA") = "1" then
            let dumpGuid (bytes: byte[]) =
                capturingLogger.LogDebug(">>> Entering dumpGuid(bytes={Bytes})", bytes)
                if bytes.Length >= 16 then
                    capturingLogger.LogDebug("<<< Exiting dumpGuid(bytes={Bytes})", bytes)
                    BitConverter.ToString(bytes, 0, 16)
                else
                    "<invalid>"

            printfn "[delta-guid-heap] priorEntries=%d addedEntries=%d" priorGuidEntryCount guids.Entries.Length

            guids.Entries
            |> Seq.mapi (fun idx b -> idx + 1, dumpGuid b)
            |> Seq.iter (fun (idx, g) -> printfn "[delta-guid-heap] idx=%d guidBytes=%s" idx g)

        writer.Flush()
        ms.ToArray()

    let buildUserStringHeapBytes () = userStrings.Bytes

    member _.AddModuleRow(name: string, nameOffsetOpt: StringOffset option, generation: int, moduleId: Guid, encId: Guid, encBaseId: Guid) =
        capturingLogger.LogDebug(">>> Entering AddModuleRow(name={Name},nameOffsetOpt={NameOffsetOpt},generation={Generation},moduleId={ModuleId},encId={EncId},encBaseId={EncBaseId})", name, nameOffsetOpt, generation, moduleId, encId, encBaseId)
        if moduleRows.Count = 0 then
            let nameToken =
                capturingLogger.LogDebug(">>> Entering nameToken()")
                match nameOffsetOpt with
                    capturingLogger.LogDebug("<<< Exiting nameToken()")
                | Some(StringOffset offset) -> offset, true
                | None -> addStringValue name, false
            // EnC Module rows use cumulative GUID handles. The delta stream is zero-padded
            // through prior generations, and these entries follow that prefix in stable order.
            let mvidIndex = forceAddGuidValue moduleId
            let encIdIndex = forceAddGuidValue encId

            // EncBaseId is handle 0 for generation 1; later generations append the previous EncId.
            let encBaseIdIndex =
                capturingLogger.LogDebug(">>> Entering encBaseIdIndex()")
                if encBaseId = System.Guid.Empty then
                    capturingLogger.LogDebug("<<< Exiting encBaseIdIndex()")
                    0
                else
                    forceAddGuidValue encBaseId

            if traceHeapOffsets.Value then
                printfn
                    "[fsharp-hotreload][module-row-write] generation=%d mvidIndex=%d encIdIndex=%d encBaseIdIndex=%d"
                    generation
                    mvidIndex
                    encIdIndex
                    encBaseIdIndex

            moduleRows.Add
                [|
                    rowElementUShort (uint16 generation)
                    stringElement nameToken
                    rowElementGuidAbsolute mvidIndex
                    rowElementGuidAbsolute encIdIndex
                    rowElementGuidAbsolute encBaseIdIndex
                |]

    /// Add a TypeDef table row per ECMA-335 II.22.37: Flags (4 bytes), TypeName,
    /// TypeNamespace (string heap), Extends (TypeDefOrRef coded index), FieldList,
    /// MethodList (simple indices). The member-list columns are written as 0 (Roslyn
    /// EnC parity): members are linked via the AddField/AddMethod EncLog entries.
    member _.AddTypeDefinitionRow(row: TypeDefinitionRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddTypeDefinitionRow(row={Row})", row)
        let nameToken = addExistingStringOffset row.NameOffset row.Name
        capturingLogger.LogDebug("<<< Exiting AddTypeDefinitionRow(row={Row})", row)
        let namespaceToken = addExistingStringOffset row.NamespaceOffset row.Namespace

        let extendsTag, extendsRow =
            capturingLogger.LogDebug(">>> Entering extendsTag(extendsRow={ExtendsRow})", extendsRow)
            match row.Extends with
                capturingLogger.LogDebug("<<< Exiting extendsTag(extendsRow={ExtendsRow})", extendsRow)
            | Some extends -> encodeTypeDefOrRef extends
            | None -> tdor_TypeDef, 0

        let rowElements =
            [|
                rowElementULong (int row.Attributes)
                stringElement nameToken
                stringElement namespaceToken
                rowElementTypeDefOrRef extendsTag extendsRow
                rowElementSimpleIndex TableNames.Field 0
                rowElementSimpleIndex TableNames.Method 0
            |]

        typeDefRows.Add rowElements

    /// Add a NestedClass table row per ECMA-335 II.22.32: NestedClass and
    /// EnclosingClass are both TypeDef row indices.
    member _.AddNestedClassRow(row: NestedClassRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddNestedClassRow(row={Row})", row)
        let rowElements =
            [|
                rowElementSimpleIndex TableNames.TypeDef row.NestedTypeDefRowId
                rowElementSimpleIndex TableNames.TypeDef row.EnclosingTypeDefRowId
            |]

        nestedClassRows.Add rowElements

    /// Add an InterfaceImpl table row per ECMA-335 II.22.23: Class (TypeDef row index)
    /// and Interface (TypeDefOrRef coded index).
    member _.AddInterfaceImplRow(row: InterfaceImplRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddInterfaceImplRow(row={Row})", row)
        let interfaceTag, interfaceRow = encodeTypeDefOrRef row.Interface
        capturingLogger.LogDebug("<<< Exiting AddInterfaceImplRow(row={Row})", row)

        let rowElements =
            [|
                rowElementSimpleIndex TableNames.TypeDef row.ClassTypeDefRowId
                rowElementTypeDefOrRef interfaceTag interfaceRow
            |]

        interfaceImplRows.Add rowElements

    /// Add a Constant table row per ECMA-335 II.22.9: Type (1-byte ELEMENT_TYPE code,
    /// physically encoded as a little-endian u2 whose high byte is the zero padding),
    /// Parent (HasConstant coded index) and Value (#Blob offset). The value blob always
    /// enters the DELTA blob heap (fresh-compile heap offsets are meaningless against
    /// the baseline+delta layout).
    member _.AddConstantRow(row: ConstantRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddConstantRow(row={Row})", row)
        let valueToken = addExistingBlobOffset None row.Value
        capturingLogger.LogDebug("<<< Exiting AddConstantRow(row={Row})", row)

        let rowElements =
            [|
                rowElementUShort (uint16 row.TypeCode)
                rowElementHasConstant row.Parent
                blobElement valueToken
            |]

        constantRows.Add rowElements

    /// Add a MethodImpl table row per ECMA-335 II.22.27: Class (TypeDef row index),
    /// MethodBody and MethodDeclaration (MethodDefOrRef coded indexes).
    member _.AddMethodImplRow(row: MethodImplRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddMethodImplRow(row={Row})", row)
        let rowElements =
            [|
                rowElementSimpleIndex TableNames.TypeDef row.ClassTypeDefRowId
                rowElementMethodDefOrRef row.MethodBody
                rowElementMethodDefOrRef row.MethodDeclaration
            |]

        methodImplRows.Add rowElements

    member _.AddMethodRow(row: MethodDefinitionRowInfo, body: MethodBodyUpdate) =
        capturingLogger.LogDebug(">>> Entering AddMethodRow(row={Row},body={Body})", row, body)
        let nameToken = addExistingStringOffset row.NameOffset row.Name

        capturingLogger.LogDebug("<<< Exiting AddMethodRow(row={Row},body={Body})", row, body)
        let signatureToken = addExistingBlobOffset row.SignatureOffset row.Signature

        let codeRva =
            capturingLogger.LogDebug(">>> Entering codeRva()")
            if body.CodeLength > 0 then
                capturingLogger.LogDebug("<<< Exiting codeRva()")
                body.CodeOffset
            else
                match row.CodeRva with
                | Some rva -> rva
                | None -> 0

        let rowElements =
            [|
                rowElementULong codeRva
                rowElementUShort (uint16 row.ImplAttributes)
                rowElementUShort (uint16 row.Attributes)
                stringElement nameToken
                blobElement signatureToken
                rowElementSimpleIndex TableNames.Param (row.FirstParameterRowId |> Option.defaultValue 0)
            |]

        methodRows.Add rowElements

    /// Add a Field table row per ECMA-335 II.22.15: Flags (2 bytes), Name (string
    /// heap), Signature (blob heap, FieldSig per II.23.2.4).
    member _.AddFieldRow(row: FieldDefinitionRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddFieldRow(row={Row})", row)
        let nameToken = addExistingStringOffset row.NameOffset row.Name
        capturingLogger.LogDebug("<<< Exiting AddFieldRow(row={Row})", row)
        let signatureToken = addExistingBlobOffset row.SignatureOffset row.Signature

        let rowElements =
            [|
                rowElementUShort (uint16 row.Attributes)
                stringElement nameToken
                blobElement signatureToken
            |]

        fieldRows.Add rowElements

    member _.AddParameterRow(row: ParameterDefinitionRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddParameterRow(row={Row})", row)
        // Validate parameter row per ECMA-335 II.22.33
        if row.RowId <= 0 then
            invalidArg "row" $"Parameter RowId must be > 0, got {row.RowId}"

        if row.SequenceNumber < 0 then
            capturingLogger.LogDebug("<<< Exiting AddParameterRow(row={Row})", row)
            invalidArg "row" $"Parameter SequenceNumber must be >= 0, got {row.SequenceNumber}"

        let nameToken = addExistingStringOffsetOption row.NameOffset row.Name

        let rowElements =
            [|
                rowElementUShort (uint16 row.Attributes)
                rowElementUShort (uint16 row.SequenceNumber)
                stringElement nameToken
            |]

        paramRows.Add rowElements

    member _.AddTypeReferenceRow(row: TypeReferenceRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddTypeReferenceRow(row={Row})", row)
        let nameToken = addExistingStringOffset row.NameOffset row.Name
        capturingLogger.LogDebug("<<< Exiting AddTypeReferenceRow(row={Row})", row)
        let namespaceToken = addExistingStringOffset row.NamespaceOffset row.Namespace

        let rowElements =
            [|
                rowElementResolutionScope row.ResolutionScope
                stringElement nameToken
                stringElement namespaceToken
            |]

        typeRefRows.Add rowElements

    member _.AddMemberReferenceRow(row: MemberReferenceRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddMemberReferenceRow(row={Row})", row)
        let nameToken = addExistingStringOffset row.NameOffset row.Name
        capturingLogger.LogDebug("<<< Exiting AddMemberReferenceRow(row={Row})", row)
        let signatureToken = addExistingBlobOffset row.SignatureOffset row.Signature

        let rowElements =
            [|
                rowElementMemberRefParent row.Parent
                stringElement nameToken
                blobElement signatureToken
            |]

        memberRefRows.Add rowElements

    member _.AddMethodSpecificationRow(row: MethodSpecificationRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddMethodSpecificationRow(row={Row})", row)
        let signatureToken = addExistingBlobOffset row.SignatureOffset row.Signature
        capturingLogger.LogDebug("<<< Exiting AddMethodSpecificationRow(row={Row})", row)

        let rowElements =
            [| rowElementMethodDefOrRef row.Method; blobElement signatureToken |]

        methodSpecRows.Add rowElements

    member _.AddTypeSpecificationRow(row: TypeSpecificationRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddTypeSpecificationRow(row={Row})", row)
        // TypeSpec row per ECMA-335 II.22.39: a single #Blob signature column.
        let signatureToken = addExistingBlobOffset row.SignatureOffset row.Signature
        let rowElements = [| blobElement signatureToken |]
        capturingLogger.LogDebug("<<< Exiting AddTypeSpecificationRow(row={Row})", row)
        typeSpecRows.Add rowElements

    member _.AddGenericParamRow(row: GenericParamRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddGenericParamRow(row={Row})", row)
        // GenericParam row per ECMA-335 II.22.20: Number, Flags, Owner
        // (TypeOrMethodDef coded index), Name.
        if row.RowId <= 0 then
            invalidArg "row" $"GenericParam RowId must be > 0, got {row.RowId}"

        if row.Number < 0 then
            capturingLogger.LogDebug("<<< Exiting AddGenericParamRow(row={Row})", row)
            invalidArg "row" $"GenericParam Number must be >= 0, got {row.Number}"

        let nameToken = addExistingStringOffset row.NameOffset row.Name

        let rowElements =
            [|
                rowElementUShort (uint16 row.Number)
                rowElementUShort (uint16 row.Attributes)
                rowElementTypeOrMethodDef row.Owner
                stringElement nameToken
            |]

        genericParamRows.Add rowElements

    /// Add a GenericParamConstraint table row per ECMA-335 II.22.21: Owner (GenericParam
    /// row index) and Constraint (TypeDefOrRef coded index).
    member _.AddGenericParamConstraintRow(row: GenericParamConstraintRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddGenericParamConstraintRow(row={Row})", row)
        let constraintTag, constraintRow = encodeTypeDefOrRef row.Constraint
        capturingLogger.LogDebug("<<< Exiting AddGenericParamConstraintRow(row={Row})", row)

        let rowElements =
            [|
                rowElementSimpleIndex TableNames.GenericParam row.OwnerGenericParamRowId
            capturingLogger.LogDebug(">>> Entering rowElements()")
            capturingLogger.LogDebug("<<< Exiting rowElements()")
                rowElementTypeDefOrRef constraintTag constraintRow
            |]

        genericParamConstraintRows.Add rowElements

    member _.AddAssemblyReferenceRow(row: AssemblyReferenceRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddAssemblyReferenceRow(row={Row})", row)
        let publicKeyToken =
            capturingLogger.LogDebug(">>> Entering publicKeyToken()")
            addExistingBlobOffset row.PublicKeyOrTokenOffset row.PublicKeyOrToken

        let nameToken = addExistingStringOffset row.NameOffset row.Name
        let cultureToken = addExistingStringOffsetOption row.CultureOffset row.Culture
        let hashToken = addExistingBlobOffset row.HashValueOffset row.HashValue

        let versionComponent value =
            capturingLogger.LogDebug(">>> Entering versionComponent(value={Value})", value)
            if value >= 0 && value <= 0xFFFF then uint16 value else 0us

        let rowElements =
            [|
                rowElementUShort (versionComponent row.Version.Major)
                rowElementUShort (versionComponent row.Version.Minor)
                rowElementUShort (versionComponent row.Version.Build)
                rowElementUShort (versionComponent row.Version.Revision)
                rowElementULong (int row.Flags)
                blobElement publicKeyToken
                stringElement nameToken
                stringElement cultureToken
                blobElement hashToken
            |]

        assemblyRefRows.Add rowElements

    member _.AddStandaloneSignatureRow(signatureBytes: byte[]) =
        capturingLogger.LogDebug(">>> Entering AddStandaloneSignatureRow(signatureBytes=<redacted>)")
        if not (isNull (box signatureBytes)) && signatureBytes.Length > 0 then
            capturingLogger.LogDebug("<<< Exiting AddStandaloneSignatureRow(signatureBytes=<redacted>)")
            let blobIndex = addBlobBytes signatureBytes
            let rowElements = [| blobElement (blobIndex, false) |]
            capturingLogger.LogDebug("AddStandaloneSignatureRow(signatureBytes=<redacted>): rowElements → {RowElements}", rowElements)
            standAloneSigRows.Add rowElements

    member _.AddCustomAttributeRow(row: CustomAttributeRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddCustomAttributeRow(row={Row})", row)
        let valueToken = addExistingBlobOffset row.ValueOffset row.Value
        capturingLogger.LogDebug("<<< Exiting AddCustomAttributeRow(row={Row})", row)

        let rowElements =
            [|
                rowElementHasCustomAttribute row.Parent
                rowElementCustomAttributeType row.Constructor
                blobElement valueToken
            |]

        customAttributeRows.Add rowElements

    member _.AddPropertyRow(row: PropertyDefinitionRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddPropertyRow(row={Row})", row)
        let nameToken = addExistingStringOffset row.NameOffset row.Name

        capturingLogger.LogDebug("<<< Exiting AddPropertyRow(row={Row})", row)
        let signatureToken = addExistingBlobOffset row.SignatureOffset row.Signature

        let rowElements =
            [|
                rowElementUShort (uint16 row.Attributes)
                stringElement nameToken
                blobElement signatureToken
            |]

        propertyRows.Add rowElements

    member _.AddEventRow(row: EventDefinitionRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddEventRow(row={Row})", row)
        let tdorTag, tdorRow = encodeTypeDefOrRef row.EventType
        capturingLogger.LogDebug("<<< Exiting AddEventRow(row={Row})", row)
        let nameToken = addExistingStringOffset row.NameOffset row.Name

        let rowElements =
            [|
                rowElementUShort (uint16 row.Attributes)
                stringElement nameToken
                rowElementTypeDefOrRef tdorTag tdorRow
            |]

        eventRows.Add rowElements

    member _.AddPropertyMapRow(row: PropertyMapRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddPropertyMapRow(row={Row})", row)
        let rowElements =
            [|
                rowElementSimpleIndex TableNames.TypeDef row.TypeDefRowId
                rowElementSimpleIndex TableNames.Property (row.FirstPropertyRowId |> Option.defaultValue 0)
            |]

        propertyMapRows.Add rowElements

    member _.AddEventMapRow(row: EventMapRowInfo) =
        capturingLogger.LogDebug(">>> Entering AddEventMapRow(row={Row})", row)
        let rowElements =
            [|
                rowElementSimpleIndex TableNames.TypeDef row.TypeDefRowId
                rowElementSimpleIndex TableNames.Event (row.FirstEventRowId |> Option.defaultValue 0)
            |]

        eventMapRows.Add rowElements

    member _.AddMethodSemanticsRow(row: MethodSemanticsMetadataUpdate) =
        capturingLogger.LogDebug(">>> Entering AddMethodSemanticsRow(row={Row})", row)
        let methodRowId = DeltaTokens.getRowNumber row.MethodToken
        capturingLogger.LogDebug("<<< Exiting AddMethodSemanticsRow(row={Row})", row)

        let assocTag, assocRowId =
            capturingLogger.LogDebug(">>> Entering assocTag(assocRowId={AssocRowId})", assocRowId)
            match row.AssociationInfo with
                capturingLogger.LogDebug("<<< Exiting assocTag(assocRowId={AssocRowId})", assocRowId)
            | MethodSemanticsAssociation.PropertyAssociation(_, propertyRowId) -> hs_Property, propertyRowId
            | MethodSemanticsAssociation.EventAssociation(_, eventRowId) -> hs_Event, eventRowId

        let rowElements =
            [|
                rowElementUShort (uint16 row.Attributes)
                rowElementSimpleIndex TableNames.Method methodRowId
                rowElementHasSemantics assocTag assocRowId
            |]

        methodSemanticsRows.Add rowElements

    /// Add an entry to the EncLog table.
    /// The EncLog records each modification made in this delta generation.
    /// Per ECMA-335 II.22.7, each entry contains a token and operation.
    member _.AddEncLogRow(table: TableName, rowId: int, operation: EditAndContinueOperation) =
        capturingLogger.LogDebug(">>> Entering AddEncLogRow(table={Table},rowId={RowId},operation={Operation})", table, rowId, operation)
        let token = DeltaTokens.makeToken table rowId
        let rowElements = [| rowElementULong token; rowElementULong operation.Value |]
        capturingLogger.LogDebug("<<< Exiting AddEncLogRow(table={Table},rowId={RowId},operation={Operation})", table, rowId, operation)
        capturingLogger.LogWarning("AddEncLogRow(table={Table},rowId={RowId},operation={Operation}): token → {Token}", table, rowId, operation, token)
        encLogRows.Add rowElements

    /// Add an entry to the EncMap table.
    /// The EncMap provides a sorted list of all tokens present in this delta.
    /// Per ECMA-335 II.22.6, entries are sorted by table then row.
    member _.AddEncMapRow(table: TableName, rowId: int) =
        capturingLogger.LogDebug(">>> Entering AddEncMapRow(table={Table},rowId={RowId})", table, rowId)
        let token = DeltaTokens.makeToken table rowId
        let rowElements = [| rowElementULong token |]
        capturingLogger.LogDebug("<<< Exiting AddEncMapRow(table={Table},rowId={RowId})", table, rowId)
        capturingLogger.LogWarning("AddEncMapRow(table={Table},rowId={RowId}): token → {Token}", table, rowId, token)
        encMapRows.Add rowElements

    member _.StringHeapBytes =
        capturingLogger.LogDebug(">>> Entering StringHeapBytes()")
        match stringHeapBytesCache with
            capturingLogger.LogDebug("<<< Exiting StringHeapBytes()")
        | Some bytes -> bytes
        | None ->
            let bytes = buildStringHeapBytes ()
            capturingLogger.LogDebug("StringHeapBytes(): bytes → {Bytes}", bytes)
            stringHeapBytesCache <- Some bytes
            bytes

    member _.StringHeapOffsets = strings.EntryOffsets

    member _.BlobHeapBytes =
        capturingLogger.LogDebug(">>> Entering BlobHeapBytes()")
        match blobHeapBytesCache with
            capturingLogger.LogDebug("<<< Exiting BlobHeapBytes()")
        | Some bytes -> bytes
        | None ->
            let bytes = buildBlobHeapBytes ()
            capturingLogger.LogDebug("BlobHeapBytes(): bytes → {Bytes}", bytes)
            blobHeapBytesCache <- Some bytes
            bytes

    member _.BlobHeapOffsets = blobs.EntryOffsets

    member _.GuidHeapBytes =
        capturingLogger.LogDebug(">>> Entering GuidHeapBytes()")
        match guidHeapBytesCache with
            capturingLogger.LogDebug("<<< Exiting GuidHeapBytes()")
        | Some bytes -> bytes
        | None ->
            let bytes = buildGuidHeapBytes ()
            capturingLogger.LogDebug("GuidHeapBytes(): bytes → {Bytes}", bytes)
            guidHeapBytesCache <- Some bytes
            bytes

    member _.UserStringHeapBytes =
        capturingLogger.LogDebug(">>> Entering UserStringHeapBytes()")
        match userStringHeapBytesCache with
            capturingLogger.LogDebug("<<< Exiting UserStringHeapBytes()")
        | Some bytes -> bytes
        | None ->
            let bytes = buildUserStringHeapBytes ()
            capturingLogger.LogDebug("UserStringHeapBytes(): bytes → {Bytes}", bytes)
            userStringHeapBytesCache <- Some bytes
            bytes

    member this.StringHeapSize = this.StringHeapBytes.Length

    member this.BlobHeapSize = this.BlobHeapBytes.Length

    member this.GuidHeapSize = this.GuidHeapBytes.Length

    member this.HeapSizes: MetadataHeapSizes =
        capturingLogger.LogDebug(">>> Entering HeapSizes(MetadataHeapSizes={MetadataHeapSizes})", MetadataHeapSizes)
        {
            StringHeapSize = this.StringHeapSize
            UserStringHeapSize = this.UserStringHeapBytes.Length
            BlobHeapSize = this.BlobHeapSize
            GuidHeapSize = this.GuidHeapSize
        capturingLogger.LogDebug("HeapSizes(MetadataHeapSizes={MetadataHeapSizes}): BlobHeapSize → {BlobHeapSize}", MetadataHeapSizes, BlobHeapSize)
        capturingLogger.LogDebug("HeapSizes(MetadataHeapSizes={MetadataHeapSizes}): GuidHeapSize → {GuidHeapSize}", MetadataHeapSizes, GuidHeapSize)
        capturingLogger.LogDebug("HeapSizes(MetadataHeapSizes={MetadataHeapSizes}): StringHeapSize → {StringHeapSize}", MetadataHeapSizes, StringHeapSize)
        capturingLogger.LogDebug("HeapSizes(MetadataHeapSizes={MetadataHeapSizes}): UserStringHeapSize → {UserStringHeapSize}", MetadataHeapSizes, UserStringHeapSize)
        capturingLogger.LogDebug("<<< Exiting HeapSizes(MetadataHeapSizes={MetadataHeapSizes})", MetadataHeapSizes)
        }

    member _.TableRows: TableRows =
        {
            Module = moduleRows.Entries
            TypeDef = typeDefRows.Entries
            capturingLogger.LogDebug(">>> Entering TableRows(TableRows={TableRows})", TableRows)
            NestedClass = nestedClassRows.Entries
            InterfaceImpl = interfaceImplRows.Entries
            Constant = constantRows.Entries
            MethodImpl = methodImplRows.Entries
            Field = fieldRows.Entries
            MethodDef = methodRows.Entries
            Param = paramRows.Entries
            TypeRef = typeRefRows.Entries
            MemberRef = memberRefRows.Entries
            MethodSpec = methodSpecRows.Entries
            TypeSpec = typeSpecRows.Entries
            GenericParam = genericParamRows.Entries
            GenericParamConstraint = genericParamConstraintRows.Entries
            AssemblyRef = assemblyRefRows.Entries
            StandAloneSig = standAloneSigRows.Entries
            CustomAttribute = customAttributeRows.Entries
            Property = propertyRows.Entries
            Event = eventRows.Entries
            PropertyMap = propertyMapRows.Entries
            EventMap = eventMapRows.Entries
            MethodSemantics = methodSemanticsRows.Entries
            EncLog = encLogRows.Entries
            capturingLogger.LogDebug("<<< Exiting TableRows(TableRows={TableRows})", TableRows)
            EncMap = encMapRows.Entries
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): Field → {Field}", TableRows, Field)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): TypeRef → {TypeRef}", TableRows, TypeRef)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): MethodSpec → {MethodSpec}", TableRows, MethodSpec)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): GenericParamConstraint → {GenericParamConstraint}", TableRows, GenericParamConstraint)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): MemberRef → {MemberRef}", TableRows, MemberRef)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): Event → {Event}", TableRows, Event)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): MethodSemantics → {MethodSemantics}", TableRows, MethodSemantics)
        capturingLogger.LogInformation("TableRows(TableRows={TableRows}): Property → {Property}", TableRows, Property)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): MethodDef → {MethodDef}", TableRows, MethodDef)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): CustomAttribute → {CustomAttribute}", TableRows, CustomAttribute)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): TypeDef → {TypeDef}", TableRows, TypeDef)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): GenericParam → {GenericParam}", TableRows, GenericParam)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): TypeSpec → {TypeSpec}", TableRows, TypeSpec)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): PropertyMap → {PropertyMap}", TableRows, PropertyMap)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): NestedClass → {NestedClass}", TableRows, NestedClass)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): Param → {Param}", TableRows, Param)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): EncMap → {EncMap}", TableRows, EncMap)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): EncLog → {EncLog}", TableRows, EncLog)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): Constant → {Constant}", TableRows, Constant)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): AssemblyRef → {AssemblyRef}", TableRows, AssemblyRef)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): Module → {Module}", TableRows, Module)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): MethodImpl → {MethodImpl}", TableRows, MethodImpl)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): InterfaceImpl → {InterfaceImpl}", TableRows, InterfaceImpl)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): StandAloneSig → {StandAloneSig}", TableRows, StandAloneSig)
        capturingLogger.LogDebug("TableRows(TableRows={TableRows}): EventMap → {EventMap}", TableRows, EventMap)
        }

    member _.HeapOffsets = heapOffsets

    /// Returns an array of row counts indexed by table number.
    /// Uses TableNames from BinaryConstants for ECMA-335 table indices.
    member _.TableRowCounts: int[] =
        let counts = Array.zeroCreate DeltaTokens.TableCount
        counts[TableNames.Module.Index] <- moduleRows.Count
        counts[TableNames.TypeDef.Index] <- typeDefRows.Count
        counts[TableNames.Nested.Index] <- nestedClassRows.Count
        counts[TableNames.InterfaceImpl.Index] <- interfaceImplRows.Count
        counts[TableNames.Constant.Index] <- constantRows.Count
        counts[TableNames.MethodImpl.Index] <- methodImplRows.Count
        counts[TableNames.Field.Index] <- fieldRows.Count
        counts[TableNames.Method.Index] <- methodRows.Count
        counts[TableNames.Param.Index] <- paramRows.Count
        counts[TableNames.TypeRef.Index] <- typeRefRows.Count
        counts[TableNames.MemberRef.Index] <- memberRefRows.Count
        counts[TableNames.MethodSpec.Index] <- methodSpecRows.Count
        counts[TableNames.TypeSpec.Index] <- typeSpecRows.Count
        counts[TableNames.GenericParam.Index] <- genericParamRows.Count
        counts[TableNames.GenericParamConstraint.Index] <- genericParamConstraintRows.Count
        counts[TableNames.AssemblyRef.Index] <- assemblyRefRows.Count
        counts[TableNames.StandAloneSig.Index] <- standAloneSigRows.Count
        counts[TableNames.CustomAttribute.Index] <- customAttributeRows.Count
        counts[TableNames.Property.Index] <- propertyRows.Count
        capturingLogger.LogDebug(">>> Entering TableRowCounts()")
        counts[TableNames.Event.Index] <- eventRows.Count
        counts[TableNames.PropertyMap.Index] <- propertyMapRows.Count
        counts[TableNames.EventMap.Index] <- eventMapRows.Count
        counts[TableNames.MethodSemantics.Index] <- methodSemanticsRows.Count
        counts[TableNames.ENCLog.Index] <- encLogRows.Count
        counts[TableNames.ENCMap.Index] <- encMapRows.Count
        capturingLogger.LogDebug("<<< Exiting TableRowCounts()")
        counts

    /// Add a user string literal to the delta's #US heap.
    /// The offset parameter is the ABSOLUTE offset from IL tokens (baseline size + delta-local offset).
    /// We convert to RELATIVE offset within the delta heap bytes, since the delta heap starts at 0
    /// but the stream header will indicate it represents data starting at heapOffsets.UserStringHeapStart.
    /// This matches how the runtime resolves tokens: absolute_token - stream_header_offset = position_in_delta_bytes.
    member _.AddUserStringLiteral(offset: int, value: string) =
        capturingLogger.LogDebug(">>> Entering AddUserStringLiteral(offset={Offset},value={Value})", offset, value)
        let start = heapOffsets.UserStringHeapStart
        // Use >= to properly compute relative offset when offset equals the heap start
        let relativeOffset = if offset >= start then offset - start else offset

        if traceHeapOffsets.Value then
            printfn
                "[fsharp-hotreload][heap-offsets] AddUserStringLiteral: absolute offset=%d, heapStart=%d, relative=%d, value=%A%s"
                offset
                start
                relativeOffset
                (value.Substring(0, min 20 value.Length))
                (if value.Length > 20 then "..." else "")

            if offset <= start then
                printfn
                    "[fsharp-hotreload][heap-offsets] WARNING: offset %d <= heapStart %d - this may indicate stale baseline!"
                    offset
                    start

        userStrings.AddEntry(relativeOffset, value)
        capturingLogger.LogDebug("<<< Exiting AddUserStringLiteral(offset={Offset},value={Value})", offset, value)
        userStringHeapBytesCache <- None

    // =========================================================================
    // IMetadataHeaps interface implementation
    // Provides unified heap access for code that works with both full assembly
    // and delta emission.
    // =========================================================================

    /// Get the IMetadataHeaps interface for unified heap access.
    member this.AsMetadataHeaps() : IMetadataHeaps =
        capturingLogger.LogDebug(">>> Entering AsMetadataHeaps()")
        { new IMetadataHeaps with
            member _.GetStringHeapIdx s = addStringValue s
            member _.GetBlobHeapIdx bytes = addBlobBytes bytes
            member _.GetGuidIdx info = guids.AddSharedEntry info
            member _.GetUserStringHeapIdx s = addUserStringValue s
        capturingLogger.LogDebug("<<< Exiting AsMetadataHeaps()")
        }
