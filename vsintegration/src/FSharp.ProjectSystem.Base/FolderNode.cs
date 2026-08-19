// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Runtime.InteropServices;
using System.Collections;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;
using VsCommands = Microsoft.VisualStudio.VSConstants.VSStd97CmdID;
using VsCommands2K = Microsoft.VisualStudio.VSConstants.VSStd2KCmdID;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
    [CLSCompliant(false)]
    [ComVisible(true)]
    public class FolderNode : HierarchyNode
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        /// <summary>
        /// Constructor for the FolderNode
        /// </summary>
        /// <param name="root">Root node of the hierarchy</param>
        /// <param name="relativePath">relative path from root i.e.: "NewFolder1\\NewFolder2\\NewFolder3</param>
        /// <param name="element">Associated project element</param>
        internal FolderNode(ProjectNode root, string relativePath, ProjectElement element)
            : base(root, element)
        {
			Scope.LogDebug(">>> Entering FolderNode(root={Root},relativePath={RelativePath},element={Element})", root, relativePath, element);
			Scope.LogDebug("<<< Exiting FolderNode(root={Root},relativePath={RelativePath},element={Element})", root, relativePath, element);
            this.VirtualNodeName = relativePath.TrimEnd('\\');
        }

        /// <summary>
        /// This relates to the SCC glyph
        /// </summary>
        public override VsStateIcon StateIconIndex
        {
            get
            {
                // The SCC manager does not support being asked for the state icon of a folder (result of the operation is undefined)
                return VsStateIcon.STATEICON_NOSTATEICON;
            }
        }

        public override NodeProperties CreatePropertiesObject()
        {
			Scope.LogDebug(">>> Entering CreatePropertiesObject()");
			Scope.LogDebug("<<< Exiting CreatePropertiesObject()");
            return new FolderNodeProperties(this);
        }

        public override void DeleteFromStorage(string path)
        {
			Scope.LogDebug(">>> Entering DeleteFromStorage(path={Path})", path);
            this.DeleteFolder(path);
			Scope.LogDebug("<<< Exiting DeleteFromStorage(path={Path})", path);
        }

        /// <summary>
        /// Get the automation object for the FolderNode
        /// </summary>
        /// <returns>An instance of the Automation.OAFolderNode type if succeeded</returns>
        public override object GetAutomationObject()
        {
			Scope.LogDebug(">>> Entering GetAutomationObject()");
            if (this.ProjectMgr == null || this.ProjectMgr.IsClosed)
            {
			Scope.LogDebug("<<< Exiting GetAutomationObject()");
                return null;
            }

            return new Automation.OAFolderItem(this.ProjectMgr.GetAutomationObject() as Automation.OAProject, this);
        }

        public override object GetIconHandle(bool open)
        {
			Scope.LogDebug(">>> Entering GetIconHandle(open={Open})", open);
			Scope.LogDebug("<<< Exiting GetIconHandle(open={Open})", open);
            return this.ProjectMgr.ImageHandler.GetIconHandle(open ? (int)ProjectNode.ImageName.OpenFolder : (int)ProjectNode.ImageName.Folder);
        }

        /// <summary>
        /// Rename Folder
        /// </summary>
        /// <param name="label">new Name of Folder</param>
        /// <returns>VSConstants.S_OK, if succeeded</returns>
        public override int SetEditLabel(string label)
        {
			Scope.LogDebug(">>> Entering SetEditLabel(label={Label})", label);
            if (String.Compare(Path.GetFileName(this.Url.TrimEnd('\\')), label, StringComparison.Ordinal) == 0)
            {
                // Label matches current Name
                return VSConstants.S_OK;
            }

            string newPath = Path.Combine(new DirectoryInfo(this.Url).Parent.FullName, label);

            // Verify that No Directory/file already exists with the new name among siblings
            for (HierarchyNode n = Parent.FirstChild; n != null; n = n.NextSibling)
            {
                if (n != this && String.Compare(n.Caption, label, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return ShowErrorMessage(SR.FileOrFolderAlreadyExists, newPath);
                }
            }

            try
            {
                RenameFolder(label);

                //Refresh the properties in the properties window
                IVsUIShell shell = this.ProjectMgr.GetService(typeof(SVsUIShell)) as IVsUIShell;
				Scope.LogDebug("SetEditLabel(label={Label}): shell → {Shell}", label, shell);
                Debug.Assert(shell != null, "Could not get the ui shell from the project");
                ErrorHandler.ThrowOnFailure(shell.RefreshPropertyBrowser(0));

                // Notify the listeners that the name of this folder is changed. This will
                // also force a refresh of the SolutionExplorer's node.
                this.OnPropertyChanged(this, (int)__VSHPROPID.VSHPROPID_Caption, 0);
            }
            catch (Exception e)
            {
				Scope.LogError("Exception in SetEditLabel(label={Label}): {Arg1}", label, e.Message);
			Scope.LogDebug("<<< Exiting SetEditLabel(label={Label})", label);
                throw new InvalidOperationException(String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.RenameFolder, CultureInfo.CurrentUICulture), e.Message));
            }
            return VSConstants.S_OK;
        }


        public override int MenuCommandId
        {
            get { return VsMenus.IDM_VS_CTXT_FOLDERNODE; }
        }

        public override Guid ItemTypeGuid
        {
            get
            {
                return VSConstants.GUID_ItemType_PhysicalFolder;
            }
        }

        public override string Url
        {
            get
            {
                return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(this.ProjectMgr.Url), this.VirtualNodeName)) + "\\";
            }
        }

        public override string Caption
        {
            get
            {
                // it might have a backslash at the end... 
                // and it might consist of Grandparent\parent\this\
                string caption = this.VirtualNodeName;
                string[] parts;
                parts = caption.Split(Path.DirectorySeparatorChar);
                caption = parts[parts.GetUpperBound(0)];
                return caption;
            }
        }

        public override string GetMkDocument()
        {
			Scope.LogDebug(">>> Entering GetMkDocument()");
            Debug.Assert(this.Url != null, "No url specified for this node");

			Scope.LogDebug("<<< Exiting GetMkDocument()");
            return this.Url;
        }

        /// <summary>
        /// Enumerate the files associated with this node.
        /// A folder node is not a file and as such no file to enumerate.
        /// </summary>
        /// <param name="files">The list of files to be placed under source control.</param>
        /// <param name="flags">The flags that are associated to the files.</param>
        public override void GetSccFiles(System.Collections.Generic.IList<string> files, System.Collections.Generic.IList<tagVsSccFilesFlags> flags)
        {
			Scope.LogDebug(">>> Entering GetSccFiles(files={Files},flags={Flags})", files, flags);
			Scope.LogDebug("<<< Exiting GetSccFiles(files={Files},flags={Flags})", files, flags);
            return;
        }

        /// <summary>
        /// This method should be overridden to provide the list of special files and associated flags for source control.
        /// </summary>
        /// <param name="sccFile">One of the file associated to the node.</param>
        /// <param name="files">The list of files to be placed under source control.</param>
        /// <param name="flags">The flags that are associated to the files.</param>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "Scc")]
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "scc")]
        public override void GetSccSpecialFiles(string sccFile, IList<string> files, IList<tagVsSccFilesFlags> flags)
        {
			Scope.LogDebug(">>> Entering GetSccSpecialFiles(sccFile={SccFile},files={Files},flags={Flags})", sccFile, files, flags);
            if (this.ExcludeNodeFromScc)
            {
                return;
            }

            if (files == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from GetSccSpecialFiles(sccFile={SccFile},files={Files},flags={Flags})", sccFile, files, flags);
                throw new ArgumentNullException("files");
            }

            if (flags == null)
            {
                throw new ArgumentNullException("flags");
            }

            if (string.IsNullOrEmpty(sccFile))
            {
				Scope.LogWarning("Throwing ArgumentException from GetSccSpecialFiles(sccFile={SccFile},files={Files},flags={Flags})", sccFile, files, flags);
			Scope.LogDebug("<<< Exiting GetSccSpecialFiles(sccFile={SccFile},files={Files},flags={Flags})", sccFile, files, flags);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "sccFile");
            }
        }

        /// <summary>
        /// Recursively walks the folder nodes and redraws the state icons
        /// </summary>
        public override void UpdateSccStateIcons()
        {
			Scope.LogDebug(">>> Entering UpdateSccStateIcons()");
            for (HierarchyNode child = this.FirstChild; child != null; child = child.NextSibling)
            {
                child.UpdateSccStateIcons();
            }
			Scope.LogDebug("<<< Exiting UpdateSccStateIcons()");
        }

        internal override int QueryStatusOnNode(Guid cmdGroup, uint cmd, IntPtr pCmdText, ref QueryStatusResult result)
        {
			Scope.LogDebug(">>> Entering QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result})", cmdGroup, cmd, pCmdText, result);
            if (cmdGroup == VsMenus.guidStandardCommandSet97)
            {
                switch ((VsCommands)cmd)
                {
                    case VsCommands.Copy:
                    case VsCommands.Paste:
                    case VsCommands.Cut:
                    case VsCommands.Rename:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                        return VSConstants.S_OK;

                    case VsCommands.NewFolder:
                    case VsCommands.AddNewItem:
                    case VsCommands.AddExistingItem:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                        return VSConstants.S_OK;
                }
            }
            else if (cmdGroup == VsMenus.guidStandardCommandSet2K)
            {
                if ((VsCommands2K)cmd == VsCommands2K.EXCLUDEFROMPROJECT)
                {
                    result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                    return VSConstants.S_OK;
                }
                if ((VsCommands2K) cmd == VsMenus.OpenFolderInExplorerCmdId)
                {
                    result |= QueryStatusResult.SUPPORTED;
                    result |= CanOpenFolderInExplorer()? QueryStatusResult.ENABLED : QueryStatusResult.INVISIBLE;
                    return VSConstants.S_OK;
                }
            }
            else
            {
			Scope.LogDebug("<<< Exiting QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result})", cmdGroup, cmd, pCmdText, result);
                return (int)OleConstants.OLECMDERR_E_UNKNOWNGROUP;
            }
            return base.QueryStatusOnNode(cmdGroup, cmd, pCmdText, ref result);
        }

        public bool CanOpenFolderInExplorer()
        {
			Scope.LogDebug(">>> Entering CanOpenFolderInExplorer()");
			Scope.LogDebug(">>> Entering OpenFolderInExplorer()");
			Scope.LogDebug("<<< Exiting OpenFolderInExplorer()");
			Scope.LogDebug("<<< Exiting CanOpenFolderInExplorer()");
            return Directory.Exists(this.Url);
        }

        public void OpenFolderInExplorer()
        {
            if (CanOpenFolderInExplorer())
                Process.Start(this.Url);
        }

        public override int ExecCommandOnNode(Guid cmdGroup, uint cmd, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
			Scope.LogDebug(">>> Entering ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
            if (cmdGroup == VsMenus.guidStandardCommandSet2K)
            {
                if ((VsCommands2K) cmd == VsMenus.OpenFolderInExplorerCmdId)
                {
                    OpenFolderInExplorer();
                    return VSConstants.S_OK;
                }
            }

			Scope.LogDebug("<<< Exiting ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
            return base.ExecCommandOnNode(cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
        }

        public override bool CanDeleteItem(__VSDELETEITEMOPERATION deleteOperation)
        {
			Scope.LogDebug(">>> Entering CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
            if (deleteOperation == __VSDELETEITEMOPERATION.DELITEMOP_DeleteFromStorage)
            {
			Scope.LogDebug("<<< Exiting CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
                return this.ProjectMgr.CanProjectDeleteItems;
            }
            return false;
        }

        /// <summary>
        /// Override if your node is not a file system folder so that
        /// it does nothing or it deletes it from your storage location.
        /// </summary>
        /// <param name="path">Path to the folder to delete</param>
        public virtual void DeleteFolder(string path)
        {
			Scope.LogDebug(">>> Entering DeleteFolder(path={Path})", path);
            if (Directory.Exists(path))
                Directory.Delete(path, true);
				Scope.LogDebug("<<< Exiting DeleteFolder(path={Path})", path);
        }

        /// <summary>
        /// creates the physical directory for a folder node
        /// Override if your node does not use file system folder
        /// </summary>
        public virtual void CreateDirectory()
        {
			Scope.LogDebug(">>> Entering CreateDirectory()");
            try
            {
                if (Directory.Exists(this.Url) == false)
                {
                    Directory.CreateDirectory(this.Url);
                }
            }
            //TODO - this should not digest all exceptions.
            catch (System.Exception e)
            {
				Scope.LogError("Exception in CreateDirectory(): {Arg0}", e.Message);
                CCITracing.Trace(e);
			Scope.LogDebug("<<< Exiting CreateDirectory()");
                throw;
            }
        }
        /// <summary>
        /// Creates a folder nodes physical directory
        /// Override if your node does not use file system folder
        /// </summary>
        /// <param name="newName"></param>
        /// <returns></returns>
        public virtual void CreateDirectory(string newName)
        {
			Scope.LogDebug(">>> Entering CreateDirectory(newName={NewName})", newName);
            if (String.IsNullOrEmpty(newName))
            {
				Scope.LogWarning("Throwing ArgumentException from CreateDirectory(newName={NewName})", newName);
                throw new ArgumentException(SR.GetString(SR.ParameterCannotBeNullOrEmpty, CultureInfo.CurrentUICulture), "newName");
            }

            try
            {
                // on a new dir && enter, we get called with the same name (so do nothing if name is the same
                char[] dummy = new char[1];
                dummy[0] = Path.DirectorySeparatorChar;
                string oldDir = this.Url;
				Scope.LogDebug("CreateDirectory(newName={NewName}): oldDir → {OldDir}", newName, oldDir);
                oldDir = oldDir.TrimEnd(dummy);
                string strNewDir = Path.Combine(Path.GetDirectoryName(oldDir), newName);

                if (String.Compare(strNewDir, oldDir, StringComparison.OrdinalIgnoreCase) != 0)
                {
                    if (Directory.Exists(strNewDir))
                    {
						Scope.LogWarning("Throwing InvalidOperationException from CreateDirectory(newName={NewName})", newName);
                        throw new InvalidOperationException(SR.GetString(SR.DirectoryExistError, CultureInfo.CurrentUICulture));
                    }
                    Directory.CreateDirectory(strNewDir);
                }
            }
            //TODO - this should not digest all exceptions.
            catch (System.Exception e)
            {
				Scope.LogError("Exception in CreateDirectory(newName={NewName}): {Arg1}", newName, e.Message);
                CCITracing.Trace(e);
			Scope.LogDebug("<<< Exiting CreateDirectory(newName={NewName})", newName);
                throw;
            }
        }

        /// <summary>
        /// Rename the physical directory for a folder node
        /// Override if your node does not use file system folder
        /// </summary>
        /// <returns></returns>
        public virtual void RenameDirectory(string newPath)
        {
			Scope.LogDebug(">>> Entering RenameDirectory(newPath={NewPath})", newPath);
            if (Directory.Exists(this.Url))
            {
                if (Directory.Exists(newPath))
                {
                    ShowErrorMessage(SR.FileOrFolderAlreadyExists, newPath);
                    return;
                }

                Directory.Move(this.Url, newPath);
            }
			Scope.LogDebug("<<< Exiting RenameDirectory(newPath={NewPath})", newPath);
        }

        private void RenameFolder(string newName)
        {
			Scope.LogDebug(">>> Entering RenameFolder(newName={NewName})", newName);
            string newPath = Path.Combine(this.Parent.VirtualNodeName, newName);
            string newFullPath = Path.Combine(this.ProjectMgr.ProjectFolder, newPath);

            // Only do the physical rename if the leaf name changed
            if (String.Compare(Path.GetFileName(VirtualNodeName), newName, StringComparison.Ordinal) != 0)
            {
                // Verify that no directory/file already exists with the new name on disk.
                // If it does, just subsume that name if our directory is empty.
                if (Directory.Exists(newFullPath) || File.Exists(newFullPath))
                {
                    // We can't delete our old directory as it is not empty
                    if (Directory.EnumerateFileSystemEntries(this.Url).Any())
                    {
                        ShowErrorMessage(SR.FolderCannotBeRenamed, newPath);
                        return;
                    }

                    // Try to delete the old (empty) directory.
                    // Note that we don't want to delete recursively in case a file was added between
                    // when we checked and when we went to delete (potential race condition).
                    Directory.Delete(this.Url, false);
                }
                else
                {
                    this.RenameDirectory(newFullPath);
                }
            }

            this.VirtualNodeName = newPath;
			Scope.LogDebug("RenameFolder(newName={NewName}): this.VirtualNodeName → {Arg1}", newName, this.VirtualNodeName);

            this.ItemNode.Rename(VirtualNodeName);

            // Let all children know of the new path
            for (HierarchyNode child = this.FirstChild; child != null; child = child.NextSibling)
            {
                if (!(child is FolderNode))
                {
                    child.SetEditLabel(child.Caption);
                }
                else
                {
                    FolderNode childFolderNode = (FolderNode)child;
					Scope.LogDebug("RenameFolder(newName={NewName}): childFolderNode → {ChildFolderNode}", newName, childFolderNode);
                    childFolderNode.RenameFolder(childFolderNode.Caption);
                }
            }

            // Some of the previous operation may have changed the selection so set it back to us
            IVsUIHierarchyWindow uiWindow = UIHierarchyUtilities.GetUIHierarchyWindow(this.ProjectMgr.Site, SolutionExplorer);
			Scope.LogDebug("RenameFolder(newName={NewName}): uiWindow → {UiWindow}", newName, uiWindow);
			Scope.LogDebug("<<< Exiting RenameFolder(newName={NewName})", newName);
            ErrorHandler.ThrowOnFailure(uiWindow.ExpandItem(this.ProjectMgr.InteropSafeIVsUIHierarchy, this.ID, EXPANDFLAGS.EXPF_SelectItem));

        }

        /// <summary>
        /// Show error message if not in automation mode, otherwise throw exception
        /// </summary>
        /// <param name="parameter">Parameter for resource string format</param>
        /// <returns>S_OK</returns>
        private int ShowErrorMessage(string resourceName, string parameter)
        {
			Scope.LogDebug(">>> Entering ShowErrorMessage(resourceName={ResourceName},parameter={Parameter})", resourceName, parameter);
            // Most likely the cause of:
            // A file or folder with the name '{0}' already exists on disk at this location. Please choose another name.
            // -or-
            // This folder cannot be renamed to '{0}' as it already exists on disk.
            string errorMessage = String.Format(CultureInfo.CurrentCulture, SR.GetStringWithCR(resourceName), parameter);
            if (!Utilities.IsInAutomationFunction(this.ProjectMgr.Site))
            {
                string title = null;
                OLEMSGICON icon = OLEMSGICON.OLEMSGICON_CRITICAL;
                OLEMSGBUTTON buttons = OLEMSGBUTTON.OLEMSGBUTTON_OK;
                OLEMSGDEFBUTTON defaultButton = OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST;
                VsShellUtilities.ShowMessageBox(this.ProjectMgr.Site, title, errorMessage, icon, buttons, defaultButton);
                return VSConstants.S_OK;
            }
            else
            {
				Scope.LogWarning("Throwing InvalidOperationException from ShowErrorMessage(resourceName={ResourceName},parameter={Parameter})", resourceName, parameter);
			Scope.LogDebug("<<< Exiting ShowErrorMessage(resourceName={ResourceName},parameter={Parameter})", resourceName, parameter);
                throw new InvalidOperationException(errorMessage);
            }
        }
    }
}
