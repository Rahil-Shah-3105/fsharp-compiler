// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

#if DOCUMENT_PROPERTIES
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using System.ComponentModel;
using Ole = Microsoft.VisualStudio.OLE.Interop;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService {
private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

/// <summary>
/// This class can be used as a base class for document properties which are 
/// displayed in the Properties Window when the document is active.  Simply add
/// some public properties and they will show up in the properties window.  
/// </summary>
    internal abstract class DocumentProperties : LocalizableProperties, ISelectionContainer, IDisposable {
        internal CodeWindowManager mgr;
        internal IVsTrackSelectionEx tracker;
        private bool visible;

        protected DocumentProperties(CodeWindowManager mgr) {
			_logger.LogDebug(">>> Entering DocumentProperties(mgr={Mgr})", mgr);
            this.mgr = mgr;
            this.visible = true;
			_logger.LogDebug("DocumentProperties(mgr={Mgr}): this.mgr → {Arg1}", mgr, this.mgr);
			_logger.LogDebug("DocumentProperties(mgr={Mgr}): this.visible → {Arg1}", mgr, this.visible);
			_logger.LogDebug("DocumentProperties(mgr={Mgr}): mgr → {Mgr1}", mgr, mgr);
            if (mgr != null) {
                IOleServiceProvider sp = mgr.CodeWindow as IOleServiceProvider;
				_logger.LogDebug("DocumentProperties(mgr={Mgr}): sp → {Sp}", mgr, sp);
                if (sp != null) {
                    ServiceProvider site = new ServiceProvider(sp);
					_logger.LogDebug("DocumentProperties(mgr={Mgr}): site → {Site}", mgr, site);
                    this.tracker = site.GetService(typeof(SVsTrackSelectionEx)) as IVsTrackSelectionEx;
					_logger.LogDebug("DocumentProperties(mgr={Mgr}): tracker → {Tracker}", mgr, tracker);
                }
            }
			_logger.LogDebug("<<< Exiting DocumentProperties(mgr={Mgr})", mgr);
        }

        [BrowsableAttribute(false)]
        public bool Visible {
            get { return this.visible; }
            set { if (this.visible != value) { this.visible = value; Refresh(); } }
        }

        /// <summary>
        /// Call this method when you want the document properties window updated with new information.
        /// </summary>
        public void Refresh() {
			_logger.LogDebug(">>> Entering Refresh()");
            if (this.tracker != null && this.visible) {
                NativeMethods.ThrowOnFailure(tracker.OnSelectChange(this));
            }
			_logger.LogDebug("<<< Exiting Refresh()");
        }

        /// This is not a property because all public properties show up in the Properties window.
        internal ISource GetSource() {
			_logger.LogDebug(">>> Entering GetSource()");
            if (this.mgr == null) return null;
			_logger.LogDebug("<<< Exiting GetSource()");
            return this.mgr.Source;
        }

        /// This is not a property because all public properties show up in the Properties window.
        public CodeWindowManager GetCodeWindowManager() {
			_logger.LogDebug(">>> Entering GetCodeWindowManager()");
			_logger.LogDebug("<<< Exiting GetCodeWindowManager()");
            return this.mgr;
        }

        public void Close() {
			_logger.LogDebug(">>> Entering Close()");
            if (this.tracker != null && this.visible)
                NativeMethods.ThrowOnFailure(tracker.OnSelectChange(null));

            this.Dispose(true);
			_logger.LogDebug("<<< Exiting Close()");
        }

        public void Dispose() {
			_logger.LogDebug(">>> Entering Dispose()");
            Dispose(true);
            // This object will be cleaned up by the Dispose method.
            // Therefore, you should call GC.SuppressFinalize
            GC.SuppressFinalize(this);
			_logger.LogDebug("Dispose(disposing={Disposing}): mgr → {Mgr}", disposing, mgr);
			_logger.LogDebug("<<< Exiting Dispose()");
        }


        protected virtual void Dispose(bool disposing) {
			_logger.LogDebug(">>> Entering Dispose(disposing={Disposing})", disposing);
            // If disposing equals true, dispose all managed 
            // and unmanaged resources.
            if (disposing) {
                // Dispose managed resources.
                
            }
            this.tracker = null;
			_logger.LogDebug("Dispose(disposing={Disposing}): tracker → {Tracker}", disposing, tracker);
			_logger.LogDebug("Dispose(disposing={Disposing}): this.tracker → {Arg1}", disposing, this.tracker);
            this.mgr = null;
			_logger.LogDebug("<<< Exiting Dispose(disposing={Disposing})", disposing);
        }

        ~DocumentProperties() {
            Dispose(false);
        }

        public virtual int CountObjects(uint flags, out uint pc) {
			_logger.LogDebug(">>> Entering CountObjects(flags={Flags})", flags);
            pc = this.visible ? (uint)1 : (uint)0;
			_logger.LogDebug("CountObjects(flags={Flags}): pc → {Pc}", flags, pc);
			_logger.LogDebug("<<< Exiting CountObjects(flags={Flags})", flags);
            return NativeMethods.S_OK;
        }
        public virtual int GetObjects(uint flags, uint count, object[] ppUnk) {
			_logger.LogDebug(">>> Entering GetObjects(flags={Flags},count={Count},ppUnk={PpUnk})", flags, count, ppUnk);
            if (count == 1) {
                ppUnk[0] = this;
            }
			_logger.LogDebug("<<< Exiting GetObjects(flags={Flags},count={Count},ppUnk={PpUnk})", flags, count, ppUnk);
            return NativeMethods.S_OK;
        }
        public virtual int SelectObjects(uint sel, object[] selobj, uint flags) {
			_logger.LogDebug(">>> Entering SelectObjects(sel={Sel},selobj={Selobj},flags={Flags})", sel, selobj, flags);
            // nop
			_logger.LogDebug("<<< Exiting SelectObjects(sel={Sel},selobj={Selobj},flags={Flags})", sel, selobj, flags);
            return NativeMethods.S_OK;
        }
    }

}
#endif
