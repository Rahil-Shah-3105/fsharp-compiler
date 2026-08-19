namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Runtime.Caching
open Microsoft.CodeAnalysis
open CancellableTasks

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
[<Sealed; NoComparison; NoEquality>]
type DocumentCache<'Value when 'Value: not struct>(name: string, ?cacheItemPolicy: CacheItemPolicy) =

    [<Literal>]
    let defaultSlidingExpiration = 2.

    let cache = new MemoryCache(name)

    let policy =
        _logBlock.LogDebug(">>> Entering policy()")
        defaultArg cacheItemPolicy (CacheItemPolicy(SlidingExpiration = (TimeSpan.FromSeconds defaultSlidingExpiration)))

    new(name: string, slidingExpirationSeconds: float) =
        new DocumentCache<'Value>(name, CacheItemPolicy(SlidingExpiration = (TimeSpan.FromSeconds slidingExpirationSeconds)))

    member _.TryGetValueAsync(doc: Document) =
        _logBlock.LogDebug(">>> Entering TryGetValueAsync(doc={Doc})", doc)
        cancellableTask {
            let! ct = CancellableTask.getCancellationToken ()
            let! currentVersion = doc.GetTextVersionAsync ct

            match cache.Get(doc.Id.ToString()) with
            | null -> return ValueNone
            | :? (VersionStamp * 'Value) as value ->
                if fst value = currentVersion then
                    return ValueSome(snd value)
                else
                    return ValueNone
            | _ -> return ValueNone
        _logBlock.LogError("Exception in TryGetValueAsync(doc={Doc}): {Arg1}", doc, value.getMessage())
        }

    member _.SetAsync(doc: Document, value: 'Value) =
        cancellableTask {
            _logBlock.LogDebug("<<< Exiting SetAsync(doc={Doc},value={Value})", doc, value)
            let! ct = CancellableTask.getCancellationToken ()
            let! currentVersion = doc.GetTextVersionAsync ct
            do cache.Set(doc.Id.ToString(), (currentVersion, value), policy)
        }

    interface IDisposable with
        member _.Dispose() = cache.Dispose()
