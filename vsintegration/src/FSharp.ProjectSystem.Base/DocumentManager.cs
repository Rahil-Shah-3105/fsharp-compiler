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
    /// This abstract class handles opening, saving of items in the hierarchy.
    /// </summary>
    internal abstract class DocumentManager
    {
        private HierarchyNode node = null;

        public HierarchyNode Node
        {
            get
            {
                return this.node;
            }
        }

        public DocumentManager(HierarchyNode node)
        {
			Scope.LogDebug(">>> Entering DocumentManager(node={Node})", node);
            this.node = node;
			Scope.LogDebug("DocumentManager(node={Node}): this.node → {Arg1}", node, this.node);
			Scope.LogDebug("DocumentManager(node={Node}): node → {Node1}", node, node);
			Scope.LogDebug("<<< Exiting DocumentManager(node={Node})", node);
        }

        /// <summary>
        /// Open a document using the standard editor. This method has no implementation since a document is abstract in this context
        /// </summary>
        /// <param name="logicalView">In MultiView case determines view to be activated by IVsMultiViewDocumentView. For a list of logical view GUIDS, see constants starting with LOGVIEWID_ defined in NativeMethods class</param>
        /// <param name="docDataExisting">IntPtr to the IUnknown interface of the existing document data object</param>
        /// <param name="windowFrame">A reference to the window frame that is mapped to the document</param>
        /// <param name="windowFrameAction">Determine the UI action on the document window</param>
        /// <returns>NotImplementedException</returns>
        /// <remarks>See FileDocumentManager class for an implementation of this method</remarks>
        public virtual int Open(ref Guid logicalView, IntPtr docDataExisting, out IVsWindowFrame windowFrame, WindowFrameShowAction windowFrameAction)
        {
			Scope.LogDebug(">>> Entering Open(logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", logicalView, docDataExisting, windowFrameAction);
			Scope.LogWarning("Throwing NotImplementedException from Open(logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", logicalView, docDataExisting, windowFrameAction);
			Scope.LogDebug("<<< Exiting Open(logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", logicalView, docDataExisting, windowFrameAction);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Open a document using a specific editor. This method has no implementation.
        /// </summary>
        /// <param name="editorFlags">Specifies actions to take when opening a specific editor. Possible editor flags are defined in the enumeration Microsoft.VisualStudio.Shell.Interop.__VSOSPEFLAGS</param>
        /// <param name="editorType">Unique identifier of the editor type</param>
        /// <param name="physicalView">Name of the physical view. If null, the environment calls MapLogicalView on the editor factory to determine the physical view that corresponds to the logical view. In this case, null does not specify the primary view, but rather indicates that you do not know which view corresponds to the logical view</param>
        /// <param name="logicalView">In MultiView case determines view to be activated by IVsMultiViewDocumentView. For a list of logical view GUIDS, see constants starting with LOGVIEWID_ defined in NativeMethods class</param>
        /// <param name="docDataExisting">IntPtr to the IUnknown interface of the existing document data object</param>
        /// <param name="frame">A reference to the window frame that is mapped to the document</param>
        /// <param name="windowFrameAction">Determine the UI action on the document window</param>
        /// <returns>NotImplementedException</returns>
        /// <remarks>See FileDocumentManager for an implementation of this method</remarks>
        public virtual int OpenWithSpecific(uint editorFlags, ref Guid editorType, string physicalView, ref Guid logicalView, IntPtr docDataExisting, out IVsWindowFrame frame, WindowFrameShowAction windowFrameAction)
        {
			Scope.LogDebug(">>> Entering OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction);
			Scope.LogWarning("Throwing NotImplementedException from OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction);
			Scope.LogDebug("<<< Exiting OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Close an open document window
        /// </summary>
        /// <param name="closeFlag">Decides how to close the document</param>
        /// <returns>S_OK if successful, otherwise an error is returned</returns>
        public virtual int Close(__FRAMECLOSE closeFlag)
        {
			Scope.LogDebug(">>> Entering Close(closeFlag={CloseFlag})", closeFlag);
            if (this.node == null || this.node.ProjectMgr == null || this.node.ProjectMgr.IsClosed)
            {
                return VSConstants.E_FAIL;
            }

            // Get info about the document
            bool isDirty, isOpen, isOpenedByUs;
            uint docCookie;
            IVsPersistDocData ppIVsPersistDocData;
            this.GetDocInfo(out isOpen, out isDirty, out isOpenedByUs, out docCookie, out ppIVsPersistDocData);

            if (isOpenedByUs)
            {
                IVsUIShellOpenDocument shell = this.Node.ProjectMgr.Site.GetService(typeof(IVsUIShellOpenDocument)) as IVsUIShellOpenDocument;
				Scope.LogDebug("Close(closeFlag={CloseFlag}): shell → {Shell}", closeFlag, shell);
                Guid logicalView = Guid.Empty;
                uint grfIDO = 0;
                IVsUIHierarchy pHierOpen;
                uint[] itemIdOpen = new uint[1];
                IVsWindowFrame windowFrame;
                int fOpen;
                ErrorHandler.ThrowOnFailure(shell.IsDocumentOpen(this.Node.ProjectMgr.InteropSafeIVsUIHierarchy, this.Node.ID, this.Node.Url, ref logicalView, grfIDO, out pHierOpen, itemIdOpen, out windowFrame, out fOpen));

                if (windowFrame != null)
                {
                    docCookie = 0;
					Scope.LogDebug("Close(closeFlag={CloseFlag}): docCookie → {DocCookie}", closeFlag, docCookie);
                    return windowFrame.CloseFrame((uint)closeFlag);
                }
            }

			Scope.LogDebug("<<< Exiting Close(closeFlag={CloseFlag})", closeFlag);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Silently saves an open document
        /// </summary>
        /// <param name="saveIfDirty">Save the open document only if it is dirty</param>
        /// <remarks>The call to SaveDocData may return Microsoft.VisualStudio.Shell.Interop.PFF_RESULTS.STG_S_DATALOSS to indicate some characters could not be represented in the current codepage</remarks>
        public virtual void Save(bool saveIfDirty)
        {
			Scope.LogDebug(">>> Entering Save(saveIfDirty={SaveIfDirty})", saveIfDirty);
            bool isDirty, isOpen, isOpenedByUs;
            uint docCookie;
            IVsPersistDocData persistDocData;
            this.GetDocInfo(out isOpen, out isDirty, out isOpenedByUs, out docCookie, out persistDocData);
            if (isDirty && saveIfDirty && persistDocData != null)
            {
                string name;
                int cancelled;
                ErrorHandler.ThrowOnFailure(persistDocData.SaveDocData(VSSAVEFLAGS.VSSAVE_SilentSave, out name, out cancelled));
            }
			Scope.LogDebug("<<< Exiting Save(saveIfDirty={SaveIfDirty})", saveIfDirty);
        }

        /// <summary>
        /// Get document properties from RDT
        /// </summary>
        public void GetDocInfo(
            out bool isOpen,     // true if the doc is opened
            out bool isDirty,    // true if the doc is dirty
            out bool isOpenedByUs, // true if opened by our project
            out uint docCookie, // VSDOCCOOKIE if open
            out IVsPersistDocData persistDocData)
        {
			Scope.LogDebug(">>> Entering GetDocInfo(isDirty={IsDirty},isOpenedByUs={IsOpenedByUs},docCookie=<redacted>,persistDocData={PersistDocData})", isDirty, isOpenedByUs, persistDocData);
            isOpen = isDirty = isOpenedByUs = false;
            docCookie = (uint)ShellConstants.VSDOCCOOKIE_NIL;
			Scope.LogDebug("GetDocInfo(isDirty={IsDirty},isOpenedByUs={IsOpenedByUs},docCookie=<redacted>,persistDocData={PersistDocData}): docCookie → {DocCookie1}", isDirty, isOpenedByUs, persistDocData, docCookie);
			Scope.LogDebug("GetDocInfo(isDirty={IsDirty},isOpenedByUs={IsOpenedByUs},docCookie=<redacted>,persistDocData={PersistDocData}): isOpen → {IsOpen}", isDirty, isOpenedByUs, persistDocData, isOpen);
            persistDocData = null;

            if (this.node == null || this.node.ProjectMgr == null || this.node.ProjectMgr.IsClosed)
            {
                return;
            }

            IVsHierarchy hierarchy;
            uint vsitemid = VSConstants.VSITEMID_NIL;

            VsShellUtilities.GetRDTDocumentInfo(this.node.ProjectMgr.Site, this.node.Url, out hierarchy, out vsitemid, out persistDocData, out docCookie);

            if (hierarchy == null || docCookie == (uint)ShellConstants.VSDOCCOOKIE_NIL)
            {
                return;
            }

            isOpen = true;
            // check if the doc is opened by another project
            if (Utilities.IsSameComObject(this.node.ProjectMgr, hierarchy))
            {
                isOpenedByUs = true;
            }

            if (persistDocData != null)
            {
                int isDocDataDirty;
                ErrorHandler.ThrowOnFailure(persistDocData.IsDocDataDirty(out isDocDataDirty));
                isDirty = (isDocDataDirty != 0);
            }
			Scope.LogDebug("<<< Exiting GetDocInfo(isDirty={IsDirty},isOpenedByUs={IsOpenedByUs},docCookie=<redacted>,persistDocData={PersistDocData})", isDirty, isOpenedByUs, persistDocData);
        }

        public string GetOwnerCaption()
        {
			Scope.LogDebug(">>> Entering GetOwnerCaption()");
            Debug.Assert(this.node != null, "No node has been initialized for the document manager");

            object pvar;
            ErrorHandler.ThrowOnFailure(this.node.GetProperty(this.node.ID, (int)__VSHPROPID.VSHPROPID_Caption, out pvar));

			Scope.LogDebug("<<< Exiting GetOwnerCaption()");
            return (pvar as string);
        }

        public void CloseWindowFrame(ref IVsWindowFrame windowFrame)
        {
			Scope.LogDebug(">>> Entering CloseWindowFrame(windowFrame={WindowFrame})", windowFrame);
            if (windowFrame != null)
            {
                try
                {
                    ErrorHandler.ThrowOnFailure(windowFrame.CloseFrame(0));
                }
                finally
                {
                    windowFrame = null;
                }
            }
			Scope.LogDebug("<<< Exiting CloseWindowFrame(windowFrame={WindowFrame})", windowFrame);
        }

        public string GetFullPathForDocument()
        {
			Scope.LogDebug(">>> Entering GetFullPathForDocument()");
            string fullPath = String.Empty;

			Scope.LogDebug("GetFullPathForDocument(): fullPath → {FullPath}", fullPath);
            Debug.Assert(this.node != null, "No node has been initialized for the document manager");

            // Get the URL representing the item
            fullPath = this.node.GetMkDocument();

            Debug.Assert(!String.IsNullOrEmpty(fullPath), "Could not retrieve the fullpath for the node" + this.Node.ID.ToString(CultureInfo.CurrentCulture));
			Scope.LogDebug("<<< Exiting GetFullPathForDocument()");
            return fullPath;
        }

        /// <summary>
        /// Updates the caption for all windows associated to the document.
        /// </summary>
        /// <param name="site">The service provider.</param>
        /// <param name="caption">The new caption.</param>
        /// <param name="docData">The IUnknown interface to a document data object associated with a registered document.</param>
        public static void UpdateCaption(IServiceProvider site, string caption, IntPtr docData)
        {
			Scope.LogDebug(">>> Entering UpdateCaption(site={Site},caption={Caption},docData={DocData})", site, caption, docData);
            if (site == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from UpdateCaption(site={Site},caption={Caption},docData={DocData})", site, caption, docData);
                throw new ArgumentNullException("site");
            }

            if (String.IsNullOrEmpty(caption))
            {
				Scope.LogWarning("Throwing ArgumentException from UpdateCaption(site={Site},caption={Caption},docData={DocData})", site, caption, docData);
                throw new ArgumentException(SR.GetString(SR.ParameterCannotBeNullOrEmpty, CultureInfo.CurrentUICulture), "caption");
            }

            IVsUIShell uiShell = site.GetService(typeof(SVsUIShell)) as IVsUIShell;
			Scope.LogDebug("UpdateCaption(site={Site},caption={Caption},docData={DocData}): uiShell → {UiShell}", site, caption, docData, uiShell);

            // We need to tell the windows to update their captions. 
            IEnumWindowFrames windowFramesEnum;
            ErrorHandler.ThrowOnFailure(uiShell.GetDocumentWindowEnum(out windowFramesEnum));
            IVsWindowFrame[] windowFrames = new IVsWindowFrame[1];
            uint fetched;
            while (windowFramesEnum.Next(1, windowFrames, out fetched) == VSConstants.S_OK && fetched == 1)
            {
                IVsWindowFrame windowFrame = windowFrames[0];
                object data;
                ErrorHandler.ThrowOnFailure(windowFrame.GetProperty((int)__VSFPROPID.VSFPROPID_DocData, out data));
                IntPtr ptr = Marshal.GetIUnknownForObject(data);
				Scope.LogDebug("UpdateCaption(site={Site},caption={Caption},docData={DocData}): ptr → {Ptr}", site, caption, docData, ptr);
                try
                {
                    if (ptr == docData)
                    {
                        ErrorHandler.ThrowOnFailure(windowFrame.SetProperty((int)__VSFPROPID.VSFPROPID_OwnerCaption, caption));
                    }
                }
                finally
                {
                    if (ptr != IntPtr.Zero)
                    {
                        Marshal.Release(ptr);
                    }
                }
            }
			Scope.LogDebug("<<< Exiting UpdateCaption(site={Site},caption={Caption},docData={DocData})", site, caption, docData);
        }

        /// <summary>
        /// Rename document in the running document table from oldName to newName.
        /// </summary>
        /// <param name="site">The service provider.</param>
        /// <param name="oldName">Full path to the old name of the document.</param>        
        /// <param name="newName">Full path to the new name of the document.</param>        
        /// <param name="newItemId">The new item id of the document</param>        
        public static void RenameDocument(IServiceProvider site, string oldName, string newName, uint newItemId)
        {
			Scope.LogDebug(">>> Entering RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId})", site, oldName, newName, newItemId);
            if (site == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId})", site, oldName, newName, newItemId);
                throw new ArgumentNullException("site");
            }

            if (String.IsNullOrEmpty(oldName))
            {
				Scope.LogWarning("Throwing ArgumentException from RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId})", site, oldName, newName, newItemId);
                throw new ArgumentException(SR.GetString(SR.ParameterCannotBeNullOrEmpty, CultureInfo.CurrentUICulture), "oldName");
            }

            if (String.IsNullOrEmpty(newName))
            {
                throw new ArgumentException(SR.GetString(SR.ParameterCannotBeNullOrEmpty, CultureInfo.CurrentUICulture), "newName");
            }

            if (newItemId == VSConstants.VSITEMID_NIL)
            {
                throw new ArgumentNullException("newItemId");
            }

            IVsRunningDocumentTable pRDT = site.GetService(typeof(SVsRunningDocumentTable)) as IVsRunningDocumentTable;
			Scope.LogDebug("RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId}): pRDT → {PRDT}", site, oldName, newName, newItemId, pRDT);

            if (pRDT == null) return;

            IVsHierarchy pIVsHierarchy;
            uint itemId;
            IntPtr docData = IntPtr.Zero;
            uint uiVsDocCookie;
            try
            {
                int hr = pRDT.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, oldName, out pIVsHierarchy, out itemId, out docData, out uiVsDocCookie);
				Scope.LogDebug("RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId}): hr → {Hr}", site, oldName, newName, newItemId, hr);
                ErrorHandler.ThrowOnFailure(hr);

                if (pIVsHierarchy == null)
                {
                    // the doc is not in the RDT yet, e.g. user never opened this doc.
                    // nothing to do then.
                }
                else
                {
                    IntPtr pUnk = Marshal.GetIUnknownForObject(pIVsHierarchy);
					Scope.LogDebug("RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId}): pUnk → {PUnk}", site, oldName, newName, newItemId, pUnk);
                    Guid iid = typeof(IVsHierarchy).GUID;
					Scope.LogDebug("RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId}): iid → {Iid}", site, oldName, newName, newItemId, iid);
                    IntPtr pHier;
                    Marshal.QueryInterface(pUnk, ref iid, out pHier);
                    try
                    {
                        ErrorHandler.ThrowOnFailure(pRDT.RenameDocument(oldName, newName, pHier, newItemId));
                    }
                    finally
                    {
                        if (pHier != IntPtr.Zero)
                            Marshal.Release(pHier);
                        if (pUnk != IntPtr.Zero)
                            Marshal.Release(pUnk);
                    }
                }
            }
            finally
            {
                if (docData != IntPtr.Zero)
                {
                    Marshal.Release(docData);
                }
            }
			Scope.LogDebug("<<< Exiting RenameDocument(site={Site},oldName={OldName},newName={NewName},newItemId={NewItemId})", site, oldName, newName, newItemId);
        }
    }
}