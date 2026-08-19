// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module internal Internal.Utilities.XmlAdapters

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
//Replacement for: System.Security.SecurityElement.Escape(line) All platforms
let s_escapeChars = [| '<'; '>'; '\"'; '\''; '&' |]

let getEscapeSequence c =
    capturingLogger.LogDebug(">>> Entering getEscapeSequence(c={C})", c)
    match c with
        capturingLogger.LogDebug("<<< Exiting getEscapeSequence(c={C})", c)
    | '<' -> "&lt;"
    | '>' -> "&gt;"
    | '\"' -> "&quot;"
    | '\'' -> "&apos;"
    | '&' -> "&amp;"
    | ch -> ch.ToString()

let escape str = String.collect getEscapeSequence str
