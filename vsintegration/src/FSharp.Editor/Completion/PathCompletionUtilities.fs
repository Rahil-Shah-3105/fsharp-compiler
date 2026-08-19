// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.Editor

open System
open System.IO

use _logBlock = Logger.LogBlock(LogEditorFunctionId.Classification_Syntactic)
module PathCompletionUtilities =

    let GetPathThroughLastSlash (quotedPath: string, quotedPathStart: int, position: int) =
        _logBlock.LogDebug(">>> Entering GetPathThroughLastSlash(quotedPath={QuotedPath},quotedPathStart={QuotedPathStart},position={Position})", quotedPath, quotedPathStart, position)
        let quoteLength = "\"".Length
        _logBlock.LogDebug("<<< Exiting GetPathThroughLastSlash(quotedPath={QuotedPath},quotedPathStart={QuotedPathStart},position={Position})", quotedPath, quotedPathStart, position)
        _logBlock.LogDebug("GetPathThroughLastSlash(quotedPath={QuotedPath},quotedPathStart={QuotedPathStart},position={Position}): quoteLength → {QuoteLength}", quotedPath, quotedPathStart, position, quoteLength)
        let positionInQuotedPath = position - quotedPathStart

        let path =
            _logBlock.LogDebug(">>> Entering path()")
            quotedPath.Substring(quoteLength, positionInQuotedPath - quoteLength).Trim()

        let afterLastSlashIndex =
            _logBlock.LogDebug(">>> Entering afterLastSlashIndex()")
            let position = Math.Min(path.Length, path.Length - 1)
            let index = path.LastIndexOf(Path.DirectorySeparatorChar, position)
            _logBlock.LogDebug("<<< Exiting afterLastSlashIndex()")
            _logBlock.LogDebug("afterLastSlashIndex(): position → {Position}", position)
            if index >= 0 then index + 1 else -1

        if afterLastSlashIndex >= 0 then
            path.Substring(0, afterLastSlashIndex)
        else
            path

    let EndsWithQuote (quotedPath: string) =
        _logBlock.LogDebug(">>> Entering EndsWithQuote(quotedPath={QuotedPath})", quotedPath)
        quotedPath.Length >= 2 && quotedPath.[quotedPath.Length - 1] = '"'
