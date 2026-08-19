// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.OLE.Interop;
using System;
using System.Collections;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using System.IO;
using System.Globalization;
using VsCommands = Microsoft.VisualStudio.VSConstants.VSStd97CmdID;
using VsCommands2K = Microsoft.VisualStudio.VSConstants.VSStd2KCmdID;
using System.Collections.Generic;
using Microsoft.VisualStudio.FSharp.LanguageService.Resources;

using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.FSharp.Control;

namespace Microsoft.VisualStudio.FSharp.LanguageService
{
    internal enum Severity
    {
        Hint,
        Warning,
        Error,
        Fatal
    };

    internal struct CommentInfo
    {
        private string lineStart;
        private string blockStart;
        private string blockEnd;
        private bool useLineComments;


        internal string LineStart
        {
            get
            {
                return this.lineStart;
            }
            set
            {
                this.lineStart = value;
            }
        }

        internal string BlockStart
        {
            get
            {
                return this.blockStart;
            }
            set
            {
                this.blockStart = value;
            }
        }

        internal string BlockEnd
        {
            get
            {
                return this.blockEnd;
            }
            set
            {
                this.blockEnd = value;
            }
        }

        internal bool UseLineComments
        {
            get
            {
                return this.useLineComments;
            }
            set
            {
                this.useLineComments = value;
            }
        }

    }

    internal static class SourceConstants
    {
        internal static int HiddenRegionCookie = 25;
    }

    //===================================================================================
    // Default Implementations
    //===================================================================================
    /// <summary>
    /// Source represents one source file and manages the parsing and intellisense on this file
    /// and keeping things like the drop down combos in sync with the source and so on.
    /// </summary>
    abstract internal class FSharpSourceBase_DEPRECATED : ISource, IVsTextLinesEvents, IVsHiddenTextClient, IVsUserDataEvents
    {
        private LanguageService_DEPRECATED service;
        private IVsTextLines textLines;
        private Colorizer colorizer;
        private CompletionSet completionSet;
        private TextSpan dirtySpan;
        private MethodData methodData;
        private ExpansionProvider expansionProvider;
        private NativeMethods.ConnectionPointCookie textLinesEvents;
        private NativeMethods.ConnectionPointCookie userDataEvents;
        private IVsTextColorState colorState;
        private IVsHiddenTextSession hiddenTextSession;
        private BackgroundRequest_DEPRECATED lastBraceMatchRequest = null;
        private string originalFileName = null;

        private bool doOutlining;
        private int openCount;
        private int lastOnIdleRequestDuration; // How long did the last completed OnIdle request take?
        static internal WORDEXTFLAGS WholeToken = (WORDEXTFLAGS)0x1000;
        private IntPtr pUnkTextLines;
        private bool disposed = false;
        private DateTime openedTime;

        protected IVsEditorAdaptersFactoryService getEditorAdapter()
        {
			_logger.LogDebug(">>> Entering getEditorAdapter()");
            var componentModel = (IComponentModel)service.Site.GetService(typeof(SComponentModel));
			_logger.LogDebug("getEditorAdapter(): componentModel → {ComponentModel}", componentModel);
			_logger.LogDebug("<<< Exiting getEditorAdapter()");
            return componentModel.GetService<IVsEditorAdaptersFactoryService>();
        }

        internal FSharpSourceBase_DEPRECATED(LanguageService_DEPRECATED service, IVsTextLines textLines, Colorizer colorizer)
        {
		_logger.LogDebug(">>> Entering FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer})", service, textLines, colorizer);
#if LANGTRACE
            Tracing.TraceRef(textLines, "Source.textLines");
#endif
            this.service = service;
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): service → {Service1}", service, textLines, colorizer, service);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): this.service → {Arg3}", service, textLines, colorizer, this.service);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): colorizer → {Colorizer1}", service, textLines, colorizer, colorizer);
            this.textLines = textLines;
            // REVIEW: why the next line? RCW in this.textLines holds IUnknown already. (released in Dispose correctly though)
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): textLines → {TextLines1}", service, textLines, colorizer, textLines);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): this.textLines → {Arg3}", service, textLines, colorizer, this.textLines);
            pUnkTextLines = Marshal.GetIUnknownForObject(this.textLines); //so it can't get disposed on us
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): pUnkTextLines → {PUnkTextLines}", service, textLines, colorizer, pUnkTextLines);
            this.colorizer = colorizer;
            this.completionSet = this.CreateCompletionSet();
            this.methodData = new MethodData(this.service.Site);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): this.colorizer → {Arg3}", service, textLines, colorizer, this.colorizer);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): completionSet → {CompletionSet}", service, textLines, colorizer, completionSet);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): methodData → {MethodData}", service, textLines, colorizer, methodData);
            this.colorState = (IVsTextColorState)textLines;
            // track source changes
            this.textLinesEvents = new NativeMethods.ConnectionPointCookie(textLines, this, typeof(IVsTextLinesEvents));
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): colorState → {ColorState}", service, textLines, colorizer, colorState);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): textLinesEvents → {TextLinesEvents}", service, textLines, colorizer, textLinesEvents);
            this.userDataEvents = new NativeMethods.ConnectionPointCookie(textLines, this, typeof(IVsUserDataEvents));

			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): userDataEvents → {UserDataEvents}", service, textLines, colorizer, userDataEvents);
            this.doOutlining = this.service.Preferences.AutoOutlining;
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): this.doOutlining → {Arg3}", service, textLines, colorizer, this.doOutlining);
            if (this.doOutlining)
            {
                GetHiddenTextSession();
            }
            this.expansionProvider = GetExpansionProvider();
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): expansionProvider → {ExpansionProvider}", service, textLines, colorizer, expansionProvider);

            this.lastOnIdleRequestDuration = 0;
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): lastOnIdleRequestDuration → {LastOnIdleRequestDuration}", service, textLines, colorizer, lastOnIdleRequestDuration);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): this.lastOnIdleRequestDuration → {Arg3}", service, textLines, colorizer, this.lastOnIdleRequestDuration);

            this.openedTime = System.DateTime.UtcNow;
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): openedTime → {OpenedTime}", service, textLines, colorizer, openedTime);
			_logger.LogDebug("FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer}): this.openedTime → {Arg3}", service, textLines, colorizer, this.openedTime);
			_logger.LogDebug("<<< Exiting FSharpSourceBase_DEPRECATED(service={Service},textLines={TextLines},colorizer={Colorizer})", service, textLines, colorizer);
        }

        ~FSharpSourceBase_DEPRECATED()
        {
#if LANGTRACE
            Trace.WriteLine("~Source");
#endif
        }

        public DateTime OpenedTime
        {
            get { return this.openedTime; }
        }

        public IVsTextColorState ColorState
        {
            get { return this.colorState; }
            set { this.colorState = value; }
        }

        public LanguageService_DEPRECATED LanguageService
        {
            get { return this.service; }
        }

        public CompletionSet CompletionSet
        {
            get { return this.completionSet; }
        }

        public Colorizer GetColorizer()
        {
			_logger.LogDebug(">>> Entering GetColorizer()");
			_logger.LogDebug("<<< Exiting GetColorizer()");
            return this.colorizer;
        }

        public void Recolorize(int startLine, int endLine)
        {
			_logger.LogDebug(">>> Entering Recolorize(startLine={StartLine},endLine={EndLine})", startLine, endLine);
            if (this.colorState != null && this.GetLineCount() > 0)
            {
                int lastLine = this.GetLineCount() - 1;
				_logger.LogDebug("Recolorize(startLine={StartLine},endLine={EndLine}): lastLine → {LastLine}", startLine, endLine, lastLine);
                startLine = Math.Min(startLine, lastLine);
				_logger.LogDebug("Recolorize(startLine={StartLine},endLine={EndLine}): startLine → {StartLine1}", startLine, endLine, startLine);
                endLine = Math.Min(endLine, lastLine);
				_logger.LogDebug("Recolorize(startLine={StartLine},endLine={EndLine}): endLine → {EndLine1}", startLine, endLine, endLine);
                this.colorState.ReColorizeLines(startLine, endLine);
            }
			_logger.LogDebug("<<< Exiting Recolorize(startLine={StartLine},endLine={EndLine})", startLine, endLine);
        }

        public AuthoringSink CreateAuthoringSink(BackgroundRequestReason reason, int line, int col)
        {
			_logger.LogDebug(">>> Entering CreateAuthoringSink(reason={Reason},line={Line},col={Col})", reason, line, col);
            int maxErrors = this.service.Preferences.MaxErrorMessages;
			_logger.LogDebug("<<< Exiting CreateAuthoringSink(reason={Reason},line={Line},col={Col})", reason, line, col);
            return new AuthoringSink(reason, line, col, maxErrors);
        }

        public CompletionSet CreateCompletionSet()
        {
			_logger.LogDebug(">>> Entering CreateCompletionSet()");
			_logger.LogDebug(">>> Entering CompletionSet(imageList={ImageList},source={Source})", imageList, source);
			_logger.LogDebug("CompletionSet(imageList={ImageList},source={Source}): source → {Source1}", imageList, source, source);
			_logger.LogDebug("<<< Exiting CompletionSet(imageList={ImageList},source={Source})", imageList, source);
			_logger.LogDebug("<<< Exiting CreateCompletionSet()");
            return new CompletionSet(this.service.GetImageList(), this);
        }


        public LanguageService_DEPRECATED Service { get { return this.service; } }


        public ExpansionProvider GetExpansionProvider()
        {
			_logger.LogDebug(">>> Entering GetExpansionProvider()");
            if (this.expansionProvider == null && this.service != null)
            {
                this.expansionProvider = this.service.CreateExpansionProvider(this);
				_logger.LogDebug("GetExpansionProvider(): expansionProvider → {ExpansionProvider}", expansionProvider);
            }
			_logger.LogDebug("<<< Exiting GetExpansionProvider()");
            return this.expansionProvider;
        }

        /// <devdiv>returns true if either CompletionSet or MethodData is being displayed.</devdiv>
        public bool IsCompletorActive
        {
            get
            {
                return (this.completionSet != null && this.completionSet.IsDisplayed) ||
                    (this.methodData != null && this.methodData.IsDisplayed);
            }
        }

        public void DismissCompletor()
        {
			_logger.LogDebug(">>> Entering DismissCompletor()");
            if (this.completionSet != null && this.completionSet.IsDisplayed)
            {
                this.completionSet.Close();
            }
            if (this.methodData != null && this.methodData.IsDisplayed)
            {
                this.methodData.Close();
            }
			_logger.LogDebug("<<< Exiting DismissCompletor()");
        }

        public void Open()
        {
			_logger.LogDebug(">>> Entering Open()");
            this.openCount++;
			_logger.LogDebug("<<< Exiting Open()");
        }

        public bool Close()
        {
#if LANGTRACE
            Trace.WriteLine("Source::Close");
#endif
            if (--this.openCount == 0)
            {
                return true;
            }
            return false;
        }

        // Overridden in source.fs, it calls this base implementation
        public virtual void Dispose()
        {
		_logger.LogDebug(">>> Entering Dispose()");
#if LANGTRACE
            Trace.WriteLine("Source::Cleanup");
#endif
            this.disposed = true;
			_logger.LogDebug("Dispose(): this.disposed → {Arg0}", this.disposed);
            try
            {
                if (this.textLinesEvents != null)
                {
                    this.textLinesEvents.Dispose();
                    this.textLinesEvents = null;
					_logger.LogDebug("Dispose(): textLinesEvents → {TextLinesEvents}", textLinesEvents);
					_logger.LogDebug("Dispose(): this.textLinesEvents → {Arg0}", this.textLinesEvents);
                }
            }
            finally
            {
                try
                {
                    if (this.userDataEvents != null)
                    {
                        this.userDataEvents.Dispose();
                        this.userDataEvents = null;
						_logger.LogDebug("Dispose(): userDataEvents → {UserDataEvents}", userDataEvents);
						_logger.LogDebug("Dispose(): this.userDataEvents → {Arg0}", this.userDataEvents);
                    }
                }
                finally
                {
                    try
                    {
                        if (this.hiddenTextSession != null)
                        {
                            // We can't throw or exit here because we need to call Dispose on the
                            // other members that need to be disposed.
                            this.hiddenTextSession.UnadviseClient();
                            // This is causing a debug assert in service\env\msenv\textmgr\vrlist.cpp
                            // at line 1997 in CVisibleRegionList::Terminate
                            //this.hiddenTextSession.Terminate();
                            this.hiddenTextSession = null;
							_logger.LogDebug("Dispose(): hiddenTextSession → {HiddenTextSession}", hiddenTextSession);
							_logger.LogDebug("Dispose(): this.hiddenTextSession → {Arg0}", this.hiddenTextSession);
                        }
                    }
                    finally
                    {
                        try
                        {
                            if (this.methodData != null)
                            {
                                this.methodData.Dispose();
                                this.methodData = null;
								_logger.LogDebug("Dispose(): methodData → {MethodData}", methodData);
								_logger.LogDebug("Dispose(): this.methodData → {Arg0}", this.methodData);
                            }
                        }
                        finally
                        {
                            try
                            {
                                if (this.completionSet != null)
                                {
                                    this.completionSet.Dispose();
                                    this.completionSet = null;
									_logger.LogDebug("Dispose(): completionSet → {CompletionSet}", completionSet);
									_logger.LogDebug("Dispose(): this.completionSet → {Arg0}", this.completionSet);
                                }
                            }
                            finally
                            {
                                    try
                                    {
                                        this.service = null;
										_logger.LogDebug("Dispose(): service → {Service}", service);
										_logger.LogDebug("Dispose(): this.service → {Arg0}", this.service);
                                        if (this.colorizer != null)
                                        {
                                            // The colorizer is owned by the core text editor, so we don't close it, the core text editor
                                            // does that for us when it is ready to do so.
                                            //colorizer.CloseColorizer();
                                            this.colorizer = null;
											_logger.LogDebug("Dispose(): colorizer → {Colorizer}", colorizer);
											_logger.LogDebug("Dispose(): this.colorizer → {Arg0}", this.colorizer);
                                        }
                                    }
                                    finally
                                    {
                                        this.colorState = null;
										_logger.LogDebug("Dispose(): colorState → {ColorState}", colorState);
										_logger.LogDebug("Dispose(): this.colorState → {Arg0}", this.colorState);
                                        try
                                        {
                                            if (this.expansionProvider != null)
                                            {
                                                this.expansionProvider.Dispose();
                                                this.expansionProvider = null;
												_logger.LogDebug("Dispose(): expansionProvider → {ExpansionProvider}", expansionProvider);
												_logger.LogDebug("Dispose(): this.expansionProvider → {Arg0}", this.expansionProvider);
                                            }

                                        }
                                        finally
                                        {
                                            // Sometimes OnCloseSource is called when language service is changed, (for example
                                            // when you save the file with a different file extension) in which case we cannot 
                                            // null out the site because that will cause a crash inside msenv.dll.
                                            //            if (this.textLines != null) {
                                            //                ((IObjectWithSite)this.textLines).SetSite(null);
                                            //            }
                                            if (this.textLines != null)
                                            {
                                                this.textLines = null;
												_logger.LogDebug("Dispose(): textLines → {TextLines}", textLines);
												_logger.LogDebug("Dispose(): this.textLines → {Arg0}", this.textLines);
                                                Marshal.Release(pUnkTextLines);
                                            }
                                        }
                                    }
                            }
                        }
                    }
                }
            }
			_logger.LogDebug("<<< Exiting Dispose()");
        }

        public bool IsClosed
        {
            get { return this.textLines == null; }
        }


        public IVsTextLines GetTextLines()
        {
			_logger.LogDebug(">>> Entering GetTextLines()");
			_logger.LogDebug("<<< Exiting GetTextLines()");
            return this.textLines;
        }
        public int GetLineLength(int line)
        {
			_logger.LogDebug(">>> Entering GetLineLength(line={Line})", line);
            int len;
            NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(line, out len));
			_logger.LogDebug("<<< Exiting GetLineLength(line={Line})", line);
            return len;
        }

        public int GetLineCount()
        {
			_logger.LogDebug(">>> Entering GetLineCount()");
            int count;
            NativeMethods.ThrowOnFailure(this.textLines.GetLineCount(out count));
			_logger.LogDebug("<<< Exiting GetLineCount()");
            return count;
        }

        public int GetPositionOfLineIndex(int line, int col)
        {
			_logger.LogDebug(">>> Entering GetPositionOfLineIndex(line={Line},col={Col})", line, col);
            int position;
            NativeMethods.ThrowOnFailure(this.textLines.GetPositionOfLineIndex(line, col, out position));
			_logger.LogDebug("<<< Exiting GetPositionOfLineIndex(line={Line},col={Col})", line, col);
            return position;
        }
        public void GetLineIndexOfPosition(int position, out int line, out int col)
        {
			_logger.LogDebug(">>> Entering GetLineIndexOfPosition(position={Position})", position);
            NativeMethods.ThrowOnFailure(this.textLines.GetLineIndexOfPosition(position, out line, out col));
			_logger.LogDebug("<<< Exiting GetLineIndexOfPosition(position={Position})", position);
        }

        public string GetLine(int line)
        {
			_logger.LogDebug(">>> Entering GetLine(line={Line})", line);
            int len;
            NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(line, out len));
			_logger.LogDebug("<<< Exiting GetLine(line={Line})", line);
            return GetText(line, 0, line, len);
        }
        public string GetText()
        {
			_logger.LogDebug(">>> Entering GetText()");
            int endLine, endCol;
            NativeMethods.ThrowOnFailure(this.textLines.GetLastLineIndex(out endLine, out endCol));
			_logger.LogDebug("<<< Exiting GetText()");
			_logger.LogDebug("<<< Exiting GetText(startLine={StartLine},startCol={StartCol},endLine={EndLine},endCol={EndCol})", startLine, startCol, endLine, endCol);
			_logger.LogDebug("<<< Exiting GetText(span={Span})", span);
            return GetText(0, 0, endLine, endCol);
        }

        public string GetText(int startLine, int startCol, int endLine, int endCol)
        {
            string text;
            Debug.Assert(TextSpanHelper.ValidCoord(this, startLine, startCol) && TextSpanHelper.ValidCoord(this, endLine, endCol));
            NativeMethods.ThrowOnFailure(this.textLines.GetLineText(startLine, startCol, endLine, endCol, out text));
            return text;
        }

        public string GetText(TextSpan span)
        {
            return GetText(span.iStartLine, span.iStartIndex, span.iEndLine, span.iEndIndex);
        }

        public string GetTextUpToLine(int line)
        {
			_logger.LogDebug(">>> Entering GetTextUpToLine(line={Line})", line);
            Debug.Assert(TextSpanHelper.ValidCoord(this, line, 0));
            int lastLine;
            NativeMethods.ThrowOnFailure(this.textLines.GetLineCount(out lastLine));
            lastLine--;
            if (line > 0) lastLine = Math.Min(line, lastLine);
            int lastIdx;
            NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(lastLine, out lastIdx));
			_logger.LogDebug("<<< Exiting GetTextUpToLine(line={Line})", line);
            return GetText(0, 0, lastLine, lastIdx);
        }

        public void SetText(string newText)
        {
			_logger.LogDebug(">>> Entering SetText(newText={NewText})", newText);
            int endLine, endCol;
            NativeMethods.ThrowOnFailure(this.textLines.GetLastLineIndex(out endLine, out endCol));
            int len = (newText == null) ? 0 : newText.Length;
			_logger.LogDebug("SetText(newText={NewText}): len → {Len}", newText, len);
            IntPtr pText = Marshal.StringToCoTaskMemAuto(newText);
			_logger.LogDebug("SetText(newText={NewText}): pText → {PText}", newText, pText);
            try
            {
                NativeMethods.ThrowOnFailure(this.textLines.ReplaceLines(0, 0, endLine, endCol, pText, len, null));
            }
            finally
            {
                Marshal.FreeCoTaskMem(pText);
            }
			_logger.LogDebug("<<< Exiting SetText(newText={NewText})", newText);
        }

        public void SetText(TextSpan span, string newText)
        {
			_logger.LogDebug(">>> Entering SetText(span={Span},newText={NewText})", span, newText);
            this.SetText(span.iStartLine, span.iStartIndex, span.iEndLine, span.iEndIndex, newText);
			_logger.LogDebug("<<< Exiting SetText(span={Span},newText={NewText})", span, newText);
        }

        public void SetText(int startLine, int startCol, int endLine, int endCol, string newText)
        {
			_logger.LogDebug(">>> Entering SetText(startLine={StartLine},startCol={StartCol},endLine={EndLine},endCol={EndCol},newText={NewText})", startLine, startCol, endLine, endCol, newText);
            int len = (newText == null) ? 0 : newText.Length;
            int realEndLine, realEndCol;
			_logger.LogDebug("SetText(startLine={StartLine},startCol={StartCol},endLine={EndLine},endCol={EndCol},newText={NewText}): len → {Len}", startLine, startCol, endLine, endCol, newText, len);
            // trim to the real bounds of the file so we don't get a COM exception
            NativeMethods.ThrowOnFailure(this.textLines.GetLastLineIndex(out realEndLine, out realEndCol));
            if (endLine > realEndLine)
            {
                endLine = realEndLine;
                endCol = realEndCol;
				_logger.LogDebug("SetText(startLine={StartLine},startCol={StartCol},endLine={EndLine},endCol={EndCol},newText={NewText}): endCol → {EndCol1}", startLine, startCol, endLine, endCol, newText, endCol);
            }
            else if (endLine == realEndLine && endCol > realEndCol)
            {
                endCol = realEndCol;
            }
            IntPtr pText = Marshal.StringToCoTaskMemAuto(newText);
			_logger.LogDebug("SetText(startLine={StartLine},startCol={StartCol},endLine={EndLine},endCol={EndCol},newText={NewText}): pText → {PText}", startLine, startCol, endLine, endCol, newText, pText);
            try
            {
                NativeMethods.ThrowOnFailure(this.textLines.ReplaceLines(startLine, startCol, endLine, endCol, pText, len, null));
            }
            finally
            {
                Marshal.FreeCoTaskMem(pText);
            }
			_logger.LogDebug("<<< Exiting SetText(startLine={StartLine},startCol={StartCol},endLine={EndLine},endCol={EndCol},newText={NewText})", startLine, startCol, endLine, endCol, newText);
        }

        public void SetText(ITextSnapshotLine line, int startIndex, int length, string newText, ITextEdit edit)
        {
			_logger.LogDebug(">>> Entering SetText(line={Line},startIndex={StartIndex},length={Length},newText={NewText},edit={Edit})", line, startIndex, length, newText, edit);
            var replaceSpan = new Span(line.Extent.Start.Position + startIndex, length);
            edit.Replace(replaceSpan, newText);
			_logger.LogDebug("SetText(line={Line},startIndex={StartIndex},length={Length},newText={NewText},edit={Edit}): replaceSpan → {ReplaceSpan}", line, startIndex, length, newText, edit, replaceSpan);
			_logger.LogDebug("<<< Exiting SetText(line={Line},startIndex={StartIndex},length={Length},newText={NewText},edit={Edit})", line, startIndex, length, newText, edit);
        }

        public object GetUserData(ref Guid key)
        {
			_logger.LogDebug(">>> Entering GetUserData(key={Key})", key);
            object data = null;
            IVsUserData iud = null;
			_logger.LogDebug("GetUserData(key={Key}): iud → {Iud}", key, iud);
            iud = (IVsUserData)this.textLines;
            int rc = iud.GetData(ref key, out data);
			_logger.LogDebug("GetUserData(key={Key}): rc → {Rc}", key, rc);
            iud = null;
			_logger.LogDebug("GetUserData(key={Key}): data → {Data}", key, data);
			_logger.LogDebug("<<< Exiting GetUserData(key={Key})", key);
            return (rc == NativeMethods.S_OK) ? data : null;
        }

        public void SetUserData(ref Guid key, object data)
        {
			_logger.LogDebug(">>> Entering SetUserData(key={Key},data={Data})", key, data);
            IVsUserData iud = (IVsUserData)this.textLines;
            NativeMethods.ThrowOnFailure(iud.SetData(ref key, data));
			_logger.LogDebug("SetUserData(key={Key},data={Data}): iud → {Iud}", key, data, iud);
			_logger.LogDebug("<<< Exiting SetUserData(key={Key},data={Data})", key, data);
        }

        // Implemented in Source.fs
        public abstract void RecordChangeToView();
        // Implemented in Source.fs
        public abstract void RecordViewRefreshed();
        // Implemented in Source.fs
        public abstract bool NeedsVisualRefresh { get; }
        // Implemented in Source.fs
        public abstract int DirtyTime { get; set; }
        // Implemented in Source.fs
        public abstract int ChangeCount { get; set; }
        // Implemented in Source.fs
        public abstract string GetExpressionAtPosition(int line, int col);

        public TextSpan DirtySpan
        {
            get
            {
                return this.dirtySpan;
            }
        }

        void AddDirty(TextSpan span)
        {
            if (!this.NeedsVisualRefresh)
            {
                this.dirtySpan = span;
            }
            else
            {
                this.dirtySpan = TextSpanHelper.Merge(dirtySpan, span);
            }
            this.RecordChangeToView();
        }

        /// <summary>
        /// This method formats the given span using the given EditArray. The default behavior does nothing.  
        /// So you need to override this method if you want formatting to work.  
        /// An empty input span means reformat the entire document.
        /// You also need to turn on Preferences.EnableFormatSelection.
        /// </summary>
        public void ReformatSpan(EditArray mgr, TextSpan span)
        {
		_logger.LogDebug(">>> Entering ReformatSpan(mgr={Mgr},span={Span})", mgr, span);
		_logger.LogDebug("<<< Exiting ReformatSpan(mgr={Mgr},span={Span})", mgr, span);
        }

        // Implemented in Source.fs
        /// <summary>Implement this method to provide different comment delimiters.</summary>
        public abstract CommentInfo GetCommentFormat();

        // Overridden in Source.fs, but it calls this base implementation
        public virtual TextSpan CommentSpan(TextSpan span)
        {
			_logger.LogDebug(">>> Entering CommentSpan(span={Span})", span);
            TextSpan result = span;
            CommentInfo commentInfo = this.GetCommentFormat();
			_logger.LogDebug("CommentSpan(span={Span}): commentInfo → {CommentInfo}", span, commentInfo);
			_logger.LogDebug("CommentSpan(span={Span}): result → {Result}", span, result);

            using (new CompoundAction(this, SR.GetString(SR.CommentSelection)))
            {
                //try to use line comments first, if we can.        
                if (commentInfo.UseLineComments && !string.IsNullOrEmpty(commentInfo.LineStart))
                {
                    span = CommentLines(span, commentInfo.LineStart);
                }
                else if (!string.IsNullOrEmpty(commentInfo.BlockStart) && !string.IsNullOrEmpty(commentInfo.BlockEnd))
                {
                    result = CommentBlock(span, commentInfo.BlockStart, commentInfo.BlockEnd);
                }
            }
			_logger.LogDebug("<<< Exiting CommentSpan(span={Span})", span);
            return result;
        }

        /// <summary>
        /// Called from Comment Selection. Default behavior is to insert line style comments
        /// at beginning and end of selection. Override to add custom behavior.
        /// </summary>
        /// <param name="span"></param>
        /// <param name="lineComment"></param>
        /// <returns>The final span of the commented lines including the comment delimiters</returns>
        // Implemented in Source.fs
        public abstract TextSpan CommentLines(TextSpan span, string lineComment);

        /// <summary>
        /// Called from Comment Selection. Default behavior is to insert block style comments
        /// at beginning and end of selection. Override to add custom behavior.
        /// </summary>
        /// <returns>The final span of the commented block including the comment delimiters</returns>
        private TextSpan CommentBlock(TextSpan span, string blockStart, string blockEnd)
        {
			_logger.LogDebug(">>> Entering CommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd})", span, blockStart, blockEnd);
            //sp. case no selection
            if (span.iStartIndex == span.iEndIndex &&
                span.iStartLine == span.iEndLine)
            {
                span.iStartIndex = this.ScanToNonWhitespaceChar(span.iStartLine);
                span.iEndIndex = this.GetLineLength(span.iEndLine);
            }
            //sp. case partial selection on single line
            if (span.iStartLine == span.iEndLine)
            {
                span.iEndIndex += blockStart.Length;
            }
            //add start comment
            this.SetText(span.iStartLine, span.iStartIndex, span.iStartLine, span.iStartIndex, blockStart);
            //add end comment
            this.SetText(span.iEndLine, span.iEndIndex, span.iEndLine, span.iEndIndex, blockEnd);
            span.iEndIndex += blockEnd.Length;
			_logger.LogDebug("<<< Exiting CommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd})", span, blockStart, blockEnd);
            return span;
        }

        /// <summary>
        /// Uncomments the given span of text and returns the span of the uncommented block.
        /// </summary>
        public TextSpan UncommentSpan(TextSpan span)
        {
			_logger.LogDebug(">>> Entering UncommentSpan(span={Span})", span);
            CommentInfo commentInfo = this.GetCommentFormat();

			_logger.LogDebug("UncommentSpan(span={Span}): commentInfo → {CommentInfo}", span, commentInfo);
            using (new CompoundAction(this, SR.GetString(SR.UncommentSelection)))
            {
                // is block comment selected?
                if (commentInfo.UseLineComments && !string.IsNullOrEmpty(commentInfo.LineStart))
                {
                    span = UncommentLines(span, commentInfo.LineStart);
                }
                else if (commentInfo.BlockStart != null && commentInfo.BlockEnd != null)
                {
                    // TODO: this doesn't work if the selection contains a mix of code and block comments
                    // or multiple block comments!!  We should use the scanner to find the embedded 
                    // comments and uncomment the resulting comment spans only.
                    this.TrimSpan(ref span);
                    span = UncommentBlock(span, commentInfo.BlockStart, commentInfo.BlockEnd);
                }
            }
			_logger.LogDebug("<<< Exiting UncommentSpan(span={Span})", span);
            return span;
        }

        // Implemented in Source.fs
        public abstract TextSpan UncommentLines(TextSpan span, string lineComment);

        /// <summary>Uncomments the given block and returns the span of the uncommented block</summary>
        public TextSpan UncommentBlock(TextSpan span, string blockStart, string blockEnd)
        {
		_logger.LogDebug(">>> Entering UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd})", span, blockStart, blockEnd);

            int startLen = this.GetLineLength(span.iStartLine);
			_logger.LogDebug("UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd}): startLen → {StartLen}", span, blockStart, blockEnd, startLen);
            int endLen = this.GetLineLength(span.iEndLine);
			_logger.LogDebug("UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd}): endLen → {EndLen}", span, blockStart, blockEnd, endLen);

            TextSpan result = span;
			_logger.LogDebug("UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd}): result → {Result}", span, blockStart, blockEnd, result);

            //sp. case no selection, try and uncomment the current line.
            if (span.iStartIndex == span.iEndIndex &&
                span.iStartLine == span.iEndLine)
            {
                span.iStartIndex = this.ScanToNonWhitespaceChar(span.iStartLine);
                span.iEndIndex = this.GetLineLength(span.iEndLine);
            }

            // Check that comment start and end blocks are possible.
            if (span.iStartIndex + blockStart.Length <= startLen && span.iEndIndex - blockStart.Length >= 0)
            {
                string startText = this.GetText(span.iStartLine, span.iStartIndex, span.iStartLine, span.iStartIndex + blockStart.Length);

                if (startText == blockStart)
                {
                    string endText = null;
					_logger.LogDebug("UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd}): endText → {EndText}", span, blockStart, blockEnd, endText);
                    TextSpan linespan = span;
                    linespan.iStartLine = linespan.iEndLine;
					_logger.LogDebug("UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd}): linespan.iStartLine → {Arg3}", span, blockStart, blockEnd, linespan.iStartLine);
					_logger.LogDebug("UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd}): linespan.iStartIndex → {Arg3}", span, blockStart, blockEnd, linespan.iStartIndex);
                    linespan.iStartIndex = linespan.iEndIndex - blockEnd.Length;
                    Debug.Assert(TextSpanHelper.IsPositive(linespan));
                    endText = this.GetText(linespan);
                    if (endText == blockEnd)
                    {
                        //yes, block comment selected; remove it        
                        this.SetText(linespan.iStartLine, linespan.iStartIndex, linespan.iEndLine, linespan.iEndIndex, null);
                        this.SetText(span.iStartLine, span.iStartIndex, span.iStartLine, span.iStartIndex + blockStart.Length, null);
                        span.iEndIndex -= blockEnd.Length;
                        if (span.iStartLine == span.iEndLine) span.iEndIndex -= blockStart.Length;
                        result = span;
                    }
                }
            }

			_logger.LogDebug("<<< Exiting UncommentBlock(span={Span},blockStart={BlockStart},blockEnd={BlockEnd})", span, blockStart, blockEnd);
            return result;
        }

        public void OnChangeLineText(TextLineChange[] lineChange, int last)
        {
			_logger.LogDebug(">>> Entering OnChangeLineText(lineChange={LineChange},last={Last})", lineChange, last);
            TextSpan span = new TextSpan();
            span.iStartIndex = lineChange[0].iStartIndex;
			_logger.LogDebug("OnChangeLineText(lineChange={LineChange},last={Last}): span.iStartIndex → {Arg2}", lineChange, last, span.iStartIndex);
			_logger.LogDebug("OnChangeLineText(lineChange={LineChange},last={Last}): span.iStartLine → {Arg2}", lineChange, last, span.iStartLine);
			_logger.LogDebug("OnChangeLineText(lineChange={LineChange},last={Last}): span.iEndLine → {Arg2}", lineChange, last, span.iEndLine);
			_logger.LogDebug("OnChangeLineText(lineChange={LineChange},last={Last}): span.iEndIndex → {Arg2}", lineChange, last, span.iEndIndex);
			_logger.LogDebug("OnChangeLineText(lineChange={LineChange},last={Last}): span → {Span}", lineChange, last, span);
            span.iStartLine = lineChange[0].iStartLine;
            span.iEndLine = lineChange[0].iOldEndLine;
            span.iEndIndex = lineChange[0].iOldEndIndex;
            AddDirty(span);
            span.iEndLine = lineChange[0].iNewEndLine;
            span.iEndIndex = lineChange[0].iNewEndIndex;
            AddDirty(span);
			_logger.LogDebug("<<< Exiting OnChangeLineText(lineChange={LineChange},last={Last})", lineChange, last);
        }

        public void OnChangeLineAttributes(int firstLine, int lastLine)
        {
		_logger.LogDebug(">>> Entering OnChangeLineAttributes(firstLine={FirstLine},lastLine={LastLine})", firstLine, lastLine);
		_logger.LogDebug("<<< Exiting OnChangeLineAttributes(firstLine={FirstLine},lastLine={LastLine})", firstLine, lastLine);
        }


        //===================================================================================
        // Helper methods:
        //===================================================================================   

        public string GetFilePath()
        {
			_logger.LogDebug(">>> Entering GetFilePath()");
            if (this.textLines == null) return null;
            var filename = FilePathUtilities.GetFilePath(this.textLines);
			_logger.LogDebug("GetFilePath(): filename → {Filename}", filename);
            if (this.originalFileName == null)
            {
                this.originalFileName = filename; // Save this off for use during rename.
				_logger.LogDebug("GetFilePath(): this.originalFileName → {Arg0}", this.originalFileName);
            }
			_logger.LogDebug("<<< Exiting GetFilePath()");
            return filename;
        }

        /// <summary>
        /// Return the column position of 1st non whitespace character on line
        /// </summary>
        /// <param name="line"></param>
        /// <returns></returns>
        public int ScanToNonWhitespaceChar(int line)
        {
			_logger.LogDebug(">>> Entering ScanToNonWhitespaceChar(line={Line})", line);
            string text = GetLine(line);
            int len = text.Length;
			_logger.LogDebug("ScanToNonWhitespaceChar(line={Line}): text → {Text}", line, text);
            int i = 0;
            while (i < len && Char.IsWhiteSpace(text[i]))
            {
                i++;
            }
			_logger.LogDebug("<<< Exiting ScanToNonWhitespaceChar(line={Line})", line);
            return i;
        }

        /// <summary>
        /// Return the column position that the user will see given the current
        /// tab size setting.  This is the opposite of VisiblePositionToColumn
        /// </summary>
        public int ColumnToVisiblePosition(int line, int col)
        {
			_logger.LogDebug(">>> Entering ColumnToVisiblePosition(line={Line},col={Col})", line, col);
            string text = this.GetLine(line);
            int tabsize = this.LanguageService.Preferences.TabSize;
			_logger.LogDebug("ColumnToVisiblePosition(line={Line},col={Col}): tabsize → {Tabsize}", line, col, tabsize);
			_logger.LogDebug("ColumnToVisiblePosition(line={Line},col={Col}): text → {Text}", line, col, text);
            int visible = 0;
            for (int i = 0, n = text.Length; i < col && i < n; i++)
            {
                char ch = text[i];
                int step = 1;
				_logger.LogDebug("ColumnToVisiblePosition(line={Line},col={Col}): step → {Step}", line, col, step);
                if (ch == '\t')
                {
                    step = tabsize - visible % tabsize;
                }
                visible += step;
            }
			_logger.LogDebug("<<< Exiting ColumnToVisiblePosition(line={Line},col={Col})", line, col);
            return visible;
        }

        /// <summary>
        /// Convert a user visible position back to char position in the buffer.
        /// This is the opposite of ColumnToVisiblePosition. In this case the 
        /// visible position was off the end of the line, it just returns the 
        /// column position at the end of the line.
        /// </summary>
        public int VisiblePositionToColumn(int line, int visiblePosition)
        {
			_logger.LogDebug(">>> Entering VisiblePositionToColumn(line={Line},visiblePosition={VisiblePosition})", line, visiblePosition);
            string text = this.GetLine(line);
            int tabsize = this.LanguageService.Preferences.TabSize;
			_logger.LogDebug("VisiblePositionToColumn(line={Line},visiblePosition={VisiblePosition}): tabsize → {Tabsize}", line, visiblePosition, tabsize);
			_logger.LogDebug("VisiblePositionToColumn(line={Line},visiblePosition={VisiblePosition}): text → {Text}", line, visiblePosition, text);
            int visible = 0;
            int i = 0;
            for (int n = text.Length; i < n; i++)
            {
                char ch = text[i];
                int step = 1;
				_logger.LogDebug("VisiblePositionToColumn(line={Line},visiblePosition={VisiblePosition}): step → {Step}", line, visiblePosition, step);
                if (ch == '\t')
                {
                    step = visible % tabsize;
                    if (step == 0) step = tabsize;
                }
                visible += step;
                if (visible > visiblePosition)
                    return i;
            }
            return i;
        }

        public TextSpan GetDocumentSpan()
        {
			_logger.LogDebug(">>> Entering GetDocumentSpan()");
            TextSpan span = new TextSpan();
            span.iStartIndex = span.iStartLine = 0;
			_logger.LogDebug("GetDocumentSpan(): span.iStartIndex → {Arg0}", span.iStartIndex);
			_logger.LogDebug("GetDocumentSpan(): span → {Span}", span);
            NativeMethods.ThrowOnFailure(this.textLines.GetLastLineIndex(out span.iEndLine, out span.iEndIndex));
			_logger.LogDebug("<<< Exiting GetDocumentSpan()");
            return span;
        }

        /// <summary>
        /// Returns normalized form of given string replacing all control chars.
        /// </summary>
        /// <param name="message"></param>
        /// <returns></returns>
        // Implemented in Source.fs
        public abstract string NormalizeErrorString(string message);
        /// Converts --flaterrors messages back to messages with embedded newlines
        public abstract string NewlineifyErrorString(string message);


        // return the type of new line to use that matches the one at the given line.
        public string GetNewLine(int line)
        {
			_logger.LogDebug(">>> Entering GetNewLine(line={Line})", line);
            string eol = "\r\n"; // "\x000D\x000A"
            LINEDATAEX[] ld = new LINEDATAEX[1];
			_logger.LogDebug("GetNewLine(line={Line}): eol → {Eol}", line, eol);
            NativeMethods.ThrowOnFailure(this.textLines.GetLineDataEx(0, line, 0, 0, ld, null));
            uint iEolType = (uint)ld[0].iEolType;
			_logger.LogDebug("GetNewLine(line={Line}): iEolType → {IEolType}", line, iEolType);
            if (iEolType == (uint)EOLTYPE.eolUNI_LINESEP)
            {
                if (this.textLines is IVsTextLines2)
                {
                    IVsTextLines2 textLines2 = (IVsTextLines2)this.textLines;
					_logger.LogDebug("GetNewLine(line={Line}): textLines2 → {TextLines2}", line, textLines2);
                    int hr = textLines2.GetEolTypeEx(ld, out iEolType);
					_logger.LogDebug("GetNewLine(line={Line}): hr → {Hr}", line, hr);
                    if (NativeMethods.Failed(hr))
                    {
#if LANGTRACE
                        Trace.WriteLine("Ignoring actual EOL type and continuing");
#endif
                        iEolType = (uint)EOLTYPE.eolUNI_LINESEP;
                    }
                }
            }

            switch (iEolType)
            {
                case (uint)EOLTYPE.eolCR:
                    eol = "\r"; // "\x000D"
                    break;
                case (uint)EOLTYPE.eolLF:
                    eol = "\n"; // "\x000A"
                    break;
                case (uint)EOLTYPE.eolUNI_LINESEP:
                    eol = "\u2028";
                    break;
                case (uint)EOLTYPE.eolUNI_PARASEP:
                    eol = "\u2029";
                    break;
                case (uint)_EOLTYPE2.eolUNI_NEL:
                    eol = "\u0085";
                    break;
            }

            NativeMethods.ThrowOnFailure(this.textLines.ReleaseLineDataEx(ld));

            return eol;
        }

        public int GetTokenInfoAt(TokenInfo[] infoArray, int col, ref TokenInfo info)
        {
			_logger.LogDebug(">>> Entering GetTokenInfoAt(infoArray={InfoArray},col={Col},info={Info})", infoArray, col, info);
            for (int i = 0, len = infoArray.Length; i < len; i++)
            {
                int start = infoArray[i].StartIndex;
                int end = infoArray[i].EndIndex;

                if (i == 0 && start > col)
                    return -1;

                if (col >= start && col <= end)
                {
                    info = infoArray[i];
                    return i;
                }
            }

			_logger.LogDebug("<<< Exiting GetTokenInfoAt(infoArray={InfoArray},col={Col},info={Info})", infoArray, col, info);
            return -1;
        }

        /// <summary>
        /// If the file has been renamed then do some cleanup.
        /// </summary>
        public void CheckForRename()
        {
			_logger.LogDebug(">>> Entering CheckForRename()");
            var currentFilename = this.GetFilePath();
            if (this.originalFileName != currentFilename)
            {
                this.originalFileName = null;
				_logger.LogDebug("CheckForRename(): this.originalFileName → {Arg0}", this.originalFileName);

                this.RecordChangeToView();
            }
			_logger.LogDebug("<<< Exiting CheckForRename()");
        }

        public void OnIdle(bool periodic)
        {
			_logger.LogDebug(">>> Entering OnIdle(periodic={Periodic})", periodic);
            CheckForRename();

            // Kick of a background parse, but only in the periodic intervals
            if (!periodic || this.service == null || this.service.LastActiveTextView == null)
            {
                return;
            }

            // Don't kick off a background parse, while the user is typing.
            // this.DirtyTime moves with every keystroke.
            int msec = System.Environment.TickCount;
            //int delay = this.service.Preferences.CodeSenseDelay; //  Math.Max(this.lastOnIdleRequestDuration, this.service.Preferences.CodeSenseDelay);
            int delay = Math.Min(1000, Math.Max(this.lastOnIdleRequestDuration / 3, this.service.Preferences.CodeSenseDelay));
			_logger.LogDebug("OnIdle(periodic={Periodic}): delay → {Delay}", periodic, delay);

            if ((msec < this.DirtyTime) ||   // Environment.TickCount wraps around every 49 days.
                (msec - this.DirtyTime > delay))
            {
                if (this.NeedsVisualRefresh && !this.service.IsServingBackgroundRequest)
                {
                    BackgroundRequest_DEPRECATED req = this.BeginBackgroundRequest(0, 0, new TokenInfo(), BackgroundRequestReason.FullTypeCheck, this.service.LastActiveTextView, RequireFreshResults.Yes, new BackgroundRequestResultHandler(this.HandleUntypedParseOrFullTypeCheckResponse));
					_logger.LogDebug("OnIdle(periodic={Periodic}): req → {Req}", periodic, req);
                    if (req != null) req.StartTimeForOnIdleRequest = Environment.TickCount;
                }
            }
			_logger.LogDebug("<<< Exiting OnIdle(periodic={Periodic})", periodic);
        }

        public TokenInfo GetTokenInfo(int line, int col)
        {
			_logger.LogDebug(">>> Entering GetTokenInfo(line={Line},col={Col})", line, col);
            if (col < 0)
            {
				_logger.LogWarning("Throwing InvalidOperationException from GetTokenInfo(line={Line},col={Col})", line, col);
                throw new InvalidOperationException("TokenInfo called with negative col");
            }
            //get current line 
            TokenInfo info = new TokenInfo();
			_logger.LogDebug("GetTokenInfo(line={Line},col={Col}): info → {Info}", line, col, info);
            //get line info
            TokenInfo[] lineInfo = this.colorizer.GetLineInfo(this.textLines, line, this.colorState);
            if (lineInfo != null)
            {
                //get character info      
                this.GetTokenInfoAt(lineInfo, col - 1, ref info);
            }

			_logger.LogDebug("<<< Exiting GetTokenInfo(line={Line},col={Col})", line, col);
            return info;
        }

        public void OnCommand(IVsTextView textView, VsCommands2K command, char ch)
        {
			_logger.LogDebug(">>> Entering OnCommand(textView={TextView},command={Command},ch={Ch})", textView, command, ch);
            if (textView == null || this.service == null || !this.service.Preferences.EnableCodeSense)
                return;

            bool backward = (command == VsCommands2K.BACKSPACE || command == VsCommands2K.BACKTAB || command == VsCommands2K.LEFT || command == VsCommands2K.LEFT_EXT);

            int line, idx;

            var hr = textView.GetCaretPos(out line, out idx);
			_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): hr → {Hr}", textView, command, ch, hr);
            if (NativeMethods.Failed(hr))
                return;

            TokenInfo info = GetTokenInfo(line, idx);
			_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): info → {Info}", textView, command, ch, info);
            TokenTriggers triggerClass = info.Trigger;


            var matchBraces = false;
			_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): matchBraces → {MatchBraces}", textView, command, ch, matchBraces);
            var methodTip = false;
			_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): methodTip → {MethodTip}", textView, command, ch, methodTip);
            MethodTipMiscellany_DEPRECATED misc = 0;
			_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): misc → {Misc}", textView, command, ch, misc);

            if ((triggerClass & TokenTriggers.MemberSelect) != 0 && (command == VsCommands2K.TYPECHAR))
            {
                BackgroundRequestReason reason = ((triggerClass & TokenTriggers.MatchBraces) != 0) ? BackgroundRequestReason.MemberSelectAndHighlightBraces : BackgroundRequestReason.MemberSelect;
				_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): reason → {Reason}", textView, command, ch, reason);
                this.Completion(textView, info, reason, RequireFreshResults.No);
            }
            else if (this.service.Preferences.EnableMatchBraces &&
                ((command != VsCommands2K.BACKSPACE) && ((command == VsCommands2K.TYPECHAR) || this.service.Preferences.EnableMatchBracesAtCaret)))
            {

                // For brace matching when the caret is before the opening brace, we need to check the token at next index
                TokenInfo nextInfo = GetTokenInfo(line, idx + 1); // ??? overflow
				_logger.LogDebug("OnCommand(textView={TextView},command={Command},ch={Ch}): nextInfo → {NextInfo}", textView, command, ch, nextInfo);
                TokenTriggers nextTriggerClass = nextInfo.Trigger;

                if (((nextTriggerClass & (TokenTriggers.MatchBraces)) != 0) || ((triggerClass & (TokenTriggers.MatchBraces)) != 0))
                    matchBraces = true;
            }

            if ((triggerClass & TokenTriggers.MethodTip) != 0   // open paren, close paren, or comma
                && (command == VsCommands2K.TYPECHAR))          // they typed it, not just arrowed over it
            {
                methodTip = true;

                misc = MethodTipMiscellany_DEPRECATED.JustPressedOpenParen;
                if ((triggerClass & TokenTriggers.ParameterNext) != 0)
                    misc = MethodTipMiscellany_DEPRECATED.JustPressedComma;
                if ((triggerClass & TokenTriggers.ParameterEnd) != 0)
                    misc = MethodTipMiscellany_DEPRECATED.JustPressedCloseParen;
            }
            else if (this.methodData.IsDisplayed)
            {
                if (command == VsCommands2K.BACKSPACE)
                {
                    // the may have just erased a paren or comma, need to re-parse
                    methodTip = true;
                    misc = MethodTipMiscellany_DEPRECATED.JustPressedBackspace;
                }
                else
                {
					var __logStart = System.Diagnostics.Stopwatch.StartNew();
					_logger.LogInformation("OnCommand(textView,command,ch)={TextView},{Command},{Ch}: database query executed in {Arg3} ms", textView, command, ch, __logStart.ElapsedMilliseconds);
                    this.methodData.Refresh(MethodTipMiscellany_DEPRECATED.Typing);
                }
            }

            if (matchBraces && methodTip)
            {
                // matchBraces = true and methodTip = true

                // backward is true when command is one of these: VsCommands2K.BACKSPACE | VsCommands2K.BACKTAB | VsCommands2K.LEFT | VsCommands2K.LEFT_EXT (1)
                // matchBraces = true when command is not BACKSPACE => BACKSPACE is excluded from the set (1)
                // methodTip = true when command is TYPECHAR or BACKSPACE => BACKSPACE is already excluded and TYPECHAR is not contained in set (1)
                // ergo: backward is always false here
                Debug.Assert(!backward);
                MatchBracesAndMethodTip(textView, line, idx, misc, info);
            }
            else if (matchBraces)
            {
                MatchBraces(textView, line, idx, info);
            }
            else if (methodTip)
            {
                MethodTip(textView, line, (backward && idx > 0) ? idx - 1 : idx, info, misc, RequireFreshResults.No);
            }
			_logger.LogDebug("<<< Exiting OnCommand(textView={TextView},command={Command},ch={Ch})", textView, command, ch);
        }

        public bool GetWordExtent(int line, int idx, WORDEXTFLAGS flags, out int startIdx, out int endIdx)
        {
			_logger.LogDebug(">>> Entering GetWordExtent(line={Line},idx={Idx},flags={Flags})", line, idx, flags);
            Debug.Assert(line >= 0 && idx >= 0);
            startIdx = endIdx = idx;

            int length;
			_logger.LogDebug("GetWordExtent(line={Line},idx={Idx},flags={Flags}): startIdx → {StartIdx}", line, idx, flags, startIdx);
            NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(line, out length));
            // pin to length of line just in case we return false and skip pinning at the end of this method.
            startIdx = endIdx = Math.Min(idx, length);
            if (length == 0)
            {
                return false;
            }

            //get the character classes
            TokenInfo[] lineInfo = this.colorizer.GetLineInfo(this.textLines, line, this.colorState);
            if (lineInfo == null || lineInfo.Length == 0) return false;

            int count = lineInfo.Length;
			_logger.LogDebug("GetWordExtent(line={Line},idx={Idx},flags={Flags}): count → {Count}", line, idx, flags, count);
            TokenInfo info = new TokenInfo();
			_logger.LogDebug("GetWordExtent(line={Line},idx={Idx},flags={Flags}): info → {Info}", line, idx, flags, info);
            int index = this.GetTokenInfoAt(lineInfo, idx, ref info);

            if (index < 0) return false;
            // don't do anything in comment or text or literal space, unless we
            // are doing intellisense in which case we want to match the entire value
            // of quoted strings.
            TokenType type = info.Type;
            if ((flags != FSharpSourceBase_DEPRECATED.WholeToken || type != TokenType.String) && (type == TokenType.Comment || type == TokenType.LineComment || type == TokenType.Text || type == TokenType.String || type == TokenType.Literal))
                return false;
            //search for a token
            switch (flags & WORDEXTFLAGS.WORDEXT_MOVETYPE_MASK)
            {
                case WORDEXTFLAGS.WORDEXT_PREVIOUS:
                    index--;
                    while (index >= 0 && !MatchToken(flags, lineInfo[index])) index--;
                    if (index < 0) return false;
                    break;

                case WORDEXTFLAGS.WORDEXT_NEXT:
                    index++;
                    while (index < count && !MatchToken(flags, lineInfo[index])) index++;
                    if (index >= count) return false;
                    break;

                case WORDEXTFLAGS.WORDEXT_NEAREST:
                    {
                        int prevIdx = index;
                        prevIdx--;
                        while (prevIdx >= 0 && !MatchToken(flags, lineInfo[prevIdx])) prevIdx--;
                        int nextIdx = index;
                        while (nextIdx < count && !MatchToken(flags, lineInfo[nextIdx])) nextIdx++;
                        if (prevIdx < 0 && nextIdx >= count) return false;
                        else if (nextIdx >= count) index = prevIdx;
                        else if (prevIdx < 0) index = nextIdx;
                        else if (index - prevIdx < nextIdx - index) index = prevIdx;
                        else
                            index = nextIdx;
                        break;
                    }

                case WORDEXTFLAGS.WORDEXT_CURRENT:
                default:
                    if (!MatchToken(flags, info))
                        return false;

                    break;
            }
            info = lineInfo[index];

            // We found something, set the span, pinned to the valid coordinates for the
            // current line.
            startIdx = Math.Min(length, info.StartIndex);
            endIdx = Math.Min(length, info.EndIndex);

            // The scanner endIndex is the last char of the symbol, but
			_logger.LogDebug("GetWordExtent(line={Line},idx={Idx},flags={Flags}): endIdx → {EndIdx}", line, idx, flags, endIdx);
            // GetWordExtent wants it to be the next char after that, so 
            // we increment the endIdx (if we can).
            if (endIdx < length) endIdx++;
			_logger.LogDebug("<<< Exiting GetWordExtent(line={Line},idx={Idx},flags={Flags})", line, idx, flags);
            return true;
        }

        static bool MatchToken(WORDEXTFLAGS flags, TokenInfo info)
        {
			_logger.LogDebug(">>> Entering MatchToken(flags={Flags},info={Info})", flags, info);
            TokenType type = info.Type;
            if ((flags & WORDEXTFLAGS.WORDEXT_FINDTOKEN) != 0)
                return !(type == TokenType.Comment || type == TokenType.LineComment);
            else
                return (type == TokenType.Keyword || type == TokenType.Identifier || type == TokenType.String || type == TokenType.Literal);
        }



        /// Trim whitespace from the beginning and ending of the given span.
        public void TrimSpan(ref TextSpan span)
        {
			_logger.LogDebug(">>> Entering TrimSpan(span={Span})", span);
            // Scan forwards past whitespace.
            int length;
            NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(span.iStartLine, out length));

            while (span.iStartLine < span.iEndLine || (span.iStartLine == span.iEndLine && span.iStartIndex < span.iEndIndex))
            {
                string text = this.GetText(span.iStartLine, 0, span.iStartLine, length);
				_logger.LogDebug("TrimSpan(span={Span}): text → {Text}", span, text);
                for (int i = span.iStartIndex; i < length; i++)
                {
                    char ch = text[i];
                    if (ch != ' ' && ch != '\t')
                        break;
                    span.iStartIndex++;
                }
                if (span.iStartIndex >= length)
                {
                    span.iStartIndex = 0;
					_logger.LogDebug("TrimSpan(span={Span}): span.iStartIndex → {Arg1}", span, span.iStartIndex);
                    span.iStartLine++;
                    NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(span.iStartLine, out length));
                }
                else
                {
                    break;
                }
            }
            // Scan backwards past whitespace.
            NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(span.iEndLine, out length));

            while (span.iStartLine < span.iEndLine || (span.iStartLine == span.iEndLine && span.iStartIndex < span.iEndIndex))
            {
                string text = GetText(span.iEndLine, 0, span.iEndLine, length);
                for (int i = span.iEndIndex - 1; i >= 0; i--)
                {
                    char ch = text[i];
                    if (ch != ' ' && ch != '\t')
                        break;
                    span.iEndIndex--;
                }
                if (span.iEndIndex <= 0)
                {
                    span.iEndLine--;
                    NativeMethods.ThrowOnFailure(this.textLines.GetLengthOfLine(span.iEndLine, out length));
                    span.iEndIndex = length;
					_logger.LogDebug("TrimSpan(span={Span}): span.iEndIndex → {Arg1}", span, span.iEndIndex);
                }
                else
                {
                    break;
                }
            }
			_logger.LogDebug("<<< Exiting TrimSpan(span={Span})", span);
        }


        // Implemented in Source.fs
        public abstract void Completion(IVsTextView textView, TokenInfo info, BackgroundRequestReason reason, RequireFreshResults requireFreshResults);

        // Implemented in Source.fs
        public abstract void HandleLostFocus();

        // got this handy code from vsxdisc alias, this is the non-MEF version of http://msdn.microsoft.com/en-us/library/microsoft.visualstudio.editor.ivseditoradaptersfactoryservice.getwpftextview.aspx
        internal static IWpfTextView GetWpfTextViewFromVsTextView(IVsTextView view)
        {
			_logger.LogDebug(">>> Entering GetWpfTextViewFromVsTextView(view={View})", view);
            if (view == null)
            {
				_logger.LogWarning("Throwing ArgumentNullException from GetWpfTextViewFromVsTextView(view={View})", view);
                throw new ArgumentNullException("view");
            }

            IVsUserData userData = view as IVsUserData;
            if (userData == null)
            {
				_logger.LogWarning("Throwing InvalidOperationException from GetWpfTextViewFromVsTextView(view={View})", view);
                throw new InvalidOperationException();
            }

            object objTextViewHost;
            if (Microsoft.VisualStudio.VSConstants.S_OK != userData.GetData(Microsoft.VisualStudio.Editor.DefGuidList.guidIWpfTextViewHost, out objTextViewHost))
            {
                throw new InvalidOperationException();
            }

            IWpfTextViewHost textViewHost = objTextViewHost as IWpfTextViewHost;
            if (textViewHost == null)
            {
			_logger.LogDebug("<<< Exiting GetWpfTextViewFromVsTextView(view={View})", view);
                throw new InvalidOperationException();
            }

            return textViewHost.TextView;
        }

        public void MethodTip(IVsTextView textView, int line, int index, TokenInfo info, MethodTipMiscellany_DEPRECATED methodTipMiscellany, RequireFreshResults requireFreshResults)
        {
			_logger.LogDebug(">>> Entering MethodTip(textView={TextView},line={Line},index={Index},info={Info},methodTipMiscellany={MethodTipMiscellany},requireFreshResults={RequireFreshResults})", textView, line, index, info, methodTipMiscellany, requireFreshResults);
            this.BeginBackgroundRequest(line, index, info, BackgroundRequestReason.MethodTip, textView, requireFreshResults, new BackgroundRequestResultHandler(this.HandleMethodTipResponse), methodTipMiscellany);
			_logger.LogDebug("<<< Exiting MethodTip(textView={TextView},line={Line},index={Index},info={Info},methodTipMiscellany={MethodTipMiscellany},requireFreshResults={RequireFreshResults})", textView, line, index, info, methodTipMiscellany, requireFreshResults);
        }

        private void HandleMethodTipResponse(BackgroundRequest_DEPRECATED req)
        {
			_logger.LogDebug(">>> Entering HandleMethodTipResponse(req={Req})", req);
            try
            {
                if (this.service == null)
                    return;

                // Don't do anything if the buffer is out of sync
                if (req.Timestamp != this.ChangeCount)
                    return;

                HandleResponseHelper(req);

                if (req.Timestamp != this.ChangeCount)
                {
                    // The user has been typing since we sent off the snapshot to be parsed
                    // TODO maybe this gets into infinite loop of wasted work if something goes wrong
                    this.MethodTip(req.View, req.Line, req.Col, req.TokenInfo, req.MethodTipMiscellany, RequireFreshResults.No);  // try again, need up-to-date parse
                }
                else
                {
                    Microsoft.FSharp.Core.FSharpOption<MethodListForAMethodTip_DEPRECATED> methodsOpt = req.ResultIntellisenseInfo.GetMethodListForAMethodTip();
					_logger.LogDebug("HandleMethodTipResponse(req={Req}): methodsOpt → {MethodsOpt}", req, methodsOpt);
					if (methodsOpt != null)
					{
						MethodListForAMethodTip_DEPRECATED methods = methodsOpt.Value;

						if (methods != null)
						{
							TextSpan spanNotToObscureWithTipPopup = new TextSpan();
							_logger.LogDebug("HandleMethodTipResponse(req={Req}): spanNotToObscureWithTipPopup → {SpanNotToObscureWithTipPopup}", req, spanNotToObscureWithTipPopup);
							spanNotToObscureWithTipPopup.iStartLine = methods.GetParameterLocations()[0].Item1;
							spanNotToObscureWithTipPopup.iStartIndex = methods.GetParameterLocations()[0].Item2;
							spanNotToObscureWithTipPopup.iEndLine = req.Line;
							_logger.LogDebug("HandleMethodTipResponse(req={Req}): spanNotToObscureWithTipPopup.iEndLine → {Arg1}", req, spanNotToObscureWithTipPopup.iEndLine);
							var __logStart = System.Diagnostics.Stopwatch.StartNew();
							spanNotToObscureWithTipPopup.iEndIndex = req.Col;
							this.methodData.Refresh(req.View, methods, spanNotToObscureWithTipPopup, req.MethodTipMiscellany);

						_logger.LogDebug("HandleMethodTipResponse(req={Req}): spanNotToObscureWithTipPopup.iEndIndex → {Arg1}", req, spanNotToObscureWithTipPopup.iEndIndex);
						_logger.LogInformation("HandleMethodTipResponse(req)={Req}: database query executed in {Arg1} ms", req, __logStart.ElapsedMilliseconds);
						}
					}
                    else if (req.MethodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedOpenParen && req.Timestamp != req.ResultTimestamp)
                    {
                        // Second-chance param info: we didn't get any result and the basis typecheck was stale. We need to retrigger the completion.
                        this.MethodTip(req.View, req.Line, req.Col, req.TokenInfo, req.MethodTipMiscellany, RequireFreshResults.Yes);
                    }
                    else
                    {
                        DismissCompletor();
                    }
			_logger.LogError("Exception in HandleMethodTipResponse(req={Req}): {Arg1}", req, e.Message);
			_logger.LogDebug("<<< Exiting HandleMethodTipResponse(req={Req})", req);
                }
#if LANGTRACE
            } catch (Exception e) {
                Trace.WriteLine("HandleMethodTipResponse exception: " + e.Message);
#endif
            }
            catch { }
        }

        public void MatchBraces(IVsTextView textView, int line, int index, TokenInfo info)
        {
			_logger.LogDebug(">>> Entering MatchBraces(textView={TextView},line={Line},index={Index},info={Info})", textView, line, index, info);
            this.BeginBackgroundRequest(line, index, info, BackgroundRequestReason.MatchBraces, textView, RequireFreshResults.No, new BackgroundRequestResultHandler(this.HandleMatchBracesResponse));
			_logger.LogDebug("<<< Exiting MatchBraces(textView={TextView},line={Line},index={Index},info={Info})", textView, line, index, info);
        }

        public void MatchBracesAndMethodTip(IVsTextView textView, int line, int index, MethodTipMiscellany_DEPRECATED misc, TokenInfo info)
        {
			_logger.LogDebug(">>> Entering MatchBracesAndMethodTip(textView={TextView},line={Line},index={Index},misc={Misc},info={Info})", textView, line, index, misc, info);
            this.BeginBackgroundRequest(line, index, info, BackgroundRequestReason.MatchBracesAndMethodTip, textView, RequireFreshResults.No, 
                req =>
                    {
                        HandleMatchBracesResponse(req);
                        HandleMethodTipResponse(req);
                    }
                );
				_logger.LogDebug("<<< Exiting MatchBracesAndMethodTip(textView={TextView},line={Line},index={Index},misc={Misc},info={Info})", textView, line, index, misc, info);
        }

        public void HandleMatchBracesResponse(BackgroundRequest_DEPRECATED req)
        {
			_logger.LogDebug(">>> Entering HandleMatchBracesResponse(req={Req})", req);
            try
            {
                if (this.service == null || req.Timestamp != this.ChangeCount)
                    return;

                // save request so it can later be reused in GetPairExtent
			_logger.LogInformation("HandleMatchBracesResponse(req)={Req}: update query executed in {Arg1} ms", req, __logStart.ElapsedMilliseconds);
			_logger.LogError("Exception in HandleMatchBracesResponse(req={Req}): {Arg1}", req, e.Message);
			_logger.LogDebug("<<< Exiting HandleMatchBracesResponse(req={Req})", req);
                HandleGetPairExtentResponse(req);
#if LANGTRACE
                Trace.WriteLine("HandleMatchBracesResponse");
#endif
                // Filter matching braces and find spans to highlight - we want to highlight 
                // matches only before opening and after closing brace
                int line;
                int idx;
                NativeMethods.ThrowOnFailure(req.View.GetCaretPos(out line, out idx));

                // Get all braces from language service and filter them
                List<BraceMatch_DEPRECATED> braces = new List<BraceMatch_DEPRECATED>();
				_logger.LogDebug("HandleMatchBracesResponse(req={Req}): braces → {Braces}", req, braces);
                foreach (BraceMatch_DEPRECATED m in req.ResultSink.Braces) braces.Add(m);
                braces.RemoveAll(delegate(BraceMatch_DEPRECATED match)
                {
                    if (match.a.iStartLine == line && match.a.iStartIndex == idx) return false;
                    if (match.b.iEndLine == line && match.b.iEndIndex == idx) return false;
                    return true;
                });

                // Transform collection of braces into an array of spans
                List<TextSpan> spans = new List<TextSpan>();
				_logger.LogDebug("HandleMatchBracesResponse(req={Req}): spans → {Spans}", req, spans);
                foreach (BraceMatch_DEPRECATED m in braces)
                {
                    spans.Add(m.a); spans.Add(m.b);
                }

                // Highlight
                if (spans.Count == 0) return;
                NativeMethods.ThrowOnFailure(req.View.HighlightMatchingBrace((uint)this.service.Preferences.HighlightMatchingBraceFlags, (uint)spans.Count, spans.ToArray()));

                //try to show the matching line in the statusbar
                if (spans.Count > 0 && this.service.Preferences.EnableShowMatchingBrace)
                {
                    IVsStatusbar statusBar = (IVsStatusbar)service.Site.GetService(typeof(SVsStatusbar));
					_logger.LogDebug("HandleMatchBracesResponse(req={Req}): statusBar → {StatusBar}", req, statusBar);
                    if (statusBar != null)
                    {
                        TextSpan span = spans[0];
						_logger.LogDebug("HandleMatchBracesResponse(req={Req}): span → {Span}", req, span);
                        bool found = false;
						_logger.LogDebug("HandleMatchBracesResponse(req={Req}): found → {Found}", req, found);
                        // Gather up the other side of the brace match so we can 
                        // display the text in the status bar. There could be more than one
                        // if MatchTriple was involved, in which case we merge them.
                        for (int i = 0, n = spans.Count; i < n; i++)
                        {
                            TextSpan brace = spans[i];
                            if (brace.iStartLine != req.Line)
                            {
                                if (brace.iEndLine != brace.iStartLine)
                                {
                                    brace.iEndLine = brace.iStartLine;
									_logger.LogDebug("HandleMatchBracesResponse(req={Req}): brace.iEndLine → {Arg1}", req, brace.iEndLine);
                                    brace.iEndIndex = this.GetLineLength(brace.iStartLine);
                                }
                                if (!found)
                                {
                                    span = brace;
                                }
                                else if (brace.iStartLine == span.iStartLine)
                                {
                                    span = TextSpanHelper.Merge(span, brace);
                                }
                                found = true;
                            }
                        }
                        if (found)
                        {
                            Debug.Assert(TextSpanHelper.IsPositive(span));
                            string text = this.GetText(span);
							_logger.LogDebug("HandleMatchBracesResponse(req={Req}): text → {Text}", req, text);

                            int start;
                            int len = text.Length;

                            for (start = 0; start < len && Char.IsWhiteSpace(text[start]); start++) ;

                            if (start < span.iEndIndex)
                            {
                                if (text.Length > 80)
                                {
                                    text = String.Format(CultureInfo.CurrentUICulture, SR.GetString(SR.Truncated), text.Substring(0, 80));
                                }
                                text = String.Format(CultureInfo.CurrentUICulture, SR.GetString(SR.BraceMatchStatus), text);
                                NativeMethods.ThrowOnFailure(statusBar.SetText(text));
                            }
                        }
                    }
                }
#if LANGTRACE
            } catch (Exception e) {
                Trace.WriteLine("HandleMatchBracesResponse exception: " + e.Message);
#endif
            }
            catch
            {
            }
        }

        public void GetPairExtents(IVsTextView textView, int line, int col, out TextSpan span)
        {
            span = new TextSpan();
            TextSpan startBraceSpan, endBraceSpan;
            this.GetPairExtents(textView, line, col, out startBraceSpan, out endBraceSpan);
            span.iStartLine = startBraceSpan.iStartLine;
            span.iStartIndex = startBraceSpan.iStartIndex;
            span.iEndLine = endBraceSpan.iStartLine;
            span.iEndIndex = endBraceSpan.iStartIndex;

            TextSpanHelper.MakePositive(ref span);
            Debug.Assert(TextSpanHelper.ValidSpan(this, span));
			_logger.LogDebug("<<< Exiting GetPairExtents(textView={TextView},line={Line},col={Col})", textView, line, col);
            return;
        }

        private bool GetPairExtents(IVsTextView textView, int line, int col, out TextSpan startBraceSpan, out TextSpan endBraceSpan)
        {
            bool found = false;
            startBraceSpan = new TextSpan();
            endBraceSpan = new TextSpan();

            // Synchronously return the matching brace location.      
            BackgroundRequest_DEPRECATED req = null;

            if (this.lastBraceMatchRequest != null && this.lastBraceMatchRequest.Timestamp == this.ChangeCount)
            {
                req = this.lastBraceMatchRequest;
            }
            else
            {
                req = this.BeginBackgroundRequest(line, col, new TokenInfo(), BackgroundRequestReason.MatchBraces, textView, RequireFreshResults.No, new BackgroundRequestResultHandler(HandleGetPairExtentResponse));
                // This blocks the UI thread. Give it a slice of time (20ms) and then just give up on this particular brace match.
                // If we end up aborting here then we'll return false and the user won't see a brace match. When HandleGetPairExtentResponse
                // is called it will fill in lastBraceMatchRequest which may match a future request.
                if (req == null || req.result == null || !req.result.TryWaitForBackgroundRequestCompletion(20))
                {
                    return false;
                }
            }

            if (req.ResultSink == null) return false;

            ArrayList braces = req.ResultSink.Braces;
            int matches = braces.Count;
            if (matches == 0)
                return found;

            // The following algorithm allows for multiple potentially overlapping
            // matches to be returned. This is because the same pairs used here are
            // also used in brace highlighting, and brace highlighting supports
            // MatchTriple which include more than 2 spans.  So here
            // we have to find which of the spans we are currently inside.

            int i = 0;
            for (i = 0; i < matches; i++)
            {
                BraceMatch_DEPRECATED m = (BraceMatch_DEPRECATED)req.ResultSink.Braces[i];
                TripleMatch t = m as TripleMatch;
                if (TextSpanHelper.ContainsInclusive(m.a, line, col))
                {
                    startBraceSpan = m.a;
                    endBraceSpan = m.b;
                    found = true;
                    break;
                }
                else if (TextSpanHelper.ContainsInclusive(m.b, line, col))
                {
                    if (t != null)
                    {
                        startBraceSpan = m.b;
                        endBraceSpan = t.c;
                    }
                    else
                    {
                        startBraceSpan = m.a;
                        endBraceSpan = m.b;
                    }
                    found = true;
                    break;
                }
                else if (t != null && TextSpanHelper.ContainsInclusive(t.c, line, col))
                {
                    startBraceSpan = m.a;
                    endBraceSpan = t.c;
                    found = true;
                    break;
                }
            }

            return found;
        }

        void HandleGetPairExtentResponse(BackgroundRequest_DEPRECATED request)
        {
            if (this.service == null)
            {
                return;
            }
            this.lastBraceMatchRequest = request;
        }

        public BackgroundRequest_DEPRECATED BeginBackgroundRequest(int line, int idx, TokenInfo info, BackgroundRequestReason reason, IVsTextView view, RequireFreshResults requireFreshResults, BackgroundRequestResultHandler callback, MethodTipMiscellany_DEPRECATED methodTipMiscellany = 0)
        {
			_logger.LogDebug(">>> Entering BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany})", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany);
            var wpfTextView = GetWpfTextViewFromVsTextView(view);
            var snapshot = wpfTextView.TextSnapshot;
			_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): wpfTextView → {WpfTextView}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, wpfTextView);

            if (this.disposed) return null;
            string fname = this.GetFilePath();

            Debug.Assert(snapshot != null);
            Debug.Assert(callback != null);

            // Check if we can shortcut executing the background request and just fill in the latest
            // cached scope for the active view from this.service.RecentFullTypeCheckResults.
            //
            // This must only kick in if ExecuteBackgroundRequest is equivalent to fetching a recent,
            // perhaps out-of-date scope.
            if (!this.NeedsVisualRefresh &&
                this.service.IsRecentScopeSufficientForBackgroundRequest(reason) &&
                (this.service.RecentFullTypeCheckResults != null) &&
                this.service.RecentFullTypeCheckFile.Equals(fname) &&
                requireFreshResults != RequireFreshResults.Yes)
            {
                BackgroundRequest_DEPRECATED request = this.service.CreateBackgroundRequest(this, line, idx, info, null, snapshot, methodTipMiscellany, fname, reason, view);
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request → {Request}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request);
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request.ResultIntellisenseInfo → {Arg8}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request.ResultIntellisenseInfo);
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request.ResultClearsDirtinessOfFile → {Arg8}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request.ResultClearsDirtinessOfFile);
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request.Timestamp → {Arg8}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request.Timestamp);
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request.IsSynchronous → {Arg8}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request.IsSynchronous);
                request.ResultIntellisenseInfo = this.service.RecentFullTypeCheckResults;
                request.ResultClearsDirtinessOfFile = false;
                request.Timestamp = this.ChangeCount;
                request.IsSynchronous = true;
                callback(request);
                return request;
            }
            else
            {

                string text = this.GetText(); // get all the text
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): text → {Text}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, text);
                BackgroundRequest_DEPRECATED request = this.service.CreateBackgroundRequest(this, line, idx, info, text, snapshot, methodTipMiscellany, fname, reason, view);
                request.Timestamp = this.ChangeCount;
                request.DirtySpan = this.dirtySpan;
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request.DirtySpan → {Arg8}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request.DirtySpan);
				_logger.LogDebug("BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany}): request.RequireFreshResults → {Arg8}", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany, request.RequireFreshResults);
                request.RequireFreshResults = requireFreshResults;

                if (!this.LanguageService.Preferences.EnableAsyncCompletion)
                {
                    request.IsSynchronous = true; //unless registry value indicates that sync ops always prefer async 
                }
                if (request.IsSynchronous)
                {
                    this.service.ExecuteBackgroundRequest(request);
                    callback(request);
                }
                else
                {
                    request.result = this.service.BeginBackgroundRequest(request, callback);
                }
			_logger.LogDebug("<<< Exiting BeginBackgroundRequest(line={Line},idx={Idx},info={Info},reason={Reason},view={View},requireFreshResults={RequireFreshResults},callback={Callback},methodTipMiscellany={MethodTipMiscellany})", line, idx, info, reason, view, requireFreshResults, callback, methodTipMiscellany);
                return request;
            }
        }

        public void HandleResponseHelper(BackgroundRequest_DEPRECATED req)
        {
            try
            {
                if (this.service == null) return;
                // If the request is out of sync with the buffer, then the error spans
                // and hidden regions could be wrong, so we ignore this parse and wait 
                // for the next OnIdle parse.
                if (req.ResultClearsDirtinessOfFile && req.Timestamp == this.ChangeCount)
                {
                    this.RecordViewRefreshed();
                    if (req.ResultIntellisenseInfo != null)
                    {

                        int end = Environment.TickCount;
                        if (req.StartTimeForOnIdleRequest != 0 && end > req.StartTimeForOnIdleRequest)
                        {
#if LANGTRACE
                            Trace.WriteLine("BackgroundRequest in " + (end - start) + " ticks");
#endif
                            this.lastOnIdleRequestDuration = end - req.StartTimeForOnIdleRequest; // for OnIdle loop
							_logger.LogDebug("HandleResponseHelper(req={Req}): lastOnIdleRequestDuration → {LastOnIdleRequestDuration}", req, lastOnIdleRequestDuration);
							_logger.LogDebug("HandleResponseHelper(req={Req}): this.lastOnIdleRequestDuration → {Arg1}", req, this.lastOnIdleRequestDuration);
                        }

                        if (req.View == this.service.LastActiveTextView)
                        {
                            this.service.RecentFullTypeCheckResults = req.ResultIntellisenseInfo;
                            this.service.RecentFullTypeCheckFile = req.FileName;
                        }
                    }
                    this.service.OnParseFileOrCheckFileComplete(req);
                }
            }
            catch
            {
			_logger.LogError("Exception in HandleResponseHelper(req={Req}): {Arg1}", req, e.Message);
            }

		_logger.LogDebug("<<< Exiting HandleResponseHelper(req={Req})", req);
        }


        public void HandleUntypedParseOrFullTypeCheckResponse(BackgroundRequest_DEPRECATED req)
        {
			_logger.LogDebug(">>> Entering HandleUntypedParseOrFullTypeCheckResponse(req={Req})", req);
            if (this.service == null) return;
            try
            {
			_logger.LogError("Exception in HandleUntypedParseOrFullTypeCheckResponse(req={Req}): {Arg1}", req, e.Message);
			_logger.LogDebug("<<< Exiting HandleUntypedParseOrFullTypeCheckResponse(req={Req})", req);
                Debug.Assert((req.Reason == BackgroundRequestReason.ParseFile || req.Reason == BackgroundRequestReason.FullTypeCheck), "this callback is being used for the wrong type of parse request");
#if LANGTRACE
                Trace.WriteLine("HandleUntypedParseOrFullTypeCheckResponse:" + req.Timestamp);
#endif
                if (this.service == null) return;

                HandleResponseHelper(req);
#if LANGTRACE
            } catch (Exception e) {
                Trace.WriteLine("HandleUntypedParseOrFullTypeCheckResponse exception: " + e.Message);
#endif
            }
            catch
            {
            }
        }

        public void FixupMarkerSpan(ref TextSpan span)
        {
			_logger.LogDebug(">>> Entering FixupMarkerSpan(span={Span})", span);
            // This is similar to TextSpanHelper.Normalize except that 
            // we try not to create empty spans at end of line, since VS doesn't like
            // empty spans for text markers.  See comment in CreateMaker in DocumentTask.cs 

            //adjust max. lines
            int lineCount;
            if (NativeMethods.Failed(this.textLines.GetLineCount(out lineCount)))
                return;
            span.iEndLine = Math.Min(span.iEndLine, lineCount - 1);
            //make sure the start is still before the end
            if (!TextSpanHelper.IsPositive(span))
            {
                span.iStartLine = span.iEndLine;
				_logger.LogDebug("FixupMarkerSpan(span={Span}): span.iStartLine → {Arg1}", span, span.iStartLine);
				_logger.LogDebug("FixupMarkerSpan(span={Span}): span.iStartIndex → {Arg1}", span, span.iStartIndex);
                span.iStartIndex = span.iEndIndex;
            }
            //adjust for line length
            int lineLength;
            if (NativeMethods.Failed(this.textLines.GetLengthOfLine(span.iStartLine, out lineLength)))
                return;
            span.iStartIndex = Math.Min(span.iStartIndex, lineLength);
            if (NativeMethods.Failed(this.textLines.GetLengthOfLine(span.iEndLine, out lineLength)))
                return;
            span.iEndIndex = Math.Min(span.iEndIndex, lineLength);

            if (TextSpanHelper.IsEmpty(span) && span.iStartIndex == lineLength && span.iEndLine + 1 < lineCount)
            {
                // Make the span include the newline if it was empty and at the end of the line.
                span.iEndLine++;
                span.iEndIndex = 0;
				_logger.LogDebug("FixupMarkerSpan(span={Span}): span.iEndIndex → {Arg1}", span, span.iEndIndex);
            }
			_logger.LogDebug("<<< Exiting FixupMarkerSpan(span={Span})", span);
        }
        private static ArrayList GroupBySeverity(ArrayList errors)
        {
			_logger.LogDebug(">>> Entering GroupBySeverity(errors={Errors})", errors);
            // Sort the errors by severity so that if there's more than 'max' errors, then
            // the errors actually reported are the most severe.  I do not use ArrayList.Sort 
            // because that would lose the order inherent in each group of errors provided by 
            // the language service, which is most likely some sort of parse-order which will 
            // make more sense to the user.
            ArrayList result = new ArrayList();
			_logger.LogDebug("GroupBySeverity(errors={Errors}): result → {Result}", errors, result);
            foreach (Severity s in new Severity[] { Severity.Fatal, Severity.Error, Severity.Warning, Severity.Hint })
            {
                foreach (ErrorNode e in errors)
                {
                    if (e.severity == s)
                    {
                        result.Add(e);
                    }
                }
            }
			_logger.LogDebug("<<< Exiting GroupBySeverity(errors={Errors})", errors);
            return result;
        }

        private void RemoveHiddenRegions()
        {
			_logger.LogDebug(">>> Entering RemoveHiddenRegions()");
            IVsHiddenTextSession session = GetHiddenTextSession();
            IVsEnumHiddenRegions ppenum;
			_logger.LogDebug("RemoveHiddenRegions(): session → {Session}", session);
            TextSpan[] aspan = new TextSpan[1];
            aspan[0] = GetDocumentSpan();
            NativeMethods.ThrowOnFailure(session.EnumHiddenRegions((uint)FIND_HIDDEN_REGION_FLAGS.FHR_BY_CLIENT_DATA, (System.IntPtr)SourceConstants.HiddenRegionCookie, aspan, out ppenum));
            uint fetched;
            IVsHiddenRegion[] aregion = new IVsHiddenRegion[1];
            while (ppenum.Next(1, aregion, out fetched) == NativeMethods.S_OK && fetched == 1)
            {
                NativeMethods.ThrowOnFailure(aregion[0].Invalidate((int)CHANGE_HIDDEN_REGION_FLAGS.chrNonUndoable));
			_logger.LogDebug("<<< Exiting RemoveHiddenRegions()");
            }

        }

        public void ToggleRegions()
        {
			_logger.LogDebug(">>> Entering ToggleRegions()");
            IVsHiddenTextSession session = GetHiddenTextSession();
            IVsEnumHiddenRegions ppenum;
			_logger.LogDebug("ToggleRegions(): session → {Session}", session);
            TextSpan[] aspan = new TextSpan[1];
            aspan[0] = GetDocumentSpan();
            NativeMethods.ThrowOnFailure(session.EnumHiddenRegions((uint)FIND_HIDDEN_REGION_FLAGS.FHR_BY_CLIENT_DATA, (System.IntPtr)SourceConstants.HiddenRegionCookie, aspan, out ppenum));
            uint fetched;
            IVsHiddenRegion[] aregion = new IVsHiddenRegion[1];
            using (new CompoundAction(this, "ToggleAllRegions"))
			using Microsoft.Extensions.Logging;
            {
                while (ppenum.Next(1, aregion, out fetched) == NativeMethods.S_OK && fetched == 1)
                {
					private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
                    uint dwState;
                    aregion[0].GetState(out dwState);
                    dwState ^= (uint)HIDDEN_REGION_STATE.hrsExpanded;
                    NativeMethods.ThrowOnFailure(aregion[0].SetState(dwState,
                        (uint)CHANGE_HIDDEN_REGION_FLAGS.chrDefault));
                }
            }
			_logger.LogDebug("<<< Exiting ToggleRegions()");
        }

        public void DisableOutlining()
        {
			_logger.LogDebug(">>> Entering DisableOutlining()");
            this.OutliningEnabled = false;
            this.RemoveHiddenRegions();
			_logger.LogDebug("DisableOutlining(): this.OutliningEnabled → {Arg0}", this.OutliningEnabled);
			_logger.LogDebug("<<< Exiting DisableOutlining()");
        }


        public IVsHiddenTextSession GetHiddenTextSession()
        {
			_logger.LogDebug(">>> Entering GetHiddenTextSession()");
            if (this.hiddenTextSession == null)
            {
                IVsHiddenTextManager htextmgr = service.Site.GetService(typeof(SVsTextManager)) as IVsHiddenTextManager;
				_logger.LogDebug("GetHiddenTextSession(): htextmgr → {Htextmgr}", htextmgr);
                if (htextmgr != null)
                {
                    IVsHiddenTextSession session = null;
                    int hr = htextmgr.GetHiddenTextSession(textLines, out session);
					_logger.LogDebug("GetHiddenTextSession(): hr → {Hr}", hr);
                    if (hr == NativeMethods.E_FAIL)
                    {
                        // Then there was no hidden text session.
                        NativeMethods.ThrowOnFailure(htextmgr.CreateHiddenTextSession(0, textLines, this, out session));
                    }
                    this.hiddenTextSession = session;
					_logger.LogDebug("GetHiddenTextSession(): hiddenTextSession → {HiddenTextSession}", hiddenTextSession);
					_logger.LogDebug("GetHiddenTextSession(): this.hiddenTextSession → {Arg0}", this.hiddenTextSession);
                }
            }
			_logger.LogDebug("<<< Exiting GetHiddenTextSession()");
            return this.hiddenTextSession;
        }

        public bool OutliningEnabled
        {
            get
            {
                return this.doOutlining;
            }
            set
            {
                if (this.doOutlining != value)
                {
                    this.doOutlining = value;
                    if (value)
                    {
                        this.RecordChangeToView();
                        // force reparse as soon as possible.
                        this.DirtyTime = Math.Max(0, this.DirtyTime - this.service.Preferences.CodeSenseDelay);
                    }
                }
            }
        }

        public void OnHiddenRegionChange(IVsHiddenRegion region, HIDDEN_REGION_EVENT evt, int fBufferModifiable)
        {
		_logger.LogDebug(">>> Entering OnHiddenRegionChange(region={Region},evt={Evt},fBufferModifiable={FBufferModifiable})", region, evt, fBufferModifiable);
		_logger.LogDebug("<<< Exiting OnHiddenRegionChange(region={Region},evt={Evt},fBufferModifiable={FBufferModifiable})", region, evt, fBufferModifiable);
        }

        public int GetTipText(IVsHiddenRegion region, string[] result)
        {
			_logger.LogDebug(">>> Entering GetTipText(region={Region},result={Result})", region, result);
            if (result != null && result.Length > 0)
            {
                TextSpan[] aspan = new TextSpan[1];
                NativeMethods.ThrowOnFailure(region.GetSpan(aspan));
                result[0] = this.GetText(aspan[0]);
            }
			_logger.LogDebug("<<< Exiting GetTipText(region={Region},result={Result})", region, result);
            return NativeMethods.S_OK;
        }

        public int GetMarkerCommandInfo(IVsHiddenRegion region, int item, string[] outText, uint[] flags)
        {
			_logger.LogDebug(">>> Entering GetMarkerCommandInfo(region={Region},item={Item},outText={OutText},flags={Flags})", region, item, outText, flags);
            if (flags != null && flags.Length > 0)
                flags[0] = 0;
            if (outText != null && outText.Length > 0)
                outText[0] = null;
			_logger.LogDebug("<<< Exiting GetMarkerCommandInfo(region={Region},item={Item},outText={OutText},flags={Flags})", region, item, outText, flags);
            return NativeMethods.E_NOTIMPL;
        }

        public int ExecMarkerCommand(IVsHiddenRegion region, int cmd)
        {
			_logger.LogDebug(">>> Entering ExecMarkerCommand(region={Region},cmd={Cmd})", region, cmd);
			_logger.LogDebug("<<< Exiting ExecMarkerCommand(region={Region},cmd={Cmd})", region, cmd);
            return NativeMethods.E_NOTIMPL;
        }

        public int MakeBaseSpanVisible(IVsHiddenRegion region, TextSpan[] span)
        {
			_logger.LogDebug(">>> Entering MakeBaseSpanVisible(region={Region},span={Span})", region, span);
			_logger.LogDebug("<<< Exiting MakeBaseSpanVisible(region={Region},span={Span})", region, span);
            return NativeMethods.E_NOTIMPL;
        }

        public void OnBeforeSessionEnd()
        {
		_logger.LogDebug(">>> Entering OnBeforeSessionEnd()");
		_logger.LogDebug("<<< Exiting OnBeforeSessionEnd()");
        }

        public abstract void OnUserDataChange(ref Guid riidKey, object vtNewValue);
    }

    /// <summary>
    /// This class can be used in a using statement to open and close a compound edit action
    /// via IVsCompoundAction interface.  Be sure to call Close() at the end of your using
    /// statement, otherwise Dispose will call Abort.
    /// </summary>
    internal class CompoundAction : IDisposable
    {
        IVsCompoundAction action;
        bool opened;
        ISource src;
        Colorizer colorizer;

        internal CompoundAction(ISource src, string description)
        {
			_logger.LogDebug(">>> Entering CompoundAction(src={Src},description={Description})", src, description);
            this.opened = false;
            this.src = src;
			_logger.LogDebug("CompoundAction(src={Src},description={Description}): this.opened → {Arg2}", src, description, this.opened);
			_logger.LogDebug("CompoundAction(src={Src},description={Description}): src → {Src1}", src, description, src);
			_logger.LogDebug("CompoundAction(src={Src},description={Description}): this.src → {Arg2}", src, description, this.src);
			_logger.LogDebug("CompoundAction(src={Src},description={Description}): opened → {Opened}", src, description, opened);
            this.action = (IVsCompoundAction)src.GetTextLines();
            if (this.action == null)
            {
				_logger.LogWarning("Throwing ArgumentNullException from CompoundAction(src={Src},description={Description})", src, description);
				_logger.LogDebug("CompoundAction(src={Src},description={Description}): action → {Action}", src, description, action);
                throw new ArgumentNullException("(IVsCompoundAction)src.GetTextLines()");
            }
            NativeMethods.ThrowOnFailure(action.OpenCompoundAction(description));
            this.opened = true;
            this.colorizer = src.GetColorizer();
            if (colorizer != null) colorizer.Suspend(); // batch colorization            
			_logger.LogDebug("CompoundAction(src={Src},description={Description}): colorizer → {Colorizer}", src, description, colorizer);
			_logger.LogDebug("<<< Exiting CompoundAction(src={Src},description={Description})", src, description);
        }

        internal void FlushEditActions()
        {
			_logger.LogDebug(">>> Entering FlushEditActions()");
            // in case there is already a compound action under way, this enables the caller
            // to see a consistent buffer coordinate system.
            action.FlushEditActions(); // sometimes returns E_NOTIMPL and this is expected!            
			_logger.LogDebug("<<< Exiting FlushEditActions()");
        }

        public virtual void Dispose()
        {
            Close();
        }

        internal void Close()
        {
            if (opened && action != null)
            {
                action.CloseCompoundAction();
                action = null;
                opened = false;
                ResumeColorization();
            }
        }

        internal void Abort()
        {
			_logger.LogDebug(">>> Entering Abort()");
            if (opened && action != null)
            {
                action.AbortCompoundAction();
                action = null;
				_logger.LogDebug("Abort(): action → {Action}", action);
                opened = false;
				_logger.LogDebug("Abort(): opened → {Opened}", opened);
                ResumeColorization(); // batch colorization
            }
			_logger.LogDebug("<<< Exiting Abort()");
        }

        void ResumeColorization()
        {
            if (colorizer != null)
            {
                colorizer.Resume(); // batch colorization
                TextSpan span = src.DirtySpan;
                int start = span.iStartLine;
                int end = span.iEndLine;
                src.Recolorize(start, end);
                colorizer = null;
            }
        }
    }

    /// <summary>
    /// This class can be used in a using statement to open and close a compound edit action
    /// via IVsCompoundAction interface from an IVsTextView.  This allows the view to optimize 
    /// it's updates based on edits you are making on the buffer, so it's the preferred way of
    /// doing things if you have access to the IVsTextView.  If not, use CompoundAction.
    /// </summary>
    internal class CompoundViewAction : IDisposable
    {
        IVsCompoundAction action;
        bool opened;
        internal CompoundViewAction(IVsTextView view, string description)
        {
			_logger.LogDebug(">>> Entering CompoundViewAction(view={View},description={Description})", view, description);
            opened = false;
            action = (IVsCompoundAction)view;
            if (this.action == null)
            {
				_logger.LogWarning("Throwing ArgumentNullException from CompoundViewAction(view={View},description={Description})", view, description);
                throw new ArgumentNullException("(IVsCompoundAction)view");
            }
            NativeMethods.ThrowOnFailure(action.OpenCompoundAction(description));
            opened = true;
			_logger.LogDebug("<<< Exiting CompoundViewAction(view={View},description={Description})", view, description);
        }

        internal void FlushEditActions()
        {
            // in case there is already a compound action under way, this enables the caller
            // to see a consistent buffer coordinate system.
            action.FlushEditActions(); // sometimes returns E_NOTIMPL and this is expected!            
        }

        /// <summary>This method calls Close if you have not already called Close</summary>
        public virtual void Dispose()
        {
            Close();
        }

        internal void Close()
        {
            if (opened && action != null)
            {
                action.CloseCompoundAction();
                action = null;
                opened = false;
            }
			_logger.LogDebug(">>> Entering Close()");
			_logger.LogError("Exception in Close(): {Arg0}", COMException.getMessage());
			_logger.LogDebug("<<< Exiting Close()");
			_logger.LogDebug("Close(): textView → {TextView}", textView);
        }

        internal void Abort()
        {
            if (opened && action != null)
            {
                action.AbortCompoundAction();
                action = null;
                opened = false;
            }
        }
    }


    //==================================================================================
    internal sealed class CompletionSet : IVsCompletionSet, IVsCompletionSetEx, IDisposable
    {
        ImageList imageList;
        bool displayed;
        string committedWord;
        char commitChar;
        int commitIndex;
        IVsTextView textView;
        Declarations_DEPRECATED decls;
        string filterText;
        ISource source;
        bool isCommitted;
        bool wasUnique;
        int initialLine = 0;
        int initialIndex = 0;
        bool haveInitialLineAndIndex = false;

        internal CompletionSet(ImageList imageList, ISource source)
        {
            this.imageList = imageList;
            this.source = source;
        }

        public bool IsDisplayed
        {
            get
            {
                return this.displayed;
            }
        }

        public bool IsCommitted
        {
            get
            {
                return this.isCommitted;
            }
        }

        public string OnCommitText
        {
            get
            {
                return this.committedWord;
            }
        }

        public void Init(IVsTextView textView, Declarations_DEPRECATED declarations, bool completeWord)
        {
			_logger.LogDebug(">>> Entering Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord})", textView, declarations, completeWord);
            Close();
            this.textView = textView;
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): textView → {TextView1}", textView, declarations, completeWord, textView);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.textView → {Arg3}", textView, declarations, completeWord, this.textView);
            this.decls = declarations;
            this.filterText = "";
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): decls → {Decls}", textView, declarations, completeWord, decls);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.decls → {Arg3}", textView, declarations, completeWord, this.decls);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.filterText → {Arg3}", textView, declarations, completeWord, this.filterText);

            //check if we have members
            long count = decls.GetCount(this.filterText);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): count → {Count}", textView, declarations, completeWord, count);
            if (count <= 0) return;

            //initialise and refresh      
            UpdateCompletionFlags flags = UpdateCompletionFlags.UCS_NAMESCHANGED;

            if (completeWord) flags |= UpdateCompletionFlags.UCS_COMPLETEWORD;

            this.wasUnique = false;
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.wasUnique → {Arg3}", textView, declarations, completeWord, this.wasUnique);
            this.initialLine = 0;
            this.initialIndex = 0;
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): initialLine → {InitialLine}", textView, declarations, completeWord, initialLine);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.initialLine → {Arg3}", textView, declarations, completeWord, this.initialLine);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): initialIndex → {InitialIndex}", textView, declarations, completeWord, initialIndex);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.initialIndex → {Arg3}", textView, declarations, completeWord, this.initialIndex);
            this.haveInitialLineAndIndex = false;

            int hr = textView.UpdateCompletionStatus(this, (uint)flags);
			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): hr → {Hr}", textView, declarations, completeWord, hr);
            NativeMethods.ThrowOnFailure(hr);

			_logger.LogDebug("Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord}): this.haveInitialLineAndIndex → {Arg3}", textView, declarations, completeWord, this.haveInitialLineAndIndex);
            this.displayed = (!this.wasUnique || !completeWord);
			_logger.LogDebug("<<< Exiting Init(textView={TextView},declarations={Declarations},completeWord={CompleteWord})", textView, declarations, completeWord);
        }

        public void Dispose()
        {
            Close();
            if (imageList != null) imageList.Dispose();
            this.imageList = null;
        }

        public void Close()
        {
            if (this.displayed && this.textView != null)
            {
                // Here we can't throw or exit because we need to call Dispose on
                // the disposable members.
                try
                {
                    textView.UpdateCompletionStatus(null, 0);
                }
                catch (COMException)
                {
                }
            }
            this.displayed = false;
            this.textView = null;
            this.initialLine = 0;
            this.initialIndex = 0;
            this.haveInitialLineAndIndex = false;
        }

        public char OnAutoComplete()
        {
			_logger.LogDebug(">>> Entering OnAutoComplete()");
            this.isCommitted = false;
            if (this.decls != null)
            {
			_logger.LogDebug("OnAutoComplete(): this.isCommitted → {Arg0}", this.isCommitted);
			_logger.LogDebug("<<< Exiting OnAutoComplete()");
                return this.decls.OnAutoComplete(this.textView, this.committedWord, this.commitChar, this.commitIndex);
            }
            return '\0';
        }

        //--------------------------------------------------------------------------
        //IVsCompletionSet methods
        //--------------------------------------------------------------------------
        public int GetImageList(out IntPtr phImages)
        {
			_logger.LogDebug(">>> Entering GetImageList()");
            phImages = this.imageList.Handle;
			_logger.LogDebug("GetImageList(): phImages → {PhImages}", phImages);
			_logger.LogDebug("<<< Exiting GetImageList()");
            return NativeMethods.S_OK;
        }

        public uint GetFlags()
        {
			_logger.LogDebug(">>> Entering GetFlags()");
			_logger.LogDebug("<<< Exiting GetFlags()");
            return (uint)UpdateCompletionFlags.CSF_HAVEDESCRIPTIONS | (uint)UpdateCompletionFlags.CSF_CUSTOMCOMMIT | (uint)UpdateCompletionFlags.CSF_INITIALEXTENTKNOWN | (uint)UpdateCompletionFlags.CSF_CUSTOMMATCHING;
        }

        public int GetCount()
        {
			_logger.LogDebug(">>> Entering GetCount()");
			_logger.LogDebug("<<< Exiting GetCount()");
            return this.decls.GetCount(this.filterText);
        }

        public int GetDisplayText(int index, out string text, int[] glyph)
        {
			_logger.LogDebug(">>> Entering GetDisplayText(index={Index},glyph={Glyph})", index, glyph);
            if (glyph != null)
            {
                glyph[0] = this.decls.GetGlyph(this.filterText, index);
            }
            text = this.decls.GetDisplayText(this.filterText, index);
			_logger.LogDebug("GetDisplayText(index={Index},glyph={Glyph}): text → {Text}", index, glyph, text);
			_logger.LogDebug("<<< Exiting GetDisplayText(index={Index},glyph={Glyph})", index, glyph);
            return NativeMethods.S_OK;
        }

        public int GetDescriptionText(int index, out string description)
        {
			_logger.LogDebug(">>> Entering GetDescriptionText(index={Index})", index);
            description = this.decls.GetDescription(this.filterText, index);
			_logger.LogDebug("GetDescriptionText(index={Index}): description → {Description}", index, description);
			_logger.LogDebug("<<< Exiting GetDescriptionText(index={Index})", index);
            return NativeMethods.S_OK;
        }

        public int GetInitialExtent(out int line, out int startIdx, out int endIdx)
        {
		_logger.LogDebug(">>> Entering GetInitialExtent()");

            int hr = NativeMethods.S_OK;
			_logger.LogDebug("GetInitialExtent(): hr → {Hr}", hr);

            // Record the initial line and index the first time this is called since Init, for use in the MemberSelect code below.
            if (!this.haveInitialLineAndIndex)
            {
                NativeMethods.ThrowOnFailure(this.textView.GetCaretPos(out this.initialLine, out this.initialIndex));
                this.haveInitialLineAndIndex = true;
				_logger.LogDebug("GetInitialExtent(): this.haveInitialLineAndIndex → {Arg0}", this.haveInitialLineAndIndex);
            }

            // When we're doing a MemberSelect, don't use the token to the right
            // of the cursor position
            if (this.decls.Reason == BackgroundRequestReason.MemberSelect)
            {
                int lineIgnored;
                int caretIdx;
                NativeMethods.ThrowOnFailure(this.textView.GetCaretPos(out lineIgnored, out caretIdx));
                line = this.initialLine;
				_logger.LogDebug("GetInitialExtent(): line → {Line}", line);
				_logger.LogDebug("GetInitialExtent(): endIdx → {EndIdx}", endIdx);
                startIdx = this.initialIndex;
				_logger.LogDebug("GetInitialExtent(): startIdx → {StartIdx}", startIdx);
                endIdx = caretIdx;
            }
            else
            {
                int idx;
                NativeMethods.ThrowOnFailure(this.textView.GetCaretPos(out line, out idx));
                hr = GetTokenExtent(line, idx, out startIdx, out endIdx);
            }

            Debug.Assert(TextSpanHelper.ValidCoord(this.source, line, startIdx) &&
                TextSpanHelper.ValidCoord(this.source, line, endIdx));
			_logger.LogDebug("<<< Exiting GetInitialExtent()");
            return hr;
        }

        int GetTokenExtent(int line, int idx, out int startIdx, out int endIdx)
        {
            int hr = Microsoft.VisualStudio.VSConstants.S_OK;
            bool rc = this.source.GetWordExtent(line, idx, FSharpSourceBase_DEPRECATED.WholeToken, out startIdx, out endIdx);
            // make sure the span is positive.
            endIdx = Math.Max(startIdx, endIdx);

            if (!rc && idx > 0)
            {
                rc = this.source.GetWordExtent(line, idx - 1, FSharpSourceBase_DEPRECATED.WholeToken, out startIdx, out endIdx);
                if (!rc)
                {
                    // Must stop core text editor from looking at startIdx and endIdx since they are likely
                    // invalid.  So we must return a real failure here, not just S_FALSE.
                    startIdx = endIdx = idx;
                    hr = Microsoft.VisualStudio.VSConstants.E_NOTIMPL;
                }
                else
                {
                    endIdx = Math.Max(endIdx, idx);
                }
            }
            return hr;
        }

        public int GetBestMatch(string textSoFar, int length, out int index, out uint flags)
        {
			_logger.LogDebug(">>> Entering GetBestMatch(textSoFar={TextSoFar},length={Length})", textSoFar, length);
            flags = 0;
            index = 0;
			_logger.LogDebug("GetBestMatch(textSoFar={TextSoFar},length={Length}): index → {Index}", textSoFar, length, index);
			_logger.LogDebug("<<< Exiting GetBestMatch(textSoFar={TextSoFar},length={Length})", textSoFar, length);
			_logger.LogDebug("GetBestMatch(textSoFar={TextSoFar},length={Length}): flags → {Flags}", textSoFar, length, flags);
#if     TRACE_PARSING
            Trace.WriteLine("GetBestMatch '" + textSoFar + "'");
#endif
            if (textSoFar != this.filterText)
            {
#pragma warning disable VSTHRD001 // Avoid legacy thread switching APIs
                System.Threading.SynchronizationContext.Current.Post((object state) =>
#pragma warning restore VSTHRD001 // Avoid legacy thread switching APIs
                {
                    this.filterText = textSoFar;
					_logger.LogDebug("GetBestMatch(textSoFar={TextSoFar},length={Length}): this.filterText → {Arg2}", textSoFar, length, this.filterText);
                    if (this.textView != null)
                    {
                        UpdateCompletionFlags ucsFlags = UpdateCompletionFlags.UCS_NAMESCHANGED;
                        NativeMethods.ThrowOnFailure(textView.UpdateCompletionStatus(this, (uint)ucsFlags));
                    }
                }, null);
            }

            bool uniqueMatch = false;
            bool shouldSelectItem = false;
            this.decls.GetBestMatch(this.filterText, textSoFar, out index, out uniqueMatch, out shouldSelectItem);
            if (index < 0 || index >= GetCount())
            {
                index = 0;
                uniqueMatch = false;
            }
            else if (shouldSelectItem)
            {
                // Indicate that we want to select something in the list.
                flags = (uint)UpdateCompletionFlags.GBM_SELECT;
            }
            if (uniqueMatch)
            {
                flags |= (uint)UpdateCompletionFlags.GBM_UNIQUE;
                this.wasUnique = true;
				_logger.LogDebug("GetBestMatch(textSoFar={TextSoFar},length={Length}): this.wasUnique → {Arg2}", textSoFar, length, this.wasUnique);
            }
            return NativeMethods.S_OK;
        }

        public int OnCommit(string textSoFar, int index, int selected, ushort commitChar, out string completeWord)
        {
			_logger.LogDebug(">>> Entering OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar})", textSoFar, index, selected, commitChar);
            char ch = (char)commitChar;
			_logger.LogDebug("<<< Exiting OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar})", textSoFar, index, selected, commitChar);
            bool isCommitChar = true;
#if     TRACE_PARSING
            Trace.WriteLine("OnCommit '" + textSoFar + "'," + index + "," + selected + "," + commitChar.ToString(CultureInfo.CurrentUICulture));
#endif
            if (commitChar != 0)
            {
                // if the char is in the list of given member names then obviously it
                // is not a commit char.
                int i = (textSoFar == null) ? 0 : textSoFar.Length;
                for (int j = 0, n = decls.GetCount(this.filterText); j < n; j++)
                {
                    string name = decls.GetName(this.filterText, j);
                    if (name.Length > i && name[i] == commitChar)
                    {
                        if (i == 0 || String.Compare(name.Substring(0, i), textSoFar, true, CultureInfo.CurrentUICulture) == 0)
                        {
                            goto nocommit; // cannot be a commit char if it is an expected char in a matching name
                        }
                    }
                }
                isCommitChar = this.decls.IsCommitChar(ch);
            }

            completeWord = textSoFar;
			_logger.LogDebug("OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar}): completeWord → {CompleteWord}", textSoFar, index, selected, commitChar, completeWord);
            if (isCommitChar)
            {
                if (selected == 0) index = -1;
                this.committedWord = completeWord = this.decls.OnCommit(this.filterText, index);
				_logger.LogDebug("OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar}): this.isCommitted → {Arg4}", textSoFar, index, selected, commitChar, this.isCommitted);
                this.commitChar = ch;
				_logger.LogDebug("OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar}): commitChar → {CommitChar1}", textSoFar, index, selected, commitChar, commitChar);
				_logger.LogDebug("OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar}): this.commitChar → {Arg4}", textSoFar, index, selected, commitChar, this.commitChar);
                this.commitIndex = index;
                this.isCommitted = true;
				_logger.LogDebug("OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar}): commitIndex → {CommitIndex}", textSoFar, index, selected, commitChar, commitIndex);
				_logger.LogDebug("OnCommit(textSoFar={TextSoFar},index={Index},selected={Selected},commitChar={CommitChar}): this.commitIndex → {Arg4}", textSoFar, index, selected, commitChar, this.commitIndex);
                return NativeMethods.S_OK;
            }
        nocommit:
            // S_FALSE return means the character is not a commit character.
            completeWord = textSoFar;
            return NativeMethods.S_FALSE;
        }

        public void Dismiss()
        {
            this.displayed = false;
            this.Close();
			_logger.LogDebug(">>> Entering Dismiss()");
			_logger.LogDebug("<<< Exiting Dismiss()");
        }

        public int CompareItems(string bstrSoFar, string bstrOther, int lCharactersToCompare, out int plResult)
        {
			_logger.LogDebug(">>> Entering CompareItems(bstrSoFar={BstrSoFar},bstrOther={BstrOther},lCharactersToCompare={LCharactersToCompare})", bstrSoFar, bstrOther, lCharactersToCompare);
            plResult = 0;
			_logger.LogDebug("CompareItems(bstrSoFar={BstrSoFar},bstrOther={BstrOther},lCharactersToCompare={LCharactersToCompare}): plResult → {PlResult}", bstrSoFar, bstrOther, lCharactersToCompare, plResult);
			_logger.LogDebug("<<< Exiting CompareItems(bstrSoFar={BstrSoFar},bstrOther={BstrOther},lCharactersToCompare={LCharactersToCompare})", bstrSoFar, bstrOther, lCharactersToCompare);
            return NativeMethods.E_NOTIMPL;
        }

        public int IncreaseFilterLevel(int iSelectedItem)
        {
			_logger.LogDebug(">>> Entering IncreaseFilterLevel(iSelectedItem={ISelectedItem})", iSelectedItem);
			_logger.LogDebug("<<< Exiting IncreaseFilterLevel(iSelectedItem={ISelectedItem})", iSelectedItem);
            return NativeMethods.E_NOTIMPL;
        }

        public int DecreaseFilterLevel(int iSelectedItem)
        {
			_logger.LogDebug(">>> Entering DecreaseFilterLevel(iSelectedItem={ISelectedItem})", iSelectedItem);
			_logger.LogDebug("<<< Exiting DecreaseFilterLevel(iSelectedItem={ISelectedItem})", iSelectedItem);
            return NativeMethods.E_NOTIMPL;
        }

        public int GetCompletionItemColor(int iIndex, out uint dwFGColor, out uint dwBGColor)
        {
			_logger.LogDebug(">>> Entering GetCompletionItemColor(iIndex={IIndex})", iIndex);
            dwFGColor = dwBGColor = 0;
			_logger.LogDebug("<<< Exiting GetCompletionItemColor(iIndex={IIndex})", iIndex);
            return NativeMethods.E_NOTIMPL;
        }

        public int GetFilterLevel(out int iFilterLevel)
        {
			_logger.LogDebug(">>> Entering GetFilterLevel()");
            iFilterLevel = 0;
			_logger.LogDebug("GetFilterLevel(): iFilterLevel → {IFilterLevel}", iFilterLevel);
			_logger.LogDebug("<<< Exiting GetFilterLevel()");
            return NativeMethods.E_NOTIMPL;
        }

        public int OnCommitComplete()
        {
			_logger.LogDebug(">>> Entering OnCommitComplete()");
            CodeWindowManager mgr = this.source.LanguageService.GetCodeWindowManagerForView(this.textView);
            if (mgr != null)
            {
                ViewFilter filter = mgr.GetFilter(this.textView);
				_logger.LogDebug("OnCommitComplete(): filter → {Filter}", filter);
                if (filter != null)
                {
                    filter.OnAutoComplete();
                }
            }
			_logger.LogDebug("<<< Exiting OnCommitComplete()");
            return NativeMethods.S_OK;
        }
    }

    //-------------------------------------------------------------------------------------

    internal sealed class MethodData : IVsMethodData, IDisposable
    {
        IServiceProvider provider;
        IVsMethodTipWindow methodTipWindow;
        MethodListForAMethodTip_DEPRECATED methods;
        private NativeStringsCacheForOverloads nativeStringsCacheForOverloads;
        int currentParameter;
        int currentMethod;
        bool displayed;
        IVsTextView textView;
        TextSpan context;

        internal MethodData(IServiceProvider site)
        {
			_logger.LogDebug(">>> Entering MethodData(site={Site})", site);
            this.provider = site;
            Microsoft.VisualStudio.Shell.Package pkg = (Microsoft.VisualStudio.Shell.Package)site.GetService(typeof(Microsoft.VisualStudio.Shell.Package));
			_logger.LogDebug("MethodData(site={Site}): pkg → {Pkg}", site, pkg);
			_logger.LogDebug("MethodData(site={Site}): this.provider → {Arg1}", site, this.provider);
			_logger.LogDebug("MethodData(site={Site}): provider → {Provider}", site, provider);
            if (pkg == null)
            {
				_logger.LogWarning("Throwing NullReferenceException from MethodData(site={Site})", site);
                throw new NullReferenceException(typeof(Microsoft.VisualStudio.Shell.Package).FullName);
            }
            Guid riid = typeof(IVsMethodTipWindow).GUID;
			_logger.LogDebug("MethodData(site={Site}): riid → {Riid}", site, riid);
            Guid clsid = typeof(VsMethodTipWindowClass).GUID;
			_logger.LogDebug("MethodData(site={Site}): clsid → {Clsid}", site, clsid);
            this.methodTipWindow = (IVsMethodTipWindow)pkg.CreateInstance(ref clsid, ref riid, typeof(IVsMethodTipWindow));
			_logger.LogDebug("MethodData(site={Site}): methodTipWindow → {MethodTipWindow}", site, methodTipWindow);
            if (this.methodTipWindow != null)
            {
                NativeMethods.ThrowOnFailure(methodTipWindow.SetMethodData(this));
            }
			_logger.LogDebug("<<< Exiting MethodData(site={Site})", site);
        }

        public IServiceProvider Provider
        {
            get { return this.provider; }
            set { this.provider = value; }
        }

        public IVsMethodTipWindow MethodTipWindow
        {
            get { return this.methodTipWindow; }
            set { this.methodTipWindow = value; }
        }

        public IVsTextView TextView
        {
            get { return this.textView; }
            set { this.textView = value; }
        }

        public bool IsDisplayed
        {
            get
            {
                return this.displayed;
            }
        }

        private static bool MethodsSeemToDiffer(MethodListForAMethodTip_DEPRECATED a, MethodListForAMethodTip_DEPRECATED b)
        {
			_logger.LogDebug(">>> Entering MethodsSeemToDiffer(a={A},b={B})", a, b);
            // this is an approximate test, that is good enough in practice
			_logger.LogDebug("<<< Exiting MethodsSeemToDiffer(a={A},b={B})", a, b);
            return (a.GetName(0) != b.GetName(0))
                || (a.GetCount() != b.GetCount())
                || (!(a.GetParameterLocations()[0].Equals(b.GetParameterLocations()[0])));
        }

        private static HashSet<string> FormalParamNames(MethodListForAMethodTip_DEPRECATED m, int index)
        {
			_logger.LogDebug(">>> Entering FormalParamNames(m={M},index={Index})", m, index);
            int numParams = m.GetParameterCount(index);
            HashSet<string> hs = new HashSet<string>();
			_logger.LogDebug("FormalParamNames(m={M},index={Index}): hs → {Hs}", m, index, hs);
			_logger.LogDebug("FormalParamNames(m={M},index={Index}): numParams → {NumParams}", m, index, numParams);
            for (int i = 0; i < numParams; ++i)
            {
                string name, display, description;
                m.GetParameterInfo(index, i, out name, out display, out description);
                hs.Add(name);
            }
			_logger.LogDebug("<<< Exiting FormalParamNames(m={M},index={Index})", m, index);
            return hs;
        }

        public void Refresh(IVsTextView textView, MethodListForAMethodTip_DEPRECATED methods, TextSpan context, MethodTipMiscellany_DEPRECATED methodTipMiscellany)
        {
			_logger.LogDebug(">>> Entering Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany})", textView, methods, context, methodTipMiscellany);
            bool needToDismissNow = false;
            if (this.displayed && methodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedBackspace
                && MethodsSeemToDiffer(this.methods, methods))
            {
				_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): needToDismissNow → {NeedToDismissNow}", textView, methods, context, methodTipMiscellany, needToDismissNow);
                // We just hit backspace, and apparently the 'set of methods' changed.  This most commonly happens in a case like
                //     foo(42, bar(    // in a tip for bar(), now press backspace
                //     foo(42, bar     // now we're in a location where we'd be in a tip for foo()
                // and we want to dismiss the tip.
                needToDismissNow = true;
            }
            this.methods = methods;
			_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): methods → {Methods1}", textView, methods, context, methodTipMiscellany, methods);
			_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): this.methods → {Arg4}", textView, methods, context, methodTipMiscellany, this.methods);
            if (nativeStringsCacheForOverloads != null)
            {
                nativeStringsCacheForOverloads.Free();
            }
            nativeStringsCacheForOverloads = new NativeStringsCacheForOverloads(methods.GetCount(), this);
            this.context = context;
			_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): nativeStringsCacheForOverloads → {NativeStringsCacheForOverloads}", textView, methods, context, methodTipMiscellany, nativeStringsCacheForOverloads);
			_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): context → {Context1}", textView, methods, context, methodTipMiscellany, context);
			_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): this.context → {Arg4}", textView, methods, context, methodTipMiscellany, this.context);
            this.textView = textView;
            if (needToDismissNow)
            {
				_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): textView → {TextView1}", textView, methods, context, methodTipMiscellany, textView);
				_logger.LogDebug("Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany}): this.textView → {Arg4}", textView, methods, context, methodTipMiscellany, this.textView);
                this.Dismiss();
            }
            else
            {
				var __logStart = System.Diagnostics.Stopwatch.StartNew();
				_logger.LogInformation("Refresh(textView,methods,context,methodTipMiscellany)={TextView},{Methods},{Context},{MethodTipMiscellany}: database query executed in {Arg4} ms", textView, methods, context, methodTipMiscellany, __logStart.ElapsedMilliseconds);
                this.Refresh(methodTipMiscellany);
            }
			_logger.LogDebug(">>> Entering Refresh(methodTipMiscellany={MethodTipMiscellany})", methodTipMiscellany);
			_logger.LogDebug("<<< Exiting Refresh(textView={TextView},methods={Methods},context={Context},methodTipMiscellany={MethodTipMiscellany})", textView, methods, context, methodTipMiscellany);
			_logger.LogDebug("<<< Exiting Refresh(methodTipMiscellany={MethodTipMiscellany})", methodTipMiscellany);
        }
        public void Refresh(MethodTipMiscellany_DEPRECATED methodTipMiscellany)
        {
            var wpfTextView = FSharpSourceBase_DEPRECATED.GetWpfTextViewFromVsTextView(textView);
            var ranges = methods.GetParameterRanges();
			_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): ranges → {Ranges}", methodTipMiscellany, ranges);
			_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): wpfTextView → {WpfTextView}", methodTipMiscellany, wpfTextView);
            Debug.Assert(ranges != null && ranges.Length > 0);

            // Don't do anything for open parens and commas that aren't intrinsic to a method call
            if (!this.displayed && methodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedCloseParen)
            {
                return;  // close paren must never cause it to appear
            }
            if (!this.displayed && methodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedOpenParen)
            {
                // the only good open paren is the start of the first param, don't want to cause a tip to be displayed $here$:  foo(x, $($y+z), w)
                if (!ranges[0].GetSpan(wpfTextView.TextSnapshot).Start.Equals(wpfTextView.Caret.Position.BufferPosition))
                    return;
            }
            if (!this.displayed && methodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedComma)
            {
                // the only good commas will be, interestingly, at the start of the following param span
                // this by virtue of fact that we assume comma is one character after where the previous parameter range ends (and thus the first character of the next range)
                var ok = false;
				_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): ok → {Ok}", methodTipMiscellany, ok);
                for (int i = 1; i < ranges.Length; ++i)
                {
                    if (ranges[i].GetSpan(wpfTextView.TextSnapshot).Start.Equals(wpfTextView.Caret.Position.BufferPosition))
                    {
                        ok = true;
                        break;
                    }
                }
                if (!ok)
                    return;
            }

            // Figure out which parameter we are in based on location of caret within the parse
            var caretPoint = wpfTextView.Caret.Position.BufferPosition;
            var endOfLinePoint = wpfTextView.Caret.ContainingTextViewLine.End;
            bool caretIsAtEndOfLine = caretPoint == endOfLinePoint;
            this.currentParameter = -1;
			_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): currentParameter → {CurrentParameter}", methodTipMiscellany, currentParameter);
			_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): this.currentParameter → {Arg1}", methodTipMiscellany, this.currentParameter);
            for (int i = ranges.Length - 1; i >= 0; --i) // need to traverse backwards, so that "f(1," at end of line sets curParam to 1, not 0
            {
                if (ranges[i].GetSpan(wpfTextView.TextSnapshot).Contains(caretPoint)
                    // ranges are half-open [...), so end-of-line is a special case...
                    || caretIsAtEndOfLine
                       && ranges[i].GetSpan(wpfTextView.TextSnapshot).End == caretPoint
                       && !(i == ranges.Length - 1 && this.methods.IsThereACloseParen())) // ...except on the closing paren (when caret at close paren, should dismiss tip, even if at EOL)
                {
                    this.currentParameter = i;
                    break;
                }
            }
            if (this.currentParameter == -1)
            {
                // a bit messy; if they just backspaced over the last comma and there's no close parenthesis, the caret is just to the right of all the param
                // ranges, but we don't want to dismiss the tip.  so look just left of the caret and see if that would be inside the final param
                if (methodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedBackspace
                    && ranges[ranges.Length - 1].GetSpan(wpfTextView.TextSnapshot).Contains(wpfTextView.Caret.Position.BufferPosition.Subtract(1)))
                {
                    this.currentParameter = ranges.Length - 1;
                }
                else
                {
                    // the caret moved left of the open parenthesis or right of the close parenthesis
                    this.currentParameter = 0;
                    this.Dismiss();
                }
            }
            // possibly select a method from overload list based on current num of params the user has
            if (methodTipMiscellany == MethodTipMiscellany_DEPRECATED.ExplicitlyInvokedViaCtrlShiftSpace
                || methodTipMiscellany == MethodTipMiscellany_DEPRECATED.JustPressedComma)
            {
                Debug.Assert(this.methods != null, "this can happen if we just called Dismiss() because we erroneously decided the caret moves outside the parens");

                var actualParamNames = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(this.methods.GetParameterNames(), s => null != s));
				_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): actualParamNames → {ActualParamNames}", methodTipMiscellany, actualParamNames);

                int numOfParamsUserHasSoFar = methods.GetParameterLocations().Length - 3; // -3 because first 3 ranges are [LID.start, LID.end, Paren], rest are params
				_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): numOfParamsUserHasSoFar → {NumOfParamsUserHasSoFar}", methodTipMiscellany, numOfParamsUserHasSoFar);
                // however note that this is never zero, "foo(" and "foo(x"  both report 1

                int curMeth = this.currentMethod;  // start wherever the user already is.  the methods are already ordered in increasing order-of-params; only can increase of user has longer param list.
				_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): curMeth → {CurMeth}", methodTipMiscellany, curMeth);
                while (curMeth < this.methods.GetCount()
                       && this.methods.GetParameterCount(curMeth) < numOfParamsUserHasSoFar
                       // if we're on a zero-arg overload, don't go past it when user has one arg; be like C#, good for e.g. Console.WriteLine(
                       && !(numOfParamsUserHasSoFar == 1 && this.methods.GetParameterCount(curMeth) == 0))
                {
                    curMeth++;
                }
                if (curMeth == this.methods.GetCount())
                {
                    // if they have 'too many' parameters, always just start at the beginning of the list
                    curMeth = 0;
                }
                else if (actualParamNames.Count > 0)
                {
                    // there are named parameters, additionally ensure the selected overload has those names, or keep advancing until it does
                    while (curMeth < this.methods.GetCount()
                           && !FormalParamNames(this.methods, curMeth).IsSupersetOf(actualParamNames))
                    {
                        curMeth++;
                    }
                }
                this.currentMethod = curMeth;
				_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): currentMethod → {CurrentMethod}", methodTipMiscellany, currentMethod);
				_logger.LogDebug("Refresh(methodTipMiscellany={MethodTipMiscellany}): this.currentMethod → {Arg1}", methodTipMiscellany, this.currentMethod);
            }
            else
            {
                // in other cases, don't update which overload we're on, the user is in control
            }
            this.UpdateView();
        }

        public void Close()
        {
            this.Dismiss();
            this.textView = null;
            this.methods = null;
        }

        public void Dismiss()
        {
            if (this.displayed && this.textView != null)
            {
                NativeMethods.ThrowOnFailure(this.textView.UpdateTipWindow(this.methodTipWindow, (uint)TipWindowFlags.UTW_DISMISS));
            }

            this.OnDismiss();
        }

        public void Dispose()
        {
            Close();
            if (this.methodTipWindow != null)
                NativeMethods.ThrowOnFailure(this.methodTipWindow.SetMethodData(null));
            this.methodTipWindow = null;
            this.provider = null;
        }

        //========================================================================
        //IVsMethodData
        public int GetOverloadCount()
        {
			_logger.LogDebug(">>> Entering GetOverloadCount()");
            if (this.textView == null || this.methods == null) return 0;
			_logger.LogDebug("<<< Exiting GetOverloadCount()");
            return this.methods.GetCount();
        }

        public int GetCurMethod()
        {
			_logger.LogDebug(">>> Entering GetCurMethod()");
			_logger.LogDebug("<<< Exiting GetCurMethod()");
            return this.currentMethod;
        }

        public int NextMethod()
        {
			_logger.LogDebug(">>> Entering NextMethod()");
            if (GetOverloadCount() > 0)
                this.currentMethod = (this.currentMethod + 1) % GetOverloadCount();
				_logger.LogDebug("NextMethod(): currentMethod → {CurrentMethod}", currentMethod);

			_logger.LogDebug("<<< Exiting NextMethod()");
            return this.currentMethod;
        }

        public int PrevMethod()
        {
			_logger.LogDebug(">>> Entering PrevMethod()");
            if (GetOverloadCount() > 0)
                this.currentMethod = (this.currentMethod + GetOverloadCount() - 1) % GetOverloadCount();
				_logger.LogDebug("PrevMethod(): currentMethod → {CurrentMethod}", currentMethod);

			_logger.LogDebug("<<< Exiting PrevMethod()");
            return this.currentMethod;
        }

        public int GetParameterCount(int method)
        {
			_logger.LogDebug(">>> Entering GetParameterCount(method={Method})", method);
            if (this.methods == null) return 0;

            if (method < 0 || method >= GetOverloadCount()) return 0;

			_logger.LogDebug("<<< Exiting GetParameterCount(method={Method})", method);
            return this.methods.GetParameterCount(method);
        }

        // which parameter is highlighted (bolded) in the tip
        public int GetCurrentParameter(int method)
        {
			_logger.LogDebug(">>> Entering GetCurrentParameter(method={Method})", method);
            if (this.methods == null) return 0;
            if (this.currentParameter < 0) return -1;

            var actualParamNames = this.methods.GetParameterNames();
			_logger.LogDebug("GetCurrentParameter(method={Method}): actualParamNames → {ActualParamNames}", method, actualParamNames);
            if (this.currentParameter >= actualParamNames.Length)
                return -1;  // can happen e.g. if after the last comma, and no param here
            if (actualParamNames[this.currentParameter] != null)
            {
                // current parameter is named
                int numParams = this.methods.GetParameterCount(method);
				_logger.LogDebug("GetCurrentParameter(method={Method}): numParams → {NumParams}", method, numParams);
                for (int i = 0; i < numParams; ++i)
                {
                    string name, display, description;
                    this.methods.GetParameterInfo(method, i, out name, out display, out description);
                    if (actualParamNames[this.currentParameter] == name)
                        return i;
                }
                // did not find a param with same name, don't highlight any
                return -1;
            }
            // if there is a named parameter to the left, don't do positional logic
            bool anyNamedParametersToTheLeftOfTheCurrentOne = false;
			_logger.LogDebug("GetCurrentParameter(method={Method}): anyNamedParametersToTheLeftOfTheCurrentOne → {AnyNamedParametersToTheLeftOfTheCurrentOne}", method, anyNamedParametersToTheLeftOfTheCurrentOne);
            for (int i = 0; i < this.currentParameter; ++i)
                if (actualParamNames[i] != null)
                    anyNamedParametersToTheLeftOfTheCurrentOne = true;
            if (anyNamedParametersToTheLeftOfTheCurrentOne)
                return -1;
            // otherwise do normal positional logic
            if (this.currentParameter >= this.GetParameterCount(this.currentMethod))
                return this.GetParameterCount(this.currentMethod);
            else
                return this.currentParameter;
        }

        public void OnDismiss()
        {
			_logger.LogDebug(">>> Entering OnDismiss()");
            this.textView = null;
            this.methods = null;
			_logger.LogDebug("OnDismiss(): this.textView → {Arg0}", this.textView);
			_logger.LogDebug("OnDismiss(): methods → {Methods}", methods);
			_logger.LogDebug("OnDismiss(): this.methods → {Arg0}", this.methods);
			_logger.LogDebug("OnDismiss(): textView → {TextView}", textView);
			_logger.LogDebug("OnDismiss(): nativeStringsCacheForOverloads → {NativeStringsCacheForOverloads}", nativeStringsCacheForOverloads);
            if (nativeStringsCacheForOverloads != null)
            {
                nativeStringsCacheForOverloads.Free();
                nativeStringsCacheForOverloads = null;
            }
            this.currentMethod = 0;
			_logger.LogDebug("OnDismiss(): currentMethod → {CurrentMethod}", currentMethod);
			_logger.LogDebug("OnDismiss(): this.currentMethod → {Arg0}", this.currentMethod);
            this.currentParameter = 0;
            this.displayed = false;
			_logger.LogDebug("OnDismiss(): currentParameter → {CurrentParameter}", currentParameter);
			_logger.LogDebug("OnDismiss(): this.currentParameter → {Arg0}", this.currentParameter);
			_logger.LogDebug("<<< Exiting OnDismiss()");
        }

        public void UpdateView()
        {
			_logger.LogDebug(">>> Entering UpdateView()");
            if (this.textView != null)
            {
                NativeMethods.ThrowOnFailure(this.textView.UpdateTipWindow(this.methodTipWindow, (uint)TipWindowFlags.UTW_CONTENTCHANGED | (uint)TipWindowFlags.UTW_CONTEXTCHANGED));
                this.displayed = true;
				_logger.LogDebug("UpdateView(): this.displayed → {Arg0}", this.displayed);
            }
			_logger.LogDebug("<<< Exiting UpdateView()");
        }

        // What region of the editor not to obscure when drawing the method tip
        public int GetContextStream(out int pos, out int length)
        {
			_logger.LogDebug(">>> Entering GetContextStream()");
            pos = 0;
            length = 0;
            int vspace;
			_logger.LogDebug("GetContextStream(): length → {Length}", length);
			_logger.LogDebug("GetContextStream(): pos → {Pos}", pos);
            NativeMethods.ThrowOnFailure(this.textView.GetNearestPosition(this.context.iStartLine, this.context.iStartIndex, out pos, out vspace));
            int endpos;
            NativeMethods.ThrowOnFailure(this.textView.GetNearestPosition(this.context.iEndLine, this.context.iEndIndex, out endpos, out vspace));
            length = endpos - pos;
            Debug.Assert(length >= 0);
			_logger.LogDebug("<<< Exiting GetContextStream()");
            return NativeMethods.S_OK;
        }


        public IntPtr GetMethodText(int method, MethodTextType type)
        {
			_logger.LogDebug(">>> Entering GetMethodText(method={Method},type={Type})", method, type);
            if (this.methods == null) return IntPtr.Zero;

            if (method < 0 || method >= GetOverloadCount()) return IntPtr.Zero;

            //a type
            if ((type == MethodTextType.MTT_TYPEPREFIX && this.methods.TypePrefixed) ||
                (type == MethodTextType.MTT_TYPEPOSTFIX && !this.methods.TypePrefixed))
            {
                var overload = nativeStringsCacheForOverloads.GetOverload(method);
				_logger.LogDebug("GetMethodText(method={Method},type={Type}): overload → {Overload}", method, type, overload);
                return overload.GetOrCreatePointerToNativeString(
                    MethodTextType.MTT_TYPEPREFIX,
                    () =>
                        {
                            string str = this.methods.GetReturnTypeText(method);
                            if (str == null) return null;
                            return this.methods.TypePrefix + str + this.methods.TypePostfix;
                        }
                    );
            }
            else
            {
                //other
                switch (type)
                {
                    case MethodTextType.MTT_OPENBRACKET:
                        return nativeStringsCacheForOverloads.GetOrCreateNativePointerForCommonString(MethodTextType.MTT_OPENBRACKET, () => methods.OpenBracket);

                    case MethodTextType.MTT_CLOSEBRACKET:
                        return nativeStringsCacheForOverloads.GetOrCreateNativePointerForCommonString(MethodTextType.MTT_CLOSEBRACKET, () => methods.CloseBracket);

                    case MethodTextType.MTT_DELIMITER:
                        return nativeStringsCacheForOverloads.GetOrCreateNativePointerForCommonString(MethodTextType.MTT_DELIMITER, () => methods.Delimiter);

                    case MethodTextType.MTT_NAME:
                        {
                            var overload = nativeStringsCacheForOverloads.GetOverload(method);
                            return overload.GetOrCreatePointerToNativeString(MethodTextType.MTT_NAME, () => methods.GetName(method));
                        }
                    case MethodTextType.MTT_DESCRIPTION:
                        {
                            var overload = nativeStringsCacheForOverloads.GetOverload(method);
                            return overload.GetOrCreatePointerToNativeString(MethodTextType.MTT_DESCRIPTION, () => methods.GetDescription(method));
                        }

                    case MethodTextType.MTT_TYPEPREFIX:
                    case MethodTextType.MTT_TYPEPOSTFIX:
                    default:
                        break;
                }
            }
			_logger.LogDebug("<<< Exiting GetMethodText(method={Method},type={Type})", method, type);
            return IntPtr.Zero;
        }

        public IntPtr GetParameterText(int method, int parameter, ParameterTextType type)
        {
			_logger.LogDebug(">>> Entering GetParameterText(method={Method},parameter={Parameter},type={Type})", method, parameter, type);
            if (this.methods == null) return IntPtr.Zero;

            if (method < 0 || method >= GetOverloadCount()) return IntPtr.Zero;

            if (parameter < 0 || parameter >= GetParameterCount(method)) return IntPtr.Zero;

            var overload = nativeStringsCacheForOverloads.GetOverload(method);
			_logger.LogDebug("GetParameterText(method={Method},parameter={Parameter},type={Type}): overload → {Overload}", method, parameter, type, overload);
            return overload.GetOrCreateParameter(
                parameter,
                type,
                () =>
                    {
                        string name;
                        string description;
                        string display;

                        this.methods.GetParameterInfo(method, parameter, out name, out display, out description);

                        switch (type)
                        {
                            case ParameterTextType.PTT_NAME:
                                return name;

                            case ParameterTextType.PTT_DESCRIPTION:
                                return description;

                            case ParameterTextType.PTT_DECLARATION:
                                return display;

                            default:
								_logger.LogWarning("Throwing ArgumentOutOfRangeException from GetParameterText(method={Method},parameter={Parameter},type={Type})", method, parameter, type);
                                throw new ArgumentOutOfRangeException("type");
                        }
                    }
                );
				_logger.LogDebug("<<< Exiting GetParameterText(method={Method},parameter={Parameter},type={Type})", method, parameter, type);
        }

        private class NativeStringsCacheForOverloads
        {
            private MethodData container;
            private const int NUMBER_OF_NATIVE_STRINGS = 3;
            private StringPointers nativeStringsCache = new StringPointers(NUMBER_OF_NATIVE_STRINGS);
            private NativeStringsCacheForOverload[] overloadsCache;
            public NativeStringsCacheForOverloads(int numberOfMethods, MethodData container)
            {
				_logger.LogDebug(">>> Entering NativeStringsCacheForOverloads(numberOfMethods={NumberOfMethods},container={Container})", numberOfMethods, container);
                overloadsCache = new NativeStringsCacheForOverload[numberOfMethods];
                this.container = container;
				_logger.LogDebug("NativeStringsCacheForOverloads(numberOfMethods={NumberOfMethods},container={Container}): container → {Container1}", numberOfMethods, container, container);
				_logger.LogDebug("NativeStringsCacheForOverloads(numberOfMethods={NumberOfMethods},container={Container}): this.container → {Arg2}", numberOfMethods, container, this.container);
				_logger.LogDebug("<<< Exiting NativeStringsCacheForOverloads(numberOfMethods={NumberOfMethods},container={Container})", numberOfMethods, container);
            }

            public NativeStringsCacheForOverload GetOverload(int methodIndex)
            {
				_logger.LogDebug(">>> Entering GetOverload(methodIndex={MethodIndex})", methodIndex);
				_logger.LogDebug("<<< Exiting GetOverload(methodIndex={MethodIndex})", methodIndex);
                return overloadsCache[methodIndex] ?? (overloadsCache[methodIndex] = new NativeStringsCacheForOverload(container.GetParameterCount(methodIndex)));
            }

            public IntPtr GetOrCreateNativePointerForCommonString(MethodTextType methodTextType, Func<string> factory)
            {
				_logger.LogDebug(">>> Entering GetOrCreateNativePointerForCommonString(methodTextType={MethodTextType},factory={Factory})", methodTextType, factory);
				_logger.LogDebug("<<< Exiting GetOrCreateNativePointerForCommonString(methodTextType={MethodTextType},factory={Factory})", methodTextType, factory);
                return nativeStringsCache.GetOrCreateStringPointer(IndexOfCommonString(methodTextType), factory);
            }

            public void Free()
            {
				_logger.LogDebug(">>> Entering Free()");
                nativeStringsCache.Free();

                foreach (var overload in overloadsCache)
                {
                    if (overload != null)
                    {
                        overload.Free();
                    }
                }
                Array.Clear(overloadsCache, 0, overloadsCache.Length);
				_logger.LogDebug("<<< Exiting Free()");
            }

            private int IndexOfCommonString(MethodTextType methodTextType)
            {
				_logger.LogDebug(">>> Entering IndexOfCommonString(methodTextType={MethodTextType})", methodTextType);
                switch(methodTextType)
                {
                    case MethodTextType.MTT_OPENBRACKET: return 0;
                    case MethodTextType.MTT_CLOSEBRACKET: return 1;
                    case MethodTextType.MTT_DELIMITER: return 2;                    
                }
				_logger.LogDebug("<<< Exiting IndexOfCommonString(methodTextType={MethodTextType})", methodTextType);
				_logger.LogWarning("Throwing ArgumentOutOfRangeException from IndexOfCommonString(methodTextType={MethodTextType})", methodTextType);
                throw new ArgumentOutOfRangeException("methodTextType");
            }
        }


        private class NativeStringsCacheForOverload
        {
            const int NUMBER_OF_POINTERS = 3;
            private StringPointers nativeStringsCache = new StringPointers(NUMBER_OF_POINTERS);
            private NativeStringsCacheForParameter[] parametersCache;

            public NativeStringsCacheForOverload(int parametersCount)
            {
				_logger.LogDebug(">>> Entering NativeStringsCacheForOverload(parametersCount={ParametersCount})", parametersCount);
                parametersCache = new NativeStringsCacheForParameter[parametersCount];
				_logger.LogDebug("NativeStringsCacheForOverload(parametersCount={ParametersCount}): parametersCache → {ParametersCache}", parametersCount, parametersCache);
				_logger.LogDebug("<<< Exiting NativeStringsCacheForOverload(parametersCount={ParametersCount})", parametersCount);
            }

            public void Free()
            {
                nativeStringsCache.Free();
                foreach (var p in parametersCache)
                {
                    if (p != null)
                    {
                        p.Free();
                    }
                }
                Array.Clear(parametersCache, 0, parametersCache.Length);
            }

            public IntPtr GetOrCreateParameter(int index, ParameterTextType parameterTextType, Func<string> factory)
            {
				_logger.LogDebug(">>> Entering GetOrCreateParameter(index={Index},parameterTextType={ParameterTextType},factory={Factory})", index, parameterTextType, factory);
                var p = parametersCache[index] ?? (parametersCache[index] = new NativeStringsCacheForParameter());
				_logger.LogDebug("GetOrCreateParameter(index={Index},parameterTextType={ParameterTextType},factory={Factory}): p → {P}", index, parameterTextType, factory, p);
				_logger.LogDebug("<<< Exiting GetOrCreateParameter(index={Index},parameterTextType={ParameterTextType},factory={Factory})", index, parameterTextType, factory);
                return p.GetOrCreate(parameterTextType, factory);
            }

            public IntPtr GetOrCreatePointerToNativeString(MethodTextType methodTextType, Func<string> factory)
            {
				_logger.LogDebug(">>> Entering GetOrCreatePointerToNativeString(methodTextType={MethodTextType},factory={Factory})", methodTextType, factory);
				_logger.LogDebug("<<< Exiting GetOrCreatePointerToNativeString(methodTextType={MethodTextType},factory={Factory})", methodTextType, factory);
                return nativeStringsCache.GetOrCreateStringPointer(IndexOfMethodTextType(methodTextType), factory);
            }

            private static int IndexOfMethodTextType(MethodTextType methodTextType)
            {
				_logger.LogDebug(">>> Entering IndexOfMethodTextType(methodTextType={MethodTextType})", methodTextType);
                switch (methodTextType)
                {
                    case MethodTextType.MTT_TYPEPREFIX:
                    case MethodTextType.MTT_TYPEPOSTFIX:
                        return 0;
                    case MethodTextType.MTT_NAME: return 1;
                    case MethodTextType.MTT_DESCRIPTION: return 2;
                }
				_logger.LogWarning("Throwing ArgumentOutOfRangeException from IndexOfMethodTextType(methodTextType={MethodTextType})", methodTextType);
				_logger.LogDebug("<<< Exiting IndexOfMethodTextType(methodTextType={MethodTextType})", methodTextType);
                throw new ArgumentOutOfRangeException("methodTextType");
            }
        }

        private class NativeStringsCacheForParameter
        {
            const int NUMBER_OF_POINTERS = 3;
            private StringPointers nativeStringCache = new StringPointers(NUMBER_OF_POINTERS);

            public void Free()
            {
                nativeStringCache.Free();
            }

            public IntPtr GetOrCreate(ParameterTextType parameterTextType, Func<string> factory)
            {
				_logger.LogDebug(">>> Entering GetOrCreate(parameterTextType={ParameterTextType},factory={Factory})", parameterTextType, factory);
				_logger.LogDebug("<<< Exiting GetOrCreate(parameterTextType={ParameterTextType},factory={Factory})", parameterTextType, factory);
                return nativeStringCache.GetOrCreateStringPointer(IndexOfParameterTextType(parameterTextType), factory);
            }

            private static int IndexOfParameterTextType(ParameterTextType parameterTextType)
            {
				_logger.LogDebug(">>> Entering IndexOfParameterTextType(parameterTextType={ParameterTextType})", parameterTextType);
                switch (parameterTextType)
                {
                    case ParameterTextType.PTT_DECLARATION:
                        return 0;
                    case ParameterTextType.PTT_DESCRIPTION:
                        return 1;
                    case ParameterTextType.PTT_NAME:
				_logger.LogWarning("Throwing ArgumentOutOfRangeException from IndexOfParameterTextType(parameterTextType={ParameterTextType})", parameterTextType);
                        return 2;
                }
				_logger.LogDebug("<<< Exiting IndexOfParameterTextType(parameterTextType={ParameterTextType})", parameterTextType);
                throw new ArgumentOutOfRangeException("parameterTextType");
            }
        }

        private struct StringPointers
        {
            private IntPtr[] ptrs;

            public StringPointers(int size)
            {
				_logger.LogDebug(">>> Entering StringPointers(size={Size})", size);
                ptrs = new IntPtr[size];
				_logger.LogDebug("StringPointers(size={Size}): ptrs → {Ptrs}", size, ptrs);
				_logger.LogDebug("<<< Exiting StringPointers(size={Size})", size);
            }
            public IntPtr GetOrCreateStringPointer(int index, Func<string> factory)
            {
				_logger.LogDebug(">>> Entering GetOrCreateStringPointer(index={Index},factory={Factory})", index, factory);
                var ptr = ptrs[index];
                if (ptr == IntPtr.Zero)
                {
                    var text = factory();
					_logger.LogDebug("GetOrCreateStringPointer(index={Index},factory={Factory}): text → {Text}", index, factory, text);
                    if (text != null)
                    {
                        ptr = Marshal.StringToBSTR(text);
                        ptrs[index] = ptr;
                    }
                }
				_logger.LogDebug("<<< Exiting GetOrCreateStringPointer(index={Index},factory={Factory})", index, factory);
                return ptr;
            }

            public void Free()
            {
                for (var i = 0; i < ptrs.Length; ++i)
                {
                    if (ptrs[i] != IntPtr.Zero)
                    {
                        Marshal.FreeBSTR(ptrs[i]);
                    }
                    ptrs[i] = IntPtr.Zero;
                }
            }
        }   
    }
}
