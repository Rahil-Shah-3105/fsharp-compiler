// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell;
using System.Net;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class ProjectDesignerDocumentManager : DocumentManager
    {
        public ProjectDesignerDocumentManager(ProjectNode node)
            : base(node)
        {
		Scope.LogDebug(">>> Entering ProjectDesignerDocumentManager(node={Node})", node);
		Scope.LogDebug("<<< Exiting ProjectDesignerDocumentManager(node={Node})", node);
        }

        public override int Open(ref Guid logicalView, IntPtr docDataExisting, out IVsWindowFrame windowFrame, WindowFrameShowAction windowFrameAction)
        {
			Scope.LogDebug(">>> Entering Open(logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", logicalView, docDataExisting, windowFrameAction);
            Guid editorGuid = VSConstants.GUID_ProjectDesignerEditor;
			Scope.LogDebug("<<< Exiting Open(logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", logicalView, docDataExisting, windowFrameAction);
            return this.OpenWithSpecific(0, ref editorGuid, String.Empty, ref logicalView, docDataExisting, out windowFrame, windowFrameAction);
        }

        public override int OpenWithSpecific(uint editorFlags, ref Guid editorType, string physicalView, ref Guid logicalView, IntPtr docDataExisting, out IVsWindowFrame frame, WindowFrameShowAction windowFrameAction)
        {
			Scope.LogDebug(">>> Entering OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction);
            frame = null;
            Debug.Assert(editorType == VSConstants.GUID_ProjectDesignerEditor, "Cannot open project designer with guid " + editorType.ToString());
			Scope.LogDebug("OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction}): frame → {Frame}", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction, frame);


            if (this.Node == null || this.Node.ProjectMgr == null || this.Node.ProjectMgr.IsClosed)
            {
                return VSConstants.E_FAIL;
            }

            IVsUIShellOpenDocument uiShellOpenDocument = this.Node.ProjectMgr.Site.GetService(typeof(SVsUIShellOpenDocument)) as IVsUIShellOpenDocument;
			Scope.LogDebug("OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction}): uiShellOpenDocument → {UiShellOpenDocument}", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction, uiShellOpenDocument);
            IOleServiceProvider serviceProvider = this.Node.ProjectMgr.Site.GetService(typeof(IOleServiceProvider)) as IOleServiceProvider;
			Scope.LogDebug("OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction}): serviceProvider → {ServiceProvider}", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction, serviceProvider);

            if (serviceProvider != null && uiShellOpenDocument != null)
            {
                string fullPath = this.GetFullPathForDocument();
                string caption = this.GetOwnerCaption();

                IVsUIHierarchy parentHierarchy = this.Node.ProjectMgr.GetProperty((int)__VSHPROPID.VSHPROPID_ParentHierarchy) as IVsUIHierarchy;
				Scope.LogDebug("OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction}): parentHierarchy → {ParentHierarchy}", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction, parentHierarchy);

                IntPtr parentHierarchyItemId = (IntPtr)this.Node.ProjectMgr.GetProperty((int)__VSHPROPID.VSHPROPID_ParentHierarchyItemid);
				Scope.LogDebug("OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction}): parentHierarchyItemId → {ParentHierarchyItemId}", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction, parentHierarchyItemId);

                ErrorHandler.ThrowOnFailure(uiShellOpenDocument.OpenSpecificEditor(editorFlags, fullPath, ref editorType, physicalView, ref logicalView, caption, parentHierarchy, (uint)(parentHierarchyItemId.ToInt32()), docDataExisting, serviceProvider, out frame));

                if (frame != null)
                {
                    if (windowFrameAction == WindowFrameShowAction.Show)
                    {
                        ErrorHandler.ThrowOnFailure(frame.Show());
                    }
                }
            }

			Scope.LogDebug("<<< Exiting OpenWithSpecific(editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting},windowFrameAction={WindowFrameAction})", editorFlags, editorType, physicalView, logicalView, docDataExisting, windowFrameAction);
            return VSConstants.S_OK;
        }

    }
}
