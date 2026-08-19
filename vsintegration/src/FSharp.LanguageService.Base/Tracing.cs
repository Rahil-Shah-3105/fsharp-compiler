// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService {
	private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    internal static class Tracing {

        [ConditionalAttribute("LANGTRACE")]
        public static void TraceRef(object obj, string msg) {
			_logger.LogDebug(">>> Entering TraceRef(obj={Obj},msg={Msg})", obj, msg);
            if (obj == null) return;
            IntPtr pUnk = Marshal.GetIUnknownForObject(obj);
			_logger.LogDebug("TraceRef(obj={Obj},msg={Msg}): pUnk → {PUnk}", obj, msg, pUnk);
            obj = null;
            Marshal.Release(pUnk);
            TraceRef(pUnk, msg);
			_logger.LogDebug("<<< Exiting TraceRef(obj={Obj},msg={Msg})", obj, msg);
        }
        [ConditionalAttribute("LANGTRACE")]
        public static void TraceRef(IntPtr pUnk, string msg) {
			_logger.LogDebug(">>> Entering TraceRef(pUnk={PUnk},msg={Msg})", pUnk, msg);
            GC.Collect(); // collect any outstanding RCW or CCW's.
            if (pUnk == IntPtr.Zero) return;
            Marshal.AddRef(pUnk);
            int count = Marshal.Release(pUnk);
            Trace.WriteLine(msg + ": 0x" + pUnk.ToString("x") + "(ref=" + count + ")");
			_logger.LogDebug("<<< Exiting TraceRef(pUnk={PUnk},msg={Msg})", pUnk, msg);
        }
    }
}
