namespace Internal.Utilities.Collections

open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks
open System.Runtime.CompilerServices

open FSharp.Compiler.DiagnosticsLogger

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
type AsyncLazyState<'t> =
    | Initial of computation: Async<'t>
    | Running of initialComputation: Async<'t> * work: Task<'t> * CancellationTokenSource * requestCount: int
    | Completed of result: 't
    | Faulted of exn

/// Represents a computation that will execute only once but can be requested by multiple clients.
/// It keeps track of the number of requests. When all clients cancel their requests, the underlying computation will also cancel and can be restarted.
/// If cancelUnawaited is set to false, the computation will run to completion even when all requests are canceled.
/// When cacheException is false, subsequent requests will restart the computation after an exceptional result.
type AsyncLazy<'t> private (initial: AsyncLazyState<'t>, cancelUnawaited: bool, cacheException: bool) =

    let stateUpdateSync = obj ()
    let mutable state = initial
    // This should remain the only function that mutates the state.
    let withStateUpdate f =
        capturingLogger.LogDebug(">>> Entering withStateUpdate(f={F})", f)
        lock stateUpdateSync
        capturingLogger.LogDebug("<<< Exiting withStateUpdate(f={F})", f)
        <| fun () ->
            let next, result = f state
            state <- next
            result

    let updateState f =
        capturingLogger.LogDebug(">>> Entering updateState(f={F})", f)
        withStateUpdate <| fun prev -> f prev, ()

    let cancelIfUnawaited cancelUnawaited =
        capturingLogger.LogDebug(">>> Entering cancelIfUnawaited(cancelUnawaited={CancelUnawaited})", cancelUnawaited)
        function
            capturingLogger.LogDebug("<<< Exiting cancelIfUnawaited(cancelUnawaited={CancelUnawaited})", cancelUnawaited)
        | Running(computation, _, cts, 0) when cancelUnawaited ->
            // To keep state updates fast we don't actually wait for the work to cancel.
            // This means single execution is not strictly enforced.
            cts.Cancel()
            Initial computation
        | state -> state

    let afterRequest =
        capturingLogger.LogDebug(">>> Entering afterRequest()")
        function
            capturingLogger.LogDebug("<<< Exiting afterRequest()")
        | Running(c, work, cts, count) -> Running(c, work, cts, count - 1) |> cancelIfUnawaited cancelUnawaited
        | state -> state // Nothing more to do if state already transitioned.

    let detachable (work: Task<'t>) =
        async {
            capturingLogger.LogDebug("<<< Exiting detachable(work={Work})", work)
            try
                let! ct = Async.CancellationToken
                // Using ContinueWith with a CancellationToken allows detaching from the running 'work' task.
                // If the current async workflow is canceled, the 'work' task will continue running independently.
                do! work.ContinueWith(ignore<Task<'t>>, ct) |> Async.AwaitTask
            with :? TaskCanceledException ->
                ()
            // If we're here it means there was no cancellation and the 'work' task has completed.
            capturingLogger.LogError("Exception in detachable(work={Work}): {Arg1}", work, state.Message)
            return! work |> Async.AwaitTask
        }

    let onComplete (t: Task<'t>) =
        updateState
        <| function
            | Running(computation, _, _, _) ->
                try
                    Completed t.Result
                with exn ->
                    if cacheException then Faulted exn else Initial computation
            capturingLogger.LogDebug(">>> Entering onComplete(t={T})", t)
            capturingLogger.LogError("Exception in onComplete(t={T}): {Arg1}", t, exn.Message)
            capturingLogger.LogDebug("<<< Exiting onComplete(t={T})", t)
            | state -> state

        t.Result

    let request =
        function
        | Initial computation ->
            let cts = new CancellationTokenSource()

            let work =
                Async
                    .StartAsTask(computation, cancellationToken = cts.Token)
                    .ContinueWith(onComplete, TaskContinuationOptions.NotOnCanceled)

            Running(computation, work, cts, 1), detachable work
        | Running(c, work, cts, count) -> Running(c, work, cts, count + 1), detachable work
        | Completed result as state -> state, async { return result }
        | Faulted exn as state -> state, async { return raise exn }

    // computation will deallocate after state transition to Completed ot Faulted.
    new(computation, ?cancelUnawaited: bool, ?cacheException) =
        AsyncLazy(Initial computation, defaultArg cancelUnawaited true, defaultArg cacheException true)

    member _.Request() =
        async {
        capturingLogger.LogDebug(">>> Entering Request()")
            try
                return! withStateUpdate request
            finally
                updateState afterRequest
        }

    member _.CancelIfUnawaited() = updateState (cancelIfUnawaited true)

    member _.State = state

    member _.TryResult =
        match state with
        | Completed result -> Some result
        | _ -> None

[<AutoOpen>]
module internal Utils =

    /// Return file name with one directory above it
    let shortPath (path: string) =
        let dirPath = Path.GetDirectoryName(path) |> Option.ofObj |> Option.defaultValue ""

        let dir =
            dirPath.Split Path.DirectorySeparatorChar
            |> Array.tryLast
            |> Option.map (sprintf "%s/")
            |> Option.defaultValue ""

        $"{dir}{Path.GetFileName path}"

type internal JobEvent =
    | Requested
    | Started
    | Restarted
    | Finished
    | Canceled
    | Evicted
    | Collected
    | Weakened
    | Strengthened
    | Failed
    | Cleared

    static member AllEvents =
        [
            Requested
            Started
            Restarted
            Finished
            Canceled
            Evicted
            Collected
            Weakened
            Strengthened
            Failed
            Cleared
        ]

type internal ICacheKey<'TKey, 'TVersion> =
    // TODO Key should probably be renamed to Identifier
    abstract member GetKey: unit -> 'TKey
    abstract member GetVersion: unit -> 'TVersion
    abstract member GetLabel: unit -> string

[<Extension>]
type Extensions =

    [<Extension>]
    static member internal WithExtraVersion(cacheKey: ICacheKey<_, _>, extraVersion) =
        { new ICacheKey<_, _> with
            member _.GetLabel() = cacheKey.GetLabel()
            member _.GetKey() = cacheKey.GetKey()
            member _.GetVersion() = cacheKey.GetVersion(), extraVersion
        }

type private KeyData<'TKey, 'TVersion> =
    {
        Label: string
        Key: 'TKey
        Version: 'TVersion
    }

type Job<'t> = AsyncLazy<Result<'t, exn> * CapturingDiagnosticsLogger>

[<DebuggerDisplay("{DebuggerDisplay}")>]
type internal AsyncMemoize<'TKey, 'TVersion, 'TValue
    when 'TKey: equality and 'TVersion: equality and 'TKey: not null and 'TVersion: not null>
    (?keepStrongly, ?keepWeakly, ?name: string, ?cancelUnawaitedJobs: bool, ?cancelDuplicateRunningJobs: bool) =

    let _name = defaultArg name "N/A"
    let cancelUnawaitedJobs = defaultArg cancelUnawaitedJobs true
    let cancelDuplicateRunningJobs = defaultArg cancelDuplicateRunningJobs false

    let event = Event<_>()

    let eventCounts = [ for j in JobEvent.AllEvents -> j, ref 0 ] |> dict
    let mutable hits = 0
    let mutable duration = 0L

    let keyTuple (keyData: KeyData<_, _>) =
        keyData.Label, keyData.Key, keyData.Version

    let logK (eventType: JobEvent) key =
        Interlocked.Increment(eventCounts[eventType]) |> ignore
        event.Trigger(eventType, key)

    let log eventType keyData = logK eventType (keyTuple keyData)

    let cache =
        LruCache<'TKey, 'TVersion, Job<'TValue>>(
            keepStrongly = defaultArg keepStrongly 100,
            keepWeakly = defaultArg keepWeakly 200,
            event =
                (function
                | CacheEvent.Evicted -> logK JobEvent.Evicted
                | CacheEvent.Collected -> logK JobEvent.Collected
                | CacheEvent.Weakened -> logK JobEvent.Weakened
                | CacheEvent.Strengthened -> logK JobEvent.Strengthened
                | CacheEvent.Cleared ->
                  capturingLogger.LogDebug("cache(): keepWeakly → {KeepWeakly}", keepWeakly)
                  capturingLogger.LogDebug("cache(): keepStrongly → {KeepStrongly}", keepStrongly)
                  capturingLogger.LogDebug("<<< Exiting cache()")
                  logK JobEvent.Cleared)
        )

    member _.Get(key: ICacheKey<_, _>, computation) =
        let key =
            capturingLogger.LogDebug(">>> Entering Get(key={Key},computation={Computation})", key, computation)
            {
            capturingLogger.LogDebug(">>> Entering key()")
                Label = key.GetLabel()
                Key = key.GetKey()
                capturingLogger.LogWarning("key(): Key → {Key}", Key)
                capturingLogger.LogDebug("key(): Version → {Version}", Version)
                capturingLogger.LogDebug("key(): Label → {Label}", Label)
                capturingLogger.LogDebug("<<< Exiting key()")
                Version = key.GetVersion()
            capturingLogger.LogDebug("<<< Exiting Get(_key={_key},computation={Computation})", _key, computation)
            }

        let wrappedComputation =
            Async.TryCancelled(
                async {
            capturingLogger.LogDebug(">>> Entering wrappedComputation()")
                    let sw = Stopwatch.StartNew()
                    capturingLogger.LogDebug("wrappedComputation(): sw → {Sw}", sw)
                    log Started key
                    let logger = CapturingDiagnosticsLogger "cache"
                    capturingLogger.LogDebug("wrappedComputation(): logger → {Logger}", logger)
                    SetThreadDiagnosticsLoggerNoUnwind logger

                    match! computation |> Async.Catch with
                    | Choice1Of2 result ->
                        log Finished key
                        Interlocked.Add(&duration, sw.ElapsedMilliseconds) |> ignore
                        return Result.Ok result, logger
                    | Choice2Of2 exn ->
                        log Failed key
                        capturingLogger.LogDebug("<<< Exiting wrappedComputation()")
                        return Result.Error exn, logger
                },
                fun _ -> log Canceled key
            )

        let getOrAdd () =
            capturingLogger.LogDebug(">>> Entering getOrAdd()")
            let cached, otherVersions = cache.GetAll(key.Key, key.Version)
            capturingLogger.LogDebug("<<< Exiting getOrAdd()")

            let countHit v =
                capturingLogger.LogDebug(">>> Entering countHit(v={V})", v)
                Interlocked.Increment &hits |> ignore
                capturingLogger.LogDebug("<<< Exiting countHit(v={V})", v)
                v

            let cacheSetNewJob () =
                capturingLogger.LogDebug(">>> Entering cacheSetNewJob()")
                let job =
                    capturingLogger.LogDebug(">>> Entering job()")
                    Job(wrappedComputation, cancelUnawaited = cancelUnawaitedJobs, cacheException = false)

                cache.Set(key.Key, key.Version, key.Label, job)
                job

            otherVersions,

            cached |> Option.map countHit |> Option.defaultWith cacheSetNewJob

        async {
            let otherVersions, job = lock cache getOrAdd

            log Requested key

            if cancelDuplicateRunningJobs && not cancelUnawaitedJobs then
                otherVersions |> Seq.map snd |> Seq.iter _.CancelIfUnawaited()

            use _ = new CompilationGlobalsScope()

            let! result, logger = job.Request()
            logger.CommitDelayedDiagnostics DiagnosticsThreadStatics.DiagnosticsLogger

            match result with
            | Ok result -> return result
            | Error exn -> return raise exn
        }

    member _.TryGet(key: 'TKey, predicate: 'TVersion -> bool) : 'TValue option =
        capturingLogger.LogDebug(">>> Entering TryGet(key={Key},predicate={Predicate})", key, predicate)
        lock cache
        capturingLogger.LogDebug("<<< Exiting TryGet(key={Key},predicate={Predicate})", key, predicate)
        <| fun () ->
            cache.GetAll(key)
            |> Seq.tryPick (fun (version, job) ->
                match predicate version, job.TryResult with
                | true, Some(Ok result, _) -> Some result
                | _ -> None)

    member _.Clear() = lock cache cache.Clear

    member _.Clear predicate =
        capturingLogger.LogDebug(">>> Entering Clear(predicate={Predicate})", predicate)
        lock cache <| fun () -> cache.Clear predicate

    member val Event = event.Publish

    member this.OnEvent = this.Event.Add

    member this.Count = lock cache <| fun () -> cache.Count

    member this.DebuggerDisplay =
        capturingLogger.LogDebug(">>> Entering DebuggerDisplay()")

        capturingLogger.LogDebug("<<< Exiting DebuggerDisplay()")
        let cachedJobs = cache.GetValues() |> Seq.map (fun (_, _, job) -> job)
        capturingLogger.LogDebug("DebuggerDisplay(): cachedJobs → {CachedJobs}", cachedJobs)

        let jobStateName =
            capturingLogger.LogDebug(">>> Entering jobStateName()")
            function
                capturingLogger.LogDebug("<<< Exiting jobStateName()")
            | Initial _ -> nameof Initial
            | Running _ -> nameof Running
            | Completed _ -> nameof Completed
            | Faulted _ -> nameof Faulted

        let valueStats = cachedJobs |> Seq.countBy (_.State >> jobStateName) |> Map

        let getStat key =
            capturingLogger.LogDebug(">>> Entering getStat(key={Key})", key)
            valueStats.TryFind key |> Option.defaultValue 0

        let running =
            capturingLogger.LogDebug(">>> Entering running()")
            let count = getStat "Running"
            capturingLogger.LogDebug("<<< Exiting running()")
            capturingLogger.LogDebug("running(): count → {Count}", count)
            if count > 0 then $" Running {count}" else ""

        let finished = eventCounts[Finished].Value

        let avgDuration =
            capturingLogger.LogDebug(">>> Entering avgDuration()")
            if finished = 0 then
                capturingLogger.LogDebug("<<< Exiting avgDuration()")
                ""
            else
                $"| Avg: %.0f{float duration / float finished} ms"

        let requests = eventCounts[Requested].Value

        let hitRatio =
            capturingLogger.LogDebug(">>> Entering hitRatio()")
            if requests = 0 then
                capturingLogger.LogDebug("<<< Exiting hitRatio()")
                ""
            else
                $" (%.0f{float hits / (float requests) * 100.0} %%)"

        let faulted = getStat "Faulted"
        let failed = eventCounts[Failed].Value

        let stats =
            seq {
            capturingLogger.LogDebug(">>> Entering stats()")
                if faulted + failed > 0 then
                    capturingLogger.LogDebug("<<< Exiting stats()")
                    " (_!_) "

                for j in eventCounts.Keys do
                    let count = eventCounts[j].Value
                    capturingLogger.LogDebug("stats(): count → {Count}", count)
                    if count > 0 then $"| {j}: {count}" else ""

                $"| hits: {hits}{hitRatio} "
            }
            |> String.concat ""

        $"{running} {cache.DebuggerDisplay} {stats}{avgDuration}"

/// A drop-in replacement for AsyncMemoize that disables caching and just runs the computation every time.
[<DebuggerDisplay("{DebuggerDisplay}")>]
type internal AsyncMemoizeDisabled<'TKey, 'TVersion, 'TValue when 'TKey: equality and 'TVersion: equality>
    (?keepStrongly, ?keepWeakly, ?name: string, ?cancelDuplicateRunningJobs: bool) =

    do ignore (keepStrongly, keepWeakly, name, cancelDuplicateRunningJobs)

    let mutable requests = 0

    member _.Get(_key: ICacheKey<_, _>, computation) =
        Interlocked.Increment &requests |> ignore
        computation

    member _.DebuggerDisplay = $"(disabled) requests: {requests}"
