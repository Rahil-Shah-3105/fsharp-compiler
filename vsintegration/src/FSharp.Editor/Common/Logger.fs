// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.Diagnostics.Tracing

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
type LogEditorFunctionId =
    | Classification_Semantic = 1
    | Classification_Syntactic = 2
    | LanguageService_HandleCommandLineArgs = 3
    | LanguageService_UpdateProjectInfo = 4
    | Completion_ShouldTrigger = 5
    | Completion_ProvideCompletionsAsync = 6
    | Completion_GetDescriptionAsync = 7
    | Completion_GetChangeAsync = 9

/// This is for ETW tracing across FSharp.Editor.
[<Sealed; EventSource(Name = "FSharpEditor")>]
type FSharpEditorEventSource() =
    inherit EventSource()

    static let instance = new FSharpEditorEventSource()
    static member Instance = instance

    [<Event(1)>]
    member this.Log(functionId: LogEditorFunctionId) =
        _logBlock.LogDebug(">>> Entering Log(functionId={FunctionId})", functionId)
        if this.IsEnabled() then
            _logBlock.LogDebug("<<< Exiting Log(functionId={FunctionId})", functionId)
            this.WriteEvent(1, int functionId)

    [<Event(2)>]
    member this.LogMessage(message: string, functionId: LogEditorFunctionId) =
        _logBlock.LogDebug(">>> Entering LogMessage(message={Message},functionId={FunctionId})", message, functionId)
        if this.IsEnabled() then
            _logBlock.LogDebug("<<< Exiting LogMessage(message={Message},functionId={FunctionId})", message, functionId)
            this.WriteEvent(2, message, int functionId)

    [<Event(3)>]
    member this.BlockStart(functionId: LogEditorFunctionId) =
        _logBlock.LogDebug(">>> Entering BlockStart(functionId={FunctionId})", functionId)
        if this.IsEnabled() then
            _logBlock.LogDebug("<<< Exiting BlockStart(functionId={FunctionId})", functionId)
            this.WriteEvent(3, int functionId)

    [<Event(4)>]
    member this.BlockStop(functionId: LogEditorFunctionId) =
        _logBlock.LogDebug(">>> Entering BlockStop(functionId={FunctionId})", functionId)
        if this.IsEnabled() then
            _logBlock.LogDebug("<<< Exiting BlockStop(functionId={FunctionId})", functionId)
            this.WriteEvent(4, int functionId)

    [<Event(5)>]
    member this.BlockMessageStart(message: string, functionId: LogEditorFunctionId) =
        _logBlock.LogDebug(">>> Entering BlockMessageStart(message={Message},functionId={FunctionId})", message, functionId)
        if this.IsEnabled() then
            _logBlock.LogDebug("<<< Exiting BlockMessageStart(message={Message},functionId={FunctionId})", message, functionId)
            this.WriteEvent(5, message, int functionId)

    [<Event(6)>]
    member this.BlockMessageStop(message: string, functionId: LogEditorFunctionId) =
        _logBlock.LogDebug(">>> Entering BlockMessageStop(message={Message},functionId={FunctionId})", message, functionId)
        if this.IsEnabled() then
            _logBlock.LogDebug("<<< Exiting BlockMessageStop(message={Message},functionId={FunctionId})", message, functionId)
            this.WriteEvent(6, message, int functionId)

[<RequireQualifiedAccess>]
module Logger =

    let Log (functionId) =
        FSharpEditorEventSource.Instance.Log(functionId)

    let LogMessage message functionId =
        FSharpEditorEventSource.Instance.LogMessage(message, functionId)

    let LogBlockStart (functionId) =
        _logBlock.LogDebug(">>> Entering LogBlockStart(functionId={FunctionId})", functionId)
        FSharpEditorEventSource.Instance.BlockStart(functionId)

    let LogBlockStop (functionId) =
        _logBlock.LogDebug(">>> Entering LogBlockStop(functionId={FunctionId})", functionId)
        FSharpEditorEventSource.Instance.BlockStop(functionId)

    let LogBlockMessageStart message functionId =
        _logBlock.LogDebug(">>> Entering LogBlockMessageStart(message={Message},functionId={FunctionId})", message, functionId)
        FSharpEditorEventSource.Instance.BlockMessageStart(message, functionId)

    let LogBlockMessageStop message functionId =
        _logBlock.LogDebug(">>> Entering LogBlockMessageStop(message={Message},functionId={FunctionId})", message, functionId)
        FSharpEditorEventSource.Instance.BlockMessageStop(message, functionId)

    let LogBlock (functionId) =
        FSharpEditorEventSource.Instance.BlockStart(functionId)

        { new IDisposable with
            _logBlock.LogDebug(">>> Entering LogBlock(functionId={FunctionId})", functionId)
            member _.Dispose() =
                _logBlock.LogDebug("<<< Exiting LogBlock(functionId={FunctionId})", functionId)
                FSharpEditorEventSource.Instance.BlockStop(functionId)
        }

    let LogBlockMessage message functionId =
        FSharpEditorEventSource.Instance.BlockMessageStart(message, functionId)

        { new IDisposable with
            _logBlock.LogDebug(">>> Entering LogBlockMessage(message={Message},functionId={FunctionId})", message, functionId)
            member _.Dispose() =
                _logBlock.LogDebug("<<< Exiting LogBlockMessage(message={Message},functionId={FunctionId})", message, functionId)
                _logBlock.LogDebug(">>> Entering Dispose()")
                FSharpEditorEventSource.Instance.BlockMessageStop(message, functionId)
        }
