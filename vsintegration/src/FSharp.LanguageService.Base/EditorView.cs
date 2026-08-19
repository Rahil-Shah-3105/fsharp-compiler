// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Shell;
using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;
using System.Diagnostics;
using System.ComponentModel.Design;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService {

    /// <summary>
    /// This class View provides an abstract base class for simple editor views
    /// that follow the VS simple embedding model.
    /// </summary>
    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public abstract class SimpleEditorView : IOleCommandTarget, IVsWindowPane, IVsToolboxUser, IVsStatusbarUser, IVsWindowPaneCommit, IOleComponent // for idle processing.
        //IServiceProvider,
        //IVsMultiViewDocumentView,
        //IVsFindTarget,
        //IVsWindowFrameNotify,
        //IVsCodeWindow,
        //IVsBroadcastMessageEvents,
        //IVsDocOutlineProvider,
        //IVsDebuggerEvents,
        // ??? VxDTE::IExtensibleObject,
        //IVsBackForwardNavigation
        // ??? public ISelectionContainer,
    {

        IServiceProvider site;
        IVsTextLines buffer;
        IOleComponentManager componentManager;
        uint componentID;

        internal SimpleEditorView() {}

        protected IServiceProvider Site {
            get { return this.site; }
            set { this.site = value; }
        }
        protected IVsTextLines Buffer {
            get { return this.buffer; }
            set { this.buffer = value; }
        }
        protected IOleComponentManager ComponentManager {
            get { return this.componentManager; }
            set { this.componentManager = value; }
        }
        protected uint ComponentId {
            get { return this.componentID; }
            set { this.componentID = value; }
        }

        protected SimpleEditorView(IVsTextLines buffer) {
			_logger.LogDebug(">>> Entering SimpleEditorView(buffer={Buffer})", buffer);
			_logger.LogDebug("<<< Exiting SimpleEditorView(buffer={Buffer})", buffer);
            this.buffer = buffer;
        }

        /// <summary>
        /// Override this method to provide custom command status, 
        /// e.g. (int)OLECMDF.OLECMDF_SUPPORTED | (int)OLECMDF.OLECMDF_ENABLED
        /// </summary>
        protected virtual int QueryCommandStatus(ref Guid guidCmdGroup, uint cmdId) {
			_logger.LogDebug(">>> Entering QueryCommandStatus(guidCmdGroup={GuidCmdGroup},cmdId={CmdId})", guidCmdGroup, cmdId);
            IServiceProvider sp = this.Site;
            if (sp != null) {
                // Delegate to menu command service just in case the child control registered some MenuCommands with it.
                IMenuCommandService svc = sp.GetService(typeof(IMenuCommandService)) as IMenuCommandService;
				_logger.LogDebug("QueryCommandStatus(guidCmdGroup={GuidCmdGroup},cmdId={CmdId}): svc → {Svc}", guidCmdGroup, cmdId, svc);
                if (svc != null) {
                    MenuCommand cmd = svc.FindCommand(new CommandID(guidCmdGroup, (int)cmdId));
					_logger.LogDebug("QueryCommandStatus(guidCmdGroup={GuidCmdGroup},cmdId={CmdId}): cmd → {Cmd}", guidCmdGroup, cmdId, cmd);
                    if (cmd != null) {
                        return cmd.OleStatus;
                    }
                }
            }
			_logger.LogDebug("<<< Exiting QueryCommandStatus(guidCmdGroup={GuidCmdGroup},cmdId={CmdId})", guidCmdGroup, cmdId);
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }
        /// <summary>
        /// Override this method to intercept the IOleCommandTarget::Exec call.
        /// </summary>
        /// <returns>Usually returns 0 if ok, or OLECMDERR_E_NOTSUPPORTED</returns>
        protected virtual int ExecCommand(ref Guid guidCmdGroup, uint cmdId, uint cmdExecOptions, IntPtr pvaIn, IntPtr pvaOut) {
			_logger.LogDebug(">>> Entering ExecCommand(guidCmdGroup={GuidCmdGroup},cmdId={CmdId},cmdExecOptions={CmdExecOptions},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, cmdId, cmdExecOptions, pvaIn, pvaOut);
            IServiceProvider sp = this.Site;
            if (sp != null) {
                // Delegate to menu command service just in case the child control registered some MenuCommands with it.
                IMenuCommandService svc = sp.GetService(typeof(IMenuCommandService)) as IMenuCommandService;
				_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},cmdId={CmdId},cmdExecOptions={CmdExecOptions},pvaIn={PvaIn},pvaOut={PvaOut}): svc → {Svc}", guidCmdGroup, cmdId, cmdExecOptions, pvaIn, pvaOut, svc);
                if (svc != null) {
                    MenuCommand cmd = svc.FindCommand(new CommandID(guidCmdGroup, (int)cmdId));
					_logger.LogDebug("ExecCommand(guidCmdGroup={GuidCmdGroup},cmdId={CmdId},cmdExecOptions={CmdExecOptions},pvaIn={PvaIn},pvaOut={PvaOut}): cmd → {Cmd}", guidCmdGroup, cmdId, cmdExecOptions, pvaIn, pvaOut, cmd);
                    if (cmd != null) {
                        cmd.Invoke();
                    }
                }
            }
			_logger.LogDebug("<<< Exiting ExecCommand(guidCmdGroup={GuidCmdGroup},cmdId={CmdId},cmdExecOptions={CmdExecOptions},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, cmdId, cmdExecOptions, pvaIn, pvaOut);
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }
        /// <summary>
        /// This method is called when IOleCommandTarget.Exec is called with 
        /// nCmdexecopt equal to MAKELONG(OLECMDEXECOPT_SHOWHELP, VSCmdOptQueryParameterList).
        /// </summary>
        /// <returns>Usually returns 0 if ok, or OLECMDERR_E_NOTSUPPORTED</returns>
        protected virtual int QueryParameterList(ref Guid guidCmdGroup, uint id, uint options, IntPtr pvaIn, IntPtr pvaOut) {
		_logger.LogDebug(">>> Entering QueryParameterList(guidCmdGroup={GuidCmdGroup},id={Id},options={Options},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, id, options, pvaIn, pvaOut);
#if LANGTRACE
            Trace.WriteLine(String.Format("QueryParameterList({0},{1})", guidCmdGroup.ToString(), id));
#endif
			_logger.LogDebug("<<< Exiting QueryParameterList(guidCmdGroup={GuidCmdGroup},id={Id},options={Options},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, id, options, pvaIn, pvaOut);
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }
        /// <internalonly/>
        /// <summary>
        /// IOleCommandTarget implementation
        /// </summary>
        public virtual int QueryStatus(ref Guid guidCmdGroup, uint cmds, OLECMD[] prgCmds, IntPtr pCmdText) {
			_logger.LogDebug(">>> Entering QueryStatus(guidCmdGroup={GuidCmdGroup},cmds={Cmds},prgCmds={PrgCmds},pCmdText={PCmdText})", guidCmdGroup, cmds, prgCmds, pCmdText);
            for (uint i = 0; i < cmds; i++) {
                int rc = QueryCommandStatus(ref guidCmdGroup, (uint)prgCmds[i].cmdID);
				_logger.LogDebug("QueryStatus(guidCmdGroup={GuidCmdGroup},cmds={Cmds},prgCmds={PrgCmds},pCmdText={PCmdText}): rc → {Rc}", guidCmdGroup, cmds, prgCmds, pCmdText, rc);

                if (rc < 0) return rc;
            }

			_logger.LogDebug("<<< Exiting QueryStatus(guidCmdGroup={GuidCmdGroup},cmds={Cmds},prgCmds={PrgCmds},pCmdText={PCmdText})", guidCmdGroup, cmds, prgCmds, pCmdText);
            return 0;
        }
        /// <internalonly/>
        public virtual int Exec(ref Guid guidCmdGroup, uint id, uint options, IntPtr pvaIn, IntPtr pvaOut) {
			_logger.LogDebug(">>> Entering Exec(guidCmdGroup={GuidCmdGroup},id={Id},options={Options},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, id, options, pvaIn, pvaOut);
            ushort lo = (ushort)(options & (uint)0xffff);
            ushort hi = (ushort)(options >> 16);
			_logger.LogDebug("Exec(guidCmdGroup={GuidCmdGroup},id={Id},options={Options},pvaIn={PvaIn},pvaOut={PvaOut}): lo → {Lo}", guidCmdGroup, id, options, pvaIn, pvaOut, lo);
            switch (lo) {
                case (ushort)OLECMDEXECOPT.OLECMDEXECOPT_SHOWHELP:
                    if ((options >> 16) == Microsoft.VisualStudio.Shell.VsMenus.VSCmdOptQueryParameterList) {
                        return QueryParameterList(ref guidCmdGroup, id, options, pvaIn, pvaOut);
                    }
                    break;
                case (ushort)OLECMDEXECOPT.OLECMDEXECOPT_PROMPTUSER: // todo
                case (ushort)OLECMDEXECOPT.OLECMDEXECOPT_DONTPROMPTUSER: // todo
                    return NativeMethods.E_NOTIMPL;
                    
                case (ushort)OLECMDEXECOPT.OLECMDEXECOPT_DODEFAULT:
                default:
			_logger.LogDebug("<<< Exiting Exec(guidCmdGroup={GuidCmdGroup},id={Id},options={Options},pvaIn={PvaIn},pvaOut={PvaOut})", guidCmdGroup, id, options, pvaIn, pvaOut);
                    return ExecCommand(ref guidCmdGroup, id, options, pvaIn, pvaOut);
            }
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }


        public virtual int ClosePane() {
			_logger.LogDebug("<<< Exiting ClosePane()");
            return this.componentManager.FRevokeComponent(this.componentID);
        }
        public abstract int CreatePaneWindow(IntPtr hwndParent, int x, int y, int cx, int cy, out IntPtr hwnd);
        public virtual int GetDefaultSize(SIZE[] size) {
			_logger.LogDebug(">>> Entering GetDefaultSize(size={Size})", size);
            size[0].cx = 100;
            size[0].cy = 100;
			_logger.LogDebug("<<< Exiting GetDefaultSize(size={Size})", size);
			_logger.LogDebug(">>> Entering CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy})", hwndParent, x, y, cx, cy);
			_logger.LogDebug("CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy}): control.Left → {Arg5}", hwndParent, x, y, cx, cy, control.Left);
			_logger.LogDebug("CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy}): control.Top → {Arg5}", hwndParent, x, y, cx, cy, control.Top);
			_logger.LogDebug("CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy}): control.Width → {Arg5}", hwndParent, x, y, cx, cy, control.Width);
			_logger.LogDebug("CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy}): control.Height → {Arg5}", hwndParent, x, y, cx, cy, control.Height);
			_logger.LogDebug("<<< Exiting CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy})", hwndParent, x, y, cx, cy);
            return NativeMethods.S_OK;
        }
        public virtual int LoadViewState(Microsoft.VisualStudio.OLE.Interop.IStream stream) {
			_logger.LogDebug(">>> Entering LoadViewState(stream={Stream})", stream);
			_logger.LogDebug("<<< Exiting LoadViewState(stream={Stream})", stream);
            return NativeMethods.S_OK;
        }
        public virtual int SaveViewState(Microsoft.VisualStudio.OLE.Interop.IStream stream) {
			_logger.LogDebug(">>> Entering SaveViewState(stream={Stream})", stream);
			_logger.LogDebug("<<< Exiting SaveViewState(stream={Stream})", stream);
            return NativeMethods.S_OK;
        }
        public virtual int SetSite(Microsoft.VisualStudio.OLE.Interop.IServiceProvider site) {
			_logger.LogDebug(">>> Entering SetSite(site={Site})", site);
            this.site = new Microsoft.VisualStudio.Shell.ServiceProvider (site);

			_logger.LogDebug("SetSite(site={Site}): site → {Site1}", site, site);
            if (this.buffer != null) {
                // register our independent view with the IVsTextManager so that it knows
                // the user is working with a view over the text buffer. this will trigger
                // the text buffer to prompt the user whether to reload the file if it is
                // edited outside of the development Environment.
                IVsTextManager textManager = (IVsTextManager)this.site.GetService(typeof(SVsTextManager));
				_logger.LogDebug("SetSite(site={Site}): textManager → {TextManager}", site, textManager);
                // NOTE: NativeMethods.ThrowOnFailure is removed from this method because you are not allowed
                // to fail a SetSite call, see debug assert at f:\dd\env\msenv\core\docwp.cpp line 87.
                int hr = 0;
				_logger.LogDebug("SetSite(site={Site}): hr → {Hr}", site, hr);
                if (textManager != null) {
                    IVsWindowPane windowPane = (IVsWindowPane)this;
					_logger.LogDebug("SetSite(site={Site}): windowPane → {WindowPane}", site, windowPane);
                    hr = textManager.RegisterIndependentView(this, this.buffer);
                    if (!NativeMethods.Succeeded(hr))
                        Debug.Assert(false, "RegisterIndependentView failed");
                }
            }

            //register with ComponentManager for Idle processing
            this.componentManager = (IOleComponentManager)this.site.GetService(typeof(SOleComponentManager));
			_logger.LogDebug("SetSite(site={Site}): componentManager → {ComponentManager}", site, componentManager);
            if (componentID == 0) {
                OLECRINFO[] crinfo = new OLECRINFO[1];

                crinfo[0].cbSize = (uint)Marshal.SizeOf(typeof(OLECRINFO));
                crinfo[0].grfcrf = (uint)_OLECRF.olecrfNeedIdleTime | (uint)_OLECRF.olecrfNeedPeriodicIdleTime | (uint)_OLECRF.olecrfNeedAllActiveNotifs | (uint)_OLECRF.olecrfNeedSpecActiveNotifs;
                crinfo[0].grfcadvf = (uint)_OLECADVF.olecadvfModal | (uint)_OLECADVF.olecadvfRedrawOff | (uint)_OLECADVF.olecadvfWarningsOff;
                crinfo[0].uIdleTimeInterval = 1000;
                int hr = this.componentManager.FRegisterComponent(this, crinfo, out this.componentID);
                if (!NativeMethods.Succeeded(hr))
                    Debug.Assert(false, "FRegisterComponent failed");
            }
			_logger.LogDebug("<<< Exiting SetSite(site={Site})", site);
            return NativeMethods.S_OK;
        }
        public virtual int TranslateAccelerator(MSG[] msg) {
			_logger.LogDebug(">>> Entering TranslateAccelerator(msg={Msg})", msg);
			_logger.LogDebug("<<< Exiting TranslateAccelerator(msg={Msg})", msg);
            return (int)NativeMethods.S_FALSE;
        }

        public virtual int IsSupported(Microsoft.VisualStudio.OLE.Interop.IDataObject data) {
			_logger.LogDebug(">>> Entering IsSupported(data={Data})", data);
			_logger.LogDebug("<<< Exiting IsSupported(data={Data})", data);
            return (int)NativeMethods.S_FALSE;
        }
        public virtual int ItemPicked(Microsoft.VisualStudio.OLE.Interop.IDataObject data) {
			_logger.LogDebug(">>> Entering ItemPicked(data={Data})", data);
			_logger.LogDebug("<<< Exiting ItemPicked(data={Data})", data);
            return NativeMethods.S_OK;
        }

        public virtual int SetInfo() {
			_logger.LogDebug(">>> Entering SetInfo()");
			_logger.LogDebug("<<< Exiting SetInfo()");
            return NativeMethods.S_OK;
        }

        public virtual int CommitPendingEdit(out int fCommitFailed) {
            fCommitFailed = 0;
			_logger.LogDebug("CommitPendingEdit(): fCommitFailed → {FCommitFailed}", fCommitFailed);
			_logger.LogDebug("<<< Exiting CommitPendingEdit()");
            return NativeMethods.S_OK;
        }

        public virtual int FDoIdle(uint grfidlef) {
			_logger.LogDebug("<<< Exiting FDoIdle(grfidlef={Grfidlef})", grfidlef);
            return 0;
        }
        public virtual void Terminate() {
		_logger.LogDebug(">>> Entering Terminate()");
        }
        public virtual int FPreTranslateMessage(MSG[] msg) {
			_logger.LogDebug(">>> Entering FPreTranslateMessage(msg={Msg})", msg);
			_logger.LogDebug("<<< Exiting FPreTranslateMessage(msg={Msg})", msg);
            return 0;
        }
        public virtual void OnEnterState(uint uStateID, int fEnter) {
		_logger.LogDebug(">>> Entering OnEnterState(uStateID={UStateID},fEnter={FEnter})", uStateID, fEnter);
        }
        public virtual void OnAppActivate(int fActive, uint dwOtherThreadID) {
		_logger.LogDebug(">>> Entering OnAppActivate(fActive={FActive},dwOtherThreadID={DwOtherThreadID})", fActive, dwOtherThreadID);
        }
        public virtual void OnLoseActivation() {
		_logger.LogDebug(">>> Entering OnLoseActivation()");
        }
        public virtual void OnActivationChange(Microsoft.VisualStudio.OLE.Interop.IOleComponent pic, int fSameComponent, OLECRINFO[] pcrinfo, int fHostIsActivating, OLECHOSTINFO[] pchostinfo, uint dwReserved) {
		_logger.LogDebug(">>> Entering OnActivationChange(pic={Pic},fSameComponent={FSameComponent},pcrinfo={Pcrinfo},fHostIsActivating={FHostIsActivating},pchostinfo={Pchostinfo},dwReserved={DwReserved})", pic, fSameComponent, pcrinfo, fHostIsActivating, pchostinfo, dwReserved);
        }
        public virtual int FContinueMessageLoop(uint uReason, IntPtr pvLoopData, MSG[] pMsgPeeked) {
			_logger.LogDebug(">>> Entering FContinueMessageLoop(uReason={UReason},pvLoopData={PvLoopData},pMsgPeeked={PMsgPeeked})", uReason, pvLoopData, pMsgPeeked);
			_logger.LogDebug("<<< Exiting FContinueMessageLoop(uReason={UReason},pvLoopData={PvLoopData},pMsgPeeked={PMsgPeeked})", uReason, pvLoopData, pMsgPeeked);
            return 1;
        }
        public virtual int FQueryTerminate(int fPromptUser) {
			_logger.LogDebug("<<< Exiting FQueryTerminate(fPromptUser={FPromptUser})", fPromptUser);
            return 1;
        }
        public virtual IntPtr HwndGetWindow(uint dwWhich, uint dwReserved) {
			_logger.LogDebug("<<< Exiting HwndGetWindow(dwWhich={DwWhich},dwReserved={DwReserved})", dwWhich, dwReserved);
            return IntPtr.Zero;
        }
        public virtual int FReserved1(uint reserved, uint message, IntPtr wParam, IntPtr lParam) {
			_logger.LogDebug(">>> Entering FReserved1(reserved={Reserved},message={Message},wParam={WParam},lParam={LParam})", reserved, message, wParam, lParam);
			_logger.LogDebug("<<< Exiting FReserved1(reserved={Reserved},message={Message},wParam={WParam},lParam={LParam})", reserved, message, wParam, lParam);
            return 1;
        }
    }

    /// <summary>
    /// This class wraps a managed WinForm control and uses that as the editor window.
    /// </summary>
    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public class EditorControl : SimpleEditorView {
		private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        Control control;
        
        internal EditorControl(IServiceProvider site, IVsTextLines buffer, Control ctrl) : base(buffer) {
			_logger.LogDebug(">>> Entering EditorControl(site={Site},buffer={Buffer},ctrl={Ctrl})", site, buffer, ctrl);
            this.control = ctrl;
            this.Site = site;
			_logger.LogDebug("EditorControl(site={Site},buffer={Buffer},ctrl={Ctrl}): this.control → {Arg3}", site, buffer, ctrl, this.control);
			_logger.LogDebug("<<< Exiting EditorControl(site={Site},buffer={Buffer},ctrl={Ctrl})", site, buffer, ctrl);
        }

        protected Control Control {
            get { return this.control; }
            set { this.control = value; }
        }

        public override int ClosePane() {
            if (control != null) {
                control.Dispose();
                control = null;
            }

            return base.ClosePane();
        }
        public override int CreatePaneWindow(IntPtr hwndParent, int x, int y, int cx, int cy, out IntPtr hwnd) {
            control.SuspendLayout();
            control.Left = x;
            control.Top = y;
            control.Width = cx;
            control.Height = cy;
            control.ResumeLayout();
            control.CreateControl();

            //HACK: For some VS throws debug asserts if WS_MAXIMIZEBOX is set
            //so we'll just turn off this window style here.
            int windowStyle = (int)UnsafeNativeMethods.GetWindowLong(this.control.Handle, NativeMethods.GWL_STYLE);
			_logger.LogDebug("CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy}): windowStyle → {WindowStyle}", hwndParent, x, y, cx, cy, windowStyle);
            windowStyle = windowStyle & ~(0x00010000); //WS_MAXIMIZEBOX;
            NativeMethods.SetWindowLong(this.Control.Handle, NativeMethods.GWL_STYLE, windowStyle);
            //End of workaround

            NativeMethods.SetParent(control.Handle, hwndParent);
            hwnd = control.Handle;
			_logger.LogDebug("CreatePaneWindow(hwndParent={HwndParent},x={X},y={Y},cx={Cx},cy={Cy}): hwnd → {Hwnd}", hwndParent, x, y, cx, cy, hwnd);
            return NativeMethods.S_OK;
        }
        public override int CommitPendingEdit(out int fCommitFailed) {
            fCommitFailed = 0;
            return NativeMethods.S_OK;
        }
        public override int FDoIdle(uint grfidlef) {
            return 0;
        }
        public override void OnAppActivate(int fActive, uint dwOtherThreadID) {
        }
        public override int FQueryTerminate(int fPromptUser) {
            return 1;
        }
        public override void OnLoseActivation() {
        }
        public override IntPtr HwndGetWindow(uint dwWhich, uint dwReserved) {
            return control.Handle;
        }
        
    }


}
