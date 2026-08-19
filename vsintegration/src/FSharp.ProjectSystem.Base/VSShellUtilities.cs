// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using Microsoft.VisualStudio.Shell.Interop;
using System.Diagnostics;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]

    /// <summary>
    ///This class provides some useful static shell based methods. 
    /// </summary>
    internal static class UIHierarchyUtilities
    {
        /// <summary>
        /// Get reference to IVsUIHierarchyWindow interface from guid persistence slot.
        /// </summary>
        /// <param name="serviceProvider">The service provider.</param>
        /// <param name="persistenceSlot">Unique identifier for a tool window created using IVsUIShell::CreateToolWindow. 
        /// The caller of this method can use predefined identifiers that map to tool windows if those tool windows 
        /// are known to the caller. </param>
        /// <returns>A reference to an IVsUIHierarchyWindow interface.</returns>
        public static IVsUIHierarchyWindow GetUIHierarchyWindow(IServiceProvider serviceProvider, Guid persistenceSlot)
        {
			Scope.LogDebug(">>> Entering GetUIHierarchyWindow(serviceProvider={ServiceProvider},persistenceSlot={PersistenceSlot})", serviceProvider, persistenceSlot);
            if (serviceProvider == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from GetUIHierarchyWindow(serviceProvider={ServiceProvider},persistenceSlot={PersistenceSlot})", serviceProvider, persistenceSlot);
                throw new ArgumentNullException("serviceProvider");
            }

            IVsUIShell shell = serviceProvider.GetService(typeof(SVsUIShell)) as IVsUIShell;
			Scope.LogDebug("GetUIHierarchyWindow(serviceProvider={ServiceProvider},persistenceSlot={PersistenceSlot}): shell → {Shell}", serviceProvider, persistenceSlot, shell);

            Debug.Assert(shell != null, "Could not get the ui shell from the project");
            if (shell == null)
            {
				Scope.LogWarning("Throwing InvalidOperationException from GetUIHierarchyWindow(serviceProvider={ServiceProvider},persistenceSlot={PersistenceSlot})", serviceProvider, persistenceSlot);
                throw new InvalidOperationException();
            }

            object pvar = null;
            IVsWindowFrame frame = null;
            IVsUIHierarchyWindow uiHierarchyWindow = null;
			Scope.LogDebug("GetUIHierarchyWindow(serviceProvider={ServiceProvider},persistenceSlot={PersistenceSlot}): uiHierarchyWindow → {UiHierarchyWindow}", serviceProvider, persistenceSlot, uiHierarchyWindow);

            try
            {
                ErrorHandler.ThrowOnFailure(shell.FindToolWindow(0, ref persistenceSlot, out frame));
                ErrorHandler.ThrowOnFailure(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out pvar));
            }
            finally
            {
                if (pvar != null)
                {
                    uiHierarchyWindow = (IVsUIHierarchyWindow)pvar;
                }
            }

			Scope.LogDebug("<<< Exiting GetUIHierarchyWindow(serviceProvider={ServiceProvider},persistenceSlot={PersistenceSlot})", serviceProvider, persistenceSlot);
            return uiHierarchyWindow;
        }
    }
}
