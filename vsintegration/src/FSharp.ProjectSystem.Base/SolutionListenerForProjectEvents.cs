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
    /// <summary>
    /// This class triggers the project events for "our" hierarchies.
    /// </summary>
    internal class SolutionListenerForProjectEvents : SolutionListener, IProjectEvents
    {
        /// <summary>
        /// Event raised just after the project file opened.
        /// </summary>
        public event EventHandler<AfterProjectFileOpenedEventArgs> AfterProjectFileOpened;

        /// <summary>
        /// Event raised before the project file closed.
        /// </summary>
        public event EventHandler<BeforeProjectFileClosedEventArgs> BeforeProjectFileClosed;

        public SolutionListenerForProjectEvents(IServiceProvider serviceProvider)
            : base(serviceProvider)
        {
		Scope.LogDebug(">>> Entering SolutionListenerForProjectEvents(serviceProvider={ServiceProvider})", serviceProvider);
        }
		Scope.LogDebug("<<< Exiting SolutionListenerForProjectEvents(serviceProvider={ServiceProvider})", serviceProvider);

        public override int OnAfterOpenProject(IVsHierarchy hierarchy, int added)
        {
			Scope.LogDebug(">>> Entering OnAfterOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
            IProjectEventsListener projectEventListener = hierarchy as IProjectEventsListener;
            if (projectEventListener != null && projectEventListener.IsProjectEventsListener)
            {
                this.RaiseAfterProjectFileOpened((added != 0) ? true : false);
            }

			Scope.LogDebug("<<< Exiting OnAfterOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
            return VSConstants.S_OK;
        }

        public override int OnBeforeCloseProject(IVsHierarchy hierarchy, int removed)
        {
			Scope.LogDebug(">>> Entering OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed})", hierarchy, removed);
            IProjectEventsListener projectEvents = hierarchy as IProjectEventsListener;
            if (projectEvents != null && projectEvents.IsProjectEventsListener)
            {
                this.RaiseBeforeProjectFileClosed((removed != 0) ? true : false);
            }

			Scope.LogDebug("<<< Exiting OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed})", hierarchy, removed);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Raises after project file opened event.
        /// </summary>
        /// <param name="added">True if the project is added to the solution after the solution is opened. false if the project is added to the solution while the solution is being opened.</param>
        private void RaiseAfterProjectFileOpened(bool added)
        {
			Scope.LogDebug(">>> Entering RaiseAfterProjectFileOpened(added={Added})", added);
            // Save event in temporary variable to avoid race condition.
            EventHandler<AfterProjectFileOpenedEventArgs> tempEvent = this.AfterProjectFileOpened;
            if (tempEvent != null)
            {
                tempEvent(this, new AfterProjectFileOpenedEventArgs(added));
            }
			Scope.LogDebug("<<< Exiting RaiseAfterProjectFileOpened(added={Added})", added);
        }

        


        /// <summary>
        /// Raises the before  project file closed event.
        /// </summary>
        /// <param name="removed">true if the project was removed from the solution before the solution was closed. false if the project was removed from the solution while the solution was being closed.</param>
        private void RaiseBeforeProjectFileClosed(bool removed)
        {
			Scope.LogDebug(">>> Entering RaiseBeforeProjectFileClosed(removed={Removed})", removed);
            // Save event in temporary variable to avoid race condition.
            EventHandler<BeforeProjectFileClosedEventArgs> tempEvent = this.BeforeProjectFileClosed;
            if (tempEvent != null)
            {
                tempEvent(this, new BeforeProjectFileClosedEventArgs(removed));
            }
			Scope.LogDebug("<<< Exiting RaiseBeforeProjectFileClosed(removed={Removed})", removed);
        }
    }
}
