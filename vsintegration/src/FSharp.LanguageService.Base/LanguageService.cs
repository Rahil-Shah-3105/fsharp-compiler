// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Shell;
using Microsoft.Win32;
using System;
using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Security.Permissions;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;
using VsShell = Microsoft.VisualStudio.Shell.VsShellUtilities;
using Microsoft.VisualStudio.FSharp.LanguageService.Resources;
using Microsoft.Extensions.Logging;


namespace Microsoft.VisualStudio.FSharp.LanguageService
{
	private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    internal enum BackgroundRequestReason
    {
        MemberSelect, // ".", also triggered by some other tokens like ".."
        MemberSelectAndHighlightBraces, // unused? No F# tokens have both MatchBraces and MemberSelect
        MatchBracesAndMethodTip, // close-paren
        MatchBraces, // moving cursor etc.
        FullTypeCheck,  // triggered on idle
        CompleteWord, //Ctrl-space
        DisplayMemberList, //Ctrl-J
        QuickInfo, // mouse hover
        MethodTip, // open-paren, close-paren or comma
        Goto, // F12
        /// <summary>
        /// This reason is used when we want to trigger only 'parsing' (without type-checking) to 
        /// update the untyped AST information (e.g. when a different file is opened). After updating
        /// the untyped scope (in F# LS), a 'null' can be returned as the result of 'ExecuteBackgroundRequest'.
        /// </summary>
        ParseFile
    };

    [CLSCompliant(false), ComVisible(true)]
    //
    // Note: Tests using this code should either be adjusted to test the corresponding feature in
    // FSharp.Editor, or deleted.  However, the tests may be exercising underlying F# Compiler 
    // functionality and thus have considerable value, they should ony be deleted if we are sure this 
    // is not the case.
    //
    public abstract class LanguageService_DEPRECATED : IDisposable, 
        IVsLanguageContextProvider, IOleServiceProvider,
        IObjectWithSite, IVsDebuggerEvents,
        IVsFormatFilterProvider,
        ILanguageServiceTestHelper
    {

        private IServiceProvider site;
        private ArrayList codeWindowManagers;
        private LanguagePreferences preferences;
        internal ArrayList sources;
        private bool disposed;
        private IVsDebugger debugger;
        private uint cookie;
        private DBGMODE dbgMode;
        private int lcid;
        private bool isServingBackgroundRequest; // used to stop the OnIdle thread making new background requests when a request is already running

        protected LanguageService_DEPRECATED()
        {
			_logger.LogDebug(">>> Entering LanguageService_DEPRECATED()");
            this.codeWindowManagers = new ArrayList();
            this.sources = new ArrayList();
			_logger.LogDebug("LanguageService_DEPRECATED(): sources → {Sources}", sources);
			_logger.LogDebug("LanguageService_DEPRECATED(): codeWindowManagers → {CodeWindowManagers}", codeWindowManagers);
			_logger.LogDebug("<<< Exiting LanguageService_DEPRECATED()");
        }

        internal abstract void Initialize();

        internal IServiceProvider Site
        {
            get { return this.site; }
        }

        internal LanguagePreferences Preferences
        {
            get
            {
                if (this.preferences == null && !disposed)
                {
                    this.preferences = this.GetLanguagePreferences();
                }
                return this.preferences;
            }
            set
            {
                this.preferences = value;
            }
        }

        /// <summary>
        /// Cleanup the sources, uiShell, shell, preferences and imageList objects
        /// and unregister this language service with VS.
        /// </summary>
        public virtual void Dispose()
        {
			_logger.LogDebug(">>> Entering Dispose()");
            OnActiveViewChanged(null);
            this.disposed = true;
			_logger.LogDebug("Dispose(): this.disposed → {Arg0}", this.disposed);
            this.StopBackgroundThread();
            this.lastActiveView = null;
			_logger.LogDebug("Dispose(): lastActiveView → {LastActiveView}", lastActiveView);
			_logger.LogDebug("Dispose(): this.lastActiveView → {Arg0}", this.lastActiveView);
            if (this.sources != null)
            {
                foreach (ISource s in this.sources)
                {
                    s.Dispose();
                }
                this.sources.Clear();
                this.sources = null;
				_logger.LogDebug("Dispose(): sources → {Sources}", sources);
				_logger.LogDebug("Dispose(): this.sources → {Arg0}", this.sources);
            }

            if (this.codeWindowManagers != null)
            {
                foreach (CodeWindowManager m in this.codeWindowManagers)
                {
                    m.Close();
                }
                this.codeWindowManagers.Clear();
                this.codeWindowManagers = null;
				_logger.LogDebug("Dispose(): codeWindowManagers → {CodeWindowManagers}", codeWindowManagers);
				_logger.LogDebug("Dispose(): this.codeWindowManagers → {Arg0}", this.codeWindowManagers);
            }

            if (this.preferences != null)
            {
                this.preferences.Dispose();
                this.preferences = null;
				_logger.LogDebug("Dispose(): preferences → {Preferences}", preferences);
				_logger.LogDebug("Dispose(): this.preferences → {Arg0}", this.preferences);
            }
            if (this.debugger != null && this.cookie != 0)
            {
                NativeMethods.ThrowOnFailure(this.debugger.UnadviseDebuggerEvents(this.cookie));
                this.cookie = 0;
				_logger.LogDebug("Dispose(): this.cookie → {Arg0}", this.cookie);
                this.debugger = null;
            }
			_logger.LogDebug("Dispose(): debugger → {Debugger}", debugger);
			_logger.LogDebug("Dispose(): this.debugger → {Arg0}", this.debugger);
            this.site = null;
			_logger.LogDebug("Dispose(): site → {Site}", site);
			_logger.LogDebug("<<< Exiting Dispose()");
        }

        // Methods implemented by subclass.
        /// It is expected that you will have one static language preferences object
        /// for your package.
        internal abstract LanguagePreferences GetLanguagePreferences();

        internal abstract void ExecuteBackgroundRequest(BackgroundRequest_DEPRECATED req);

        /// If this returns true we can reuse a recent IntellisenseInfo if its available
        internal abstract bool IsRecentScopeSufficientForBackgroundRequest(BackgroundRequestReason req);

        internal Guid GetLanguageServiceGuid()
        {
			_logger.LogDebug(">>> Entering GetLanguageServiceGuid()");
			_logger.LogDebug("<<< Exiting GetLanguageServiceGuid()");
            return this.GetType().GUID;
        }

		// Provides context from the language service to the Visual Studio core editor.
		int IVsLanguageContextProvider.UpdateLanguageContext(uint dwHint, IVsTextLines buffer, TextSpan[] ptsSelection, object ptr)
        {
            if (ptr != null && ptr is IVsUserContext && buffer is IVsTextBuffer)
                return UpdateLanguageContext((LanguageContextHint)dwHint, buffer, ptsSelection, (IVsUserContext)ptr);
            else
                return NativeMethods.E_FAIL;
        }

        /// <summary>
        /// Call this method if you want UpdateLanguageContext to be called again.
        /// </summary>
        internal void SetUserContextDirty(string fileName)
        {
			_logger.LogDebug(">>> Entering SetUserContextDirty(fileName={FileName})", fileName);
            if (string.IsNullOrEmpty(fileName)) return;
            IVsWindowFrame windowFrame = null;
            uint itemID = Microsoft.VisualStudio.VSConstants.VSITEMID_NIL;
            IVsUIHierarchy hierarchy = null;
            if (VsShell.IsDocumentOpen(this.Site, fileName, Guid.Empty, out hierarchy, out itemID, out windowFrame))
            {
                IVsUserContext context;
                if (windowFrame != null)
                {
                    object prop;
                    int hr = windowFrame.GetProperty((int)__VSFPROPID.VSFPROPID_UserContext, out prop);
					_logger.LogDebug("SetUserContextDirty(fileName={FileName}): hr → {Hr}", fileName, hr);
                    context = (IVsUserContext)prop;
                    if (NativeMethods.Succeeded(hr) && context != null)
                    {
                        context.SetDirty(1);
                    }
                }
            }
			_logger.LogDebug("<<< Exiting SetUserContextDirty(fileName={FileName})", fileName);
        }

        internal virtual int UpdateLanguageContext(LanguageContextHint hint, IVsTextLines buffer, TextSpan[] ptsSelection, IVsUserContext context)
        {
            // From the docs: Any failure code: means the implementer is "passing" on this opportunity to provide context and the text editor will fall back to other mechanisms.
            if (ptsSelection == null || ptsSelection.Length != 1) return NativeMethods.E_FAIL;
            context.RemoveAttribute(null, null);
            TextSpan span = ptsSelection[0];
            IVsTextLines lastActiveBuffer;
            IVsTextView lastActiveView = this.LastActiveTextView;
            if (lastActiveView == null) return NativeMethods.E_FAIL;
            NativeMethods.ThrowOnFailure(lastActiveView.GetBuffer(out lastActiveBuffer));
            if (lastActiveBuffer != buffer) return NativeMethods.E_FAIL;
            ISource source = GetSource(buffer);
            if (source == null) return NativeMethods.E_FAIL;

            var req = source.BeginBackgroundRequest(span.iStartLine, span.iStartIndex, new TokenInfo(), BackgroundRequestReason.FullTypeCheck, lastActiveView, RequireFreshResults.Yes, new BackgroundRequestResultHandler(this.HandleUpdateLanguageContextResponse));

            if (req == null || req.Result == null) return NativeMethods.E_FAIL;

            if ((req.IsSynchronous ||
                    ((req.Result != null) && req.Result.TryWaitForBackgroundRequestCompletion(1000))))
            {
                if (req.IsAborted) return NativeMethods.E_FAIL;
                if (req.ResultIntellisenseInfo != null)
                {
                    req.ResultIntellisenseInfo.GetF1KeywordString(span, context);
					_logger.LogDebug(">>> Entering TryWaitForBackgroundRequestCompletion(millisecondsTimeout={MillisecondsTimeout})", millisecondsTimeout);
					_logger.LogDebug("<<< Exiting TryWaitForBackgroundRequestCompletion(millisecondsTimeout={MillisecondsTimeout})", millisecondsTimeout);
                    return NativeMethods.S_OK;
                }
            }
            else // result is asynchronous and have not completed within 1000 ms
            {
                context.AddAttribute(VSUSERCONTEXTATTRIBUTEUSAGE.VSUC_Usage_Filter, "devlang", "fsharp");
                context.AddAttribute(VSUSERCONTEXTATTRIBUTEUSAGE.VSUC_Usage_LookupF1_CaseSensitive, "keyword", "fsharp.typechecking.incomplete");
                return NativeMethods.S_OK;
            }
            return NativeMethods.E_FAIL;

        }
        internal void HandleUpdateLanguageContextResponse(BackgroundRequest_DEPRECATED req)
        {
		_logger.LogDebug(">>> Entering HandleUpdateLanguageContextResponse(req={Req})", req);
		_logger.LogDebug("<<< Exiting HandleUpdateLanguageContextResponse(req={Req})", req);
        }

        internal virtual ImageList GetImageList()
        {
			_logger.LogDebug(">>> Entering GetImageList()");
            ImageList ilist = new ImageList();
            ilist.ImageSize = new Size(16, 16);
			_logger.LogDebug("GetImageList(): ilist → {Ilist}", ilist);
            ilist.TransparentColor = Color.FromArgb(255, 0, 255);
            Stream stream = typeof(LanguageService_DEPRECATED).Assembly.GetManifestResourceStream("Resources.completionset.bmp");
			_logger.LogDebug("GetImageList(): stream → {Stream}", stream);
            ilist.Images.AddStrip(new Bitmap(stream));
			_logger.LogDebug("<<< Exiting GetImageList()");
            return ilist;
        }

        internal bool IsMacroRecordingOn()
        {
			_logger.LogDebug(">>> Entering IsMacroRecordingOn()");
            IVsShell shell = this.GetService(typeof(SVsShell)) as IVsShell;
            if (shell != null)
            {
                object pvar;
                NativeMethods.ThrowOnFailure(shell.GetProperty((int)__VSSPROPID.VSSPROPID_RecordState, out pvar));
                shell = null;
                if (pvar != null)
                {
                    return ((VSRECORDSTATE)pvar == VSRECORDSTATE.VSRECORDSTATE_ON);
                }
            }
			_logger.LogDebug("<<< Exiting IsMacroRecordingOn()");
            return false;
        }

        internal IVsDebugger GetIVsDebugger()
        {
			_logger.LogDebug(">>> Entering GetIVsDebugger()");
            if (this.debugger == null)
            {
                Guid guid = typeof(Microsoft.VisualStudio.Shell.Interop.IVsDebugger).GUID;
				_logger.LogDebug("GetIVsDebugger(): guid → {Guid}", guid);
                this.debugger = this.GetService(typeof(IVsDebugger)) as IVsDebugger;
				_logger.LogDebug("GetIVsDebugger(): debugger → {Debugger}", debugger);
                if (this.debugger != null)
                {
                    NativeMethods.ThrowOnFailure(debugger.AdviseDebuggerEvents(this, out this.cookie));
                    DBGMODE[] mode = new DBGMODE[1];
                    NativeMethods.ThrowOnFailure(debugger.GetMode(mode));
                    this.dbgMode = mode[0];
					_logger.LogDebug("GetIVsDebugger(): dbgMode → {DbgMode}", dbgMode);
					_logger.LogDebug("GetIVsDebugger(): this.dbgMode → {Arg0}", this.dbgMode);
                }
            }
			_logger.LogDebug("<<< Exiting GetIVsDebugger()");
            return debugger;
        }

        internal IVsTextMacroHelper GetIVsTextMacroHelperIfRecordingOn()
        {
			_logger.LogDebug(">>> Entering GetIVsTextMacroHelperIfRecordingOn()");
            if (IsMacroRecordingOn())
            {
                IVsTextManager textmgr = (IVsTextManager)this.GetService(typeof(SVsTextManager));
				_logger.LogDebug("GetIVsTextMacroHelperIfRecordingOn(): textmgr → {Textmgr}", textmgr);
			_logger.LogDebug("<<< Exiting GetIVsTextMacroHelperIfRecordingOn()");
                return (IVsTextMacroHelper)textmgr;
            }
            return null;
        }

        internal void OpenDocument(string path)
        {
			_logger.LogDebug(">>> Entering OpenDocument(path={Path})", path);
            VsShell.OpenDocument(this.site, path);
			_logger.LogDebug("<<< Exiting OpenDocument(path={Path})", path);
        }

        // State used for OnIdle synchronization of dropdown menu and other visual elements dependent on the active view
        internal int lastLine = -1;
        internal int lastCol = -1;
        internal string lastFileName;
        internal IVsTextView lastActiveView;
        // STATIC ROOT INTO PROJECT BUILD
        internal IntellisenseInfo_DEPRECATED recentFullTypeCheckResults = null;
        internal string recentFullTypeCheckFile = null;

        /// <devdoc>
        /// Returns the last active IVsTextView that is managed by this language service.
        /// </devdoc>
        internal IVsTextView LastActiveTextView
        {
            get { return this.lastActiveView; }
        }

        /// Returns the last active successful fetch of an IntellisenseInfo that is managed by this language service.
        /// This is only relevant to the active text view and is cleared each time the text view is switched. If it
        /// is null we must make a background request to the language service to get the recent full typecheck results.
        /// If a file is dirty, an OnIdle call will kick in to refresh the recent results.
        internal IntellisenseInfo_DEPRECATED RecentFullTypeCheckResults
        {
            get { return this.recentFullTypeCheckResults; }
            set { this.recentFullTypeCheckResults = value; }
        }

        internal string RecentFullTypeCheckFile
        {
            get { return this.recentFullTypeCheckFile; }
            set { this.recentFullTypeCheckFile = value; }
        }


        /// <devdoc>
        /// Return whether or not the last active text view is one of ours or not.
        /// </devdoc>
        internal bool IsActive
        {
            get
            {
                if (disposed) return false;
                if (this.lastActiveView == null) return false;
                return this.GetSource(this.lastActiveView) != null;
            }
        }

        internal virtual int OnIdle(bool periodic, IOleComponentManager mgr)
        {
			_logger.LogDebug(">>> Entering OnIdle(periodic={Periodic},mgr={Mgr})", periodic, mgr);
            if (!this.IsActive)
                return 0;

            // here's our chance to synchronize combo's and so on, 
            // first we see if the caret has moved.                
            IVsTextView view = this.lastActiveView;
            if (view == null) return 0;
            ISource s = this.GetSource(view);
			_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): s → {S}", periodic, mgr, s);
            if (s == null) return 0;

            int line = -1, col = -1;
            var hr = view.GetCaretPos(out line, out col);
			_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): hr → {Hr}", periodic, mgr, hr);
            if (NativeMethods.Failed(hr))
                return 0;

            if (line != this.lastLine || col != this.lastCol || this.lastFileName == null)
            {
                this.lastLine = line;
				_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): lastLine → {LastLine}", periodic, mgr, lastLine);
				_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): this.lastLine → {Arg2}", periodic, mgr, this.lastLine);
                this.lastCol = col;
                this.lastFileName = s.GetFilePath();
				_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): lastCol → {LastCol}", periodic, mgr, lastCol);
				_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): this.lastCol → {Arg2}", periodic, mgr, this.lastCol);
                CodeWindowManager cwm = this.GetCodeWindowManagerForView(view);
				_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): cwm → {Cwm}", periodic, mgr, cwm);
                if (cwm != null)
                {
                    this.OnCaretMoved(cwm, view, line, col);
                }
            }
            s.OnIdle(periodic);  // do idle processing for currently-focused file
            bool moreToDo = false;
			_logger.LogDebug("<<< Exiting OnIdle(periodic={Periodic},mgr={Mgr})", periodic, mgr);
			_logger.LogDebug("OnIdle(periodic={Periodic},mgr={Mgr}): moreToDo → {MoreToDo}", periodic, mgr, moreToDo);
#if CHECK_ALL_DIRTY_FILES_ON_PERIODIC_IDLE
            if (periodic && mgr.FContinueIdle() != 0)
            {
                // while there is spare idle time, pick a dirty file (if there is one) and do idle processing for it
                for (int i = 0; i < this.sources.Count; ++i)
                {
                    Source so = this.sources[i] as Source;
                    if (so != null && so.IsDirty)
                    {
                        so.OnIdle(periodic);
                        if (mgr.FContinueIdle() == 0)
                        {
                            moreToDo = true;
                            break;
                        }
                    }
                }
            }
#endif
            return moreToDo ? 1 : 0;
        }

        internal abstract TypeAndMemberDropdownBars CreateDropDownHelper(IVsTextView forView);

        internal virtual void OnActiveViewChanged(IVsTextView textView)
        {
			_logger.LogDebug(">>> Entering OnActiveViewChanged(textView={TextView})", textView);
            this.lastActiveView = textView;
            this.lastFileName = null;
			_logger.LogDebug("OnActiveViewChanged(textView={TextView}): this.lastActiveView → {Arg1}", textView, this.lastActiveView);
			_logger.LogDebug("OnActiveViewChanged(textView={TextView}): this.lastFileName → {Arg1}", textView, this.lastFileName);
            this.recentFullTypeCheckResults = null;
            this.recentFullTypeCheckFile = null;
			_logger.LogDebug("OnActiveViewChanged(textView={TextView}): recentFullTypeCheckResults → {RecentFullTypeCheckResults}", textView, recentFullTypeCheckResults);
			_logger.LogDebug("<<< Exiting OnActiveViewChanged(textView={TextView})", textView);
        }
        internal virtual void OnActiveViewLostFocus(IVsTextView textView)
        {
            FSharpSourceBase_DEPRECATED s = (FSharpSourceBase_DEPRECATED)this.GetSource(textView);
            if (s != null) s.HandleLostFocus();
			_logger.LogDebug("OnActiveViewLostFocus(textView={TextView}): s → {S}", textView, s);
			_logger.LogDebug("<<< Exiting OnActiveViewLostFocus(textView={TextView})", textView);
        }
        internal virtual void OnCaretMoved(CodeWindowManager mgr, IVsTextView textView, int line, int col)
        {
			_logger.LogDebug(">>> Entering OnCaretMoved(mgr={Mgr},textView={TextView},line={Line},col={Col})", mgr, textView, line, col);
            if (mgr.DropDownHelper != null)
                mgr.DropDownHelper.SynchronizeDropdowns(textView, line, col);
				_logger.LogDebug("<<< Exiting OnCaretMoved(mgr={Mgr},textView={TextView},line={Line},col={Col})", mgr, textView, line, col);
        }

        internal virtual void SynchronizeDropdowns()
        {
			_logger.LogDebug(">>> Entering SynchronizeDropdowns()");
            IVsTextView textView = this.LastActiveTextView;
            if (textView != null)
            {
                CodeWindowManager mgr = this.GetCodeWindowManagerForView(textView);
				_logger.LogDebug("SynchronizeDropdowns(): mgr → {Mgr}", mgr);
                if (mgr != null && mgr.DropDownHelper != null)
                {
                    try
                    {
                        int line = -1, col = -1;
                        if (NativeMethods.Failed(textView.GetCaretPos(out line, out col)))
                            return;
                        mgr.DropDownHelper.SynchronizeDropdowns(textView, line, col);
                    }
                    catch { }
					_logger.LogError("Exception in SynchronizeDropdowns(): {Arg0}", ex.Message);
                }
            }
			_logger.LogDebug("<<< Exiting SynchronizeDropdowns()");
        }

        protected virtual void OnChangesCommitted(uint flags, Microsoft.VisualStudio.TextManager.Interop.TextSpan[] ptsChanged)
        {
		_logger.LogDebug(">>> Entering OnChangesCommitted(flags={Flags},ptsChanged={PtsChanged})", flags, ptsChanged);
		_logger.LogDebug("<<< Exiting OnChangesCommitted(flags={Flags},ptsChanged={PtsChanged})", flags, ptsChanged);
        }

        internal abstract Colorizer GetColorizer(IVsTextLines buffer);

        // We have to make sure we return the same colorizer for each text buffer,
        // so we keep a hashtable of IVsTextLines -> Source objects, the Source
        // object owns the Colorizer for that buffer.  If this method returns null
        // then it means the text buffer does not belong to this language service.
        internal ISource GetSource(IVsTextLines buffer)
        {
			_logger.LogDebug(">>> Entering GetSource(buffer={Buffer})", buffer);
            if (buffer == null) return null;
            foreach (ISource src in this.sources)
            {
                if (src.GetTextLines() == buffer)
                {
                    return src;
                }
            }
			_logger.LogDebug("<<< Exiting GetSource(buffer={Buffer})", buffer);
			_logger.LogDebug("<<< Exiting GetSource(view={View})", view);
			_logger.LogDebug("<<< Exiting GetSource(fname={Fname})", fname);
            return null;
        }

        internal ISource GetSource(IVsTextView view)
        {
            if (view == null) return null;
            IVsTextLines buffer;
            NativeMethods.ThrowOnFailure(view.GetBuffer(out buffer));
            return GetSource(buffer);
        }

        internal ISource GetSource(string fname)
        {
            if (this.sources != null)
            {
                foreach (ISource s in this.sources)
                {
                    if (NativeMethods.IsSamePath(s.GetFilePath(), fname))
                        return s;
                }
            }
            return null;
        }

        internal virtual void OnCloseSource(ISource source)
        {
			_logger.LogDebug(">>> Entering OnCloseSource(source={Source})", source);
            // JAF: Consider using cancellation token to stop the real (non-MLS) background thread.
            // StopBackgroundThread();  
            if (this.sources != null)
            {
                if (this.sources.Contains(source))
                {
                    this.sources.Remove(source);
                }
            }
			_logger.LogDebug("<<< Exiting OnCloseSource(source={Source})", source);
        }

        internal virtual bool IsSourceOpen(ISource src)
        {
			_logger.LogDebug(">>> Entering IsSourceOpen(src={Src})", src);
			_logger.LogDebug("<<< Exiting IsSourceOpen(src={Src})", src);
            return (this.sources != null) && this.sources.Contains(src);
        }

        internal bool IsDebugging
        {
            get
            {
                if (this.debugger == null)
                {
                    this.debugger = GetIVsDebugger();
                }
                return this.dbgMode != DBGMODE.DBGMODE_Design;
            }
        }

#if DOCUMENT_PROPERTIES
        // Override this method to create your own custom document properties for
        // display in the Properties Window when the editor for this Source is active.
        // Default is null which means there will be no document properties.
        internal virtual DocumentProperties CreateDocumentProperties(CodeWindowManager mgr)
        {
			_logger.LogDebug(">>> Entering CreateDocumentProperties(mgr={Mgr})", mgr);
			_logger.LogDebug("<<< Exiting CreateDocumentProperties(mgr={Mgr})", mgr);
            return null;
        }
#endif

        /// If the functionName is supported, return a new IVsExpansionFunction object.
        internal virtual ExpansionFunction CreateExpansionFunction(ExpansionProvider provider, string functionName)
        {
			_logger.LogDebug(">>> Entering CreateExpansionFunction(provider={Provider},functionName={FunctionName})", provider, functionName);
			_logger.LogDebug("<<< Exiting CreateExpansionFunction(provider={Provider},functionName={FunctionName})", provider, functionName);
            return null;
        }
        internal virtual ExpansionProvider CreateExpansionProvider(ISource src)
        {
			_logger.LogDebug(">>> Entering CreateExpansionProvider(src={Src})", src);
			_logger.LogDebug("<<< Exiting CreateExpansionProvider(src={Src})", src);
            return new ExpansionProvider(src);
        }

        internal virtual CodeWindowManager CreateCodeWindowManager(IVsCodeWindow codeWindow, ISource source)
        {
			_logger.LogDebug(">>> Entering CreateCodeWindowManager(codeWindow={CodeWindow},source={Source})", codeWindow, source);
			_logger.LogDebug("<<< Exiting CreateCodeWindowManager(codeWindow={CodeWindow},source={Source})", codeWindow, source);
            return new CodeWindowManager(this, codeWindow, source);
        }



        internal object GetService(Type serviceType)
        {
			_logger.LogDebug(">>> Entering GetService(serviceType={ServiceType})", serviceType);
            if (this.site != null)
            {
			_logger.LogDebug("<<< Exiting GetService(serviceType={ServiceType})", serviceType);
                return this.site.GetService(serviceType);
            }
            return null;
        }

        public virtual int QueryService(ref Guid guidService, ref Guid iid, out IntPtr obj)
        {
			_logger.LogDebug(">>> Entering QueryService(guidService={GuidService},iid={Iid})", guidService, iid);
            obj = IntPtr.Zero;
            if (this.site != null)
            {
                IOleServiceProvider psp = this.GetService(typeof(IOleServiceProvider)) as IOleServiceProvider;
				_logger.LogDebug("QueryService(guidService={GuidService},iid={Iid}): psp → {Psp}", guidService, iid, psp);
                if (psp != null)
                    NativeMethods.ThrowOnFailure(psp.QueryService(ref guidService, ref iid, out obj));
			_logger.LogDebug("<<< Exiting QueryService(guidService={GuidService},iid={Iid})", guidService, iid);
                return 0;
            }
            return (int)NativeMethods.E_UNEXPECTED;
        }

        // Override this method if you want to insert your own view filter
        // into the command chain.  
        internal virtual ViewFilter CreateViewFilter(CodeWindowManager mgr, IVsTextView newView)
        {
			_logger.LogDebug(">>> Entering CreateViewFilter(mgr={Mgr},newView={NewView})", mgr, newView);
			_logger.LogDebug("<<< Exiting CreateViewFilter(mgr={Mgr},newView={NewView})", mgr, newView);
            return new ViewFilter(mgr, newView);
        }

        internal void AddCodeWindowManager(CodeWindowManager m)
        {
			_logger.LogDebug(">>> Entering AddCodeWindowManager(m={M})", m);
            this.codeWindowManagers.Add(m);
			_logger.LogDebug("<<< Exiting AddCodeWindowManager(m={M})", m);
        }

        internal void RemoveCodeWindowManager(CodeWindowManager m)
        {
			_logger.LogDebug(">>> Entering RemoveCodeWindowManager(m={M})", m);
            this.codeWindowManagers.Remove(m);
			_logger.LogDebug("<<< Exiting RemoveCodeWindowManager(m={M})", m);
        }

        internal CodeWindowManager GetCodeWindowManagerForView(IVsTextView view)
        {
			_logger.LogDebug(">>> Entering GetCodeWindowManagerForView(view={View})", view);
            if (view == null) return null;
            foreach (CodeWindowManager m in this.codeWindowManagers)
            {
                if (m.CodeWindow != null)
                {
                    IVsTextView pView;
                    int hr = m.CodeWindow.GetLastActiveView(out pView);
					_logger.LogDebug("GetCodeWindowManagerForView(view={View}): hr → {Hr}", view, hr);
                    if (hr == NativeMethods.S_OK && pView == view)
                        return m;
                }
            }
			_logger.LogDebug("<<< Exiting GetCodeWindowManagerForView(view={View})", view);
            return null;
        }

        internal CodeWindowManager GetCodeWindowManagerForSource(ISource src)
        {
			_logger.LogDebug(">>> Entering GetCodeWindowManagerForSource(src={Src})", src);
            if (src == null) return null;
            foreach (CodeWindowManager m in this.codeWindowManagers)
            {
                if (m.Source == src)
                {
                    return m;
                }
            }
			_logger.LogDebug("<<< Exiting GetCodeWindowManagerForSource(src={Src})", src);
            return null;
        }

        /// <summary>Executes the given command if it is enabled and supported using the
        /// current SUIHostCommandDispatcher.</summary>
        internal int DispatchCommand(Guid cmdGuid, uint cmdId, IntPtr pvaIn, IntPtr pvaOut)
        {
			_logger.LogDebug(">>> Entering DispatchCommand(cmdGuid={CmdGuid},cmdId={CmdId},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGuid, cmdId, pvaIn, pvaOut);
            int hr = NativeMethods.E_FAIL;
            IOleCommandTarget cmdTarget = this.Site.GetService(typeof(SUIHostCommandDispatcher)) as IOleCommandTarget;
			_logger.LogDebug("DispatchCommand(cmdGuid={CmdGuid},cmdId={CmdId},pvaIn={PvaIn},pvaOut={PvaOut}): cmdTarget → {CmdTarget}", cmdGuid, cmdId, pvaIn, pvaOut, cmdTarget);
			_logger.LogDebug("DispatchCommand(cmdGuid={CmdGuid},cmdId={CmdId},pvaIn={PvaIn},pvaOut={PvaOut}): hr → {Hr}", cmdGuid, cmdId, pvaIn, pvaOut, hr);
            if (cmdTarget != null)
            {
                OLECMD[] prgCmds = new OLECMD[1];
                prgCmds[0].cmdID = cmdId;
                hr = cmdTarget.QueryStatus(ref cmdGuid, 1, prgCmds, IntPtr.Zero);
                if (hr == NativeMethods.S_OK &&
                    ((prgCmds[0].cmdf & (uint)OLECMDF.OLECMDF_ENABLED) == (uint)OLECMDF.OLECMDF_ENABLED))
                {
                    hr = cmdTarget.Exec(ref cmdGuid, cmdId, 0, IntPtr.Zero, IntPtr.Zero);
                }
            }
			_logger.LogDebug("<<< Exiting DispatchCommand(cmdGuid={CmdGuid},cmdId={CmdId},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGuid, cmdId, pvaIn, pvaOut);
            return hr;
        }

        internal void ScrollToEnd(IVsWindowFrame frame)
        {
			_logger.LogDebug(">>> Entering ScrollToEnd(frame={Frame})", frame);
            IVsTextView view = VsShell.GetTextView(frame);
            if (view != null)
            {
                ScrollToEnd(view);
            }
			_logger.LogDebug("<<< Exiting ScrollToEnd(frame={Frame})", frame);
        }
        internal void ScrollToEnd(IVsTextView view)
        {
			_logger.LogDebug(">>> Entering ScrollToEnd(view={View})", view);
            IVsTextLines buffer;
            NativeMethods.ThrowOnFailure(view.GetBuffer(out buffer));
            int lines;
            NativeMethods.ThrowOnFailure(buffer.GetLineCount(out lines));
            int lineHeight;
            NativeMethods.ThrowOnFailure(view.GetLineHeight(out lineHeight));
            NativeMethods.RECT bounds = new NativeMethods.RECT();
			_logger.LogDebug("ScrollToEnd(view={View}): bounds → {Bounds}", view, bounds);
            NativeMethods.GetClientRect(view.GetWindowHandle(), ref bounds);
            int visibleLines = ((bounds.bottom - bounds.top) / lineHeight) - 1;
			_logger.LogDebug("ScrollToEnd(view={View}): visibleLines → {VisibleLines}", view, visibleLines);
            // The line number needed to be passed to SetTopLine is ZERO based, so need to subtract ONE from number of total lines
            int top = Math.Max(0, lines - visibleLines - 1);
			_logger.LogDebug("ScrollToEnd(view={View}): top → {Top}", view, top);
            Debug.Assert(lines > top, "Cannot set top line to be greater than total number of lines");
#if XMLTRACE
            Trace.WriteLine("ScrollToEnd: lines=" + lines + ", visibleLines=" + visibleLines + ", top=" + top);
#endif
            NativeMethods.ThrowOnFailure(view.SetTopLine(top));
			_logger.LogDebug("<<< Exiting ScrollToEnd(view={View})", view);
        }

        internal BackgroundRequestAsyncResult_DEPRECATED BeginBackgroundRequest(BackgroundRequest_DEPRECATED request, BackgroundRequestResultHandler handler)
        {
			_logger.LogDebug(">>> Entering BeginBackgroundRequest(request={Request},handler={Handler})", request, handler);
            EnsureBackgroundThreadStarted();
            lock (this)
            {
                request.Callback = handler;
				_logger.LogDebug("BeginBackgroundRequest(request={Request},handler={Handler}): request.Callback → {Arg2}", request, handler, request.Callback);
                this.requests.Enqueue(request);
                this.isServingBackgroundRequest = true;
				_logger.LogDebug("BeginBackgroundRequest(request={Request},handler={Handler}): this.isServingBackgroundRequest → {Arg2}", request, handler, this.isServingBackgroundRequest);
                this.backgroundRequestPending.Set();
                this.backgroundRequestDone.Reset();
                // Return a capability to wait on the completion of the background request
				_logger.LogDebug("<<< Exiting BeginBackgroundRequest(request={Request},handler={Handler})", request, handler);
                return new BackgroundRequestAsyncResult_DEPRECATED(request, this.backgroundRequestDone);
            }
        }


        internal BackgroundRequest_DEPRECATED CreateBackgroundRequest(FSharpSourceBase_DEPRECATED s, int line, int idx, TokenInfo info, string sourceText, ITextSnapshot snapshot, MethodTipMiscellany_DEPRECATED methodTipMiscellany, string fname, BackgroundRequestReason reason, IVsTextView view)
        {
			_logger.LogDebug(">>> Entering CreateBackgroundRequest(s={S},line={Line},idx={Idx},info={Info},sourceText={SourceText},snapshot={Snapshot},methodTipMiscellany={MethodTipMiscellany},fname={Fname},reason={Reason},view={View})", s, line, idx, info, sourceText, snapshot, methodTipMiscellany, fname, reason, view);
            // We set this to "false" because we are effectively abandoning any currently executing background request, e.g. an OnIdle request
            this.isServingBackgroundRequest = false;
			_logger.LogDebug("CreateBackgroundRequest(s={S},line={Line},idx={Idx},info={Info},sourceText={SourceText},snapshot={Snapshot},methodTipMiscellany={MethodTipMiscellany},fname={Fname},reason={Reason},view={View}): this.isServingBackgroundRequest → {Arg10}", s, line, idx, info, sourceText, snapshot, methodTipMiscellany, fname, reason, view, this.isServingBackgroundRequest);
            bool sync = false;
			_logger.LogDebug("CreateBackgroundRequest(s={S},line={Line},idx={Idx},info={Info},sourceText={SourceText},snapshot={Snapshot},methodTipMiscellany={MethodTipMiscellany},fname={Fname},reason={Reason},view={View}): sync → {Sync}", s, line, idx, info, sourceText, snapshot, methodTipMiscellany, fname, reason, view, sync);
            if (!this.Preferences.EnableAsyncCompletion)
            {
                sync = true; //unless registry value indicates that sync ops always prefer async 
            }
			_logger.LogDebug("<<< Exiting CreateBackgroundRequest(s={S},line={Line},idx={Idx},info={Info},sourceText={SourceText},snapshot={Snapshot},methodTipMiscellany={MethodTipMiscellany},fname={Fname},reason={Reason},view={View})", s, line, idx, info, sourceText, snapshot, methodTipMiscellany, fname, reason, view);
            return CreateBackgroundRequest(line, idx, info, sourceText, snapshot, methodTipMiscellany, fname, reason, view, s.CreateAuthoringSink(reason, line, idx), s, s.ChangeCount, sync);
        }

        // Implemented in FSharpLanguageService.fs
        internal abstract BackgroundRequest_DEPRECATED CreateBackgroundRequest(int line, int col, TokenInfo info, string sourceText, ITextSnapshot snapshot, MethodTipMiscellany_DEPRECATED methodTipMiscellany, string fname, BackgroundRequestReason reason, IVsTextView view,AuthoringSink sink, ISource source, int timestamp, bool synchronous);

        // Implemented in FSharpLanguageService.fs
        internal abstract void OnParseFileOrCheckFileComplete(BackgroundRequest_DEPRECATED req);

        internal void EnsureBackgroundThreadStarted()
        {
			_logger.LogDebug(">>> Entering EnsureBackgroundThreadStarted()");
            if (this.backgroundThread == null && !disposed)
            {
                this.backgroundRequestPending = new ManualResetEvent(false);
				_logger.LogDebug("EnsureBackgroundThreadStarted(): backgroundRequestPending → {BackgroundRequestPending}", backgroundRequestPending);
				_logger.LogDebug("EnsureBackgroundThreadStarted(): backgroundThread → {BackgroundThread}", backgroundThread);
                this.backgroundThreadTerminated = new ManualResetEvent(false);
				_logger.LogDebug("EnsureBackgroundThreadStarted(): backgroundThreadTerminated → {BackgroundThreadTerminated}", backgroundThreadTerminated);
                this.backgroundRequestDone = new ManualResetEvent(false);
				_logger.LogDebug("EnsureBackgroundThreadStarted(): backgroundRequestDone → {BackgroundRequestDone}", backgroundRequestDone);
                this.backgroundThread = new Thread(new ThreadStart(BackgroundRequestThread));
                this.backgroundThread.Start();
            }
			_logger.LogDebug("<<< Exiting EnsureBackgroundThreadStarted()");
        }

        internal void StopBackgroundThread()
        {
			_logger.LogDebug(">>> Entering StopBackgroundThread()");
            if (this.backgroundThread != null)
            {
                requests.Set(new BackgroundRequest_DEPRECATED(true));
                ManualResetEvent ptt = this.backgroundThreadTerminated;
                this.backgroundRequestPending.Set();
                if (!ptt.WaitOne(10, false))
                { // give it a few milliseconds...
                    // Then kill it right away so devenv.exe shuts down quickly and so that
                    // the parse thread doesn't try to access services that are already shutdown.
                    try
                    {
                        this.backgroundThread.Abort();
                        this.backgroundRequestDone.Set(); // make sure this gets set!
                    }
                    catch
                    {
					_logger.LogError("Exception in StopBackgroundThread(): {Arg0}", ex.Message);
                    }
                    this.backgroundThread = null;
					_logger.LogDebug("StopBackgroundThread(): backgroundThread → {BackgroundThread}", backgroundThread);
					_logger.LogDebug("StopBackgroundThread(): this.backgroundThread → {Arg0}", this.backgroundThread);
                }
            }
            CleanupThread();
			_logger.LogDebug("<<< Exiting StopBackgroundThread()");
        }

        internal void CleanupThread()
        {
			_logger.LogDebug(">>> Entering CleanupThread()");
            this.backgroundRequestPending = null;
            this.backgroundThreadTerminated = null;
			_logger.LogDebug("CleanupThread(): this.backgroundRequestPending → {Arg0}", this.backgroundRequestPending);
			_logger.LogDebug("CleanupThread(): backgroundThreadTerminated → {BackgroundThreadTerminated}", backgroundThreadTerminated);
			_logger.LogDebug("CleanupThread(): this.backgroundThreadTerminated → {Arg0}", this.backgroundThreadTerminated);
            this.backgroundThread = null;
            this.backgroundRequestDone = null;
			_logger.LogDebug("CleanupThread(): backgroundThread → {BackgroundThread}", backgroundThread);
			_logger.LogDebug("<<< Exiting CleanupThread()");
        }

        internal bool IsServingBackgroundRequest
        {
            get { return this.isServingBackgroundRequest; }
        }

        internal PendingRequests_DEPRECATED requests = new PendingRequests_DEPRECATED();
        internal ManualResetEvent backgroundRequestPending;
        internal ManualResetEvent backgroundThreadTerminated = new ManualResetEvent(false);
        private ManualResetEvent backgroundRequestDone;

        internal Thread backgroundThread;

        internal void BackgroundRequestThread()
        {
			_logger.LogDebug(">>> Entering BackgroundRequestThread()");
            try
            {

                // Initialize this thread's culture info with that of the shell's LCID
                Thread.CurrentThread.CurrentUICulture = new CultureInfo(this.lcid);
                bool stop = false;
				_logger.LogDebug("BackgroundRequestThread(): stop → {Stop}", stop);
                while (!stop)
                {
                    if (!backgroundRequestPending.WaitOne(10000, true))
                    {
                        break;
                    }
                    BackgroundRequest_DEPRECATED req = null;
					_logger.LogDebug("BackgroundRequestThread(): req → {Req}", req);
                    lock (this)
                    {
                        req = this.requests.Dequeue();
                        backgroundRequestPending.Reset();
                    }
                    if (req.Terminate)
                        break;

                    try
                    {
                        // Ensure that no new OnIdle requests are issued during the execution of this request
                        this.isServingBackgroundRequest = true;
						_logger.LogDebug("BackgroundRequestThread(): this.isServingBackgroundRequest → {Arg0}", this.isServingBackgroundRequest);

                        this.ExecuteBackgroundRequest(req);

                        // If another parse request has already come in then the
                        // user must be typing really fast (e.g. macros) and 
                        // so we throw this response away, and go right on to the
                        // next request.
                        // Note this must be asynchronous (do NOT call invoke).
                        // Reason being that the UI thread may then want to call
                        // StopBackgroundThread, which would deadlock if this was synchronous.
                        if (!requests.ContainsSimilarRequest(req) || req.Reason == BackgroundRequestReason.FullTypeCheck)
                        {
                            UIThread.Run(
                                    delegate()
                                    {
                                        req.Callback(req);
                                    }
                                );
                        }
                    }
                    catch (ThreadAbortException)
                    {
						_logger.LogError("Exception in BackgroundRequestThread(): {Arg0}", ThreadAbortException.getMessage());
                        stop = true;
                    }
                    catch
                    {
						_logger.LogError("Exception in BackgroundRequestThread(): {Arg0}", ThreadAbortException.Message);
                        // prevent a stray exception from ending the LS processing thread; without this we'll exit the while loop and
                        // this thread will quietly exit and there will no longer be a LS running
                    }
                    finally
                    {
                        if (this.backgroundRequestDone != null) //thread cleanup might have set this to null
                        {
                            this.backgroundRequestDone.Set();
                        }
                    }
                    this.isServingBackgroundRequest = false;
                }
                ManualResetEvent ptt = backgroundThreadTerminated;
                CleanupThread();
                ptt.Set();
                this.isServingBackgroundRequest = false;
            }
            catch
            {
			_logger.LogDebug("<<< Exiting BackgroundRequestThread()");
                // final exception handler for the thread, to make sure the whole VS process does not come down due to stray exception
#if LANGTRACE
                Trace.WriteLine("Background Parse Thread Aborted");
#endif
            }
            this.isServingBackgroundRequest = false;
        }


        public void GetSite(ref Guid iid, out IntPtr ptr)
        {
			_logger.LogDebug(">>> Entering GetSite(iid={Iid})", iid);
            IntPtr pUnk = Marshal.GetIUnknownForObject(this.site);
            try
			_logger.LogDebug("GetSite(iid={Iid}): pUnk → {PUnk}", iid, pUnk);
            {
                Marshal.QueryInterface(pUnk, ref iid, out ptr);
            }
            finally
            {
                // This is to release the reference from GetIUnknownForObject.
                // There may be an additional reference from the QueryInterface that will be owned by the caller of GetSite
                Marshal.Release(pUnk);
            }
			_logger.LogDebug("<<< Exiting GetSite(iid={Iid})", iid);
        }
        public void SetSite(object site)
        {
			_logger.LogDebug(">>> Entering SetSite(site={Site})", site);
            if (site is IServiceProvider)
            {
                this.site = (IServiceProvider)site;
				_logger.LogDebug("SetSite(site={Site}): site → {Site1}", site, site);
            }
            else if (site is IOleServiceProvider)
            {
                this.site = new Microsoft.VisualStudio.Shell.ServiceProvider ((IOleServiceProvider)site);
            }
            Microsoft.VisualStudio.Shell.Package pkg = (Microsoft.VisualStudio.Shell.Package)this.site.GetService(typeof(Microsoft.VisualStudio.Shell.Package));
			_logger.LogDebug("SetSite(site={Site}): pkg → {Pkg}", site, pkg);
            this.lcid = pkg.GetProviderLocale();
			_logger.LogDebug("SetSite(site={Site}): lcid → {Lcid}", site, lcid);
			_logger.LogDebug("<<< Exiting SetSite(site={Site})", site);
        }

        public virtual int OnModeChange(DBGMODE dbgmodeNew)
        {
			_logger.LogDebug(">>> Entering OnModeChange(dbgmodeNew={DbgmodeNew})", dbgmodeNew);
            this.dbgMode = dbgmodeNew;
			_logger.LogDebug("OnModeChange(dbgmodeNew={DbgmodeNew}): this.dbgMode → {Arg1}", dbgmodeNew, this.dbgMode);
			_logger.LogDebug("<<< Exiting OnModeChange(dbgmodeNew={DbgmodeNew})", dbgmodeNew);
            return NativeMethods.S_OK;
        }

        /// Return true if the given encoding information is invalid for your language service
        /// Default always returns false.  If you return true, then also return an error
        /// message to display to the user.
        internal virtual bool QueryInvalidEncoding(__VSTFF format, out string errorMessage)
        {
			_logger.LogDebug(">>> Entering QueryInvalidEncoding(format={Format})", format);
            errorMessage = null;
			_logger.LogDebug("QueryInvalidEncoding(format={Format}): errorMessage → {ErrorMessage}", format, errorMessage);
			_logger.LogDebug("<<< Exiting QueryInvalidEncoding(format={Format})", format);
            return false;
        }

		// Provides the list of available extensions for Save As.
		// The following default filter string is automatically added
		// by Visual Studio:
		// "All Files (*.*)\n*.*\nText Files (*.txt)\n*.txt\n"
		internal abstract string GetFormatFilterList();

		// Provides the index to the filter matching the extension of the file passed in.
		internal abstract int CurFileExtensionFormat(string fileName);

        int IVsFormatFilterProvider.QueryInvalidEncoding(uint format, out string pbstrMessage)
        {
            if (QueryInvalidEncoding((__VSTFF)format, out pbstrMessage))
            {
                return NativeMethods.S_OK;
            }
            return NativeMethods.S_FALSE;
        }

        int IVsFormatFilterProvider.CurFileExtensionFormat(string bstrFileName, out uint pdwExtnIndex)
        {
            pdwExtnIndex = 0;
            if (!string.IsNullOrEmpty(bstrFileName))
            {
                int i = CurFileExtensionFormat(bstrFileName);
                if (i >= 0)
                {
                    pdwExtnIndex = (uint)i;
                    return NativeMethods.S_OK;
                }
            }
            return NativeMethods.E_FAIL; // return 0 - but no match found.
        }

        int IVsFormatFilterProvider.GetFormatFilterList(out string pbstrFilterList)
        {
            pbstrFilterList = GetFormatFilterList();
            if (pbstrFilterList.Contains("|"))
            {
                string[] sa = pbstrFilterList.Split('|');
                pbstrFilterList = string.Join("\n", sa);
            }
            if (pbstrFilterList == null)
                return NativeMethods.E_FAIL;

            // Must be terminated with a new line character.
            // (since inside VS this results in the proper Win32 saveas dialog double null 
            // termination format since the new lines are replaced with nulls).
            // (See dlgsave.cpp line 163 in the InvokeSaveAsDlg function).
            if (!pbstrFilterList.EndsWith("\n", StringComparison.OrdinalIgnoreCase))
                pbstrFilterList = pbstrFilterList + "\n";

            return NativeMethods.S_OK;
        }

        /// <summary>
        /// Version number will increment to indicate a change in the semantics of preexisting methods. 
        /// </summary>
        int ILanguageServiceTestHelper.GetSemanticsVersion()
        {
            return 3;
        }

    } // end class LanguageService

    internal class BackgroundRequestAsyncResult_DEPRECATED
    {
        ManualResetEvent globalRequestCompletedEvent;
        BackgroundRequest_DEPRECATED req;

        internal BackgroundRequestAsyncResult_DEPRECATED(BackgroundRequest_DEPRECATED req, ManualResetEvent globalRequestCompletedEvent)
        {
			_logger.LogDebug(">>> Entering BackgroundRequestAsyncResult_DEPRECATED(req={Req},globalRequestCompletedEvent={GlobalRequestCompletedEvent})", req, globalRequestCompletedEvent);
            this.globalRequestCompletedEvent = globalRequestCompletedEvent;
            this.req = req;
			_logger.LogDebug("BackgroundRequestAsyncResult_DEPRECATED(req={Req},globalRequestCompletedEvent={GlobalRequestCompletedEvent}): req → {Req1}", req, globalRequestCompletedEvent, req);
			_logger.LogDebug("BackgroundRequestAsyncResult_DEPRECATED(req={Req},globalRequestCompletedEvent={GlobalRequestCompletedEvent}): this.globalRequestCompletedEvent → {Arg2}", req, globalRequestCompletedEvent, this.globalRequestCompletedEvent);
			_logger.LogDebug("<<< Exiting BackgroundRequestAsyncResult_DEPRECATED(req={Req},globalRequestCompletedEvent={GlobalRequestCompletedEvent})", req, globalRequestCompletedEvent);
        }
        internal bool TryWaitForBackgroundRequestCompletion(int millisecondsTimeout)
        {
            return this.globalRequestCompletedEvent.WaitOne(millisecondsTimeout, false);
        }

    }

    internal delegate void BackgroundRequestResultHandler(BackgroundRequest_DEPRECATED request);

    internal enum MethodTipMiscellany_DEPRECATED
    {
        Typing,                                 // OnCommand TYPECHAR nothing special refresh already-displayed tip
        ExplicitlyInvokedViaCtrlShiftSpace,     // ViewFilter PARAMINFO
        JustPressedBackspace,                   // OnCommand BACKSPACE
        JustPressedOpenParen,                   // OnCommand TYPECHAR TokenTriggers ParamStart
        JustPressedComma,                       // OnCommand TYPECHAR TokenTriggers ParamNext
        JustPressedCloseParen,                  // OnCommand TYPECHAR TokenTriggers ParamEnd
    }

    internal class BackgroundRequest_DEPRECATED
    {
        int line, col;
        ISource source;
        TextSpan dirtySpan;
        string fileName;
        string text;
        BackgroundRequestReason reason;
        IVsTextView view;
        ITextSnapshot snapshot;
        bool terminate;
        BackgroundRequestResultHandler callback;
        AuthoringSink sink;
        IntellisenseInfo_DEPRECATED scope;
        bool isFreshFullTypeCheck;
        int startTimeForOnIdleRequest;
        string quickInfoText;
        TextSpan quickInfoSpan;
        TokenInfo tokenInfo;
        int timestamp;
        int resultTimestamp;
        RequireFreshResults requireFreshResults;
        bool isSynchronous;
        internal BackgroundRequestAsyncResult_DEPRECATED result;

        internal MethodTipMiscellany_DEPRECATED MethodTipMiscellany { get; set; }

        internal RequireFreshResults RequireFreshResults
        {
            get { return requireFreshResults; }
            set { requireFreshResults = value; }
        }

        internal bool IsSynchronous
        {
            get { return isSynchronous; }
            set { isSynchronous = value; }
        }

        internal BackgroundRequestAsyncResult_DEPRECATED Result
        {
            get { return result; }
        }

        internal int Line
        {
            get { return this.line; }
            set { this.line = value; }
        }

        internal int Col
        {
            get { return this.col; }
            set { this.col = value; }
        }

        internal TextSpan DirtySpan
        {
            get { return this.dirtySpan; }
            set { this.dirtySpan = value; }
        }

        internal string FileName
        {
            get { return this.fileName; }
            set { this.fileName = value; }
        }

        internal string Text
        {
            get { return this.text; }
            set { this.text = value; }
        }

        internal BackgroundRequestReason Reason
        {
            get { return this.reason; }
            set { this.reason = value; }
        }

        internal IVsTextView View
        {
            get { return this.view; }
            set { this.view = value; }
        }

        internal ITextSnapshot Snapshot
        {
            get { return this.snapshot; }
            set { this.snapshot = value; }
        }

        internal bool Terminate
        {
            get { return this.terminate; }
            set { this.terminate = value; }
        }

        internal BackgroundRequestResultHandler Callback
        {
            get { return this.callback; }
            set { this.callback = value; }
        }

        internal AuthoringSink ResultSink
        {
            get { return this.sink; }
            set { this.sink = value; }
        }

        internal IntellisenseInfo_DEPRECATED ResultIntellisenseInfo
        {
            get { return this.scope; }
            set { this.scope = value; }
        }

        internal bool ResultClearsDirtinessOfFile
        {
            get { return this.isFreshFullTypeCheck; }
            set { this.isFreshFullTypeCheck = value; }
        }

        internal int StartTimeForOnIdleRequest
        {
            get { return this.startTimeForOnIdleRequest; }
            set { this.startTimeForOnIdleRequest = value; }
        }

        internal string ResultQuickInfoText
        {
            get { return this.quickInfoText; }
            set { this.quickInfoText = value; }
        }

        internal TextSpan ResultQuickInfoSpan
        {
            get { return this.quickInfoSpan; }
            set { this.quickInfoSpan = value; }
        }

        internal TokenInfo TokenInfo
        {
            get { return this.tokenInfo; }
            set { this.tokenInfo = value; }
        }

        internal int Timestamp
        {
            get { return this.timestamp; }
            set { this.timestamp = value; }
        }

        /// File timestamp (ChangeCount) that the results correspond to. This will be different than Timestamp in the case
        /// that stale result were used.
        internal int ResultTimestamp
        {
            get { return this.resultTimestamp; }
            set { this.resultTimestamp = value; }
        }

        internal BackgroundRequest_DEPRECATED(bool terminate)
        {
			_logger.LogDebug(">>> Entering BackgroundRequest_DEPRECATED(terminate={Terminate})", terminate);
            this.Terminate = terminate;
			_logger.LogDebug("BackgroundRequest_DEPRECATED(terminate={Terminate}): this.Terminate → {Arg1}", terminate, this.Terminate);
			_logger.LogDebug("<<< Exiting BackgroundRequest_DEPRECATED(terminate={Terminate})", terminate);
        }

        /// <summary>
        /// Source that represents the opened file for which the parse request was created. 
        /// This can be used for accessing information like file name, line lengths etc.
        /// </summary>
        internal ISource Source
        {
            get { return this.source; }
            set { this.source = value; }
        }

        internal bool IsAborted { get; set; }

        internal BackgroundRequest_DEPRECATED(int line, int col, TokenInfo info, string src, ITextSnapshot snapshot, MethodTipMiscellany_DEPRECATED methodTipMiscellany, string fname,
                                 BackgroundRequestReason reason, IVsTextView view,
                                 AuthoringSink sink, ISource source, int timestamp, bool synchronous)
        {
            this.Source = source;
            this.Timestamp = timestamp;
            this.Line = line;
            this.Col = col;
            this.FileName = fname;
            this.Text = src;
            this.Reason = reason;
            this.View = view;
            this.Snapshot = snapshot;
            this.MethodTipMiscellany = methodTipMiscellany;
            this.ResultSink = sink;
            this.TokenInfo = info;
            this.isSynchronous = synchronous;

            this.ResultIntellisenseInfo = null;
            this.ResultClearsDirtinessOfFile = false;
        }
    }

    /// <summary>
    /// Represents result returned from scope.Goto
    /// If Success = true, then Url\Span should be filled, ErrorDescription will be null
    /// If Success = false - then only ErrorDescription will have value, Url and Span will have default values
    /// </summary>
    internal class GotoDefinitionResult_DEPRECATED
    {
        private GotoDefinitionResult_DEPRECATED(bool success, string url, TextSpan span, string errorDescription)
        {
			_logger.LogDebug(">>> Entering GotoDefinitionResult_DEPRECATED(success={Success},url={Url},span={Span},errorDescription={ErrorDescription})", success, url, span, errorDescription);
            Success = success;
            Url = url;
            ErrorDescription = errorDescription;
            Span = span;
			_logger.LogDebug("GotoDefinitionResult_DEPRECATED(success={Success},url={Url},span={Span},errorDescription={ErrorDescription}): Success → {Success1}", success, url, span, errorDescription, Success);
			_logger.LogDebug("GotoDefinitionResult_DEPRECATED(success={Success},url={Url},span={Span},errorDescription={ErrorDescription}): Span → {Span1}", success, url, span, errorDescription, Span);
			_logger.LogDebug("<<< Exiting GotoDefinitionResult_DEPRECATED(success={Success},url={Url},span={Span},errorDescription={ErrorDescription})", success, url, span, errorDescription);
        }

        public bool Success { get; private set; }
        public string Url { get; private set; }
        public TextSpan Span { get; private set; }
        public string ErrorDescription { get; private set; }

        /// <summary>
        /// Creates instance of GotoDefinitionResult that will have Success = true
        /// </summary>
        /// <param name="url">Path to source file</param>
        /// <param name="span">Location in source file</param>
        /// <returns>New instance of GotoDefinitionResult</returns>
        public static GotoDefinitionResult_DEPRECATED MakeSuccess(string url, TextSpan span)
        {
			_logger.LogDebug(">>> Entering MakeSuccess(url={Url},span={Span})", url, span);
            if (url == null)
				_logger.LogWarning("Throwing ArgumentNullException from MakeSuccess(url={Url},span={Span})", url, span);
			_logger.LogDebug("<<< Exiting MakeSuccess(url={Url},span={Span})", url, span);
                throw new ArgumentNullException("url");

            return new GotoDefinitionResult_DEPRECATED(true, url, span, null);
        }

        /// <summary>
        /// Creates instance of GotoDefinitionResult that will have Success = false
        /// </summary>
        /// <param name="errorDescription">Error message</param>
        /// <returns>New instance of GotoDefinitionResult</returns>
        public static GotoDefinitionResult_DEPRECATED MakeError(string errorDescription)
        {
			_logger.LogDebug(">>> Entering MakeError(errorDescription={ErrorDescription})", errorDescription);
            if (String.IsNullOrWhiteSpace(errorDescription))
				_logger.LogWarning("Throwing ArgumentNullException from MakeError(errorDescription={ErrorDescription})", errorDescription);
			_logger.LogDebug("<<< Exiting MakeError(errorDescription={ErrorDescription})", errorDescription);
                throw new ArgumentNullException("errorDescription");
            return new GotoDefinitionResult_DEPRECATED(false, null, default(TextSpan), errorDescription);
        }
    }

    /// <summary>
    /// Stores incoming requests
    /// Maintains queue using following rules
    /// 1. Max amount of items in queue = 2
    /// 2. requests are divided to UI and non-UI
    /// 3. UI request discards all requests that were enqueued before
    /// 4. non-UI request replaces old non-UI request that was enqueued before
    /// 5. if non-UI request is enqueued after UI request -> nothing happens and they will be dequeued subsequently
    /// 
    /// </summary>
    internal class PendingRequests_DEPRECATED
    {
        private enum RequestType
        {
            Ui,
            NonUi
        }

        private readonly object syncRoot = new object();

        // invariants: (first == null && second == null) || (first != null && second == null) || (first != null && second != null)
        // first == null && second == null => count == 0
        // first != null && second == null => count == 1
        // first != null && second != null => count == 2
        private BackgroundRequest_DEPRECATED first;
        private BackgroundRequest_DEPRECATED second;

        public void Enqueue(BackgroundRequest_DEPRECATED newRequest)
        {
			_logger.LogDebug(">>> Entering Enqueue(newRequest={NewRequest})", newRequest);
            if (newRequest == null)
				_logger.LogWarning("Throwing ArgumentNullException from Enqueue(newRequest={NewRequest})", newRequest);
                throw new ArgumentNullException("newRequest");

            lock (syncRoot)
            {
                if (first == null)
                {
                    // 0-items                    
                    // just add request to the queue
                    first = newRequest;
                }
                else if (second == null)
                {
                    // 1-item                    
                    var currentType = GetRequestType(newRequest);
					_logger.LogDebug("Enqueue(newRequest={NewRequest}): currentType → {CurrentType}", newRequest, currentType);
                    var previousType = GetRequestType(first);
					_logger.LogDebug("Enqueue(newRequest={NewRequest}): previousType → {PreviousType}", newRequest, previousType);

                    if (currentType == RequestType.Ui || (currentType == previousType))
                    {
                        // - Ui requests discard everything
                        // - non-Ui request discard non-Ui request
                        first = newRequest;
                    }
                    else
                    {
                        // we got here if current type is non-Ui and prev type is Ui
                        second = newRequest;
                    }
					_logger.LogDebug("Enqueue(newRequest={NewRequest}): second → {Second}", newRequest, second);

                }
                else
                {
                    // 2 items

                    // the only situation with we can have 2 requests in queue is [Ui; Non-Ui]
                    Debug.Assert(GetRequestType(first) == RequestType.Ui);
                    Debug.Assert(GetRequestType(second) == RequestType.NonUi);

                    var requestType = GetRequestType(newRequest);
					_logger.LogDebug("Enqueue(newRequest={NewRequest}): requestType → {RequestType}", newRequest, requestType);
                    if (requestType == RequestType.Ui)
                    {
                        // discard both old requests
                        first = newRequest;
                        second = null;
                    }
                    else
                    {
                        // replace non-Ui request with a new one
                        second = newRequest;
                    }
                }
            }
        }

        /// <summary>
        /// Checks if request queue contains request similar to the given one.
        /// </summary>
        public bool ContainsSimilarRequest(BackgroundRequest_DEPRECATED request)
        {
			_logger.LogDebug(">>> Entering ContainsSimilarRequest(request={Request})", request);
            var requestType = GetRequestType(request); 
            lock (syncRoot)
            {
			_logger.LogDebug("ContainsSimilarRequest(request={Request}): requestType → {RequestType}", request, requestType);
                if (first == null)
                {
                    // 0 items
                    return false;
                }
                else if (second == null)
                {
                    // 1 item
                    return requestType == GetRequestType(first);
                }
                else
                {
                    // 2 items (both Ui and non-Ui)
					_logger.LogDebug("<<< Exiting ContainsSimilarRequest(request={Request})", request);
                    return true;
                }
            }
        }

        /// <summary>
        /// Gets request from queue
        /// </summary>
        /// <returns></returns>
        public BackgroundRequest_DEPRECATED Dequeue()
        {
			_logger.LogDebug(">>> Entering Dequeue()");
            lock (syncRoot)
            {
                Debug.Assert(first != null);
                var tmp = first;
                
                first = second;
				_logger.LogDebug("Dequeue(): first → {First}", first);
                second = null;
				_logger.LogDebug("Dequeue(): second → {Second}", second);
                
				_logger.LogDebug("<<< Exiting Dequeue()");
                return tmp;
            }
        }

        /// <summary>
        /// Discards all requests added so far and enqueues specified request.
        /// </summary>
        public void Set(BackgroundRequest_DEPRECATED r)
        {
			_logger.LogDebug(">>> Entering Set(r={R})", r);
            lock (syncRoot)
            {
                first = null;
				_logger.LogDebug("Set(r={R}): first → {First}", r, first);
                second = null;
				_logger.LogDebug("Set(r={R}): second → {Second}", r, second);

                Enqueue(r);
            }
			_logger.LogDebug("<<< Exiting Set(r={R})", r);
        }

        /// for tests only!!!
        internal int Count
        {
            get
            {
                if (first == null)
                    return 0;
                if (second == null)
                    return 1;
                return 2;
            }
        }

        private static RequestType GetRequestType(BackgroundRequest_DEPRECATED r)
        {
			_logger.LogDebug(">>> Entering GetRequestType(r={R})", r);
            switch (r.Reason)
            {
                case BackgroundRequestReason.ParseFile:
                case BackgroundRequestReason.FullTypeCheck:
                    return RequestType.NonUi;
                default:
					_logger.LogDebug("<<< Exiting GetRequestType(r={R})", r);
                    return RequestType.Ui;        
            }
        }
    }

    internal abstract class IntellisenseInfo_DEPRECATED
    {
        internal abstract System.Tuple<string,TextSpan> GetDataTipText(int line, int col);

        internal abstract Microsoft.FSharp.Control.FSharpAsync<Declarations_DEPRECATED> GetDeclarations(ITextSnapshot textSnapshot, int line, int col, BackgroundRequestReason reason);

        internal abstract Microsoft.FSharp.Core.FSharpOption<MethodListForAMethodTip_DEPRECATED> GetMethodListForAMethodTip();

        internal abstract GotoDefinitionResult_DEPRECATED Goto(IVsTextView textView, int line, int col);

        internal abstract void GetF1KeywordString(TextSpan span, IVsUserContext context);
    }

    // Note, this class is only implemented once in the F# Language Service implementation, in the F# code which implements the
    // declaration set. It would be better if all the implementation details in this code were put in the F# code.
    internal abstract class Declarations_DEPRECATED
    {
        internal abstract bool IsEmpty();

        internal abstract int GetCount(string filterText);

        internal abstract string GetDisplayText(string filterText, int index);

        internal abstract String GetName(string filterText, int index);

        internal abstract string GetNameInCode(string filterText, int index);

        internal abstract String GetDescription(string filterText, int index);

        internal abstract int GetGlyph(string filterText, int index);

        internal abstract BackgroundRequestReason Reason { get; }

        // return whether this is a uniqueMatch or not
        internal abstract void GetBestMatch(string filterText, String value, out int index, out bool uniqueMatch, out bool shouldSelectItem);

        internal abstract bool IsCommitChar(char commitCharacter);

        internal abstract string OnCommit(string filterText, int index);

        // This method allows the implementer to do something after completion is finished, for example,
        // in the XML editor the when the user selects a start tag name "<foo", this method is used to
        // insert the end tag automatically "></foo>".  The framework makes sure this method is called at
        // the right time, after VS has actually inserted the result from OnCommit, in this case "foo".
        // It returns one more character to process, which may itself be a trigger for more intellisense.
        internal abstract char OnAutoComplete(IVsTextView textView, string committedText, char commitCharacter, int index);
    }

    //-------------------------------------------------------------------------------------

    // Note: DEPRECATED CODE ONLY ACTIVE IN UNIT TESTING VIA "UNROSLYNIZED" UNIT TESTS. 
    //
    // Note: Tests using this code should either be adjusted to test the corresponding feature in
    // FSharp.Editor, or deleted.  However, the tests may be exercising underlying F# Compiler 
    // functionality and thus have considerable value, they should ony be deleted if we are sure this 
    // is not the case.
    //
    // represents all the information necessary to display and navigate withing a method tip (e.g. param info, overloads, ability to move thru overloads and params)
    internal abstract class MethodListForAMethodTip_DEPRECATED
    {

        internal abstract string GetName(int index);

        internal abstract int GetCount();

        internal abstract string GetDescription(int index);

        internal abstract string GetReturnTypeText(int index);

        internal abstract int GetParameterCount(int index);

        internal abstract void GetParameterInfo(int index, int parameter, out string name, out string display, out string description);

        internal abstract int GetColumnOfStartOfLongId();  // 0-based - this is used for left aligning the tip that gets drawn on the screen

        internal abstract bool IsThereACloseParen();  // false if either this is a call without parens "f x" or the parser recovered as in "f(x,y"

        internal abstract Tuple<int, int>[] GetParameterLocations(); // 0-based: longId start, longId end, open paren, <tuple ends> (see below) - relative to the ITextSnapshot this was created against
        //          let resultVal = some.functionOrMethod.call   (   arg1 ,  arg2 )
        //                          ^                        ^   ^        ^       ^
        // start of call identifier ^                        ^   ^        ^       ^
        //                            end of call identifier ^   ^        ^       ^
        //        open paren (or start of first arg if no paren) ^        ^       ^
        //                                                       end of   ^       ^
        //                                                          each arg      ^
        //
        // and thus arg ranges are e.g. computed to be:          |--------|-------|
        // and so when in those regions, we bold that param

        internal abstract ITrackingSpan[] GetParameterRanges();  // GetParameterLocations above is for unit testing; VS uses GetParameterRanges instead, to track changes as user types // TODO can we remove GetParameterLocations and move unit tests to GetParameterRanges?

        internal abstract string[] GetParameterNames(); // an entry for each actual parameter, either null, or the parameter name if this is a named parameter (e.g. "f(0,y=4)" has [|null;"y"|] )

        internal virtual string OpenBracket
        {
            get { return "("; }
        }
        internal virtual string CloseBracket
        {
            get { return ")"; }
        }
        internal virtual string Delimiter
        {
            get { return ", "; }
        }
        internal virtual bool TypePrefixed
        {
            get { return false; }
        }
        internal virtual string TypePrefix
        {
            get { return null; }
        }
        internal virtual string TypePostfix
        {
            get { return null; }
        }
    }

    internal class BraceMatch_DEPRECATED
    {
        internal TextSpan a;
        internal TextSpan b;
        internal int priority;

        internal BraceMatch_DEPRECATED(TextSpan a, TextSpan b, int priority)
        {
			_logger.LogDebug(">>> Entering BraceMatch_DEPRECATED(a={A},b={B},priority={Priority})", a, b, priority);
            this.a = a;
            this.b = b;
			_logger.LogDebug("BraceMatch_DEPRECATED(a={A},b={B},priority={Priority}): this.a → {Arg3}", a, b, priority, this.a);
			_logger.LogDebug("BraceMatch_DEPRECATED(a={A},b={B},priority={Priority}): b → {B1}", a, b, priority, b);
			_logger.LogDebug("BraceMatch_DEPRECATED(a={A},b={B},priority={Priority}): this.b → {Arg3}", a, b, priority, this.b);
            this.priority = priority;
			_logger.LogDebug("<<< Exiting BraceMatch_DEPRECATED(a={A},b={B},priority={Priority})", a, b, priority);
        }

    }

    internal class TripleMatch : BraceMatch_DEPRECATED
    {
        internal TextSpan c;

        internal TripleMatch(TextSpan a, TextSpan b, TextSpan c, int priority)
            : base(a, b, priority)
        {
			_logger.LogDebug(">>> Entering TripleMatch(a={A},b={B},c={C},priority={Priority})", a, b, c, priority);
            this.c = c;
			_logger.LogDebug("TripleMatch(a={A},b={B},c={C},priority={Priority}): c → {C1}", a, b, c, priority, c);
			_logger.LogDebug("TripleMatch(a={A},b={B},c={C},priority={Priority}): this.c → {Arg4}", a, b, c, priority, this.c);
			_logger.LogDebug("<<< Exiting TripleMatch(a={A},b={B},c={C},priority={Priority})", a, b, c, priority);
        }
    }

    internal delegate void OnErrorAddedHandler(string path, string subcategory, string message, TextSpan context, Severity sev);
    /// <summary>
    /// AuthoringSink is used to gather information from the parser to help in the following:
    /// - error reporting
    /// - matching braces (ctrl-])
    /// - intellisense: Member Selection, CompleteWord, QuickInfo, MethodTips
    /// - management of the autos window in the debugger
    /// - breakpoint validation
    /// </summary>
    /// 
    internal class AuthoringSink
    {
        internal BackgroundRequestReason reason;
        internal int line;
        internal int col;
        internal ArrayList Spans;
        internal ArrayList Braces;
        internal bool foundMatchingBrace;
        internal ArrayList errors;
        private int[] errorCounts;
        private int maxErrors;

        public event OnErrorAddedHandler OnErrorAdded;

        internal AuthoringSink(BackgroundRequestReason reason, int line, int col, int maxErrors)
        {
			_logger.LogDebug(">>> Entering AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors})", reason, line, col, maxErrors);
            this.reason = reason;
            this.errors = new ArrayList();
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): this.reason → {Arg4}", reason, line, col, maxErrors, this.reason);
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): errors → {Errors}", reason, line, col, maxErrors, errors);
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): col → {Col1}", reason, line, col, maxErrors, col);
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): this.col → {Arg4}", reason, line, col, maxErrors, this.col);
            this.line = line;
            this.col = col;
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): line → {Line1}", reason, line, col, maxErrors, line);
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): this.line → {Arg4}", reason, line, col, maxErrors, this.line);
            this.Spans = new ArrayList();
            this.Braces = new ArrayList();
            this.errorCounts = new int[4];
            this.maxErrors = maxErrors;
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): Braces → {Braces}", reason, line, col, maxErrors, Braces);
			_logger.LogDebug("AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors}): Spans → {Spans}", reason, line, col, maxErrors, Spans);
			_logger.LogDebug("<<< Exiting AuthoringSink(reason={Reason},line={Line},col={Col},maxErrors={MaxErrors})", reason, line, col, maxErrors);
        }

        internal int Line
        {
            get { return this.line; }
        }

        internal int Column
        {
            get { return this.col; }
        }

        internal BackgroundRequestReason Reason
        {
            get { return this.reason; }
        }

        internal bool FoundMatchingBrace
        {
            get { return this.foundMatchingBrace; }
            set { this.foundMatchingBrace = value; }
        }


        private void AddBraces(BraceMatch_DEPRECATED b)
        {
			_logger.LogDebug(">>> Entering AddBraces(b={B})", b);
            this.foundMatchingBrace = true;
            int i = 0;
			_logger.LogDebug("AddBraces(b={B}): this.foundMatchingBrace → {Arg1}", b, this.foundMatchingBrace);
            for (int n = this.Braces.Count; i < n; i++)
            {
                BraceMatch_DEPRECATED a = (BraceMatch_DEPRECATED)this.Braces[i];
				_logger.LogDebug("AddBraces(b={B}): a → {A}", b, a);
                if (a.priority < b.priority)
                    break;
            }
            this.Braces.Insert(i, b);
			_logger.LogDebug("<<< Exiting AddBraces(b={B})", b);
        }

        /// <summary>Use this property to find if your parser should call MatchPair or MatchTriple</summary>
        internal bool BraceMatching
        {
            get
            {
                switch (this.reason)
                {
                    case BackgroundRequestReason.MatchBraces:
                    case BackgroundRequestReason.MatchBracesAndMethodTip:
                    case BackgroundRequestReason.MemberSelectAndHighlightBraces:
                        return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Whenever a matching pair is parsed, e.g. '{' and '}', this method is called
        /// with the text span of both the left and right item. The
        /// information is used when a user types "ctrl-]" in VS
        /// to find a matching brace and when auto-highlight matching
        /// braces is enabled.  A priority can also be given so that multiple overlapping pairs 
        /// can be prioritized for brace matching.  The matching pair with the highest priority 
        /// (largest integer value) wins.
        /// </summary>
        internal virtual void MatchPair(TextSpan span, TextSpan endContext, int priority)
        {
			_logger.LogDebug(">>> Entering MatchPair(span={Span},endContext={EndContext},priority={Priority})", span, endContext, priority);
            if (BraceMatching)
            {
                TextSpanHelper.MakePositive(ref span);
                TextSpanHelper.MakePositive(ref endContext);
                if (TextSpanHelper.ContainsInclusive(span, this.line, this.col) ||
                    TextSpanHelper.ContainsInclusive(endContext, this.line, this.col))
                {
                    this.Spans.Add(span);
                    this.Spans.Add(endContext);
                    AddBraces(new BraceMatch_DEPRECATED(span, endContext, priority));
                }
            }
			_logger.LogDebug("<<< Exiting MatchPair(span={Span},endContext={EndContext},priority={Priority})", span, endContext, priority);
        }

        /// <summary>
        /// Matching triples are used to highlight in bold a completed statement.  For example
        /// when you type the closing brace on a foreach statement VS highlights in bold the statement
        /// that was closed.  The first two source contexts are the beginning and ending of the statement that
        /// opens the block (for example, the span of the "foreach(...){" and the third source context
        /// is the closing brace for the block (e.g., the "}").  A priority can also be given so that
        /// multiple overlapping pairs can be prioritized for brace matching.  
        /// The matching pair with the highest priority  (largest integer value) wins.
        /// </summary>
        internal virtual void MatchTriple(TextSpan startSpan, TextSpan middleSpan, TextSpan endSpan, int priority)
        {
			_logger.LogDebug(">>> Entering MatchTriple(startSpan={StartSpan},middleSpan={MiddleSpan},endSpan={EndSpan},priority={Priority})", startSpan, middleSpan, endSpan, priority);
            if (BraceMatching)
            {
                TextSpanHelper.MakePositive(ref startSpan);
                TextSpanHelper.MakePositive(ref middleSpan);
                TextSpanHelper.MakePositive(ref endSpan);
                if (TextSpanHelper.ContainsInclusive(startSpan, this.line, this.col) ||
                    TextSpanHelper.ContainsInclusive(middleSpan, this.line, this.col) ||
                    TextSpanHelper.ContainsInclusive(endSpan, this.line, this.col))
                {
                    this.Spans.Add(startSpan);
                    this.Spans.Add(middleSpan);
                    this.Spans.Add(endSpan);
                    AddBraces(new TripleMatch(startSpan, middleSpan, endSpan, priority));
                }
            }
			_logger.LogDebug("<<< Exiting MatchTriple(startSpan={StartSpan},middleSpan={MiddleSpan},endSpan={EndSpan},priority={Priority})", startSpan, middleSpan, endSpan, priority);
        }

        /// <summary>
        /// AutoExpression is in support of IVsLanguageDebugInfo.GetProximityExpressions.
        /// It is called for each expression that might be interesting for
        /// a user in the "Auto Debugging" window. All names that are
        /// set using StartName and QualifyName are already automatically
        /// added to the "Auto" window! This means that AutoExpression
        /// is rarely used.
        /// </summary>
        internal virtual void AutoExpression(TextSpan expr)
        {
		_logger.LogDebug(">>> Entering AutoExpression(expr={Expr})", expr);
		_logger.LogDebug("<<< Exiting AutoExpression(expr={Expr})", expr);
        }

        /// <summary>
        /// CodeSpan is in support of IVsLanguageDebugInfo.ValidateBreakpointLocation.
        /// It is called for each region that contains "executable" code.
        /// This is used to validate breakpoints. Comments are
        /// automatically taken care of based on TokenInfo returned from scanner. 
        /// Normally this method is called when a procedure is started/ended.
        /// </summary>
        internal virtual void CodeSpan(TextSpan span)
        {
		_logger.LogDebug(">>> Entering CodeSpan(span={Span})", span);
		_logger.LogDebug("<<< Exiting CodeSpan(span={Span})", span);
        }

        /// <summary>
        /// Add an error message. This method also filters out duplicates so you only
        /// see the unique errors in the error list window.
        /// </summary>
        internal virtual void AddError(string path, string subcategory, string message, TextSpan context, Severity sev)
        {
			_logger.LogDebug(">>> Entering AddError(path={Path},subcategory={Subcategory},message={Message},context={Context},sev={Sev})", path, subcategory, message, context, sev);
            if (context.iStartLine < 0 || context.iEndLine < context.iStartLine || context.iStartIndex < 0 || (context.iEndLine == context.iStartLine && context.iEndIndex < context.iStartIndex))
            {
                //TODO: reenable this!
                //Debug.Assert(false);
                return;
            }
            int i = (int)sev;
            if (this.errorCounts[i] == this.maxErrors)
                return; // reached maximum

            // Make sure the error is unique.
            foreach (ErrorNode n in this.errors)
            {
                if ((TextSpanHelper.IsSameSpan(n.context, context) ||
                     TextSpanHelper.IsEmbedded(n.context, context) ||
                     TextSpanHelper.IsEmbedded(context, n.context)) &&
                    n.message == message &&
                    n.severity == sev &&
                    n.uri == path)
                {
                    return; // then it's a duplicate!
                }
            }
            this.errorCounts[i]++;
            this.errors.Add(new ErrorNode(path, subcategory, message, context, sev));
            if (this.OnErrorAdded != null)
                this.OnErrorAdded.Invoke(path, subcategory, message, context, sev);
				_logger.LogDebug("<<< Exiting AddError(path={Path},subcategory={Subcategory},message={Message},context={Context},sev={Sev})", path, subcategory, message, context, sev);
        }

    }; // AuthoringSink

    internal class ErrorNode
    {
        internal string uri;
        internal string message;
        internal string subcategory;
        internal TextSpan context;
        internal Severity severity;
        internal ErrorNode(string uri, string subcategory, string message, TextSpan context, Severity severity)
        {
			_logger.LogDebug(">>> Entering ErrorNode(uri={Uri},subcategory={Subcategory},message={Message},context={Context},severity={Severity})", uri, subcategory, message, context, severity);
            this.uri = uri;
            this.subcategory = subcategory;
			_logger.LogDebug("ErrorNode(uri={Uri},subcategory={Subcategory},message={Message},context={Context},severity={Severity}): this.uri → {Arg5}", uri, subcategory, message, context, severity, this.uri);
			_logger.LogDebug("ErrorNode(uri={Uri},subcategory={Subcategory},message={Message},context={Context},severity={Severity}): this.subcategory → {Arg5}", uri, subcategory, message, context, severity, this.subcategory);
            this.message = message;
            this.context = context;
            this.severity = severity;
			_logger.LogDebug("ErrorNode(uri={Uri},subcategory={Subcategory},message={Message},context={Context},severity={Severity}): this.message → {Arg5}", uri, subcategory, message, context, severity, this.message);
			_logger.LogDebug("<<< Exiting ErrorNode(uri={Uri},subcategory={Subcategory},message={Message},context={Context},severity={Severity})", uri, subcategory, message, context, severity);
        }
    }


}
