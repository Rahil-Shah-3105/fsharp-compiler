// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows; 
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Collections;
using System.Text;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]

    internal abstract class SolutionListener : IVsSolutionEvents3, IVsSolutionEvents4, IDisposable
    {
        private uint eventsCookie = (uint)ShellConstants.VSCOOKIE_NIL;
        private IVsSolution solution = null;
        private IServiceProvider serviceProvider = null;
        private bool isDisposed;
        /// <summary>
        /// Defines an object that will be a mutex for this object for synchronizing thread calls.
        /// </summary>
        private static volatile object Mutex = new object();

        public SolutionListener(IServiceProvider serviceProvider)
        {
		Scope.LogDebug(">>> Entering SolutionListener(serviceProvider={ServiceProvider})", serviceProvider);

            this.serviceProvider = serviceProvider;
			Scope.LogDebug("SolutionListener(serviceProvider={ServiceProvider}): serviceProvider → {ServiceProvider1}", serviceProvider, serviceProvider);
			Scope.LogDebug("SolutionListener(serviceProvider={ServiceProvider}): this.serviceProvider → {Arg1}", serviceProvider, this.serviceProvider);
            this.solution = serviceProvider.GetService(typeof(SVsSolution)) as IVsSolution;

			Scope.LogDebug("SolutionListener(serviceProvider={ServiceProvider}): solution → {Solution}", serviceProvider, solution);
            Debug.Assert(this.solution != null, "Could not get the IVsSolution object from the services exposed by this project");

            if (this.solution == null)
            {
				Scope.LogWarning("Throwing InvalidOperationException from SolutionListener(serviceProvider={ServiceProvider})", serviceProvider);
			Scope.LogDebug("<<< Exiting SolutionListener(serviceProvider={ServiceProvider})", serviceProvider);
                throw new InvalidOperationException();
            }
        }

        public uint EventsCookie
        {
            get
            {
                return this.eventsCookie;
            }
        }

        public IVsSolution Solution
        {
            get
            {
                return this.solution;
            }
        }

        public IServiceProvider ServiceProvider
        {
            get
            {
                return this.serviceProvider;
            }
        }

        public virtual int OnAfterCloseSolution(object reserved)
        {
			Scope.LogDebug(">>> Entering OnAfterCloseSolution(reserved={Reserved})", reserved);
			Scope.LogDebug("<<< Exiting OnAfterCloseSolution(reserved={Reserved})", reserved);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterClosingChildren(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterClosingChildren(hierarchy={Hierarchy})", hierarchy);
			Scope.LogDebug("<<< Exiting OnAfterClosingChildren(hierarchy={Hierarchy})", hierarchy);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterLoadProject(IVsHierarchy stubHierarchy, IVsHierarchy realHierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterLoadProject(stubHierarchy={StubHierarchy},realHierarchy={RealHierarchy})", stubHierarchy, realHierarchy);
			Scope.LogDebug("<<< Exiting OnAfterLoadProject(stubHierarchy={StubHierarchy},realHierarchy={RealHierarchy})", stubHierarchy, realHierarchy);
            return VSConstants.E_NOTIMPL;
        }
        
        public virtual int OnAfterMergeSolution(object pUnkReserved)
        {
			Scope.LogDebug(">>> Entering OnAfterMergeSolution(pUnkReserved={PUnkReserved})", pUnkReserved);
			Scope.LogDebug("<<< Exiting OnAfterMergeSolution(pUnkReserved={PUnkReserved})", pUnkReserved);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterOpenProject(IVsHierarchy hierarchy, int added)
        {
			Scope.LogDebug(">>> Entering OnAfterOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
			Scope.LogDebug("<<< Exiting OnAfterOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterOpenSolution(object pUnkReserved, int fNewSolution)
        {
			Scope.LogDebug(">>> Entering OnAfterOpenSolution(pUnkReserved={PUnkReserved},fNewSolution={FNewSolution})", pUnkReserved, fNewSolution);
			Scope.LogDebug("<<< Exiting OnAfterOpenSolution(pUnkReserved={PUnkReserved},fNewSolution={FNewSolution})", pUnkReserved, fNewSolution);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterOpeningChildren(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterOpeningChildren(hierarchy={Hierarchy})", hierarchy);
			Scope.LogDebug("<<< Exiting OnAfterOpeningChildren(hierarchy={Hierarchy})", hierarchy);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnBeforeCloseProject(IVsHierarchy hierarchy, int removed)
        {
			Scope.LogDebug(">>> Entering OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed})", hierarchy, removed);
			Scope.LogDebug("<<< Exiting OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed})", hierarchy, removed);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnBeforeCloseSolution(object pUnkReserved)
        {
			Scope.LogDebug(">>> Entering OnBeforeCloseSolution(pUnkReserved={PUnkReserved})", pUnkReserved);
			Scope.LogDebug("<<< Exiting OnBeforeCloseSolution(pUnkReserved={PUnkReserved})", pUnkReserved);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnBeforeClosingChildren(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnBeforeClosingChildren(hierarchy={Hierarchy})", hierarchy);
			Scope.LogDebug("<<< Exiting OnBeforeClosingChildren(hierarchy={Hierarchy})", hierarchy);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnBeforeOpeningChildren(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnBeforeOpeningChildren(hierarchy={Hierarchy})", hierarchy);
			Scope.LogDebug("<<< Exiting OnBeforeOpeningChildren(hierarchy={Hierarchy})", hierarchy);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnBeforeUnloadProject(IVsHierarchy realHierarchy, IVsHierarchy rtubHierarchy)
        {
			Scope.LogDebug(">>> Entering OnBeforeUnloadProject(realHierarchy={RealHierarchy},rtubHierarchy={RtubHierarchy})", realHierarchy, rtubHierarchy);
			Scope.LogDebug("<<< Exiting OnBeforeUnloadProject(realHierarchy={RealHierarchy},rtubHierarchy={RtubHierarchy})", realHierarchy, rtubHierarchy);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnQueryCloseProject(IVsHierarchy hierarchy, int removing, ref int cancel)
        {
			Scope.LogDebug(">>> Entering OnQueryCloseProject(hierarchy={Hierarchy},removing={Removing},cancel={Cancel})", hierarchy, removing, cancel);
			Scope.LogDebug("<<< Exiting OnQueryCloseProject(hierarchy={Hierarchy},removing={Removing},cancel={Cancel})", hierarchy, removing, cancel);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnQueryCloseSolution(object pUnkReserved, ref int cancel)
        {
			Scope.LogDebug(">>> Entering OnQueryCloseSolution(pUnkReserved={PUnkReserved},cancel={Cancel})", pUnkReserved, cancel);
			Scope.LogDebug("<<< Exiting OnQueryCloseSolution(pUnkReserved={PUnkReserved},cancel={Cancel})", pUnkReserved, cancel);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int cancel)
        {
			Scope.LogDebug(">>> Entering OnQueryUnloadProject(pRealHierarchy={PRealHierarchy},cancel={Cancel})", pRealHierarchy, cancel);
			Scope.LogDebug("<<< Exiting OnQueryUnloadProject(pRealHierarchy={PRealHierarchy},cancel={Cancel})", pRealHierarchy, cancel);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterAsynchOpenProject(IVsHierarchy hierarchy, int added)
        {
			Scope.LogDebug(">>> Entering OnAfterAsynchOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
			Scope.LogDebug("<<< Exiting OnAfterAsynchOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterChangeProjectParent(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterChangeProjectParent(hierarchy={Hierarchy})", hierarchy);
			Scope.LogDebug("<<< Exiting OnAfterChangeProjectParent(hierarchy={Hierarchy})", hierarchy);
            return VSConstants.E_NOTIMPL;
        }

        public virtual int OnAfterRenameProject(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterRenameProject(hierarchy={Hierarchy})", hierarchy);
			Scope.LogDebug("<<< Exiting OnAfterRenameProject(hierarchy={Hierarchy})", hierarchy);
            return VSConstants.E_NOTIMPL;
        }

        /// <summary>
        /// Fired before a project is moved from one parent to another in the solution explorer
        /// </summary>
        public virtual int OnQueryChangeProjectParent(IVsHierarchy hierarchy, IVsHierarchy newParentHier, ref int cancel)
        {
			Scope.LogDebug(">>> Entering OnQueryChangeProjectParent(hierarchy={Hierarchy},newParentHier={NewParentHier},cancel={Cancel})", hierarchy, newParentHier, cancel);
			Scope.LogDebug("<<< Exiting OnQueryChangeProjectParent(hierarchy={Hierarchy},newParentHier={NewParentHier},cancel={Cancel})", hierarchy, newParentHier, cancel);
            return VSConstants.E_NOTIMPL;
        }

        public void Dispose()
        {
			Scope.LogDebug(">>> Entering Dispose()");
            this.Dispose(true);
            GC.SuppressFinalize(this);
			Scope.LogDebug("<<< Exiting Dispose()");
        }

        public void Init()
        {
			Scope.LogDebug(">>> Entering Init()");
            if (this.solution != null)
            {
                this.solution.AdviseSolutionEvents(this, out this.eventsCookie);
            }
			Scope.LogDebug("<<< Exiting Init()");
        }

        /// <summary>
        /// The method that does the cleanup.
        /// </summary>
        /// <param name="disposing"></param>
        public virtual void Dispose(bool disposing)
        {
			Scope.LogDebug(">>> Entering Dispose(disposing={Disposing})", disposing);
            // Everybody can go here.
            if (!this.isDisposed)
            {
                // Synchronize calls to the Dispose simultaneously.
                lock (Mutex)
                {
                    if (!this.isDisposed)
                    {
                        if (disposing && this.eventsCookie != (uint)ShellConstants.VSCOOKIE_NIL && this.solution != null)
                        {
                            this.solution.UnadviseSolutionEvents((uint)this.eventsCookie);
                            this.eventsCookie = (uint)ShellConstants.VSCOOKIE_NIL;
                        }

                        this.isDisposed = true;
						Scope.LogDebug("Dispose(disposing={Disposing}): this.isDisposed → {Arg1}", disposing, this.isDisposed);
                    }
                }
            }
			Scope.LogDebug("<<< Exiting Dispose(disposing={Disposing})", disposing);
        }
    }
}
