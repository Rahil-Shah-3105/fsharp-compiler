// LinkedList uses nulls, so we need to disable the nullability warnings for this file.
namespace FSharp.Compiler.Caches

open System
open System.Collections.Generic
open System.Collections.Concurrent
open System.Threading
open System.Diagnostics
open System.Diagnostics.Metrics

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
module CacheMetrics =
    let Meter = FSharp.Compiler.Diagnostics.Metrics.Meter
    let adds = Meter.CreateCounter<int64>("adds", "count")
    let updates = Meter.CreateCounter<int64>("updates", "count")
    let hits = Meter.CreateCounter<int64>("hits", "count")
    let misses = Meter.CreateCounter<int64>("misses", "count")
    let evictions = Meter.CreateCounter<int64>("evictions", "count")
    let evictionFails = Meter.CreateCounter<int64>("eviction-fails", "count")

    let allCounters = [ adds; updates; hits; misses; evictions; evictionFails ]

    let creations = Meter.CreateCounter<int64>("creations", "count")
    let disposals = Meter.CreateCounter<int64>("disposals", "count")

    let mkTags (name: string) =
        capturingLogger.LogDebug(">>> Entering mkTags(name={Name})", name)
        // Avoid TagList(ReadOnlySpan<...>) to support net472 runtime
        // Only the cache name is tagged: a per-instance id would be published on every measurement,
        // inflating the tag payload sent to any connected exporter for no in-process benefit.
        let mutable tags = TagList()
        capturingLogger.LogDebug("mkTags(name={Name}): tags → {Tags}", name, tags)
        tags.Add("name", box name)
        capturingLogger.LogDebug("<<< Exiting mkTags(name={Name})", name)
        tags

    let Add (tags: inref<TagList>) = adds.Add(1L, &tags)
    let Update (tags: inref<TagList>) = updates.Add(1L, &tags)
    let Hit (tags: inref<TagList>) = hits.Add(1L, &tags)
    let Miss (tags: inref<TagList>) = misses.Add(1L, &tags)
    let Eviction (tags: inref<TagList>) = evictions.Add(1L, &tags)
    let EvictionFail (tags: inref<TagList>) = evictionFails.Add(1L, &tags)
    let Created (tags: inref<TagList>) = creations.Add(1L, &tags)
    let Disposed (tags: inref<TagList>) = disposals.Add(1L, &tags)

    type Stats() =
        let totals = Map [ for counter in allCounters -> counter.Name, ref 0L ]
        let total key = totals[key].Value

        let mutable ratio = Double.NaN

        let updateRatio () =
            capturingLogger.LogDebug(">>> Entering updateRatio()")
            ratio <- float (total hits.Name) / float (total hits.Name + total misses.Name)

        member _.Incr key v =
            capturingLogger.LogDebug(">>> Entering Incr(key={Key},v={V})", key, v)
            assert (totals.ContainsKey key)
            Interlocked.Add(totals[key], v) |> ignore

            capturingLogger.LogDebug("<<< Exiting Incr(key={Key},v={V})", key, v)
            if key = hits.Name || key = misses.Name then
                updateRatio ()

        member _.GetTotals() =
            capturingLogger.LogDebug(">>> Entering GetTotals()")
            [ for k in totals.Keys -> k, total k ] |> Map.ofList

        member _.Ratio = ratio

        override _.ToString() =
            let parts =
                capturingLogger.LogDebug(">>> Entering parts()")
                [
                    for kv in totals do
                        yield $"{kv.Key}={kv.Value.Value}"
                    if not (Double.IsNaN ratio) then
                        yield $"hit-ratio={ratio:P2}"
                capturingLogger.LogDebug("<<< Exiting parts()")
                ]

            String.Join(", ", parts)

    let statsByName = ConcurrentDictionary<string, Stats>()

    let getStatsByName name =
        capturingLogger.LogDebug(">>> Entering getStatsByName(name={Name})", name)
        statsByName.GetOrAdd(name, fun _ -> Stats())

    let getTotalsByName name = (getStatsByName name).GetTotals()

    let getRatioByName name = (getStatsByName name).Ratio

    let ListenToAll () =
        capturingLogger.LogDebug(">>> Entering ListenToAll()")
        let listener = new MeterListener()

        capturingLogger.LogDebug("ListenToAll(): listener → {Listener}", listener)
        for instrument in allCounters do
            listener.EnableMeasurementEvents instrument

        listener.SetMeasurementEventCallback(fun instrument v tags _ ->
            match tags[0].Value with
            | :? string as name ->
                let stats = getStatsByName name
                stats.Incr instrument.Name v
            | _ -> assert false)

        listener.Start()
        capturingLogger.LogDebug("<<< Exiting ListenToAll()")
        listener :> IDisposable

    let StatsToString () =
        capturingLogger.LogDebug(">>> Entering StatsToString()")
        let headers = [ "Cache name"; "hit-ratio" ] @ (allCounters |> List.map _.Name)
        capturingLogger.LogDebug("<<< Exiting StatsToString()")
        capturingLogger.LogDebug("StatsToString(): headers → {Headers}", headers)

        let rows =
            capturingLogger.LogDebug(">>> Entering rows()")
            [
                for kv in statsByName do
                    let name = kv.Key
                    let stats = kv.Value
                    let totals = stats.GetTotals()

                    [
                        yield name
                        yield $"{stats.Ratio:P2}"
                        for c in allCounters do
                            yield $"{totals[c.Name]}"
                    capturingLogger.LogDebug("rows(): name → {Name}", name)
                    capturingLogger.LogDebug("rows(): totals → {Totals}", totals)
                    capturingLogger.LogDebug("<<< Exiting rows()")
                    ]
            ]

        FSharp.Compiler.Diagnostics.Metrics.printTable headers rows

    let CaptureStatsAndWriteToConsole () =
        let listener = ListenToAll()

        { new IDisposable with
            capturingLogger.LogDebug(">>> Entering CaptureStatsAndWriteToConsole()")
            member _.Dispose() =
                listener.Dispose()
                capturingLogger.LogDebug("<<< Exiting CaptureStatsAndWriteToConsole()")
                Console.WriteLine(StatsToString())
        }

[<RequireQualifiedAccess>]
type EvictionMode =
    | NoEviction
    | Immediate
    | MailboxProcessor

[<Struct; RequireQualifiedAccess; NoComparison; NoEquality>]
type CacheOptions<'Key> =
    {
        /// Total capacity, determines the size of the underlying store.
        TotalCapacity: int

        /// Safety margin size as a percentage of TotalCapacity.
        HeadroomPercentage: int

        /// Mechanism to use for evicting items from the cache.
        EvictionMode: EvictionMode

        /// Comparer to use for keys.
        Comparer: IEqualityComparer<'Key>
    }

module CacheOptions =
    let forceImmediate =
        capturingLogger.LogDebug(">>> Entering forceImmediate()")
        try
            capturingLogger.LogDebug("<<< Exiting forceImmediate()")
            Environment.GetEnvironmentVariable("FSharp_CacheEvictionImmediate") <> null
        with _ ->
            capturingLogger.LogError("Exception in forceImmediate(): {Arg0}", _.Message)
            false

    let defaultEvictionMode =
        capturingLogger.LogDebug(">>> Entering defaultEvictionMode()")
        if forceImmediate then
            capturingLogger.LogDebug("<<< Exiting defaultEvictionMode()")
            EvictionMode.Immediate
        else
            EvictionMode.MailboxProcessor

    let getDefault comparer =
        capturingLogger.LogDebug(">>> Entering getDefault(comparer={Comparer})", comparer)
        {
            CacheOptions.TotalCapacity = 1024
            CacheOptions.HeadroomPercentage = 50
            CacheOptions.EvictionMode = defaultEvictionMode
            capturingLogger.LogDebug("getDefault(comparer={Comparer}): CacheOptions.Comparer → {Arg1}", comparer, CacheOptions.Comparer)
            capturingLogger.LogDebug("getDefault(comparer={Comparer}): CacheOptions.TotalCapacity → {Arg1}", comparer, CacheOptions.TotalCapacity)
            capturingLogger.LogDebug("getDefault(comparer={Comparer}): CacheOptions.EvictionMode → {Arg1}", comparer, CacheOptions.EvictionMode)
            capturingLogger.LogDebug("getDefault(comparer={Comparer}): CacheOptions.HeadroomPercentage → {Arg1}", comparer, CacheOptions.HeadroomPercentage)
            capturingLogger.LogDebug("<<< Exiting getDefault(comparer={Comparer})", comparer)
            CacheOptions.Comparer = comparer
        }

    let getReferenceIdentity () = getDefault HashIdentity.Reference

    let withNoEviction options =
        { options with
            capturingLogger.LogDebug(">>> Entering withNoEviction(options={Options})", options)
            capturingLogger.LogDebug("withNoEviction(options={Options}): CacheOptions.EvictionMode → {Arg1}", options, CacheOptions.EvictionMode)
            capturingLogger.LogDebug("<<< Exiting withNoEviction(options={Options})", options)
            CacheOptions.EvictionMode = EvictionMode.NoEviction
        }

// It is important that this is not a struct, because LinkedListNode holds a reference to it,
// and it holds the reference to that Node, in a circular way.
[<Sealed; NoComparison; NoEquality>]
[<DebuggerDisplay("{ToString()}")>]
type CachedEntity<'Key, 'Value> =
    val mutable private key: 'Key
    val mutable private value: 'Value

    [<DefaultValue(false)>]
    val mutable private node: LinkedListNode<CachedEntity<'Key, 'Value>>

    private new(key, value) = { key = key; value = value }

    member this.Node = this.node
    member this.Key = this.key
    member this.Value = this.value

    member this.UpdateValue(value: 'Value) = this.value <- value

    static member Create(key: 'Key, value: 'Value) =
        let entity = CachedEntity(key, value)
        // The contract is that each CachedEntity always has a LinkedListNode referencing itself.
        entity.node <- LinkedListNode(entity)
        entity

    override this.ToString() = $"{this.Key}"

[<Struct>]
type EvictionQueueMessage<'Entity, 'Target> =
    | Add of 'Entity * 'Target
    | Update of 'Entity

[<Sealed; NoComparison; NoEquality>]
[<DebuggerDisplay("{DebugDisplay()}")>]
type Cache<'Key, 'Value when 'Key: not null> internal (options: CacheOptions<'Key>, ?name) =

    do
        if options.TotalCapacity < 0 then
            invalidArg "Capacity" "Capacity must be positive"

        if options.HeadroomPercentage < 0 then
            invalidArg "HeadroomPercentage" "HeadroomPercentage must be positive"

    let name = defaultArg name (Guid.NewGuid().ToString())

    // Determine evictable headroom as the percentage of total capcity, since we want to not resize the dictionary.
    let headroom =
        capturingLogger.LogDebug(">>> Entering headroom()")
        int (float options.TotalCapacity * float options.HeadroomPercentage / 100.0)

    // Non-evictable capacity.
    let capacity = options.TotalCapacity - headroom

    let mutable store =
        capturingLogger.LogDebug(">>> Entering mutable(store={Store})", store)
        ConcurrentDictionary<'Key, CachedEntity<'Key, 'Value>>(Environment.ProcessorCount, capacity, options.Comparer)

    let evictionQueue = LinkedList<CachedEntity<'Key, 'Value>>()

    let evicted = Event<_>()
    let evictionFailed = Event<_>()

    let tags = CacheMetrics.mkTags name

    // Track disposal state (0 = not disposed, 1 = disposed)
    let mutable disposed = 0

    let mutable deadKeysCount = 0

    // Keys with unreliable identity can prevent eviction, taking up space in the cache.
    // In such case we rebuild the store to remove dead keys.
    let rebuildStore () =
        capturingLogger.LogDebug(">>> Entering rebuildStore()")
        let newStore =
            capturingLogger.LogDebug(">>> Entering newStore()")
            ConcurrentDictionary<'Key, CachedEntity<'Key, 'Value>>(Environment.ProcessorCount, capacity, options.Comparer)

        for entity in evictionQueue do
            newStore.TryAdd(entity.Key, entity) |> ignore

        Interlocked.Exchange(&store, newStore) |> ignore

    let processEvictionMessage msg =
        capturingLogger.LogDebug(">>> Entering processEvictionMessage(msg={Msg})", msg)
        match msg with
        | EvictionQueueMessage.Add(entity: CachedEntity<_, _>, target) when isNull entity.Node.List ->
            evictionQueue.AddLast(entity.Node)
            // store has been rebuilt while this message was in the queue.
            if store <> target then
                store.TryAdd(entity.Key, entity) |> ignore

            // Evict one immediately if necessary.
            if evictionQueue.Count > capacity then
                let first = nonNull evictionQueue.First
                evictionQueue.Remove(first)

                match store.TryRemove(first.Value.Key) with
                | true, _ ->
                    CacheMetrics.Eviction &tags
                    evicted.Trigger()
                | _ ->
                    CacheMetrics.EvictionFail &tags
                    evictionFailed.Trigger()
                    deadKeysCount <- deadKeysCount + 1

                    if deadKeysCount > headroom / 2 then
                        rebuildStore ()

        | EvictionQueueMessage.Update entity when entity.Node.List = evictionQueue ->
            // Just move this node to the end of the list.
            evictionQueue.Remove(entity.Node)
            capturingLogger.LogDebug("<<< Exiting processEvictionMessage(msg={Msg})", msg)
            evictionQueue.AddLast(entity.Node)

        // Store updates are not synchronized with evictionQueue. It is possible the entity is no longer in the queue or already added.
        | _ -> ()

    let startEvictionProcessor ct =
        MailboxProcessor.Start(
            (fun mb ->
                let rec processNext () =
                    async {
                    capturingLogger.LogDebug(">>> Entering startEvictionProcessor(ct={Ct})", ct)
                        let! message = mb.Receive()
                        capturingLogger.LogDebug(">>> Entering processNext()")
                        processEvictionMessage message
                        capturingLogger.LogDebug("<<< Exiting startEvictionProcessor(ct={Ct})", ct)
                        capturingLogger.LogDebug("<<< Exiting processNext()")
                        return! processNext ()
                    }

                processNext ()),
            ct
        )

    let immediate msg =
        capturingLogger.LogDebug(">>> Entering immediate(msg={Msg})", msg)
        lock evictionQueue <| fun () -> processEvictionMessage msg

    let post, disposeEvictionProcessor =
        capturingLogger.LogDebug(">>> Entering post(disposeEvictionProcessor={DisposeEvictionProcessor})", disposeEvictionProcessor)
        match options.EvictionMode with
            capturingLogger.LogDebug("<<< Exiting post(disposeEvictionProcessor={DisposeEvictionProcessor})", disposeEvictionProcessor)
        | EvictionMode.NoEviction -> ignore, ignore
        | EvictionMode.Immediate -> immediate, ignore
        | EvictionMode.MailboxProcessor ->
            let cts = new CancellationTokenSource()
            capturingLogger.LogDebug("post(disposeEvictionProcessor={DisposeEvictionProcessor}): cts → {Cts}", disposeEvictionProcessor, cts)
            let evictionProcessor = startEvictionProcessor cts.Token
            let post = evictionProcessor.Post

            let dispose () =
                capturingLogger.LogDebug(">>> Entering dispose()")
                cts.Cancel()
                cts.Dispose()
                capturingLogger.LogDebug("<<< Exiting dispose()")
                evictionProcessor.Dispose()

            post, dispose

    do CacheMetrics.Created &tags

    member val Evicted = evicted.Publish
    member val EvictionFailed = evictionFailed.Publish

    member _.TryGetValue(key: 'Key, value: outref<'Value>) =
        capturingLogger.LogDebug(">>> Entering TryGetValue(key={Key},value={Value})", key, value)
        match store.TryGetValue(key) with
            capturingLogger.LogDebug("<<< Exiting TryGetValue(key={Key},value={Value})", key, value)
        | true, entity ->
            CacheMetrics.Hit &tags
            post (EvictionQueueMessage.Update entity)
            value <- entity.Value
            true
        | _ ->
            CacheMetrics.Miss &tags
            value <- Unchecked.defaultof<'Value>
            false

    member _.TryAdd(key: 'Key, value: 'Value) =
        capturingLogger.LogDebug(">>> Entering TryAdd(key={Key},value={Value})", key, value)
        let entity = CachedEntity.Create(key, value)

        capturingLogger.LogDebug("TryAdd(key={Key},value={Value}): entity → {Entity}", key, value, entity)
        let added = store.TryAdd(key, entity)
        capturingLogger.LogDebug("TryAdd(key={Key},value={Value}): added → {Added}", key, value, added)

        if added then
            CacheMetrics.Add &tags
            capturingLogger.LogDebug("<<< Exiting TryAdd(key={Key},value={Value})", key, value)
            post (EvictionQueueMessage.Add(entity, store))

        added

    member _.GetOrAdd(key, valueFactory) =
        capturingLogger.LogDebug(">>> Entering GetOrAdd(key={Key},valueFactory={ValueFactory})", key, valueFactory)
        let mutable wasMiss = false
        capturingLogger.LogDebug("<<< Exiting GetOrAdd(key={Key},valueFactory={ValueFactory})", key, valueFactory)

        let makeEntity key =
            capturingLogger.LogDebug(">>> Entering makeEntity(key={Key})", key)
            wasMiss <- true
            let entity = CachedEntity.Create(key, valueFactory key)
            capturingLogger.LogDebug("<<< Exiting makeEntity(key={Key})", key)
            capturingLogger.LogDebug("makeEntity(key={Key}): entity → {Entity}", key, entity)
            entity

        let result = store.GetOrAdd(key, makeEntity)

        if wasMiss then
            post (EvictionQueueMessage.Add(result, store))
            CacheMetrics.Add &tags
            CacheMetrics.Miss &tags
        else
            post (EvictionQueueMessage.Update result)
            CacheMetrics.Hit &tags

        result.Value

    member _.AddOrUpdate(key, value) =
        capturingLogger.LogDebug(">>> Entering AddOrUpdate(key={Key},value={Value})", key, value)
        capturingLogger.LogDebug("AddOrUpdate(key={Key},value={Value}): addValue → {AddValue}", key, value, addValue)
        let addValue = CachedEntity.Create(key, value)
        capturingLogger.LogDebug("<<< Exiting AddOrUpdate(key={Key},value={Value})", key, value)

        let updateValue (_: 'Key) (oldEntity: CachedEntity<_, _>) =
            oldEntity.UpdateValue(value)
            oldEntity

        let result = store.AddOrUpdate(key, addValue, updateValue)

        // Returned value tells us if the entity was added or updated.
        if Object.ReferenceEquals(addValue, result) then
            CacheMetrics.Add &tags
            post (EvictionQueueMessage.Add(addValue, store))
        else
            CacheMetrics.Update &tags
            post (EvictionQueueMessage.Update result)

    member _.Dispose() =
        if Interlocked.Exchange(&disposed, 1) = 0 then
            disposeEvictionProcessor ()
            CacheMetrics.Disposed &tags

    interface IDisposable with
        member this.Dispose() =
            this.Dispose()
            GC.SuppressFinalize(this)

    // Finalizer to ensure eviction loop is cancelled if Dispose wasn't called.
    override this.Finalize() = this.Dispose()

#if DEBUG
    // Shows the totals aggregated for this cache's name. Populated only while a metrics listener
    // (CacheMetrics.ListenToAll, e.g. under --times or the editor's metrics view) is running.
    member _.DebugDisplay() =
        (CacheMetrics.getStatsByName name).ToString()
#endif
