// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Runtime.InteropServices;
using System.Collections;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;
using VsCommands = Microsoft.VisualStudio.VSConstants.VSStd97CmdID;
using VsCommands2K = Microsoft.VisualStudio.VSConstants.VSStd2KCmdID;
using System.Security.Permissions;


namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    [CLSCompliant(false), ComVisible(true)]
    public abstract class ReferenceNode : HierarchyNode
    {
        public delegate void CannotAddReferenceErrorMessage();

        internal ReferenceNode(ProjectNode root, ProjectElement element)
            : base(root, element)
        {
			Scope.LogDebug(">>> Entering ReferenceNode(root={Root},element={Element})", root, element);
            this.ExcludeNodeFromScc = true;
			Scope.LogDebug("ReferenceNode(root={Root}): this.ExcludeNodeFromScc → {Arg1}", root, this.ExcludeNodeFromScc);
			Scope.LogDebug("<<< Exiting ReferenceNode(root={Root},element={Element})", root, element);
			Scope.LogDebug("ReferenceNode(root={Root},element={Element}): this.ExcludeNodeFromScc → {Arg2}", root, element, this.ExcludeNodeFromScc);
        }

        internal ReferenceNode(ProjectNode root)
            : base(root)
        {
            this.ExcludeNodeFromScc = true;
        }

        public override int MenuCommandId
        {
            get { return VsMenus.IDM_VS_CTXT_REFERENCE; }
        }

        public override Guid ItemTypeGuid
        {
            get { return Guid.Empty; }
        }

        public override string Url
        {
            get
            {
                return String.Empty;
            }
        }

        public override string Caption
        {
            get
            {
                return String.Empty;
            }
        }

        public override NodeProperties CreatePropertiesObject()
        {
			Scope.LogDebug(">>> Entering CreatePropertiesObject()");
			Scope.LogDebug("<<< Exiting CreatePropertiesObject()");
            return new ReferenceNodeProperties(this);
        }

        /// <summary>
        /// Get an instance of the automation object for ReferenceNode
        /// </summary>
        /// <returns>An instance of Automation.OAReferenceItem type if succeeded</returns>
        public override object GetAutomationObject()
        {
			Scope.LogDebug(">>> Entering GetAutomationObject()");
            if (this.ProjectMgr == null || this.ProjectMgr.IsClosed)
            {
			Scope.LogDebug("<<< Exiting GetAutomationObject()");
                return null;
            }

            return new Automation.OAReferenceItem(this.ProjectMgr.GetAutomationObject() as Automation.OAProject, this);
        }

        /// <summary>
        /// Disable inline editing of Caption of a ReferenceNode
        /// </summary>
        /// <returns>null</returns>
        public override string GetEditLabel()
        {
			Scope.LogDebug(">>> Entering GetEditLabel()");
			Scope.LogDebug("<<< Exiting GetEditLabel()");
            return null;
        }


        public override object GetIconHandle(bool open)
        {
			Scope.LogDebug(">>> Entering GetIconHandle(open={Open})", open);
            int offset = (this.CanShowDefaultIcon() ? (int)ProjectNode.ImageName.Reference : (int)ProjectNode.ImageName.DanglingReference);
			Scope.LogDebug("GetIconHandle(open={Open}): offset → {Offset}", open, offset);
			Scope.LogDebug("<<< Exiting GetIconHandle(open={Open})", open);
            return this.ProjectMgr.ImageHandler.GetIconHandle(offset);
        }

        /// <summary>
        /// This method is called by the interface method GetMkDocument to specify the item moniker.
        /// </summary>
        /// <returns>The moniker for this item</returns>
        public override string GetMkDocument()
        {
			Scope.LogDebug(">>> Entering GetMkDocument()");
			Scope.LogDebug("<<< Exiting GetMkDocument()");
            return this.Url;
        }

        /// <summary>
        /// Not supported.
        /// </summary>
        public override int ExcludeFromProject()
        {
			Scope.LogDebug(">>> Entering ExcludeFromProject()");
			Scope.LogDebug("<<< Exiting ExcludeFromProject()");
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>
        /// References node cannot be dragged.
        /// </summary>
        /// <returns>A stringbuilder.</returns>
        public override StringBuilder PrepareSelectedNodesForClipBoard()
        {
			Scope.LogDebug(">>> Entering PrepareSelectedNodesForClipBoard()");
			Scope.LogDebug("<<< Exiting PrepareSelectedNodesForClipBoard()");
            return null;
        }

        public override void DoDefaultAction()
        {
			Scope.LogDebug(">>> Entering DoDefaultAction()");
            this.ShowObjectBrowser();
			Scope.LogDebug("<<< Exiting DoDefaultAction()");
        }

        public virtual bool CanBeReferencedFromFSI()
        {
			Scope.LogDebug(">>> Entering CanBeReferencedFromFSI()");
			Scope.LogDebug("<<< Exiting CanBeReferencedFromFSI()");
            return false;
        }

        public virtual string GetReferenceForFSI()
        {
			Scope.LogDebug(">>> Entering GetReferenceForFSI()");
			Scope.LogDebug("<<< Exiting GetReferenceForFSI()");
            return null;
        }

        internal override int QueryStatusOnNode(Guid cmdGroup, uint cmd, IntPtr pCmdText, ref QueryStatusResult result)
        {
			Scope.LogDebug(">>> Entering QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result})", cmdGroup, cmd, pCmdText, result);
            if (cmdGroup == VsMenus.guidStandardCommandSet2K)
            {
                if ((VsCommands2K)cmd == VsCommands2K.QUICKOBJECTSEARCH)
                {
                    result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                    return VSConstants.S_OK;
                }
            }
            else if (cmdGroup == VSProjectConstants.FSharpSendThisReferenceToInteractiveCmd.Guid && cmd == VSProjectConstants.FSharpSendThisReferenceToInteractiveCmd.ID)
            {
                if (CanBeReferencedFromFSI())
                {
                    result |= QueryStatusResult.SUPPORTED; 
                    if (GetReferenceForFSI() != null)
                    {
                        result |= QueryStatusResult.ENABLED;
                    }
                }
                
                return VSConstants.S_OK;
            }
            else
            {
			Scope.LogDebug("<<< Exiting QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result})", cmdGroup, cmd, pCmdText, result);
                return (int)OleConstants.OLECMDERR_E_UNKNOWNGROUP;
            }
            return base.QueryStatusOnNode(cmdGroup, cmd, pCmdText, ref result);
        }

        public override int ExecCommandOnNode(Guid cmdGroup, uint cmd, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
			Scope.LogDebug(">>> Entering ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
            if (cmdGroup == VsMenus.guidStandardCommandSet2K)
            {
                if ((VsCommands2K)cmd == VsCommands2K.QUICKOBJECTSEARCH)
                {
                    return this.ShowObjectBrowser();
                }
            }
            else if (cmdGroup == VSProjectConstants.FSharpSendThisReferenceToInteractiveCmd.Guid && cmd == VSProjectConstants.FSharpSendThisReferenceToInteractiveCmd.ID)
            {
                var reference = GetReferenceForFSI();
				Scope.LogDebug("ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): reference → {Reference}", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut, reference);
                if (reference != null)
                {
                    ProjectMgr.SendReferencesToFSI(new[] { reference });
                }
			Scope.LogDebug("<<< Exiting ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
                return VSConstants.S_OK;
            }
            return base.ExecCommandOnNode(cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);

        }

        /// <summary>
        /// If this is a managed assembly that has been resolved, its simple name.  Else if this is project reference, the filename (sans path/extension).  Else string.Empty.
        /// This is only used in the "IsAlreadyAdded" logic to prevent adding two references to same-named assemblies via the VS UI.
        /// </summary>
        public virtual string SimpleName
        {
            get
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Links a reference node to the project and hierarchy.  Returns true if succeeds, false otherwise.
        /// </summary>
        public virtual bool AddReference()
        {
			Scope.LogDebug(">>> Entering AddReference()");
            ReferenceContainerNode referencesFolder = this.ProjectMgr.FindChild(ReferenceContainerNode.ReferencesNodeVirtualName) as ReferenceContainerNode;
            Debug.Assert(referencesFolder != null, "Could not find the References node");
			Scope.LogDebug("AddReference(): referencesFolder → {ReferencesFolder}", referencesFolder);


            var checkResult = CheckIfCanAddReference();
			Scope.LogDebug("AddReference(): checkResult → {CheckResult}", checkResult);
            if (!checkResult.Ok)
            {
                if (!string.IsNullOrEmpty(checkResult.Message))
                {
					Scope.LogWarning("Throwing InvalidOperationException from AddReference()");
                    throw new InvalidOperationException(checkResult.Message);
                }
                return false;
            }

            // Link the node to the project file.
            this.BindReferenceData();

            // At this point force the item to be refreshed
            this.ItemNode.RefreshProperties();

            referencesFolder.AddChild(this);

			Scope.LogDebug("<<< Exiting AddReference()");
            return true;
        }

        /// <summary>
        /// Refreshes a reference by re-resolving it and redrawing the icon.
        /// </summary>
        internal virtual void RefreshReference(BuildResult buildResult)
        {
			Scope.LogDebug(">>> Entering RefreshReference(buildResult={BuildResult})", buildResult);
            this.ResolveReference(buildResult);
            this.ReDraw(UIHierarchyElement.Icon);
			Scope.LogDebug("<<< Exiting RefreshReference(buildResult={BuildResult})", buildResult);
        }

        /// <summary>
        /// Resolves references.
        /// </summary>
        internal virtual void ResolveReference(BuildResult buildResult)
        {
		Scope.LogDebug(">>> Entering ResolveReference(buildResult={BuildResult})", buildResult);

		Scope.LogDebug("<<< Exiting ResolveReference(buildResult={BuildResult})", buildResult);
        }

        /// <summary>
        /// Validates that a reference can be added.
        /// </summary>
        /// <returns>Success if the reference can be added.</returns>
        internal virtual AddReferenceCheckResult CheckIfCanAddReference()
        {
			Scope.LogDebug(">>> Entering CheckIfCanAddReference()");
            // When this method is called this reference has not yet been added to the hierarchy, only instantiated.
            ReferenceNode existingNode;
            if (this.IsAlreadyAdded(out existingNode))
            {
			Scope.LogDebug("<<< Exiting CheckIfCanAddReference()");
                return AddReferenceCheckResult.Failed();
            }

            return AddReferenceCheckResult.Success;
        }


        /// <summary>
        /// Checks if a reference is already added. The method parses all references and compares the Url.
        /// </summary>
        /// <returns>true if the assembly has already been added.</returns>
        public virtual bool IsAlreadyAdded(out ReferenceNode existingNode)
        {
			Scope.LogDebug(">>> Entering IsAlreadyAdded()");
            ReferenceContainerNode referencesFolder = this.ProjectMgr.FindChild(ReferenceContainerNode.ReferencesNodeVirtualName) as ReferenceContainerNode;
            Debug.Assert(referencesFolder != null, "Could not find the References node");
			Scope.LogDebug("IsAlreadyAdded(): referencesFolder → {ReferencesFolder}", referencesFolder);

            for (HierarchyNode n = referencesFolder.FirstChild; n != null; n = n.NextSibling)
            {
                ReferenceNode referenceNode = n as ReferenceNode;
                if (null != referenceNode)
                {
                    if (!string.IsNullOrEmpty(referenceNode.SimpleName) && 0==string.CompareOrdinal(referenceNode.SimpleName, this.SimpleName))
                    {
                        existingNode = referenceNode;
						Scope.LogDebug("IsAlreadyAdded(): existingNode → {ExistingNode}", existingNode);
                        return true;
                    }
                }
            }

            existingNode = null;
			Scope.LogDebug("<<< Exiting IsAlreadyAdded()");
            return false;
        }

        /// <summary>
        /// Gets the Guid to use to set VSOJBECTINFO.pguidLib for the call to IVsObjBrowser.NavigateTo
        /// </summary>
        public virtual Guid GetBrowseLibraryGuid()
        {
			Scope.LogDebug(">>> Entering GetBrowseLibraryGuid()");
			Scope.LogDebug("<<< Exiting GetBrowseLibraryGuid()");
            return Guid.Empty;
        }

        protected virtual bool CanShowUrlInOnObjectBrowser()
        {
			Scope.LogDebug(">>> Entering CanShowUrlInOnObjectBrowser()");
			Scope.LogDebug("<<< Exiting CanShowUrlInOnObjectBrowser()");
            return !string.IsNullOrEmpty(Url) && File.Exists(Url);
        }

        /// <summary>
        /// Shows the Object Browser
        /// </summary>
        /// <returns></returns>
        public virtual int ShowObjectBrowser()
        {
			Scope.LogDebug(">>> Entering ShowObjectBrowser()");
            if (!CanShowUrlInOnObjectBrowser())
            {
                return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
            }

            // Request unmanaged code permission in order to be able to create the unmanaged memory representing the guid.
            new SecurityPermission(SecurityPermissionFlag.UnmanagedCode).Demand();

            Guid guid = GetBrowseLibraryGuid();
			Scope.LogDebug("ShowObjectBrowser(): guid → {Guid}", guid);
            IntPtr ptr = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(guid.ToByteArray().Length);
			Scope.LogDebug("ShowObjectBrowser(): ptr → {Ptr}", ptr);
            System.Runtime.InteropServices.Marshal.StructureToPtr(guid, ptr, false);

            int returnValue = VSConstants.S_OK;
			Scope.LogDebug("ShowObjectBrowser(): returnValue → {ReturnValue}", returnValue);
            try
            {
                VSOBJECTINFO[] objInfo = new VSOBJECTINFO[1];

                objInfo[0].pguidLib = ptr;
                objInfo[0].pszLibName = this.Url;

                IVsObjBrowser objBrowser = this.ProjectMgr.Site.GetService(typeof(SVsObjBrowser)) as IVsObjBrowser;
				Scope.LogDebug("ShowObjectBrowser(): objBrowser → {ObjBrowser}", objBrowser);

                ErrorHandler.ThrowOnFailure(objBrowser.NavigateTo(objInfo, 0));
            }
            catch (COMException e)
            {
                Trace.WriteLine("Exception" + e.ErrorCode);
                returnValue = e.ErrorCode;
            }
            finally
            {
                if (ptr != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(ptr);
                }
            }

			Scope.LogDebug("<<< Exiting ShowObjectBrowser()");
            return returnValue;
        }

        public override bool CanDeleteItem(__VSDELETEITEMOPERATION deleteOperation)
        {
			Scope.LogDebug(">>> Entering CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
            if (deleteOperation == __VSDELETEITEMOPERATION.DELITEMOP_RemoveFromProject)
            {
			Scope.LogDebug("<<< Exiting CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
                return true;
            }
            return false;
        }

        public abstract void BindReferenceData();
    }

    internal class AddReferenceCheckResult
    {
        public static readonly AddReferenceCheckResult Success = new AddReferenceCheckResult(true, null);

        public bool Ok { get; private set; }
        public string Message { get; private set; }

        private AddReferenceCheckResult(bool ok, string message)
        {
			Scope.LogDebug(">>> Entering AddReferenceCheckResult(ok={Ok},message={Message})", ok, message);
            Ok = ok;
            Message = message;
			Scope.LogDebug("AddReferenceCheckResult(ok={Ok},message={Message}): Message → {Message1}", ok, message, Message);
			Scope.LogDebug("<<< Exiting AddReferenceCheckResult(ok={Ok},message={Message})", ok, message);
        }

        public static AddReferenceCheckResult Failed(string message = null)
        {
			Scope.LogDebug(">>> Entering Failed(message={Message})", message);
			Scope.LogDebug("<<< Exiting Failed(message={Message})", message);
            return new AddReferenceCheckResult(false, message);
        }
    }
}
