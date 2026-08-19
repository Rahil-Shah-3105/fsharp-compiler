// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Designer.Interfaces;
using Microsoft.VisualStudio.Shell;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Collections;
using System.Xml;
using System.Text;
using System.Net;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    /// <summary>
    /// helper to make the editor ignore external changes
    /// </summary>
    internal class SuspendFileChanges
    {
        private string documentFileName;

        private bool isSuspending;

        private IServiceProvider site;

        private IVsDocDataFileChangeControl fileChangeControl;

        public SuspendFileChanges(IServiceProvider site, string document)
        {
			Scope.LogDebug(">>> Entering SuspendFileChanges(site={Site},document={Document})", site, document);
            this.site = site;
            this.documentFileName = document;
			Scope.LogDebug("SuspendFileChanges(site={Site},document={Document}): this.site → {Arg2}", site, document, this.site);
			Scope.LogDebug("<<< Exiting SuspendFileChanges(site={Site},document={Document})", site, document);
        }
    
        
        public void Suspend()
        {
			Scope.LogDebug(">>> Entering Suspend()");
            if (this.isSuspending)
                return;

            IntPtr docData = IntPtr.Zero;
            try
            {
                IVsRunningDocumentTable rdt = this.site.GetService(typeof(SVsRunningDocumentTable)) as IVsRunningDocumentTable;
				Scope.LogDebug("Suspend(): rdt → {Rdt}", rdt);
                
                IVsHierarchy hierarchy;
                uint itemId;
                uint docCookie;
                IVsFileChangeEx fileChange;


                if (rdt == null) return;

                ErrorHandler.ThrowOnFailure(rdt.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, this.documentFileName, out hierarchy, out itemId, out docData, out docCookie));

                if ((docCookie == (uint)ShellConstants.VSDOCCOOKIE_NIL) || docData == IntPtr.Zero)
                    return;

                fileChange = this.site.GetService(typeof(SVsFileChangeEx)) as IVsFileChangeEx;

				Scope.LogDebug("Suspend(): fileChange → {FileChange}", fileChange);
                if (fileChange != null)
                {
                    this.isSuspending = true;
					Scope.LogDebug("Suspend(): this.isSuspending → {Arg0}", this.isSuspending);
                    ErrorHandler.ThrowOnFailure(fileChange.IgnoreFile(0, this.documentFileName, (int)1));
                    if (docData != IntPtr.Zero)
                    {
                        IVsPersistDocData persistDocData = null;
						Scope.LogDebug("Suspend(): persistDocData → {PersistDocData}", persistDocData);

                        // if interface is not supported, return null
                        object unknown = Marshal.GetObjectForIUnknown(docData);
						Scope.LogDebug("Suspend(): unknown → {Unknown}", unknown);
                        if (unknown is IVsPersistDocData)
                        {
                            persistDocData = (IVsPersistDocData)unknown;
                            if (persistDocData is IVsDocDataFileChangeControl)
                            {
                                this.fileChangeControl = (IVsDocDataFileChangeControl)persistDocData;
								Scope.LogDebug("Suspend(): fileChangeControl → {FileChangeControl}", fileChangeControl);
                                if (this.fileChangeControl != null)
                                {
                                    ErrorHandler.ThrowOnFailure(this.fileChangeControl.IgnoreFileChanges(1));
                                }
                            }
                        }
                    }
                }
            }
            catch (InvalidCastException e)
            {
                Trace.WriteLine("Exception" + e.Message);
            }    
            finally
            {
                if (docData != IntPtr.Zero)
                {
                    Marshal.Release(docData);
                }
            }
			Scope.LogDebug("<<< Exiting Suspend()");
            return;
        }

        public void Resume()
        {
			Scope.LogDebug(">>> Entering Resume()");
            if (!this.isSuspending)
                return;
            IVsFileChangeEx fileChange;
            fileChange = this.site.GetService(typeof(SVsFileChangeEx)) as IVsFileChangeEx;
            if (fileChange != null)
            {
                this.isSuspending = false;
				Scope.LogDebug("Resume(): this.isSuspending → {Arg0}", this.isSuspending);
                ErrorHandler.ThrowOnFailure(fileChange.IgnoreFile(0, this.documentFileName, 0));
                if (this.fileChangeControl != null)
                {
                    ErrorHandler.ThrowOnFailure(this.fileChangeControl.IgnoreFileChanges(0));
                }
            }
			Scope.LogDebug("<<< Exiting Resume()");
        }
    }
}
