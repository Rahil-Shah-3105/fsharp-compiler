// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio;
using System;
using System.Globalization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell.Interop;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;
using VsCommands = Microsoft.VisualStudio.VSConstants.VSStd97CmdID;
using VsCommands2K = Microsoft.VisualStudio.VSConstants.VSStd2KCmdID;
using VsShell = Microsoft.VisualStudio.Shell.VsShellUtilities;
using Microsoft.VisualStudio.FSharp.LanguageService.Resources;
using Microsoft.VisualStudio.FSharp.LanguageService; 
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService {
    /// <summary>
    /// ViewFilter provides a default implementation of IVsTextViewFilter providing a
    /// handling of the following VS commands:
    /// 
    /// VsCommands.GotoDefn
    /// VsCommands.GotoDecl
    /// VsCommands.GotoRef
    /// VsCommands2K.COMMENT_BLOCK
    /// VsCommands2K.UNCOMMENT_BLOCK
    /// VsCommands2K.SHOWMEMBERLIST
    /// VsCommands2K.COMPLETEWORD
    /// VsCommands2K.PARAMINFO
    /// VsCommands2K.QUICKINFO
    /// VsCommands2K.OUTLN_STOP_HIDING_ALL
    /// VsCommands2K.OUTLN_START_AUTOHIDING
    /// VsCommands2K.SHOWCONTEXTMENU
    /// 
    /// Most of the work is delegated to the Source object.
    /// </summary>
    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public class ViewFilter : IVsTextViewFilter, IVsTextViewEvents, IOleCommandTarget, IDisposable, IVsExpansionEvents {
		private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        private CodeWindowManager mgr;
        private NativeMethods.ConnectionPointCookie textViewEvents;
        private LanguageService_DEPRECATED service;
        private IVsTextView textView;
        private IOleCommandTarget nextTarget;
        private TextTipData textTipData;
        private ISource source;
        // the current dataTipText info...
        private int quickInfoRequestLine;
        private int quickInfoRequestCol;
        private TextSpan quickInfoSpan;
        private string quickInfoText;
        private bool gotQuickInfo;
        private bool wasCompletionActive;
        private bool commentSupported;
        private bool autoCompleted;
        private bool autoCompletedNothing;
        private bool autoCompleteTypeChar;
        private IntPtr pvaChar;
        private bool gotEnterKey;
        private bool snippetBound;
        private VsCommands gotoCmd;
        private readonly Guid guidInteractive = new Guid("8B9BF77B-AF94-4588-8847-2EB2BFFD29EB");
        private readonly uint cmdIDDebugSelection = 0x01;

        protected bool SnippetBound {
            get { return snippetBound; }
            set { snippetBound = value; }
        }

        private NativeMethods.ConnectionPointCookie expansionEvents;

        private Microsoft.VisualStudio.Shell.Package projectSystemPackage = null;

        private Microsoft.VisualStudio.Shell.Package GetProjectSystemPackage()
        {
			_logger.LogDebug(">>> Entering GetProjectSystemPackage()");
            // Ideally the FsiToolWindow would be a part of the language service, but right now its code lives in the
            // project system, and it would require setup authoring changes to update it.  So for now, we just force-load the
            // project system when FSI commands are first used, which is good enough.
            if (this.projectSystemPackage == null)
            {
                IVsShell shell = this.service.Site.GetService(typeof(SVsShell)) as IVsShell;
				_logger.LogDebug("GetProjectSystemPackage(): shell → {Shell}", shell);
                Guid PackageToBeLoadedGuid = new Guid("{91a04a73-4f2c-4e7c-ad38-c1a68e7da05c}");  // FSharp ProjectSystem guid
				_logger.LogDebug("GetProjectSystemPackage(): PackageToBeLoadedGuid → {PackageToBeLoadedGuid}", PackageToBeLoadedGuid);
                Microsoft.VisualStudio.Shell.Interop.IVsPackage pkg;
                shell.LoadPackage(ref PackageToBeLoadedGuid, out pkg);
                this.projectSystemPackage = (Microsoft.VisualStudio.Shell.Package)pkg; // we know our object is an instance of this type
				_logger.LogDebug("GetProjectSystemPackage(): projectSystemPackage → {ProjectSystemPackage}", projectSystemPackage);
            }
			_logger.LogDebug("<<< Exiting GetProjectSystemPackage()");
            return this.projectSystemPackage;
        }

        internal ViewFilter(CodeWindowManager mgr, IVsTextView view) {
			_logger.LogDebug(">>> Entering ViewFilter(mgr={Mgr},view={View})", mgr, view);
            this.pvaChar = IntPtr.Zero;
            this.mgr = mgr;
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): this.pvaChar → {Arg2}", mgr, view, this.pvaChar);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): mgr → {Mgr1}", mgr, view, mgr);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): this.mgr → {Arg2}", mgr, view, this.mgr);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): pvaChar → {PvaChar}", mgr, view, pvaChar);
            this.service = mgr.LanguageService;
            this.source = mgr.Source;
            this.commentSupported = this.service.Preferences.EnableCommenting;
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): service → {Service}", mgr, view, service);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): this.service → {Arg2}", mgr, view, this.service);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): source → {Source}", mgr, view, source);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): this.source → {Arg2}", mgr, view, this.source);
			_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): this.commentSupported → {Arg2}", mgr, view, this.commentSupported);
            this.textView = view;
            NativeMethods.ThrowOnFailure(view.AddCommandFilter(this, out nextTarget));
            this.textViewEvents = new NativeMethods.ConnectionPointCookie(view, this, typeof(IVsTextViewEvents));
            if (this.service != null) {
                IVsExpansionManager emgr = this.service.Site.GetService(typeof(SVsExpansionManager)) as IVsExpansionManager;
				_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): emgr → {Emgr}", mgr, view, emgr);
                if (emgr != null) {
                    int fBound;
					_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): textView → {TextView}", mgr, view, textView);
					_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): this.textView → {Arg2}", mgr, view, this.textView);
					_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): textViewEvents → {TextViewEvents}", mgr, view, textViewEvents);
                    emgr.GetSnippetShortCutKeybindingState(out fBound);
                    this.snippetBound = fBound == 0 ? false : true;
                    this.expansionEvents = new NativeMethods.ConnectionPointCookie(emgr, this, typeof(IVsExpansionEvents));
					_logger.LogDebug("ViewFilter(mgr={Mgr},view={View}): expansionEvents → {ExpansionEvents}", mgr, view, expansionEvents);
                }
            }
			_logger.LogDebug("<<< Exiting ViewFilter(mgr={Mgr},view={View})", mgr, view);
        }

        ~ViewFilter() {
            Dispose();
#if LANGTRACE
            Trace.WriteLine("~ViewFilter");
#endif
        }

        public virtual void Dispose() {
			_logger.LogDebug(">>> Entering Dispose()");
            this.textView = null;
            this.service = null;
			_logger.LogDebug("Dispose(): this.textView → {Arg0}", this.textView);
			_logger.LogDebug("Dispose(): service → {Service}", service);
			_logger.LogDebug("Dispose(): this.service → {Arg0}", this.service);
			_logger.LogDebug("Dispose(): mgr → {Mgr}", mgr);
			_logger.LogDebug("Dispose(): this.mgr → {Arg0}", this.mgr);
			_logger.LogDebug("Dispose(): pvaChar → {PvaChar}", pvaChar);
            this.nextTarget = null;
            this.textTipData = null;
            this.mgr = null;
			_logger.LogDebug("Dispose(): nextTarget → {NextTarget}", nextTarget);
			_logger.LogDebug("Dispose(): this.nextTarget → {Arg0}", this.nextTarget);
			_logger.LogDebug("Dispose(): textTipData → {TextTipData}", textTipData);
			_logger.LogDebug("Dispose(): this.textTipData → {Arg0}", this.textTipData);
            if (this.pvaChar != IntPtr.Zero) {
                Marshal.FreeCoTaskMem(pvaChar);
                pvaChar = IntPtr.Zero;
            }
            GC.SuppressFinalize(this); // REVIEW: Why this?
			_logger.LogDebug("<<< Exiting Dispose()");
        }

        public virtual void Close() {
		_logger.LogDebug(">>> Entering Close()");
#if LANGTRACE
            Trace.WriteLine("ViewFilter::Close");
#endif
            if (this.expansionEvents != null) {
                expansionEvents.Dispose();
                expansionEvents = null;
				_logger.LogDebug("Close(): expansionEvents → {ExpansionEvents}", expansionEvents);
            }
            if (textViewEvents != null) {
                textViewEvents.Dispose();
                textViewEvents = null;
				_logger.LogDebug("Close(): textViewEvents → {TextViewEvents}", textViewEvents);
            }

            if (textView == this.service.LastActiveTextView)
                this.service.OnActiveViewChanged(null);

            textView.RemoveCommandFilter(this); // do not care about HRESULT.
            if (textTipData != null) {
                textTipData.Close(textView);
                textTipData = null;
				_logger.LogDebug("Close(): textTipData → {TextTipData}", textTipData);
            }

            Dispose();
			_logger.LogDebug("<<< Exiting Close()");
        }
        const int SizeOfVariant = 16;

        public virtual int OnAfterSnippetsKeyBindingChange(uint dwCmdGuid, uint dwCmdId, int fBound) {
			_logger.LogDebug(">>> Entering OnAfterSnippetsKeyBindingChange(dwCmdGuid={DwCmdGuid},dwCmdId={DwCmdId},fBound={FBound})", dwCmdGuid, dwCmdId, fBound);
            this.snippetBound = fBound == 0 ? false : true;
			_logger.LogDebug("<<< Exiting OnAfterSnippetsKeyBindingChange(dwCmdGuid={DwCmdGuid},dwCmdId={DwCmdId},fBound={FBound})", dwCmdGuid, dwCmdId, fBound);
            return Microsoft.VisualStudio.VSConstants.S_OK;
        }

        public virtual int OnAfterSnippetsUpdate() {
			_logger.LogDebug(">>> Entering OnAfterSnippetsUpdate()");
			_logger.LogDebug(">>> Entering Update(textValue={TextValue},pos={Pos},len={Len},textView={TextView})", textValue, pos, len, textView);
			_logger.LogDebug("Update(textValue={TextValue},pos={Pos},len={Len},textView={TextView}): pos → {Pos1}", textValue, pos, len, textView, pos);
			_logger.LogDebug("Update(textValue={TextValue},pos={Pos},len={Len},textView={TextView}): len → {Len1}", textValue, pos, len, textView, len);
			_logger.LogDebug("<<< Exiting Update(textValue={TextValue},pos={Pos},len={Len},textView={TextView})", textValue, pos, len, textView);
			_logger.LogDebug("<<< Exiting OnAfterSnippetsUpdate()");
            return Microsoft.VisualStudio.VSConstants.S_OK;
        }

        /// <summary>Return the CodeWindowManager that created this view filter.</summary>
        public CodeWindowManager CodeWindowManager {
            get { return this.mgr; }
        }

        /// <summary>Return the Source object encapsulating the text buffer.</summary>
        internal ISource Source {
            get { return this.source; }
        }

        /// <summary>Get or set the TextTipData object used for displaying tool tips.</summary>
        public TextTipData TextTipData {
            get {
                if (this.textTipData == null) {
                    this.textTipData = this.CreateTextTipData();
                }
                return this.textTipData;
            }
            set { this.textTipData = value; }
        }

        /// <summary>Return the IVsTextView associated with this filter.</summary>
        public IVsTextView TextView {
            get { return this.textView; }
        }

        public virtual bool IsExpansionUIActive {
            get {
                IVsTextViewEx tve = this.textView as IVsTextViewEx;
                if (tve != null && tve.IsExpansionUIActive() == Microsoft.VisualStudio.VSConstants.S_OK) {
                    return true;
                }
                return false;
            }
        }

        /// <summary>Returns the result of Source.GetWordExtent.</summary>
        public virtual int GetWordExtent(int line, int index, uint flags, TextSpan[] span) {
			_logger.LogDebug(">>> Entering GetWordExtent(line={Line},index={Index},flags={Flags},span={Span})", line, index, flags, span);
            Debug.Assert(line >= 0 && index >= 0);
            if (span == null) NativeHelpers.RaiseComError(NativeMethods.E_INVALIDARG);
            else
                span[0] = new TextSpan();

            span[0].iStartLine = span[0].iEndLine = line;
            span[0].iStartIndex = span[0].iEndIndex = index;

            int start, end;

            if (!this.source.GetWordExtent(line, index, (WORDEXTFLAGS)flags, out start, out end)) {
                return NativeMethods.S_FALSE;
            }

            span[0].iStartIndex = start;
            span[0].iEndIndex = end;
            TextSpanHelper.MakePositive(ref span[0]);
			_logger.LogDebug("<<< Exiting GetWordExtent(line={Line},index={Index},flags={Flags},span={Span})", line, index, flags, span);
            return NativeMethods.S_OK;
        }

        /// <summary>
        /// If Preferences.EnableQuickInfo is true then this method kicks of a parse with the 
        /// reason BackgroundRequestReason.QuickInfo to find information about the current token.  If the
        /// parse finds something (returned via the IntellisenseInfo.GetDataTipText) then it is
        /// displayed using the TextTipData object.  When the asynchronous parse is finished
        /// GetFullDataTipText is called to pop up the tip.
        /// </summary>
        public virtual int GetDataTipText(TextSpan[] aspan, out string textValue) {
			_logger.LogDebug(">>> Entering GetDataTipText(aspan={Aspan})", aspan);
            textValue = null;

			_logger.LogDebug("GetDataTipText(aspan={Aspan}): textValue → {TextValue}", aspan, textValue);
            TextSpan span = aspan[0];

            if (!service.Preferences.EnableQuickInfo) {
                return NativeMethods.E_FAIL;
            }

            if (span.iEndLine == this.quickInfoRequestLine && span.iEndIndex == this.quickInfoRequestCol) {
                if (!gotQuickInfo) {
                    // still parsing on the background thread, so return E_PENDING.
                    return (int)NativeMethods.E_PENDING;
                }

                this.quickInfoRequestLine = -1;
				_logger.LogDebug("GetDataTipText(aspan={Aspan}): quickInfoRequestLine → {QuickInfoRequestLine}", aspan, quickInfoRequestLine);
				_logger.LogDebug("GetDataTipText(aspan={Aspan}): this.quickInfoRequestLine → {Arg1}", aspan, this.quickInfoRequestLine);
                int hr = this.GetFullDataTipText(this.quickInfoText, quickInfoSpan, out textValue);
				_logger.LogDebug("GetDataTipText(aspan={Aspan}): hr → {Hr}", aspan, hr);
                aspan[0] = this.quickInfoSpan;
                if (hr != NativeMethods.S_OK)
                    return hr;
            } else {
                // kick off the background parse to get this information...
                this.quickInfoText = null;
				_logger.LogDebug("GetDataTipText(aspan={Aspan}): this.quickInfoText → {Arg1}", aspan, this.quickInfoText);
                this.gotQuickInfo = false;
                this.quickInfoRequestLine = span.iEndLine;
				_logger.LogDebug("GetDataTipText(aspan={Aspan}): this.gotQuickInfo → {Arg1}", aspan, this.gotQuickInfo);
                this.quickInfoRequestCol = span.iEndIndex;
                this.source.BeginBackgroundRequest(span.iEndLine, span.iEndIndex, new TokenInfo(), BackgroundRequestReason.QuickInfo, this.textView, RequireFreshResults.No, new BackgroundRequestResultHandler(GetDataTipResponse));
			_logger.LogDebug("GetDataTipText(aspan={Aspan}): quickInfoRequestCol → {QuickInfoRequestCol}", aspan, quickInfoRequestCol);
			_logger.LogDebug("GetDataTipText(aspan={Aspan}): this.quickInfoRequestCol → {Arg1}", aspan, this.quickInfoRequestCol);
			_logger.LogDebug("<<< Exiting GetDataTipText(aspan={Aspan})", aspan);
                return (int)NativeMethods.E_PENDING;
            }
            // This return code means that regardless of whether we found any tooltip or not
            // the error associated with a code marker takes precedence (see DocumentTask.cs).
            return (int)TipSuccesses.TIP_S_ONLYIFNOMARKER;
        }


        internal void GetDataTipResponse(BackgroundRequest_DEPRECATED req)
        {
			_logger.LogDebug(">>> Entering GetDataTipResponse(req={Req})", req);
            if (req == null || req.Source == null || req.Source.IsClosed) return;

            if ((req.ResultQuickInfoText != null) && TextSpanHelper.ContainsInclusive(req.ResultQuickInfoSpan, this.quickInfoRequestLine, this.quickInfoRequestCol))
            {
                this.quickInfoText = req.ResultQuickInfoText;
				_logger.LogDebug("GetDataTipResponse(req={Req}): this.quickInfoText → {Arg1}", req, this.quickInfoText);
                this.gotQuickInfo = true;
                this.quickInfoSpan = req.ResultQuickInfoSpan;
				_logger.LogDebug("GetDataTipResponse(req={Req}): this.gotQuickInfo → {Arg1}", req, this.gotQuickInfo);
				_logger.LogDebug("GetDataTipResponse(req={Req}): quickInfoSpan → {QuickInfoSpan}", req, quickInfoSpan);
				_logger.LogDebug("GetDataTipResponse(req={Req}): this.quickInfoSpan → {Arg1}", req, this.quickInfoSpan);

            }
			_logger.LogDebug("<<< Exiting GetDataTipResponse(req={Req})", req);
        }

        public virtual int GetPairExtents(int line, int index, TextSpan[] span) {
			_logger.LogDebug(">>> Entering GetPairExtents(line={Line},index={Index},span={Span})", line, index, span);
            Debug.Assert(line >= 0 && index >= 0);
            // This call from VS does not support returning E_PENDING.
            if (span == null) return NativeMethods.E_INVALIDARG;

            this.source.GetPairExtents(this.textView, line, index, out span[0]);
            TextSpanHelper.MakePositive(ref span[0]);
			_logger.LogDebug("<<< Exiting GetPairExtents(line={Line},index={Index},span={Span})", line, index, span);
            return NativeMethods.S_OK;
        }

        public virtual void OnChangeCaretLine(IVsTextView view, int line, int col) {
		_logger.LogDebug(">>> Entering OnChangeCaretLine(view={View},line={Line},col={Col})", view, line, col);
        }

        public virtual void OnChangeScrollInfo(IVsTextView view, int iBar, int iMinUnit, int iMaxUnits, int iVisibleUnits, int iFirstVisibleUnit) {
		_logger.LogDebug(">>> Entering OnChangeScrollInfo(view={View},iBar={IBar},iMinUnit={IMinUnit},iMaxUnits={IMaxUnits},iVisibleUnits={IVisibleUnits},iFirstVisibleUnit={IFirstVisibleUnit})", view, iBar, iMinUnit, iMaxUnits, iVisibleUnits, iFirstVisibleUnit);
        }

        public virtual void OnKillFocus(IVsTextView view) {
			_logger.LogDebug(">>> Entering OnKillFocus(view={View})", view);
            this.service.OnActiveViewLostFocus(view);
            this.mgr.OnKillFocus(view);
			_logger.LogDebug("<<< Exiting OnKillFocus(view={View})", view);
        }

        public virtual void OnSetBuffer(IVsTextView view, IVsTextLines buffer) {
			_logger.LogDebug(">>> Entering OnSetBuffer(view={View},buffer={Buffer})", view, buffer);
            Debug.Assert(buffer == this.mgr.Source.GetTextLines());
			_logger.LogDebug("<<< Exiting OnSetBuffer(view={View},buffer={Buffer})", view, buffer);
        }

        public virtual void OnSetFocus(IVsTextView view) {
			_logger.LogDebug(">>> Entering OnSetFocus(view={View})", view);
            this.service.OnActiveViewChanged(view);
            if (this.mgr != null) this.mgr.OnSetFocus(view); // is null during shutdown.
			_logger.LogDebug("<<< Exiting OnSetFocus(view={View})", view);
        }

        /// <summary>
        /// Override this method to intercept the IOleCommandTarget::QueryStatus call.
        /// </summary>
        /// <param name="guidCmdGroup"></param>
        /// <param name="nCmdId"></param>
        /// <returns>Usually returns a combination of OLECMDF flags, for example
        /// OLECMDF_ENABLED | OLECMDF_SUPPORTED.  
        /// Return E_FAIL if want to delegate to the next command target.
        /// </returns>
        protected virtual int QueryCommandStatus(ref Guid guidCmdGroup, uint nCmdId)
        {
			_logger.LogDebug(">>> Entering QueryCommandStatus(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId})", guidCmdGroup, nCmdId);
            ExpansionProvider ep = GetExpansionProvider();
            if (ep != null && ep.InTemplateEditingMode)
            {
                int hr = 0;
                if (ep.HandleQueryStatus(ref guidCmdGroup, nCmdId, out hr))
                    return hr;
            }
            if (guidCmdGroup == typeof(VsCommands).GUID)
            {
                VsCommands cmd = (VsCommands)nCmdId;
				_logger.LogDebug("QueryCommandStatus(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId}): cmd → {Cmd}", guidCmdGroup, nCmdId, cmd);

                switch (cmd)
                {
                case VsCommands.GotoDefn:
                case VsCommands.GotoDecl:
                case VsCommands.GotoRef:
                case VsCommands.Goto:
                    return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                }
            }
            else if (guidCmdGroup == typeof(VsCommands2K).GUID)
            {
                VsCommands2K cmd = (VsCommands2K)nCmdId;

                switch (cmd)
                {
                case VsCommands2K.FORMATDOCUMENT:
                    if (this.CanReformat())
                        return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                    break;
                case VsCommands2K.FORMATSELECTION:
                    if (this.CanReformat())
                        return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                    break;

                case VsCommands2K.COMMENT_BLOCK:
                case VsCommands2K.UNCOMMENT_BLOCK:
                    if (this.commentSupported)
                        return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                    break;

                case VsCommands2K.SHOWMEMBERLIST:
                case VsCommands2K.COMPLETEWORD:
                case VsCommands2K.PARAMINFO:
                    return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;

                case VsCommands2K.QUICKINFO:
                    if (this.service.Preferences.EnableQuickInfo)
                    {
                        return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                    }
                    break;

                //                    case VsCommands2K.HANDLEIMEMESSAGE:
                //                        return 0;

                // Let the core editor handle this.  Stop outlining also removes user
                // defined hidden sections so it is handy to keep this enabled.
                //                    case VsCommands2K.OUTLN_STOP_HIDING_ALL: 
                //                        int rc = (int)OLECMDF.OLECMDF_SUPPORTED;
                //                        if (this.source.OutliningEnabled) {
                //                            rc |= (int)OLECMDF.OLECMDF_ENABLED;
                //                        }
                //                        return rc;

                case VsCommands2K.OUTLN_START_AUTOHIDING:
                    if (this.source.OutliningEnabled)
                    {
                        return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
                    }
                    return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;

                case VsCommands2K.OUTLN_STOP_HIDING_ALL: //"stop outlining" on context menu
                    if (this.source.OutliningEnabled)
                    {
                        return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                    }
                    return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
                }
            }
            else if (guidCmdGroup == Microsoft.VisualStudio.VSConstants.VsStd11)
            {
                if (nCmdId == (uint)Microsoft.VisualStudio.VSConstants.VSStd11CmdID.ExecuteSelectionInInteractive)
                {
                    return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                }
                else if (nCmdId == (uint)Microsoft.VisualStudio.VSConstants.VSStd11CmdID.ExecuteLineInInteractive)
                {
                    return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED | (int)OLECMDF.OLECMDF_DEFHIDEONCTXTMENU;
                }
            }
            else if (guidCmdGroup == guidInteractive)
            {
                if (nCmdId == cmdIDDebugSelection)
                {
                    var dbgState = Interactive.Hooks.GetDebuggerState(GetProjectSystemPackage());
					_logger.LogDebug("QueryCommandStatus(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId}): dbgState → {DbgState}", guidCmdGroup, nCmdId, dbgState);

                    if (dbgState == Interactive.FsiDebuggerState.AttachedNotToFSI)
                        return (int)OLECMDF.OLECMDF_INVISIBLE;
                    else
                        return (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED;
                }
            }

			_logger.LogDebug("<<< Exiting QueryCommandStatus(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId})", guidCmdGroup, nCmdId);
            return (int)NativeMethods.E_FAIL; // delegate to next command target.
        }

        /// <summary>
        /// The parameter list of a command is queried by calling Exec with the LOWORD
        /// of nCmdexecopt set to OLECMDEXECOPT_SHOWHELP (instead of the more usual
        /// OLECMDEXECOPT_DODEFAULT), the HIWORD of nCmdexecopt set to
        /// VSCmdOptQueryParameterList, pvaIn set to NULL, and pvaOut pointing to an
        /// empty VARIANT ready to receive the result BSTR.  This should be done only
        /// for commands that are marked with the ALLOWPARAMS flags in the command
        /// table.        
        /// </summary>
        /// <returns>Usually returns 0 if ok, or OLECMDERR_E_NOTSUPPORTED</returns>
        protected virtual int QueryParameterList(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut) {
		_logger.LogDebug(">>> Entering QueryParameterList(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
#if LANGTRACE
            Trace.WriteLine(String.Format("QueryParameterList({0},{1})", guidCmdGroup.ToString(), nCmdId));
#endif
            if (guidCmdGroup == typeof(VsCommands).GUID)
            {
                VsCommands cmd = (VsCommands)nCmdId;
                switch (cmd)
                {
                    case VsCommands.Goto:
                        Marshal.GetNativeVariantForObject("~", pvaOut);  // No clue what this is, just copying from  env\Editor\Pkg\Impl\VsTextViewAdapter_Commands.cs
                        return Microsoft.VisualStudio.VSConstants.S_OK;
                }
            }
			_logger.LogDebug("<<< Exiting QueryParameterList(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        public virtual bool HandlePreExec(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut) {
			_logger.LogDebug(">>> Entering HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
            
            this.wasCompletionActive = this.Source.IsCompletorActive;
			_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): this.wasCompletionActive → {Arg5}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, this.wasCompletionActive);
            this.gotEnterKey = false;

			_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): gotEnterKey → {GotEnterKey}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, gotEnterKey);
			_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): this.gotEnterKey → {Arg5}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, this.gotEnterKey);
            int line;
            int col;
            var hr = textView.GetCaretPos(out line, out col);
			_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): hr → {Hr}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, hr);
            if (NativeMethods.Failed(hr))
                return false;

            if (guidCmdGroup == typeof(VsCommands).GUID) {
                VsCommands cmd = (VsCommands)nCmdId;
			_logger.LogDebug("<<< Exiting HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
				_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): cmd → {Cmd}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, cmd);
#if TRACE_EXEC
                if (cmd != VsCommands.SolutionCfg && cmd != VsCommands.SearchCombo) {
                    Trace.WriteLine(String.Format("ExecCommand: {0}", cmd.ToString()));
                }
#endif

                
                switch (cmd) {
                    case VsCommands.GotoDefn:
                    case VsCommands.GotoDecl:
                    case VsCommands.GotoRef:
                        HandleGoto(cmd, line, col);
                        return true;
                }
            } else if (guidCmdGroup == typeof(VsCommands2K).GUID) {

                VsCommands2K cmd = (VsCommands2K)nCmdId;

                switch (cmd) {
                    case VsCommands2K.FORMATDOCUMENT:
                        this.ReformatDocument();
                        return true;

                    case VsCommands2K.FORMATSELECTION:
                        this.ReformatSelection();
                        return true;

                    case VsCommands2K.COMMENT_BLOCK:
                        this.CommentSelection();
                        return true;

                    case VsCommands2K.UNCOMMENT_BLOCK:
                        this.UncommentSelection();
                        return true;

                    case VsCommands2K.COMPLETEWORD:
                        this.source.Completion(this.textView, this.source.GetTokenInfo(line, col), BackgroundRequestReason.CompleteWord, RequireFreshResults.No);
                        return true;

                    case VsCommands2K.SHOWMEMBERLIST:
                        this.source.Completion(this.textView, this.source.GetTokenInfo(line, col), BackgroundRequestReason.DisplayMemberList, RequireFreshResults.No);
                        return true;

                    case VsCommands2K.PARAMINFO:
                        this.source.MethodTip(this.textView, line, col, this.source.GetTokenInfo(line, col), MethodTipMiscellany_DEPRECATED.ExplicitlyInvokedViaCtrlShiftSpace, RequireFreshResults.No);
                        return true;

                    case VsCommands2K.QUICKINFO: 
                        HandleQuickInfo(line, col);
                        return true;

                    case VsCommands2K.SHOWCONTEXTMENU:
                        this.ShowContextMenu(Microsoft.VisualStudio.Shell.VsMenus.IDM_VS_CTXT_CODEWIN, Microsoft.VisualStudio.Shell.VsMenus.guidSHLMainMenu, null);
                        return true;

                    //                    case VsCommands2K.HANDLEIMEMESSAGE:
                    //                        if (pvaOut != IntPtr.Zero) {
                    //                            Marshal.GetNativeVariantForObject(false, pvaOut); //debug this make sure it's right ...
                    //                        }
                    //                        break;

                    case VsCommands2K.OUTLN_STOP_HIDING_ALL:
                        this.source.OutliningEnabled = false;
                        break;

                    case VsCommands2K.OUTLN_START_AUTOHIDING:
                        this.source.OutliningEnabled = true;
                        break;

                }
            }
            else if (guidCmdGroup == Microsoft.VisualStudio.VSConstants.VsStd11)
            {
                if (nCmdId == (uint) Microsoft.VisualStudio.VSConstants.VSStd11CmdID.ExecuteSelectionInInteractive)
                {
                    Interactive.Hooks.OnMLSend(GetProjectSystemPackage(), Interactive.FsiEditorSendAction.ExecuteSelection, null, null);
                    return true;
                }
                else if (nCmdId == (uint) Microsoft.VisualStudio.VSConstants.VSStd11CmdID.ExecuteLineInInteractive)
                {
                    Interactive.Hooks.OnMLSend(GetProjectSystemPackage(), Interactive.FsiEditorSendAction.ExecuteLine, null, null);
                    return true;
                }
            }
            else if (guidCmdGroup == guidInteractive)
            {
                if (nCmdId == cmdIDDebugSelection)
                {
                    Interactive.Hooks.OnMLSend(GetProjectSystemPackage(), Interactive.FsiEditorSendAction.DebugSelection, null, null);
                    return true;
                }
            }

            return false;
        }

        /// <summary>This method hooks up HandleSmartIndent and Source.OnCommand.  </summary>
        public virtual void HandlePostExec(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut, bool bufferWasChanged) {
		_logger.LogDebug(">>> Entering HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut},bufferWasChanged={BufferWasChanged})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged);

            if (guidCmdGroup == typeof(VsCommands2K).GUID) {
                Microsoft.VisualStudio.VSConstants.VSStd2KCmdID cmd = (VsCommands2K)nCmdId;
				_logger.LogDebug("HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut},bufferWasChanged={BufferWasChanged}): cmd → {Cmd}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged, cmd);
                char ch = '\0';
				_logger.LogDebug("HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut},bufferWasChanged={BufferWasChanged}): ch → {Ch}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged, ch);
                if (cmd == VsCommands2K.TYPECHAR && pvaIn != IntPtr.Zero) {
                    Variant v = Variant.ToVariant(pvaIn);
					_logger.LogDebug("HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut},bufferWasChanged={BufferWasChanged}): v → {V}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged, v);
		_logger.LogDebug("<<< Exiting HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut},bufferWasChanged={BufferWasChanged})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged);
                    ch = v.ToChar();

#if TRACE_EXEC
                    Trace.WriteLine(String.Format("ExecCommand: {0}, '{1}', {2}", cmd.ToString(), ch.ToString(), (int)ch));
#endif
                }

                switch (cmd) {
                    case Microsoft.VisualStudio.VSConstants.VSStd2KCmdID.RETURN:
                        gotEnterKey = true;
						_logger.LogDebug("HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut},bufferWasChanged={BufferWasChanged}): gotEnterKey → {GotEnterKey}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged, gotEnterKey);
                        // Handle smart-indentation after core text editor has
                        // actually performed the newline operation.
                        if (bufferWasChanged && !this.wasCompletionActive && this.service.Preferences.IndentStyle == IndentingStyle.Smart) {
                            if (HandleSmartIndent())
                                break;
                        }
                        break;

                    case VsCommands2K.TYPECHAR:
                    case VsCommands2K.BACKSPACE:
                    case VsCommands2K.TAB:
                    case VsCommands2K.BACKTAB:
                    case VsCommands2K.DELETE:
                        // check general trigger characters for intellisense
                        if (bufferWasChanged) {
                        this.source.OnCommand(this.textView, cmd, ch);
                        }
                        break;
                    // these commands are important for parameter info and parentheses matching
                    case VsCommands2K.LEFT:
                    case VsCommands2K.LEFT_EXT:
                    case VsCommands2K.RIGHT:
                    case VsCommands2K.RIGHT_EXT:
                    case VsCommands2K.WORDNEXT:
                    case VsCommands2K.WORDNEXT_EXT:
                    case VsCommands2K.WORDPREV:
                    case VsCommands2K.WORDPREV_EXT:
                    // handle keys that change the location as well to make sure that parameter info disappears
                    case VsCommands2K.UP:
                    case VsCommands2K.UP_EXT:
                    case VsCommands2K.DOWN:
                    case VsCommands2K.DOWN_EXT:
                    case VsCommands2K.HOME:
                    case VsCommands2K.HOME_EXT:
                    case VsCommands2K.END:
                    case VsCommands2K.END_EXT:
                        // check general trigger characters for intellisense
                        this.source.OnCommand(this.textView, cmd, ch);
                        break;
                    case VsCommands2K.OUTLN_STOP_HIDING_ALL:
                        this.source.DisableOutlining();
                        break;
                    case VsCommands2K.OUTLN_START_AUTOHIDING:
                        // subtle way of calling this.source.OnUntypedParseInfoUpdate(..);
                        this.source.RecordChangeToView();
                        break;
                    case VsCommands2K.OUTLN_TOGGLE_ALL:
                        this.source.ToggleRegions();
                        break;
                }
            }
            return;
        }

        [DllImport("oleaut32")]
        static extern void VariantInit(IntPtr pObject);
        [DllImport("oleaut32", PreserveSig = false)]
        static extern void VariantClear(IntPtr pObject);

        /// <summary>
        /// Override this method to intercept the IOleCommandTarget::Exec call.
        /// </summary>
        /// <returns>Usually returns 0 if ok, or OLECMDERR_E_NOTSUPPORTED</returns>
        protected virtual int ExecCommand(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut) {
		_logger.LogDebug(">>> Entering ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);

            this.autoCompleted = false;
			_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): this.autoCompleted → {Arg5}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, this.autoCompleted);
            int rc = 0;
			_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): rc → {Rc}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, rc);
            if (this.IsExpansionUIActive) {
                // Pass it along to the expansion UI picker.
                return this.InnerExec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
            }

            ExpansionProvider ep = GetExpansionProvider();
			_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): ep → {Ep}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, ep);
            if (ep != null && ep.InTemplateEditingMode ) {
                if (ep.HandlePreExec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut))
                    return rc;
            }

            if (!HandlePreExec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut) &&
                this.nextTarget != null) {

                // Pass it along the chain.
                int count = this.source.ChangeCount;
				_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): count → {Count}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, count);
                rc = this.InnerExec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
                if (!Microsoft.VisualStudio.ErrorHandler.Succeeded(rc))
                    return rc;

                bool bufferWasChanged = count != source.ChangeCount;

                if (this.autoCompleted) {
                    this.autoCompleted = false;
                    // See if completion set just completed, so we can do auto-completion synchronously.
                    CompletionSet cset = this.source.CompletionSet;
                    if (cset != null) {
                        if (this.autoCompletedNothing &&
                            this.wasCompletionActive && guidCmdGroup == typeof(VsCommands2K).GUID &&
                            nCmdId == (uint)VsCommands2K.RETURN) {
                            // This happens if the user typed ENTER while the CompletionSet was active,
                            // but selected nothing from the list.  In this case the ENTER key was gobbled up
                            // by the CompletionSet, and we want the ENTER key inserted into the buffer instead.
                            this.wasCompletionActive = false;
							_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): this.wasCompletionActive → {Arg5}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, this.wasCompletionActive);
                            this.InnerExec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
                        }
                    }
                    if (this.autoCompleteTypeChar) {
                        // Auto-complete typed a different char so we skip HandlePostExec in this case.
                        return rc;
                    }
                }

                if (ep != null && ep.InTemplateEditingMode ) {
                    if (ep.HandlePostExec(ref guidCmdGroup, nCmdId, nCmdexecopt, gotEnterKey, pvaIn, pvaOut))
                        return rc;
                }
                HandlePostExec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, bufferWasChanged);
            }
			_logger.LogDebug("<<< Exiting ExecCommand(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
            return rc;
        }

        protected virtual int InnerExec(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut) {
			_logger.LogDebug(">>> Entering InnerExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
			_logger.LogDebug("<<< Exiting InnerExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
            return this.nextTarget.Exec(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
        }

        public virtual void OnAutoComplete() {
			_logger.LogDebug(">>> Entering OnAutoComplete()");
            this.autoCompletedNothing = false;
            this.autoCompleteTypeChar = false;
			_logger.LogDebug("OnAutoComplete(): this.autoCompletedNothing → {Arg0}", this.autoCompletedNothing);
			_logger.LogDebug("OnAutoComplete(): this.autoCompleteTypeChar → {Arg0}", this.autoCompleteTypeChar);
            CompletionSet cset = this.source.CompletionSet;
            if (cset != null) {
                char ch = cset.OnAutoComplete();
				_logger.LogDebug("OnAutoComplete(): ch → {Ch}", ch);
                if (ch != '\0') {
                    this.autoCompleteTypeChar = true;
                    bool wca = this.wasCompletionActive;
                    TypeChar(ch);
                    this.wasCompletionActive = wca;
                } else {
                    this.autoCompletedNothing = string.IsNullOrEmpty(cset.OnCommitText);
                }
            }
            // This must be placed after the above TypeChar because TypeChar re-enters
            // ExecCommand and we do not want to do the autoCompleted block until after
            // this method returns.
            this.autoCompleted = true;
			_logger.LogDebug("OnAutoComplete(): this.autoCompleted → {Arg0}", this.autoCompleted);
			_logger.LogDebug("<<< Exiting OnAutoComplete()");
        }

        // Executes a VsCommands2K.TYPECHAR command on the current command chain.
        public int TypeChar(char ch) {
		_logger.LogDebug(">>> Entering TypeChar(ch={Ch})", ch);

            if (this.pvaChar == IntPtr.Zero) {
                this.pvaChar = Marshal.AllocCoTaskMem(SizeOfVariant);
				_logger.LogDebug("TypeChar(ch={Ch}): pvaChar → {PvaChar}", ch, pvaChar);
            }
            if (pvaChar == IntPtr.Zero)
                return NativeMethods.E_OUTOFMEMORY;

            VariantInit(pvaChar);
            Marshal.GetNativeVariantForObject(ch, pvaChar);
            int rc = 0;
			_logger.LogDebug("TypeChar(ch={Ch}): rc → {Rc}", ch, rc);
            try {
				Guid cmdGroup = typeof(VsCommands2K).GUID;
				_logger.LogDebug("TypeChar(ch={Ch}): cmdGroup → {CmdGroup}", ch, cmdGroup);
                rc = ExecCommand(ref cmdGroup, (uint)VsCommands2K.TYPECHAR, 0, pvaChar, IntPtr.Zero);
            } finally {
                VariantClear(pvaChar);
            }
			_logger.LogDebug("<<< Exiting TypeChar(ch={Ch})", ch);
            return rc;
        }

        /// Override this method if you want to support smart indenting.
        /// This will only be called if Preferences.Indenting == IndentingStyle.Smart which is
        /// only available if you set your language service registry key ShowSmartIndent to 1.
        public virtual bool HandleSmartIndent() {
			_logger.LogDebug(">>> Entering HandleSmartIndent()");
			_logger.LogDebug("<<< Exiting HandleSmartIndent()");
            return false;
        }

        /// <internalonly/>
        int IOleCommandTarget.QueryStatus(ref Guid guidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText) {
            for (uint i = 0; i < cCmds; i++) {
                int rc = QueryCommandStatus(ref guidCmdGroup, (uint)prgCmds[i].cmdID);

                if (rc == NativeMethods.E_FAIL) {
                    if (nextTarget != null) {
                        try {
                            return this.nextTarget.QueryStatus(ref guidCmdGroup, cCmds, prgCmds, pCmdText);
                        } catch (Exception) {
                            // We are going to return the failed return code below
                        }
                    }

                    return rc;
                }

                prgCmds[i].cmdf = (uint)rc;
            }

            return NativeMethods.S_OK;
        }

        /// <internalonly/>
        int IOleCommandTarget.Exec(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut) {

            ushort lo = (ushort)(nCmdexecopt & (uint)0xffff);
            ushort hi = (ushort)(nCmdexecopt >> 16);
            switch (lo) {
                case (ushort)OLECMDEXECOPT.OLECMDEXECOPT_SHOWHELP:
                    if ((nCmdexecopt >> 16) == Microsoft.VisualStudio.Shell.VsMenus.VSCmdOptQueryParameterList) {
                        return QueryParameterList(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
                    }
                    break;
                default:
                    // On every command, update the tip window if it's active.
                    if (this.textTipData != null && this.textTipData.IsActive())
                        textTipData.CheckCaretPosition(this.textView);

                    int rc = 0;
                    try {
                        rc = ExecCommand(ref guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
                    } catch (COMException e) {
                        int hr = e.ErrorCode;
                        // We silently fail on the following errors because the user has
                        // most likely already been prompted with things like source control checkout
                        // dialogs and so forth.
                        if (hr != (int)TextBufferErrors.BUFFER_E_LOCKED &&
                            hr != (int)TextBufferErrors.BUFFER_E_READONLY &&
                            hr != (int)TextBufferErrors.BUFFER_E_READONLY_REGION &&
                            hr != (int)TextBufferErrors.BUFFER_E_SCC_READONLY) {
                            throw;
                        }
                    }

                    return rc;
            }
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>This method is called to handle the VsCommands2K.QUICKINFO command.</summary>
        public virtual void HandleQuickInfo(int line, int col) {
			_logger.LogDebug(">>> Entering HandleQuickInfo(line={Line},col={Col})", line, col);
            // Get the tip text at that location. 
            this.source.BeginBackgroundRequest(line, col, new TokenInfo(), BackgroundRequestReason.QuickInfo, this.textView, RequireFreshResults.No, 
                new BackgroundRequestResultHandler(HandleQuickInfoResponse));
				_logger.LogDebug("<<< Exiting HandleQuickInfo(line={Line},col={Col})", line, col);
        }

        void HandleQuickInfoResponse(BackgroundRequest_DEPRECATED req){
            if (req == null || req.Source == null || req.Source.IsClosed) return;

            int line;
            int col;
            // Get the caret position
            NativeMethods.ThrowOnFailure(this.textView.GetCaretPos(out line, out col));

            string text = null;
            if (req.ResultIntellisenseInfo != null) {
                text = req.ResultQuickInfoText;
                if (text == null || !TextSpanHelper.ContainsInclusive(req.ResultQuickInfoSpan, line, col))
                {
                    return; // caret has moved.
                }
            } else {
                return;
            }

            string fullText;
            TextSpan ts = new TextSpan();
            ts.iStartLine = ts.iEndLine = line;
            ts.iStartIndex = ts.iEndIndex = col;
            NativeMethods.ThrowOnFailure(GetFullDataTipText(text, ts, out fullText));

            if (String.IsNullOrEmpty(fullText)) {
                return;
            }

            int iPos, iSpace, iLength;

            // Calculate the stream position
            NativeMethods.ThrowOnFailure(textView.GetNearestPosition(ts.iStartLine, ts.iStartIndex, out iPos, out iSpace));
            iLength = 0;

            // Tear down the method tip window if it's there
            this.source.DismissCompletor();

            // Update the text tip window
            TextTipData textTipData = this.TextTipData;

            textTipData.Update(fullText, iPos, iLength, this.textView);
        }

        /// <summary>This method checks to see if the IVsDebugger is running, and if so, 
        /// calls it to get additional information about the current token and returns a combined result.
        /// You can return an HRESULT here like TipSuccesses2.TIP_S_NODEFAULTTIP.</summary>
        public virtual int GetFullDataTipText(string textValue, TextSpan ts, out string fullTipText) {
			_logger.LogDebug(">>> Entering GetFullDataTipText(textValue={TextValue},ts={Ts})", textValue, ts);
            IVsTextLines textLines;
            fullTipText = textValue;

			_logger.LogDebug("GetFullDataTipText(textValue={TextValue},ts={Ts}): fullTipText → {FullTipText}", textValue, ts, fullTipText);
            NativeMethods.ThrowOnFailure(this.textView.GetBuffer(out textLines));

            // Now, check if the debugger is running and has anything to offer
            try {
                Microsoft.VisualStudio.Shell.Interop.IVsDebugger debugger = this.service.GetIVsDebugger();
				_logger.LogDebug("GetFullDataTipText(textValue={TextValue},ts={Ts}): debugger → {Debugger}", textValue, ts, debugger);
                if (debugger != null && this.mgr.LanguageService.IsDebugging) {
                    TextSpan[] tsdeb = new TextSpan[1] { new TextSpan() };
                    if (!TextSpanHelper.IsEmpty(ts)) {
                        // While debugging we always want to evaluate the expression user is hovering over
                        // TODO: This is failing, but it's not critical. We will enter into the if block
                        // below and return false.
                        if (NativeMethods.Failed(textView.GetWordExtent(ts.iStartLine, ts.iStartIndex, (uint)WORDEXTFLAGS.WORDEXT_FINDEXPRESSION, tsdeb))) {
                            textView.GetWordExtent(ts.iStartLine, ts.iStartIndex, (uint)WORDEXTFLAGS.WORDEXT_FINDTOKEN, tsdeb);
                        }
                        // If it failed to find something, then it means their is no expression so return S_FALSE
                        if (TextSpanHelper.IsEmpty(tsdeb[0])) {
                            return NativeMethods.S_FALSE;
                        }
                    }
                    string debugTextTip = null;

                    var expressionIsland = this.source.GetExpressionAtPosition(ts.iStartLine, ts.iStartIndex);
					_logger.LogDebug("GetFullDataTipText(textValue={TextValue},ts={Ts}): expressionIsland → {ExpressionIsland}", textValue, ts, expressionIsland);
                    int hr = debugger.GetDataTipValue(textLines, tsdeb, expressionIsland, out debugTextTip);
					_logger.LogDebug("GetFullDataTipText(textValue={TextValue},ts={Ts}): hr → {Hr}", textValue, ts, hr);

                    fullTipText = debugTextTip;
                    if (hr == (int)TipSuccesses2.TIP_S_NODEFAULTTIP) {
                        return hr;
                    }
                    if (!string.IsNullOrEmpty(debugTextTip) && debugTextTip != textValue) {
                        // The debugger in this case returns "=value [type]" which we can
                        // append to the variable name so we get "x=value[type]" as the full tip.
                        int i = debugTextTip.IndexOf('=');
                        if (i >= 0) {
                            string spacer = (i < debugTextTip.Length - 1 && debugTextTip[i + 1] == ' ') ? " " : "";
                            fullTipText = textValue + spacer + debugTextTip.Substring(i);
                        }
                    }
			_logger.LogError("Exception in GetFullDataTipText(textValue={TextValue},ts={Ts}): {Arg2}", textValue, ts, COMException.getMessage());
			_logger.LogDebug("<<< Exiting GetFullDataTipText(textValue={TextValue},ts={Ts})", textValue, ts);
                }
#if LANGTRACE
            } catch (COMException e) {
                Trace.WriteLine("COMException: GetDataTipValue, errorcode=" + e.ErrorCode);
#else
            } catch (COMException) {
#endif
            }
            if (string.IsNullOrEmpty(fullTipText)) {
                fullTipText = textValue;
            }
            return NativeMethods.S_OK;

        }

        /// <summary>Creates the TextTipData object and returns it</summary>
        public virtual TextTipData CreateTextTipData() {
			_logger.LogDebug(">>> Entering CreateTextTipData()");
            // create it 
			_logger.LogDebug(">>> Entering TextTipData(site={Site})", site);
			_logger.LogDebug("<<< Exiting CreateTextTipData()");
			_logger.LogDebug("<<< Exiting TextTipData(site={Site})", site);
            return new TextTipData(this.service.Site);

        }

        /// <summary>Handles VsCommands.GotoDefn, VsCommands.GotoDecl and VsCommands.GotoRef by
        /// calling OnSyncGoto on the Source object and opening the text editor on the resulting
        /// URL, then scrolling to the resulting span.</summary>
        public virtual void HandleGoto(VsCommands cmd, int line, int col) {
		_logger.LogDebug(">>> Entering HandleGoto(cmd={Cmd},line={Line},col={Col})", cmd, line, col);

            // Get the tip text at that location. 
            this.gotoCmd = cmd;
			_logger.LogDebug("HandleGoto(cmd={Cmd},line={Line},col={Col}): gotoCmd → {GotoCmd}", cmd, line, col, gotoCmd);
            this.source.BeginBackgroundRequest(line, col, new TokenInfo(), BackgroundRequestReason.Goto, this.textView, RequireFreshResults.No, 
                new BackgroundRequestResultHandler(HandleGotoResponse));
				_logger.LogDebug("HandleGoto(cmd={Cmd},line={Line},col={Col}): this.gotoCmd → {Arg3}", cmd, line, col, this.gotoCmd);
				_logger.LogDebug("<<< Exiting HandleGoto(cmd={Cmd},line={Line},col={Col})", cmd, line, col);
        }

        void HandleGotoResponse(BackgroundRequest_DEPRECATED req) {
            if (req == null || req.Source == null || req.Source.IsClosed) return;

            // Make sure caret hasn't moved since we kicked this off.
            TextSpan[] aSpan = new TextSpan[1];
            int line, col;
            NativeMethods.ThrowOnFailure(this.textView.GetCaretPos(out line, out col));
            if (req.Line != line || req.Col != col)
                return; // caret has moved.

            string url = null;
            TextSpan span;
            IntellisenseInfo_DEPRECATED scope = req.ResultIntellisenseInfo;
            if (scope != null && gotoCmd == Microsoft.VisualStudio.VSConstants.VSStd97CmdID.GotoDefn)
            {
                var gotoResult = scope.Goto(textView, line, col);
                if (!gotoResult.Success)
                {
                    ShowErrorMessageBox(gotoResult.ErrorDescription);
                    return;
                }
                url = gotoResult.Url;
                span = gotoResult.Span;
            } else {
                return;
            }
            if (url == null || url.Trim().Length == 0) { // nothing to show
                return;
            }

            // Open the referenced document, and scroll to the given location.
            IVsUIHierarchy hierarchy;
            uint itemID;
            IVsWindowFrame frame;
            IVsTextView view;

            VsShell.OpenDocument(this.service.Site, url, NativeMethods.LOGVIEWID_Code, out hierarchy, out itemID, out frame, out view);
            if (view != null) {
                TextSpanHelper.MakePositive(ref span);
                NativeMethods.ThrowOnFailure(view.SendExplicitFocus());
                NativeMethods.ThrowOnFailure(view.EnsureSpanVisible(span));
                NativeMethods.ThrowOnFailure(view.SetSelection(span.iStartLine, span.iStartIndex, span.iEndLine, span.iEndIndex));
            }
        }

        private void ShowErrorMessageBox(string message)
        {
			_logger.LogDebug(">>> Entering ShowErrorMessageBox(message={Message})", message);
            var uiManager = this.service.Site.GetService(typeof(SOleComponentUIManager)) as IOleComponentUIManager;

			_logger.LogDebug("ShowErrorMessageBox(message={Message}): uiManager → {UiManager}", message, uiManager);
            if (uiManager == null)
                NativeHelpers.RaiseComError(NativeMethods.E_FAIL);

            int dialogResult;
            var clsidNull = Guid.Empty;

            var hr = uiManager.ShowMessage(
                (uint)OLEROLE.OLEROLE_MAINCOMPONENT,
                ref clsidNull,
                null,
                message,
                null,
                0,
                OLEMSGBUTTON.OLEMSGBUTTON_OK,
                OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST,
                OLEMSGICON.OLEMSGICON_CRITICAL,
                0,
                out dialogResult);

            NativeMethods.ThrowOnFailure(hr);
			_logger.LogDebug("<<< Exiting ShowErrorMessageBox(message={Message})", message);
        }

        public virtual ExpansionProvider GetExpansionProvider() {
			_logger.LogDebug(">>> Entering GetExpansionProvider()");
			_logger.LogDebug("<<< Exiting GetExpansionProvider()");
            return this.source.GetExpansionProvider();
        }

        public virtual void ShowContextMenu(int menuId, Guid groupGuid, IOleCommandTarget target) {
			_logger.LogDebug(">>> Entering ShowContextMenu(menuId={MenuId},groupGuid={GroupGuid},target={Target})", menuId, groupGuid, target);
            IVsUIShell uiShell = this.service.GetService(typeof(SVsUIShell)) as IVsUIShell;
            if (uiShell != null && !this.service.IsMacroRecordingOn()) { // disable context menu while recording macros.
				_logger.LogDebug("ShowContextMenu(menuId={MenuId},groupGuid={GroupGuid},target={Target}): uiShell → {UiShell}", menuId, groupGuid, target, uiShell);
                System.Drawing.Point pt = System.Windows.Forms.Cursor.Position;
                POINTS[] pnts = new POINTS[1];
                pnts[0].x = (short)pt.X;
                pnts[0].y = (short)pt.Y;
                int hr = uiShell.ShowContextMenu(0, ref groupGuid, menuId, pnts, target);
				_logger.LogDebug("ShowContextMenu(menuId={MenuId},groupGuid={GroupGuid},target={Target}): hr → {Hr}", menuId, groupGuid, target, hr);
                if (!NativeMethods.Succeeded(hr)) {
                    Debug.Assert(false, "uiShell.ShowContextMenu returned " + hr);
                }
            }
            uiShell = null;
			_logger.LogDebug("<<< Exiting ShowContextMenu(menuId={MenuId},groupGuid={GroupGuid},target={Target})", menuId, groupGuid, target);
        }

        // Special View filter command handling.
        public virtual void CommentSelection() {
			_logger.LogDebug(">>> Entering CommentSelection()");
            if (this.service == null) return;

            TextSpan span = GetSelection();
			_logger.LogDebug("CommentSelection(): span → {Span}", span);
            span = this.source.CommentSpan(span);

            NativeMethods.ThrowOnFailure(this.textView.SetSelection(span.iStartLine, span.iStartIndex, span.iEndLine, span.iEndIndex));
			_logger.LogDebug("<<< Exiting CommentSelection()");
        }

        /// <summary>Returns the current selection, adjusted to become a positive text span</summary>
        public TextSpan GetSelection() {
			_logger.LogDebug(">>> Entering GetSelection()");
            //get text range
            TextSpan[] aspan = new TextSpan[1];
            NativeMethods.ThrowOnFailure(this.textView.GetSelectionSpan(aspan));
            if (!TextSpanHelper.IsPositive(aspan[0])) {
                TextSpanHelper.MakePositive(ref aspan[0]);
            }
			_logger.LogDebug("<<< Exiting GetSelection()");
            return aspan[0];
        }

        public virtual void UncommentSelection() {
			_logger.LogDebug(">>> Entering UncommentSelection()");
            //get text range
            TextSpan span = GetSelection();
			_logger.LogDebug("UncommentSelection(): span → {Span}", span);
            
            span = this.source.UncommentSpan(span);

			_logger.LogDebug("<<< Exiting UncommentSelection()");
            NativeMethods.ThrowOnFailure(textView.SetSelection(span.iStartLine, span.iStartIndex, span.iEndLine, span.iEndIndex));

        }

        public virtual void ReformatDocument() {
			_logger.LogDebug(">>> Entering ReformatDocument()");
            if (this.CanReformat()) {
                Debug.Assert(this.source != null);
                if (this.source != null) {
                    TextSpan span = this.source.GetDocumentSpan();
					_logger.LogDebug("ReformatDocument(): span → {Span}", span);
                    using (EditArray mgr = new EditArray(this.source, this.TextView, true, SR.GetString(SR.FormatSpan))) {
                        this.source.ReformatSpan(mgr, span);
                        mgr.ApplyEdits();
                    }
                }
            }
			_logger.LogDebug("<<< Exiting ReformatDocument()");
        }

        public virtual void ReformatSelection() {
			_logger.LogDebug(">>> Entering ReformatSelection()");
            if (this.CanReformat()) {
                Debug.Assert(this.source != null);
                if (this.source != null) {
                    TextSpan ts = GetSelection();
					_logger.LogDebug("ReformatSelection(): ts → {Ts}", ts);
                    if (TextSpanHelper.IsEmpty(ts)) {
                        // format just this current line.
                        ts.iStartIndex = 0;
						_logger.LogDebug("ReformatSelection(): ts.iStartIndex → {Arg0}", ts.iStartIndex);
						_logger.LogDebug("ReformatSelection(): ts.iEndLine → {Arg0}", ts.iEndLine);
                        ts.iEndLine = ts.iStartLine;
                        ts.iEndIndex = this.source.GetLineLength(ts.iStartLine);
                    }
                    using (EditArray mgr = new EditArray(this.source, this.TextView, true, SR.GetString(SR.FormatSpan))) {
                        this.source.ReformatSpan(mgr, ts);
                        mgr.ApplyEdits();
                    }
                }
            }
			_logger.LogDebug("<<< Exiting ReformatSelection()");
        }

        /// <summary>This method returns true if the FormatDocument and FormatSelection commands
        /// are to be enabled.  Default returns false if debugging, otherwise it returns
        /// the result for Preferences.EnableFormatSelection.</summary>
        public virtual bool CanReformat() {
			_logger.LogDebug(">>> Entering CanReformat()");
            if (this.service == null) return false;
            if (this.service.IsDebugging) return false;
			_logger.LogDebug("<<< Exiting CanReformat()");
            return this.service.Preferences.EnableFormatSelection;
        }
    }

    /// <summary>This class provides a default implementation of IVsTextTipData for
    /// use in the IVsTextTipWindow for displaying tool tips.</summary>
    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public class TextTipData : IVsTextTipData {
        IVsTextTipWindow textTipWindow;
        int pos;
        int len;
        string text;
        bool isWindowUp;

        internal TextTipData(IServiceProvider site) {
            if (site == null)
                throw new System.ArgumentNullException("site");

            //this.textView = view;
            // Create our method tip window (through the local registry)
            Type t = typeof(IVsTextTipWindow);
            Guid riid = t.GUID;

            Guid clsid = typeof(VsTextTipWindowClass).GUID;
            Microsoft.VisualStudio.Shell.Package pkg = (Microsoft.VisualStudio.Shell.Package)site.GetService(typeof(Microsoft.VisualStudio.Shell.Package));
            if (pkg == null) {
                throw new NullReferenceException(typeof(Microsoft.VisualStudio.Shell.Package).FullName);
            }
            this.textTipWindow = (IVsTextTipWindow)pkg.CreateInstance(ref clsid, ref riid, t);
            if (this.textTipWindow == null)
                NativeHelpers.RaiseComError(NativeMethods.E_FAIL);
            else
                NativeMethods.ThrowOnFailure(textTipWindow.SetTextTipData(this));
        }

        public void Close(IVsTextView textView) {
			_logger.LogDebug(">>> Entering Close(textView={TextView})", textView);
            if (this.textTipWindow != null) {
                if (this.isWindowUp)
                    NativeMethods.ThrowOnFailure(textView.UpdateTipWindow(this.textTipWindow, (uint)TipWindowFlags.UTW_DISMISS));

                this.textTipWindow = null;
				_logger.LogDebug("Close(textView={TextView}): textTipWindow → {TextTipWindow}", textView, textTipWindow);
				_logger.LogDebug("Close(textView={TextView}): this.textTipWindow → {Arg1}", textView, this.textTipWindow);
            }
			_logger.LogDebug("<<< Exiting Close(textView={TextView})", textView);
        }

        public bool IsActive() { return this.isWindowUp; }

        public void Update(string textValue, int pos, int len, IVsTextView textView) {
            if (textView == null) return;

            this.pos = pos;
            this.len = len;
            this.text = textValue;
            if (textValue == null || textValue.Length == 0)
                NativeHelpers.RaiseComError(NativeMethods.E_FAIL);

            int hr = textView.UpdateTipWindow(textTipWindow, (uint)TipWindowFlags.UTW_CONTEXTCHANGED | (uint)TipWindowFlags.UTW_CONTENTCHANGED);
            Debug.Assert(NativeMethods.Succeeded(hr), "UpdateTipWindow");
            this.isWindowUp = true;
        }

        public void CheckCaretPosition(IVsTextView textView)
        {
			_logger.LogDebug(">>> Entering CheckCaretPosition(textView={TextView})", textView);
            if (textView == null) return;

            int line, col, pos, space;

            var hr = textView.GetCaretPos(out line, out col);
			_logger.LogDebug("CheckCaretPosition(textView={TextView}): hr → {Hr}", textView, hr);
            if (NativeMethods.Failed(hr))
                return;

            NativeMethods.ThrowOnFailure(textView.GetNearestPosition(line, col, out pos, out space));
            if (pos < this.pos || pos > this.pos + this.len)
            {
                NativeMethods.ThrowOnFailure(textView.UpdateTipWindow(this.textTipWindow, (uint)TipWindowFlags.UTW_DISMISS));
            }
			_logger.LogDebug("<<< Exiting CheckCaretPosition(textView={TextView})", textView);
        }

        ////////////////////////////////////////////////////////////////////////////////
        public virtual int GetTipText(string[] pbstrText, out int pfFontData) {
			_logger.LogDebug(">>> Entering GetTipText(pbstrText={PbstrText})", pbstrText);
            pfFontData = 0; // TODO: Do whatever formatting we might want...
            if (pbstrText == null || pbstrText.Length == 0)
                return NativeMethods.E_INVALIDARG;

            pfFontData = 0; // TODO: Do whatever formatting we might want...
            pbstrText[0] = this.text;
			_logger.LogDebug("<<< Exiting GetTipText(pbstrText={PbstrText})", pbstrText);
            return NativeMethods.S_OK;
        }

        public virtual int GetTipFontInfo(int iChars, uint[] pdwFontInfo) {
			_logger.LogDebug(">>> Entering GetTipFontInfo(iChars={IChars},pdwFontInfo={PdwFontInfo})", iChars, pdwFontInfo);
			_logger.LogDebug("<<< Exiting GetTipFontInfo(iChars={IChars},pdwFontInfo={PdwFontInfo})", iChars, pdwFontInfo);
            return NativeMethods.E_NOTIMPL;
        }

        public virtual int GetContextStream(out int piPos, out int piLen) {
			_logger.LogDebug(">>> Entering GetContextStream()");
            piPos = this.pos;
            piLen = this.len;
			_logger.LogDebug("GetContextStream(): piLen → {PiLen}", piLen);
			_logger.LogDebug("GetContextStream(): piPos → {PiPos}", piPos);
			_logger.LogDebug("<<< Exiting GetContextStream()");
            return NativeMethods.S_OK;
        }

        public virtual void OnDismiss() {
			_logger.LogDebug(">>> Entering OnDismiss()");
            this.isWindowUp = false;
			_logger.LogDebug("OnDismiss(): this.isWindowUp → {Arg0}", this.isWindowUp);
			_logger.LogDebug("<<< Exiting OnDismiss()");
        }

        public virtual void UpdateView() {
		_logger.LogDebug(">>> Entering UpdateView()");
        }
    }
}
