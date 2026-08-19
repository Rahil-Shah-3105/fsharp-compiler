// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using System.Runtime.InteropServices;
using System.Collections;
using System.IO;
using Microsoft.Win32;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using System.Diagnostics;
using System.Xml;
using System.Text;
using VsCommands = Microsoft.VisualStudio.VSConstants.VSStd97CmdID;
using VsCommands2K = Microsoft.VisualStudio.VSConstants.VSStd2KCmdID;
using Microsoft.VisualStudio.FSharp.LanguageService.Resources;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService {

    internal class DefaultFieldValue {
        private string field;
        private string value;

        internal DefaultFieldValue(string field, string value) {
			_logger.LogDebug(">>> Entering DefaultFieldValue(field={Field},value={Value})", field, value);
            this.field = field;
            this.value = value;
			_logger.LogDebug("DefaultFieldValue(field={Field},value={Value}): this.field → {Arg2}", field, value, this.field);
			_logger.LogDebug("DefaultFieldValue(field={Field},value={Value}): value → {Value1}", field, value, value);
			_logger.LogDebug("<<< Exiting DefaultFieldValue(field={Field},value={Value})", field, value);
        }

        internal string Field {
            get { return this.field; }
        }

        internal string Value {
            get { return this.value; }
        }
    }

    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public class ExpansionProvider : IDisposable, IVsExpansionClient {
		private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        IVsTextView view;
        ISource source;
        IVsExpansion vsExpansion;
        IVsExpansionSession expansionSession;
        bool expansionActive;
        bool expansionPrepared;
        bool completorActiveDuringPreExec;
        ArrayList fieldDefaults; // CDefaultFieldValues
        string titleToInsert;
        string pathToInsert;

        internal ExpansionProvider(ISource src) {
			_logger.LogDebug(">>> Entering ExpansionProvider(src={Src})", src);
            if (src == null){
				_logger.LogWarning("Throwing ArgumentNullException from ExpansionProvider(src={Src})", src);
                throw new ArgumentNullException("src");
            }
            this.fieldDefaults = new ArrayList();
			_logger.LogDebug("ExpansionProvider(src={Src}): fieldDefaults → {FieldDefaults}", src, fieldDefaults);
            if (src == null)
                throw new System.ArgumentNullException();

            this.source = src;
			_logger.LogDebug("ExpansionProvider(src={Src}): source → {Source}", src, source);
			_logger.LogDebug("ExpansionProvider(src={Src}): this.source → {Arg1}", src, this.source);
            this.vsExpansion = null; // do we need a Close() method here?

			_logger.LogDebug("ExpansionProvider(src={Src}): vsExpansion → {VsExpansion}", src, vsExpansion);
            // QI for IVsExpansion
            IVsTextLines buffer = src.GetTextLines();
			_logger.LogDebug("ExpansionProvider(src={Src}): buffer → {Buffer}", src, buffer);
            this.vsExpansion = (IVsExpansion)buffer;
            if (this.vsExpansion == null) {
                throw new ArgumentNullException("(IVsExpansion)src.GetTextLines()");
            }
        }

        ~ExpansionProvider() {
#if LANGTRACE
            Trace.WriteLine("~ExpansionProvider");
#endif
        }

        public virtual void Dispose() {
			_logger.LogDebug(">>> Entering Dispose()");
            EndTemplateEditing(true);
            this.source = null;
			_logger.LogDebug("Dispose(): source → {Source}", source);
			_logger.LogDebug("Dispose(): this.source → {Arg0}", this.source);
            this.vsExpansion = null;
            this.view = null;
			_logger.LogDebug("Dispose(): vsExpansion → {VsExpansion}", vsExpansion);
			_logger.LogDebug("Dispose(): this.vsExpansion → {Arg0}", this.vsExpansion);
			_logger.LogDebug("Dispose(): view → {View}", view);
            GC.SuppressFinalize(this);
			_logger.LogDebug("<<< Exiting Dispose()");
        }

        internal ISource Source {
            get { return this.source; }
        }

        internal IVsTextView TextView {
            get { return this.view; }
        }

        internal IVsExpansion Expansion {
            get { return this.vsExpansion; }
        }

        internal IVsExpansionSession ExpansionSession {
            get { return this.expansionSession; }
        }

        internal virtual bool HandleQueryStatus(ref Guid guidCmdGroup, uint nCmdId, out int hr) {
			_logger.LogDebug(">>> Entering HandleQueryStatus(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId})", guidCmdGroup, nCmdId);
            // in case there's something to conditionally support later on...
            hr = 0;
			_logger.LogDebug("<<< Exiting HandleQueryStatus(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId})", guidCmdGroup, nCmdId);
            return false;
        }

        internal virtual bool InTemplateEditingMode {
            get {
                return this.expansionActive;
            }
        }

        internal virtual TextSpan GetExpansionSpan() {
			_logger.LogDebug(">>> Entering GetExpansionSpan()");
            if (this.expansionSession == null){
				_logger.LogWarning("Throwing InvalidOperationException from GetExpansionSpan()");
                throw new System.InvalidOperationException(SR.GetString(SR.NoExpansionSession));
            }
            TextSpan[] pts = new TextSpan[1];
            int hr = this.expansionSession.GetSnippetSpan(pts);
			_logger.LogDebug("GetExpansionSpan(): hr → {Hr}", hr);
            if (NativeMethods.Succeeded(hr)) {
			_logger.LogDebug("<<< Exiting GetExpansionSpan()");
                return pts[0];
            }
            return new TextSpan();
        }


        internal virtual bool HandlePreExec(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut) {
			_logger.LogDebug(">>> Entering HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
            if (!this.expansionActive || this.expansionSession == null) {
				return false;
            }

            this.completorActiveDuringPreExec = this.IsCompletorActive(this.view);            

            if (guidCmdGroup == typeof(VsCommands2K).GUID) {
                VsCommands2K cmd = (VsCommands2K)nCmdId;
			_logger.LogDebug("<<< Exiting HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut);
				_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): cmd → {Cmd}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, cmd);
#if TRACE_EXEC
                Trace.WriteLine(String.Format("ExecCommand: {0}", cmd.ToString()));
#endif
                switch (cmd) {
                    case VsCommands2K.CANCEL:
                        if (this.completorActiveDuringPreExec)
                            return false;
                        EndTemplateEditing(true);
                        return true;
                    case VsCommands2K.RETURN:
                        bool leaveCaret = false;
						_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): leaveCaret → {LeaveCaret}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, leaveCaret);
                        int line = 0, col = 0;
                        if (NativeMethods.Succeeded(this.view.GetCaretPos(out line, out col))) {
                            TextSpan span = GetExpansionSpan();
							_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): span → {Span}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, span);
                            if (!TextSpanHelper.ContainsExclusive(span, line, col)) {
                                leaveCaret = true;
                            }
                        }
                        if (this.completorActiveDuringPreExec)
                            return false;
                        if (this.completorActiveDuringPreExec)
                            return false;
                        EndTemplateEditing(leaveCaret);
                        if (leaveCaret)
                            return false;
                        return true;
                    case VsCommands2K.BACKTAB:
                        if (this.completorActiveDuringPreExec)
                            return false;
                        this.expansionSession.GoToPreviousExpansionField();
                        return true;
                    case VsCommands2K.TAB:
                        if (this.completorActiveDuringPreExec)
                            return false;
                        this.expansionSession.GoToNextExpansionField(0); // fCommitIfLast=false
                        return true;
#if TRACE_EXEC
                    case VsCommands2K.TYPECHAR:
                        if (pvaIn != IntPtr.Zero) {
                            Variant v = Variant.ToVariant(pvaIn);
							_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): v → {V}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, v);
                            char ch = v.ToChar();
							_logger.LogDebug("HandlePreExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): ch → {Ch}", guidCmdGroup, nCmdId, nCmdexecopt, pvaIn, pvaOut, ch);
                            Trace.WriteLine(String.Format("TYPECHAR: {0}, '{1}', {2}", cmd.ToString(), ch.ToString(), (int)ch));
                        }
                        return true;
#endif
                }
            }
            return false;
        }

        internal virtual bool HandlePostExec(ref Guid guidCmdGroup, uint nCmdId, uint nCmdexecopt, bool commit, IntPtr pvaIn, IntPtr pvaOut) {
			_logger.LogDebug(">>> Entering HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},commit={Commit},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, commit, pvaIn, pvaOut);
            if (guidCmdGroup == typeof(VsCommands2K).GUID) {
                VsCommands2K cmd = (VsCommands2K)nCmdId;
				_logger.LogDebug("HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},commit={Commit},pvaIn={PvaIn},pvaOut={PvaOut}): cmd → {Cmd}", guidCmdGroup, nCmdId, nCmdexecopt, commit, pvaIn, pvaOut, cmd);
                switch (cmd) {
                    case VsCommands2K.RETURN:
                        if (this.completorActiveDuringPreExec && commit) {
                            // if the completor was active during the pre-exec we want to let it handle the command first
                            // so we didn't deal with this in pre-exec. If we now get the command, we want to end
                            // the editing of the expansion. We also return that we handled the command so auto-indenting doesn't happen
                            EndTemplateEditing(false);
                            this.completorActiveDuringPreExec = false;
							_logger.LogDebug("HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},commit={Commit},pvaIn={PvaIn},pvaOut={PvaOut}): this.completorActiveDuringPreExec → {Arg6}", guidCmdGroup, nCmdId, nCmdexecopt, commit, pvaIn, pvaOut, this.completorActiveDuringPreExec);
                            return true;
                        }
                        break;
                }
            }
            this.completorActiveDuringPreExec = false;
			_logger.LogDebug("<<< Exiting HandlePostExec(guidCmdGroup={GuidCmdGroup},nCmdId={NCmdId},nCmdexecopt={NCmdexecopt},commit={Commit},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, nCmdId, nCmdexecopt, commit, pvaIn, pvaOut);
            return false;
        }

        internal virtual bool DisplayExpansionBrowser(IVsTextView view, string prompt, string[] types, bool includeNullType, string[] kinds, bool includeNullKind) {
			_logger.LogDebug(">>> Entering DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind})", view, prompt, types, includeNullType, kinds, includeNullKind);
            if (this.expansionActive) this.EndTemplateEditing(true);

            if (this.source.IsCompletorActive) {
                this.source.DismissCompletor();
            }

            this.view = view;
			_logger.LogDebug("DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind}): view → {View1}", view, prompt, types, includeNullType, kinds, includeNullKind, view);
            IServiceProvider site = this.source.LanguageService.Site;
			_logger.LogDebug("DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind}): site → {Site}", view, prompt, types, includeNullType, kinds, includeNullKind, site);
            IVsTextManager2 textmgr = site.GetService(typeof(SVsTextManager)) as IVsTextManager2;
			_logger.LogDebug("DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind}): textmgr → {Textmgr}", view, prompt, types, includeNullType, kinds, includeNullKind, textmgr);
            if (textmgr == null) return false;
            IVsExpansionManager exmgr;
			_logger.LogDebug("DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind}): this.view → {Arg6}", view, prompt, types, includeNullType, kinds, includeNullKind, this.view);
            textmgr.GetExpansionManager(out exmgr);
            Guid languageSID = this.source.LanguageService.GetLanguageServiceGuid();
			_logger.LogDebug("DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind}): languageSID → {LanguageSID}", view, prompt, types, includeNullType, kinds, includeNullKind, languageSID);
            int hr = 0;
            if (exmgr != null) {
                hr = exmgr.InvokeInsertionUI(view, // pView
                    this, // pClient
                    languageSID, // guidLang
                    types, // bstrTypes
                    (types == null) ? 0 : types.Length, // iCountTypes
                    includeNullType ? 1 : 0,  // fIncludeNULLType
                    kinds, // bstrKinds
                    (kinds == null) ? 0 : kinds.Length, // iCountKinds
                    includeNullKind ? 1 : 0, // fIncludeNULLKind
                    prompt, // bstrPrefixText
                    ">" //bstrCompletionChar
                    );
                if (NativeMethods.Succeeded(hr)) {
                    return true;
                }
            }
			_logger.LogDebug("<<< Exiting DisplayExpansionBrowser(view={View},prompt={Prompt},types={Types},includeNullType={IncludeNullType},kinds={Kinds},includeNullKind={IncludeNullKind})", view, prompt, types, includeNullType, kinds, includeNullKind);
            return false;
        }

        internal virtual bool InsertSpecificExpansion(IVsTextView view, XmlElement snippet, TextSpan pos, string relativePath) {
			_logger.LogDebug(">>> Entering InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath})", view, snippet, pos, relativePath);
            if (this.expansionActive) this.EndTemplateEditing(true);

            if (this.source.IsCompletorActive) {
                this.source.DismissCompletor();
            }

            this.view = view;
			_logger.LogDebug("InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath}): view → {View1}", view, snippet, pos, relativePath, view);
			_logger.LogDebug("InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath}): this.view → {Arg4}", view, snippet, pos, relativePath, this.view);
            MSXML.IXMLDOMDocument doc = (MSXML.IXMLDOMDocument)new MSXML.DOMDocumentClass();
			_logger.LogDebug("InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath}): doc → {Doc}", view, snippet, pos, relativePath, doc);
            if (!doc.loadXML(snippet.OuterXml)) {
				_logger.LogWarning("Throwing ArgumentException from InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath})", view, snippet, pos, relativePath);
                throw new ArgumentException(doc.parseError.reason);
            }
            Guid guidLanguage = this.source.LanguageService.GetLanguageServiceGuid();
			_logger.LogDebug("InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath}): guidLanguage → {GuidLanguage}", view, snippet, pos, relativePath, guidLanguage);

            int hr = this.vsExpansion.InsertSpecificExpansion(doc, pos, this, guidLanguage, relativePath, out this.expansionSession);
			_logger.LogDebug("InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath}): hr → {Hr}", view, snippet, pos, relativePath, hr);
            if (hr != NativeMethods.S_OK || this.expansionSession == null) {
                this.EndTemplateEditing(true);
            } else {
                this.expansionActive = true;
				_logger.LogDebug("InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath}): this.expansionActive → {Arg4}", view, snippet, pos, relativePath, this.expansionActive);
			_logger.LogDebug("<<< Exiting InsertSpecificExpansion(view={View},snippet={Snippet},pos={Pos},relativePath={RelativePath})", view, snippet, pos, relativePath);
                return true;
            }
            return false;
        }

        bool IsCompletorActive(IVsTextView view){
            if (this.source.IsCompletorActive)
                return true;

            IVsTextViewEx viewex = view as IVsTextViewEx;
            if (viewex  != null) {
                return viewex.IsCompletorWindowActive() == Microsoft.VisualStudio.VSConstants.S_OK;
            }

            return false;
        }

        internal virtual bool InsertNamedExpansion(IVsTextView view, string title, string path, TextSpan pos, bool showDisambiguationUI) {
		_logger.LogDebug(">>> Entering InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI})", view, title, path, pos, showDisambiguationUI);

            if (this.source.IsCompletorActive) {
                this.source.DismissCompletor();
            }

            this.view = view;
			_logger.LogDebug("InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI}): view → {View1}", view, title, path, pos, showDisambiguationUI, view);
			_logger.LogDebug("InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI}): this.view → {Arg5}", view, title, path, pos, showDisambiguationUI, this.view);
            if (this.expansionActive) this.EndTemplateEditing(true);

            Guid guidLanguage = this.source.LanguageService.GetLanguageServiceGuid();
			_logger.LogDebug("InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI}): guidLanguage → {GuidLanguage}", view, title, path, pos, showDisambiguationUI, guidLanguage);

            int hr = this.vsExpansion.InsertNamedExpansion(title, path, pos, this, guidLanguage, showDisambiguationUI ? 1 : 0, out this.expansionSession);
			_logger.LogDebug("InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI}): hr → {Hr}", view, title, path, pos, showDisambiguationUI, hr);

            if (hr != NativeMethods.S_OK || this.expansionSession == null) {
                this.EndTemplateEditing(true);
                return false;
            } else if (hr == NativeMethods.S_OK) {
                this.expansionActive = true;
				_logger.LogDebug("InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI}): this.expansionActive → {Arg5}", view, title, path, pos, showDisambiguationUI, this.expansionActive);
			_logger.LogDebug("<<< Exiting InsertNamedExpansion(view={View},title={Title},path={Path},pos={Pos},showDisambiguationUI={ShowDisambiguationUI})", view, title, path, pos, showDisambiguationUI);
                return true;
            }
            return false;
        }

        /// <summary>Returns S_OK if match found, S_FALSE if expansion UI is shown, and error otherwise</summary>
        internal virtual int FindExpansionByShortcut(IVsTextView view, string shortcut, TextSpan span, bool showDisambiguationUI, out string title, out string path) {
			_logger.LogDebug(">>> Entering FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI})", view, shortcut, span, showDisambiguationUI);
            if (this.expansionActive) this.EndTemplateEditing(true);
            this.view = view;
			_logger.LogDebug("FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI}): view → {View1}", view, shortcut, span, showDisambiguationUI, view);
			_logger.LogDebug("FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI}): this.view → {Arg4}", view, shortcut, span, showDisambiguationUI, this.view);
            title = path = null;

            LanguageService_DEPRECATED svc = this.source.LanguageService;
			_logger.LogDebug("FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI}): svc → {Svc}", view, shortcut, span, showDisambiguationUI, svc);
            IVsExpansionManager mgr = svc.Site.GetService(typeof(SVsExpansionManager)) as IVsExpansionManager;
			_logger.LogDebug("FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI}): mgr → {Mgr}", view, shortcut, span, showDisambiguationUI, mgr);
            if (mgr == null) return NativeMethods.E_FAIL ;
            Guid guidLanguage = svc.GetLanguageServiceGuid();
			_logger.LogDebug("FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI}): guidLanguage → {GuidLanguage}", view, shortcut, span, showDisambiguationUI, guidLanguage);

            TextSpan[] pts = new TextSpan[1];
            pts[0] = span;
            int hr = mgr.GetExpansionByShortcut(this, guidLanguage, shortcut, this.TextView, pts, showDisambiguationUI ? 1 : 0, out path, out title);
			_logger.LogDebug("FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI}): hr → {Hr}", view, shortcut, span, showDisambiguationUI, hr);
			_logger.LogDebug("<<< Exiting FindExpansionByShortcut(view={View},shortcut={Shortcut},span={Span},showDisambiguationUI={ShowDisambiguationUI})", view, shortcut, span, showDisambiguationUI);
            return hr;
        }

        public virtual IVsExpansionFunction GetExpansionFunction(XmlElement xmlFunctionNode, string fieldName) {
			_logger.LogDebug(">>> Entering GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName})", xmlFunctionNode, fieldName);
            string functionName = null;
            ArrayList rgFuncParams = new ArrayList();
			_logger.LogDebug("GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName}): rgFuncParams → {RgFuncParams}", xmlFunctionNode, fieldName, rgFuncParams);

            // first off, get the function string from the node
            string function = xmlFunctionNode.InnerText;

            if (function == null || function.Length == 0)
                return null;

            bool inIdent = false;
			_logger.LogDebug("GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName}): inIdent → {InIdent}", xmlFunctionNode, fieldName, inIdent);
            bool inParams = false;
			_logger.LogDebug("GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName}): inParams → {InParams}", xmlFunctionNode, fieldName, inParams);
            int token = 0;
			_logger.LogWarning("GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName}): token → {Token}", xmlFunctionNode, fieldName, token);

            // initialize the vars needed for our super-complex function parser :-)
            for (int i = 0, n = function.Length; i < n; i++) {
                char ch = function[i];

                // ignore and skip whitespace
                if (!Char.IsWhiteSpace(ch)) {
                    switch (ch) {
                        case ',':
                            if (!inIdent || !inParams)
                                i = n; // terminate loop
                            else {
                                // we've hit a comma, so end this param and move on...
                                string name = function.Substring(token, i - token);
                                rgFuncParams.Add(name);
                                inIdent = false;
                            }
                            break;
                        case '(':
                            if (!inIdent || inParams)
                                i = n; // terminate loop
                            else {
                                // we've hit the (, so we know the token before this is the name of the function
                                functionName = function.Substring(token, i - token);
                                inIdent = false;
                                inParams = true;
                            }
                            break;
                        case ')':
                            if (!inParams)
                                i = n; // terminate loop
                            else {
                                if (inIdent) {
                                    // save last param and stop
                                    string name = function.Substring(token, i - token);
                                    rgFuncParams.Add(name);
                                    inIdent = false;
                                }
                                i = n; // terminate loop
                            }
                            break;
                        default:
                            if (!inIdent) {
                                inIdent = true;
                                token = i;
                            }
                            break;
                    }
                }
            }

            if (functionName != null && functionName.Length > 0) {
                ExpansionFunction func = this.source.LanguageService.CreateExpansionFunction(this, functionName);
				_logger.LogDebug("GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName}): func → {Func}", xmlFunctionNode, fieldName, func);
                if (func != null) {
                    func.FieldName = fieldName;
					_logger.LogDebug("GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName}): func.FieldName → {Arg2}", xmlFunctionNode, fieldName, func.FieldName);
                    func.Arguments = (string[])rgFuncParams.ToArray(typeof(string));
                    return func;
                }
            }
			_logger.LogDebug(">>> Entering ExpansionFunction()");
			_logger.LogDebug(">>> Entering ExpansionFunction(provider={Provider})", provider);
			_logger.LogDebug("<<< Exiting ExpansionFunction(provider={Provider})", provider);
			_logger.LogDebug("<<< Exiting GetExpansionFunction(xmlFunctionNode={XmlFunctionNode},fieldName={FieldName})", xmlFunctionNode, fieldName);
            return null;
        }

        internal virtual void PrepareTemplate(string title, string path) {            
			_logger.LogDebug(">>> Entering PrepareTemplate(title={Title},path={Path})", title, path);
            if (title == null)
				_logger.LogWarning("Throwing ArgumentNullException from PrepareTemplate(title={Title},path={Path})", title, path);
                throw new System.ArgumentNullException("title");

            // stash the title and path for when we actually insert the template
            this.titleToInsert = title;
			_logger.LogDebug("PrepareTemplate(title={Title},path={Path}): this.titleToInsert → {Arg2}", title, path, this.titleToInsert);
            this.pathToInsert = path;
            this.expansionPrepared = true;
			_logger.LogDebug("PrepareTemplate(title={Title},path={Path}): this.pathToInsert → {Arg2}", title, path, this.pathToInsert);
        }

        void SetFieldDefault(string field, string value) {
            if (!this.expansionPrepared) {
                throw new System.InvalidOperationException(SR.GetString(SR.TemplateNotPrepared));
            }
            if (field == null) throw new System.ArgumentNullException("field");
            if (value == null) throw new System.ArgumentNullException("value");

            // we have an expansion "prepared" to insert, so we can now save this
            // field default to set when the expansion is actually inserted
            this.fieldDefaults.Add(new DefaultFieldValue(field, value));
        }

        internal virtual void BeginTemplateEditing(int line, int col) {
			_logger.LogDebug(">>> Entering BeginTemplateEditing(line={Line},col={Col})", line, col);
            if (!this.expansionPrepared) {
				_logger.LogWarning("Throwing InvalidOperationException from BeginTemplateEditing(line={Line},col={Col})", line, col);
                throw new System.InvalidOperationException(SR.GetString(SR.TemplateNotPrepared));
            }

            TextSpan tsInsert = new TextSpan();
			_logger.LogDebug("BeginTemplateEditing(line={Line},col={Col}): tsInsert → {TsInsert}", line, col, tsInsert);
			_logger.LogDebug("BeginTemplateEditing(line={Line},col={Col}): tsInsert.iStartLine → {Arg2}", line, col, tsInsert.iStartLine);
			_logger.LogDebug("BeginTemplateEditing(line={Line},col={Col}): tsInsert.iStartIndex → {Arg2}", line, col, tsInsert.iStartIndex);
            tsInsert.iStartLine = tsInsert.iEndLine = line;
            tsInsert.iStartIndex = tsInsert.iEndIndex = col;

            Guid languageSID = this.source.LanguageService.GetType().GUID;
			_logger.LogDebug("BeginTemplateEditing(line={Line},col={Col}): languageSID → {LanguageSID}", line, col, languageSID);

            int hr = this.vsExpansion.InsertNamedExpansion(this.titleToInsert,
                                                            this.pathToInsert,
                                                            tsInsert,
                                                            (IVsExpansionClient)this,
                                                            languageSID,
                                                            0, // fShowDisambiguationUI,
                out this.expansionSession);

            if (hr != NativeMethods.S_OK) {
                this.EndTemplateEditing(true);
            }
            this.pathToInsert = null;
			_logger.LogDebug("BeginTemplateEditing(line={Line},col={Col}): this.pathToInsert → {Arg2}", line, col, this.pathToInsert);
            this.titleToInsert = null;
			_logger.LogDebug("<<< Exiting BeginTemplateEditing(line={Line},col={Col})", line, col);
        }

        internal virtual void EndTemplateEditing(bool leaveCaret) {
			_logger.LogDebug(">>> Entering EndTemplateEditing(leaveCaret={LeaveCaret})", leaveCaret);
            if (!this.expansionActive || this.expansionSession == null) {
                this.expansionActive = false;
				_logger.LogDebug("EndTemplateEditing(leaveCaret={LeaveCaret}): this.expansionActive → {Arg1}", leaveCaret, this.expansionActive);
                return;
            }

            this.expansionSession.EndCurrentExpansion(leaveCaret ? 1 : 0); // fLeaveCaret=true
            this.expansionSession = null;
			_logger.LogDebug("EndTemplateEditing(leaveCaret={LeaveCaret}): expansionSession → {ExpansionSession}", leaveCaret, expansionSession);
			_logger.LogDebug("EndTemplateEditing(leaveCaret={LeaveCaret}): this.expansionSession → {Arg1}", leaveCaret, this.expansionSession);
            this.expansionActive = false;
			_logger.LogDebug("<<< Exiting EndTemplateEditing(leaveCaret={LeaveCaret})", leaveCaret);
        }

        internal virtual bool GetFieldSpan(string field, out TextSpan pts) {
			_logger.LogDebug(">>> Entering GetFieldSpan(field={Field})", field);
            if (this.expansionSession == null) {
				_logger.LogWarning("Throwing InvalidOperationException from GetFieldSpan(field={Field})", field);
                throw new System.InvalidOperationException(SR.GetString(SR.NoExpansionSession));
            }
            if (this.expansionSession != null) {
                TextSpan[] apt = new TextSpan[1];
                this.expansionSession.GetFieldSpan(field, apt);
                pts = apt[0];
				_logger.LogDebug("GetFieldSpan(field={Field}): pts → {Pts}", field, pts);
                return true;
            } else {
                pts = new TextSpan();
				_logger.LogDebug("<<< Exiting GetFieldSpan(field={Field})", field);
                return false;
            }
        }

        internal virtual bool GetFieldValue(string field, out string value) {
			_logger.LogDebug(">>> Entering GetFieldValue(field={Field})", field);
            if (this.expansionSession == null) {
				_logger.LogWarning("Throwing InvalidOperationException from GetFieldValue(field={Field})", field);
                throw new System.InvalidOperationException(SR.GetString(SR.NoExpansionSession));
            }
            if (this.expansionSession != null) {
                this.expansionSession.GetFieldValue(field, out value);
            } else {
                value = null;
				_logger.LogDebug("GetFieldValue(field={Field}): value → {Value}", field, value);
            }
			_logger.LogDebug("<<< Exiting GetFieldValue(field={Field})", field);
			_logger.LogDebug("<<< Exiting GetFieldValue(name={Name})", name);
            return value != null;
        }

        public int EndExpansion() {
			_logger.LogDebug(">>> Entering EndExpansion()");
            this.expansionActive = false;
            this.expansionSession = null;
			_logger.LogDebug("EndExpansion(): this.expansionActive → {Arg0}", this.expansionActive);
			_logger.LogDebug("EndExpansion(): expansionSession → {ExpansionSession}", expansionSession);
			_logger.LogDebug("<<< Exiting EndExpansion()");
            return NativeMethods.S_OK;
        }

        public virtual int FormatSpan(IVsTextLines buffer, TextSpan[] ts) {
			_logger.LogDebug(">>> Entering FormatSpan(buffer={Buffer},ts={Ts})", buffer, ts);
            if (this.source.GetTextLines() != buffer) {
				_logger.LogWarning("Throwing ArgumentException from FormatSpan(buffer={Buffer},ts={Ts})", buffer, ts);
                throw new System.ArgumentException(SR.GetString(SR.UnknownBuffer), "buffer");
            }
            int rc = NativeMethods.E_NOTIMPL;
			_logger.LogDebug("FormatSpan(buffer={Buffer},ts={Ts}): rc → {Rc}", buffer, ts, rc);
            if (ts != null) {
                for (int i = 0, n = ts.Length; i < n; i++) {
                    if (this.source.LanguageService.Preferences.EnableFormatSelection) {
                        TextSpan span = ts[i];
                        // We should not merge edits in this case because it might clobber the
                        // $varname$ spans which are markers for yellow boxes.
                        using (EditArray edits = new EditArray(this.source, this.view, false, SR.GetString(SR.FormatSpan))) {
                            this.source.ReformatSpan(edits, span);
                            edits.ApplyEdits();
                        }
                        rc = NativeMethods.S_OK;
                    }
                }
            }
			_logger.LogDebug("<<< Exiting FormatSpan(buffer={Buffer},ts={Ts})", buffer, ts);
            return rc;
        }

        public virtual int IsValidKind(IVsTextLines buffer, TextSpan[] ts, string bstrKind, out int /*BOOL*/ fIsValid)
        {
			_logger.LogDebug(">>> Entering IsValidKind(buffer={Buffer},ts={Ts},bstrKind={BstrKind})", buffer, ts, bstrKind);
            fIsValid = 0;
            if (this.source.GetTextLines() != buffer)
            {
				_logger.LogWarning("Throwing ArgumentException from IsValidKind(buffer={Buffer},ts={Ts},bstrKind={BstrKind})", buffer, ts, bstrKind);
                throw new System.ArgumentException(SR.GetString(SR.UnknownBuffer), "buffer");
            }

            fIsValid = 1;
			_logger.LogDebug("<<< Exiting IsValidKind(buffer={Buffer},ts={Ts},bstrKind={BstrKind})", buffer, ts, bstrKind);
            return NativeMethods.S_OK;
        }

        public virtual int IsValidType(IVsTextLines buffer, TextSpan[] ts, string[] rgTypes, int iCountTypes, out int /*BOOL*/ fIsValid)
        {
			_logger.LogDebug(">>> Entering IsValidType(buffer={Buffer},ts={Ts},rgTypes={RgTypes},iCountTypes={ICountTypes})", buffer, ts, rgTypes, iCountTypes);
            fIsValid = 0;
            if (this.source.GetTextLines() != buffer) {
				_logger.LogWarning("Throwing ArgumentException from IsValidType(buffer={Buffer},ts={Ts},rgTypes={RgTypes},iCountTypes={ICountTypes})", buffer, ts, rgTypes, iCountTypes);
				_logger.LogDebug("IsValidType(buffer={Buffer},ts={Ts},rgTypes={RgTypes},iCountTypes={ICountTypes}): fIsValid → {FIsValid}", buffer, ts, rgTypes, iCountTypes, fIsValid);
                throw new System.ArgumentException(SR.GetString(SR.UnknownBuffer), "buffer");
            }
            
            fIsValid = 1;
			_logger.LogDebug("<<< Exiting IsValidType(buffer={Buffer},ts={Ts},rgTypes={RgTypes},iCountTypes={ICountTypes})", buffer, ts, rgTypes, iCountTypes);
            return NativeMethods.S_OK;
        }

        public virtual int OnItemChosen(string pszTitle, string pszPath) {
			_logger.LogDebug(">>> Entering OnItemChosen(pszTitle={PszTitle},pszPath={PszPath})", pszTitle, pszPath);
            TextSpan ts;
            view.GetCaretPos(out ts.iStartLine, out ts.iStartIndex);
            ts.iEndLine = ts.iStartLine;
			_logger.LogDebug("OnItemChosen(pszTitle={PszTitle},pszPath={PszPath}): ts.iEndLine → {Arg2}", pszTitle, pszPath, ts.iEndLine);
			_logger.LogDebug("OnItemChosen(pszTitle={PszTitle},pszPath={PszPath}): ts.iEndIndex → {Arg2}", pszTitle, pszPath, ts.iEndIndex);
            ts.iEndIndex = ts.iStartIndex;

            if (this.expansionSession != null) { // previous session should have been ended by now!
                EndTemplateEditing(true);
            }

            Guid languageSID = this.source.LanguageService.GetType().GUID;
			_logger.LogDebug("OnItemChosen(pszTitle={PszTitle},pszPath={PszPath}): languageSID → {LanguageSID}", pszTitle, pszPath, languageSID);

            // insert the expansion

            int hr = this.vsExpansion.InsertNamedExpansion(pszTitle,
                pszPath,
                ts,
                (IVsExpansionClient)this,
                languageSID,
                0, // fShowDisambiguationUI, (FALSE)
                out this.expansionSession);

			_logger.LogDebug("<<< Exiting OnItemChosen(pszTitle={PszTitle},pszPath={PszPath})", pszTitle, pszPath);
            return hr;
        }

        public virtual int PositionCaretForEditing(IVsTextLines pBuffer, TextSpan[] ts) {
			_logger.LogDebug(">>> Entering PositionCaretForEditing(pBuffer={PBuffer},ts={Ts})", pBuffer, ts);
            // NOP
			_logger.LogDebug("<<< Exiting PositionCaretForEditing(pBuffer={PBuffer},ts={Ts})", pBuffer, ts);
            return NativeMethods.S_OK;
        }

        public virtual int OnAfterInsertion(IVsExpansionSession session) {
			_logger.LogDebug(">>> Entering OnAfterInsertion(session={Session})", session);
			_logger.LogDebug("<<< Exiting OnAfterInsertion(session={Session})", session);
            return NativeMethods.S_OK;
        }

        public virtual int OnBeforeInsertion(IVsExpansionSession session) {
			_logger.LogDebug(">>> Entering OnBeforeInsertion(session={Session})", session);
            if (session == null)
                return NativeMethods.E_UNEXPECTED;

            this.expansionPrepared = false;
			_logger.LogDebug("OnBeforeInsertion(session={Session}): this.expansionPrepared → {Arg1}", session, this.expansionPrepared);
            this.expansionActive = true;

			_logger.LogDebug("OnBeforeInsertion(session={Session}): this.expansionActive → {Arg1}", session, this.expansionActive);
            // stash the expansion session pointer while the expansion is active
            if (this.expansionSession == null) {
                this.expansionSession = session;
            } else {
                // these better be the same!
                Debug.Assert(this.expansionSession == session);
            }

            // now set any field defaults that we have.
            foreach (DefaultFieldValue dv in this.fieldDefaults) {
                this.expansionSession.SetFieldDefault(dv.Field, dv.Value);
            }
            this.fieldDefaults.Clear();
			_logger.LogDebug("<<< Exiting OnBeforeInsertion(session={Session})", session);
            return NativeMethods.S_OK;
        }

        public virtual int GetExpansionFunction(MSXML.IXMLDOMNode xmlFunctionNode, string fieldName, out IVsExpansionFunction func) {

            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            using(StringReader stream = new StringReader(xmlFunctionNode.xml))
            using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                doc.Load(reader);
                func = GetExpansionFunction(doc.DocumentElement, fieldName);
            }
            return NativeMethods.S_OK;
        }
    }


    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public abstract class ExpansionFunction : IVsExpansionFunction {
        ExpansionProvider provider;
        string fieldName;
        string[] args;
        string[] list;

        /// <summary>You must construct this object with an ExpansionProvider</summary>
        private ExpansionFunction() {
        }

        internal ExpansionFunction(ExpansionProvider provider) {
            this.provider = provider;
        }

        public ExpansionProvider ExpansionProvider {
            get { return this.provider; }
        }

        public string[] Arguments {
            get { return this.args; }
            set { this.args = value; }
        }

        public string FieldName {
            get { return this.fieldName; }
            set { this.fieldName = value; }
        }

        public abstract string GetCurrentValue();

        public virtual string GetDefaultValue() {
            // This must call GetCurrentValue sincs during initialization of the snippet
            // VS will call GetDefaultValue and not GetCurrentValue.
			_logger.LogDebug(">>> Entering GetDefaultValue()");
			_logger.LogDebug("<<< Exiting GetDefaultValue()");
			_logger.LogDebug(">>> Entering GetCurrentValue()");
			_logger.LogError("Exception in GetCurrentValue(): {Arg0}", ex.Message);
			_logger.LogDebug("<<< Exiting GetCurrentValue()");
            return GetCurrentValue();
        }

        /// <summary>Override this method if you want intellisense drop support on a list of possible values.</summary>
        public virtual string[] GetIntellisenseList() {
			_logger.LogDebug(">>> Entering GetIntellisenseList()");
			_logger.LogDebug("<<< Exiting GetIntellisenseList()");
            return null;
        }

        /// <summary>
        /// Gets the value of the specified argument, resolving any fields referenced in the argument.
        /// In the substitution, "$$" is replaced with "$" and any floating '$' signs are left unchanged,
        /// for example "$US 23.45" is returned as is.  Only if the two dollar signs enclose a string of
        /// letters or digits is this considered a field name (e.g. "$foo123$").  If the field is not found
        /// then the unresolved string "$foo" is returned.
        /// </summary>
        public string GetArgument(int index) {
			_logger.LogDebug(">>> Entering GetArgument(index={Index})", index);
            if (args == null || args.Length == 0 || index > args.Length) return null;
            string arg = args[index];
			_logger.LogDebug("GetArgument(index={Index}): arg → {Arg}", index, arg);
            if (arg == null) return null;
            int i = arg.IndexOf('$');
            if (i >= 0) {
                StringBuilder sb = new StringBuilder();
				_logger.LogDebug("GetArgument(index={Index}): sb → {Sb}", index, sb);
                int len = arg.Length;
                int start = 0;

                while (i >= 0 && i + 1 < len) {
                    sb.Append(arg.Substring(start, i - start));
                    start = i;
                    i++;
                    if (arg[i] == '$') {
                        sb.Append('$');
                        start = i + 1; // $$ is resolved to $.
                    } else {
                        // parse name of variable.
                        int j = i;
                        for (; j < len; j++) {
                            if (!Char.IsLetterOrDigit(arg[j]))
                                break;
                        }
                        if (j == len) {
                            // terminating '$' not found.
                            sb.Append('$');
                            start = i;
                            break;
                        } else if (arg[j] == '$') {
                            string name = arg.Substring(i, j - i);
                            string value;
                            if (GetFieldValue(name, out value)) {
                                sb.Append(value);
                            } else {
                                // just return the unresolved variable.
                                sb.Append('$');
                                sb.Append(name);
                                sb.Append('$');
                            }
                            start = j + 1;
                        } else {
                            // invalid syntax, e.g. "$US 23.45" or some such thing                            
                            sb.Append('$');
                            sb.Append(arg.Substring(i, j - i));
                            start = j;
                        }
                    }
                    i = arg.IndexOf('$', start);
                }
                if (start < len) {
                    sb.Append(arg.Substring(start, len - start));
                }
                arg = sb.ToString();
            }
            // remove quotes around string literals.
            if (arg.Length > 2 && arg[0] == '"' && arg[arg.Length - 1] == '"') {
                arg = arg.Substring(1, arg.Length - 2);
            } else if (arg.Length > 2 && arg[0] == '\'' && arg[arg.Length - 1] == '\'') {
                arg = arg.Substring(1, arg.Length - 2);
            }
			_logger.LogDebug("<<< Exiting GetArgument(index={Index})", index);
            return arg;
        }

        public bool GetFieldValue(string name, out string value) {
            value = null;
            if (this.provider != null && this.provider.ExpansionSession != null) {
                int hr = this.provider.ExpansionSession.GetFieldValue(name, out value);
                return NativeMethods.Succeeded(hr);
            }
            return false;
        }

        public TextSpan GetSelection() {
			_logger.LogDebug(">>> Entering GetSelection()");
            TextSpan result = new TextSpan();
            ExpansionProvider provider = this.ExpansionProvider;
			_logger.LogDebug("GetSelection(): result → {Result}", result);
            if (provider != null && provider.TextView != null) {
                NativeMethods.ThrowOnFailure(provider.TextView.GetSelection(out result.iStartLine,
                    out result.iStartIndex, out result.iEndLine, out result.iEndIndex));
            }
			_logger.LogDebug("<<< Exiting GetSelection()");
            return result;
        }

        public virtual int FieldChanged(string bstrField, out int fRequeryValue) {
			_logger.LogDebug(">>> Entering FieldChanged(bstrField={BstrField})", bstrField);
            // Returns true if we care about this field changing.
            // We care if the field changes if one of the arguments refers to it.
            if (this.args != null) {
                string var = "$" + bstrField + "$";
                foreach (string arg in this.args) {
                    if (arg == var) {
                        fRequeryValue = 1; // we care!
                        return NativeMethods.S_OK;
                    }
                }
            }
            fRequeryValue = 0;
			_logger.LogDebug("<<< Exiting FieldChanged(bstrField={BstrField})", bstrField);
            return NativeMethods.S_OK;
        }

        public int GetCurrentValue(out string bstrValue, out int hasDefaultValue) {
            try {
                bstrValue = this.GetCurrentValue();
            } catch {
                bstrValue = String.Empty;
            }
			_logger.LogDebug("GetCurrentValue(): bstrValue → {BstrValue}", bstrValue);
            hasDefaultValue = (bstrValue == null) ? 0 : 1;
			_logger.LogDebug("GetCurrentValue(): hasDefaultValue → {HasDefaultValue}", hasDefaultValue);
            return NativeMethods.S_OK;
        }

        public int GetDefaultValue(out string bstrValue, out int hasCurrentValue) {
            try {
                bstrValue = this.GetDefaultValue();
            } catch {
                bstrValue = String.Empty;
            }
            hasCurrentValue = (bstrValue == null) ? 0 : 1;
			_logger.LogDebug("GetDefaultValue(): hasCurrentValue → {HasCurrentValue}", hasCurrentValue);
            return NativeMethods.S_OK;
        }

        public virtual int GetFunctionType(out uint pFuncType) {
			_logger.LogDebug(">>> Entering GetFunctionType()");
            if (this.list == null) {
                this.list = this.GetIntellisenseList();
            }
            pFuncType = (this.list == null) ? (uint)_ExpansionFunctionType.eft_Value : (uint)_ExpansionFunctionType.eft_List;
			_logger.LogDebug("<<< Exiting GetFunctionType()");
            return NativeMethods.S_OK;
        }

        public virtual int GetListCount(out int iListCount) {
			_logger.LogDebug(">>> Entering GetListCount()");
            if (this.list == null) {
                this.list = this.GetIntellisenseList();
            }
            if (this.list != null) {
                iListCount = this.list.Length;
            } else {
				_logger.LogDebug("GetListCount(): iListCount → {IListCount}", iListCount);
                iListCount = 0;
            }
			_logger.LogDebug("<<< Exiting GetListCount()");
            return NativeMethods.S_OK;
        }

        public virtual int GetListText(int iIndex, out string ppszText) {
			_logger.LogDebug(">>> Entering GetListText(iIndex={IIndex})", iIndex);
            if (this.list == null) {
                this.list = this.GetIntellisenseList();
            }
            if (this.list != null) {
                ppszText = this.list[iIndex];
            } else {
				_logger.LogDebug("GetListText(iIndex={IIndex}): ppszText → {PpszText}", iIndex, ppszText);
                ppszText = null;
            }
			_logger.LogDebug("<<< Exiting GetListText(iIndex={IIndex})", iIndex);
            return NativeMethods.S_OK;
        }

        public virtual int ReleaseFunction() {
			_logger.LogDebug(">>> Entering ReleaseFunction()");
            this.provider = null;
			_logger.LogDebug("ReleaseFunction(): this.provider → {Arg0}", this.provider);
			_logger.LogDebug("<<< Exiting ReleaseFunction()");
            return NativeMethods.S_OK;
        }
    }

    // todo: for some reason VsExpansionManager is wrong.
    [Guid("4970C2BC-AF33-4a73-A34F-18B0584C40E4")]
    internal class SVsExpansionManager {
    }

}
