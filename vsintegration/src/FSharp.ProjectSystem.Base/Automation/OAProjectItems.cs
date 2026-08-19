// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Reflection;
using IServiceProvider = System.IServiceProvider;
using Microsoft.VisualStudio.OLE.Interop;
using EnvDTE;
using System.IO;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.VisualStudio.FSharp.ProjectSystem;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
    /// <summary>
    /// Contains ProjectItem objects
    /// </summary>
    [SuppressMessage("Microsoft.Naming", "CA1710:IdentifiersShouldHaveCorrectSuffix")]
    [ComVisible(true), CLSCompliant(false)]
    public class OAProjectItems : OANavigableProjectItems
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        internal OAProjectItems(OAProject project, HierarchyNode nodeWithItems)
            : base(project, nodeWithItems)
        {
		Scope.LogDebug(">>> Entering OAProjectItems(project={Project},nodeWithItems={NodeWithItems})", project, nodeWithItems);
		Scope.LogDebug("<<< Exiting OAProjectItems(project={Project},nodeWithItems={NodeWithItems})", project, nodeWithItems);
        }

        /// <summary>
        /// Creates a new project item from an existing item template file and adds it to the project. 
        /// </summary>
        /// <param name="fileName">The full path and file name of the template project file.</param>
        /// <param name="name">The file name to use for the new project item.</param>
        /// <returns>A ProjectItem object. </returns>
        public override EnvDTE.ProjectItem AddFromTemplate(string fileName, string name)
        {
			Scope.LogDebug(">>> Entering AddFromTemplate(fileName={FileName},name={Name})", fileName, name);
            return UIThread.DoOnUIThread(delegate() {
                if (this.Project == null || this.Project.Project == null || this.Project.Project.Site == null || this.Project.Project.IsClosed)
                {
					Scope.LogWarning("Throwing InvalidOperationException from AddFromTemplate(fileName={FileName},name={Name})", fileName, name);
                    throw new InvalidOperationException();
                }

                ProjectNode proj = this.Project.Project;

                IVsExtensibility3 extensibility = this.Project.Project.Site.GetService(typeof(IVsExtensibility)) as IVsExtensibility3;
				Scope.LogDebug("AddFromTemplate(fileName={FileName},name={Name}): extensibility → {Extensibility}", fileName, name, extensibility);

                if (extensibility == null)
                {
                    throw new InvalidOperationException();
                }

                EnvDTE.ProjectItem itemAdded = null;
				Scope.LogDebug("AddFromTemplate(fileName={FileName},name={Name}): itemAdded → {ItemAdded}", fileName, name, itemAdded);
                extensibility.EnterAutomationFunction();

                try
                {
                    string fixedFileName = fileName;
					Scope.LogDebug("AddFromTemplate(fileName={FileName},name={Name}): fixedFileName → {FixedFileName}", fileName, name, fixedFileName);

                    if (!File.Exists(fileName))
                    {
                        string tempFileName = GetTemplateNoZip(fileName);
                        if (File.Exists(tempFileName))
                        {
                            fixedFileName = tempFileName;
                        }
                    }

                    // Determine the operation based on the extension of the filename.
                    // We should run the wizard only if the extension is vstemplate
                    // otherwise it's a clone operation
                    VSADDITEMOPERATION op;

                    if (Utilities.IsTemplateFile(fixedFileName))
                    {
                        op = VSADDITEMOPERATION.VSADDITEMOP_RUNWIZARD;
						Scope.LogDebug("AddFromTemplate(fileName={FileName},name={Name}): op → {Op}", fileName, name, op);
                    }
                    else
                    {
                        op = VSADDITEMOPERATION.VSADDITEMOP_CLONEFILE;
                    }

                    VSADDRESULT[] result = new VSADDRESULT[1];

                    // It is not a very good idea to throw since the AddItem might return Cancel or Abort.
                    // The problem is that up in the call stack the wizard code does not check whether it has received a ProjectItem or not and will crash.
                    // The other problem is that we cannot get add wizard dialog back if a cancel or abort was returned because we throw and that code will never be executed. Typical catch 22.
                    ErrorHandler.ThrowOnFailure(proj.AddItem(this.NodeWithItems.ID, op, name, 0, new string[1] { fixedFileName }, IntPtr.Zero, result));

                    string fileDirectory = proj.GetBaseDirectoryForAddingFiles(this.NodeWithItems);
                    string templateFilePath = System.IO.Path.Combine(fileDirectory, name);
                    itemAdded = this.EvaluateAddResult(result[0], templateFilePath);
                }
                finally
                {
                    extensibility.ExitAutomationFunction();
                }

			Scope.LogDebug("<<< Exiting AddFromTemplate(fileName={FileName},name={Name})", fileName, name);
                return itemAdded;
            });
        }

        /// <summary>
        /// Adds a folder to the collection of ProjectItems with the given name.
        /// 
        /// The kind must be null, empty string, or the string value of vsProjectItemKindPhysicalFolder.
        /// Virtual folders are not supported by this implementation.
        /// </summary>
        /// <param name="name">The name of the new folder to add</param>
        /// <param name="kind">A string representing a Guid of the folder kind.</param>
        /// <returns>A ProjectItem representing the newly added folder.</returns>
        public override ProjectItem AddFolder(string name, string kind)
        {
			Scope.LogDebug(">>> Entering AddFolder(name={Name},kind={Kind})", name, kind);
            return UIThread.DoOnUIThread(delegate() {
                if (this.Project == null || this.Project.Project == null || this.Project.Project.Site == null || this.Project.Project.IsClosed)
                {
					Scope.LogWarning("Throwing InvalidOperationException from AddFolder(name={Name},kind={Kind})", name, kind);
                    throw new InvalidOperationException();
                }
                //Verify name is not null or empty
                Utilities.ValidateFileName(this.Project.Project.Site, name);

                //Verify that kind is null, empty, or a physical folder
                if (!(string.IsNullOrEmpty(kind) || kind.Equals(EnvDTE.Constants.vsProjectItemKindPhysicalFolder)))
                {
					Scope.LogWarning("Throwing ArgumentException from AddFolder(name={Name},kind={Kind})", name, kind);
                    throw new ArgumentException("Parameter specification for AddFolder was not meet", "kind");
                }

                for (HierarchyNode child = this.NodeWithItems.FirstChild; child != null; child = child.NextSibling)
                {
                    if (child.Caption.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException(String.Format(CultureInfo.CurrentCulture, "Folder already exists with the name '{0}'", name));
                    }
                }

                ProjectNode proj = this.Project.Project;

                IVsExtensibility3 extensibility = this.Project.Project.Site.GetService(typeof(IVsExtensibility)) as IVsExtensibility3;
				Scope.LogDebug("AddFolder(name={Name},kind={Kind}): extensibility → {Extensibility}", name, kind, extensibility);

                if (extensibility == null)
                {
                    throw new InvalidOperationException();
                }

                HierarchyNode newFolder = null;
				Scope.LogDebug("AddFolder(name={Name},kind={Kind}): newFolder → {NewFolder}", name, kind, newFolder);
                extensibility.EnterAutomationFunction();

                //In the case that we are adding a folder to a folder, we need to build up
                //the path to the project node.
                name = Path.Combine(this.NodeWithItems.VirtualNodeName, name);
				Scope.LogDebug("AddFolder(name={Name},kind={Kind}): name → {Name1}", name, kind, name);

                try
                {
                    newFolder = proj.CreateFolderNodes(name);
                }
                finally
                {
                    extensibility.ExitAutomationFunction();
                }

			Scope.LogDebug("<<< Exiting AddFolder(name={Name},kind={Kind})", name, kind);
                return newFolder.GetAutomationObject() as ProjectItem;
            });
        }

        /// <summary>
        /// Copies a source file and adds it to the project.
        /// </summary>
        /// <param name="filePath">The path and file name of the project item to be added.</param>
        /// <returns>A ProjectItem object. </returns>
        public override EnvDTE.ProjectItem AddFromFileCopy(string filePath)
        {
			Scope.LogDebug(">>> Entering AddFromFileCopy(filePath={FilePath})", filePath);
			Scope.LogDebug("<<< Exiting AddFromFileCopy(filePath={FilePath})", filePath);
            return this.AddItem(filePath, VSADDITEMOPERATION.VSADDITEMOP_OPENFILE);
        }

        /// <summary>
        /// Adds a project item from a file that is installed in a project directory structure. 
        /// </summary>
        /// <param name="fileName">The file name of the item to add as a project item. </param>
        /// <returns>A ProjectItem object. </returns>
        public override EnvDTE.ProjectItem AddFromFile(string fileName)
        {
			Scope.LogDebug(">>> Entering AddFromFile(fileName={FileName})", fileName);
            // TODO: VSADDITEMOP_LINKTOFILE
			Scope.LogDebug("<<< Exiting AddFromFile(fileName={FileName})", fileName);
            return this.AddItem(fileName, VSADDITEMOPERATION.VSADDITEMOP_OPENFILE);
        }

        /// <summary>
        /// Adds an item to the project.
        /// </summary>
        /// <param name="path">The full path of the item to add.</param>
        /// <param name="op">The VSADDITEMOPERATION to use when adding the item.</param>
        /// <returns>A ProjectItem object. </returns>
        public virtual EnvDTE.ProjectItem AddItem(string path, VSADDITEMOPERATION op)
        {
			Scope.LogDebug(">>> Entering AddItem(path={Path},op={Op})", path, op);
            return UIThread.DoOnUIThread(delegate() {
                if (this.Project == null || this.Project.Project == null || this.Project.Project.Site == null || this.Project.Project.IsClosed)
                {
					Scope.LogWarning("Throwing InvalidOperationException from AddItem(path={Path},op={Op})", path, op);
                    throw new InvalidOperationException();
                }

                ProjectNode proj = this.Project.Project;

                IVsExtensibility3 extensibility = this.Project.Project.Site.GetService(typeof(IVsExtensibility)) as IVsExtensibility3;
				Scope.LogDebug("AddItem(path={Path},op={Op}): extensibility → {Extensibility}", path, op, extensibility);

                if (extensibility == null)
                {
                    throw new InvalidOperationException();
                }

                EnvDTE.ProjectItem itemAdded = null;
				Scope.LogDebug("AddItem(path={Path},op={Op}): itemAdded → {ItemAdded}", path, op, itemAdded);
                extensibility.EnterAutomationFunction();

                try
                {
                    VSADDRESULT[] result = new VSADDRESULT[1];
                    ErrorHandler.ThrowOnFailure(proj.AddItem(this.NodeWithItems.ID, op, path, 0, new string[1] { path }, IntPtr.Zero, result));

                    string fileName = System.IO.Path.GetFileName(path);
                    string fileDirectory = proj.GetBaseDirectoryForAddingFiles(this.NodeWithItems);
                    string filePathInProject = System.IO.Path.Combine(fileDirectory, fileName);

                    itemAdded = this.EvaluateAddResult(result[0], filePathInProject);
                }
                finally
                {
                    extensibility.ExitAutomationFunction();
                }

			Scope.LogDebug("<<< Exiting AddItem(path={Path},op={Op})", path, op);
                return itemAdded;
            });
        }

        /// <summary>
        /// Evaluates the result of an add operation.
        /// </summary>
        /// <param name="result">The VSADDRESULT returned by the Add methods</param>
        /// <param name="path">The full path of the item added.</param>
        /// <returns>A ProjectItem object.</returns>
        public virtual EnvDTE.ProjectItem EvaluateAddResult(VSADDRESULT result, string path)
        {
			Scope.LogDebug(">>> Entering EvaluateAddResult(result={Result},path={Path})", result, path);
            return UIThread.DoOnUIThread(delegate() {
                if (result == VSADDRESULT.ADDRESULT_Success)
                {
                    HierarchyNode nodeAdded = this.NodeWithItems.FindChild(path);
					Scope.LogDebug("EvaluateAddResult(result={Result},path={Path}): nodeAdded → {NodeAdded}", result, path, nodeAdded);
                    Debug.Assert(nodeAdded != null, "We should have been able to find the new element in the hierarchy");
                    if (nodeAdded != null)
                    {
                        EnvDTE.ProjectItem item = null;
						Scope.LogDebug("EvaluateAddResult(result={Result},path={Path}): item → {Item}", result, path, item);
                        if (nodeAdded is FileNode)
                        {
                            item = new OAFileItem(this.Project, nodeAdded as FileNode);
                        }
                        else
                        {
                            item = new OAProjectItem<HierarchyNode>(this.Project, nodeAdded);
                        }

                        this.Items.Add(item);
                        return item;
                    }
                }
			Scope.LogDebug("<<< Exiting EvaluateAddResult(result={Result},path={Path})", result, path);
                return null;
            });
        }

        /// <summary>
        /// Removes .zip extensions from the components of a path.
        /// </summary>
        private static string GetTemplateNoZip(string fileName)
        {
			Scope.LogDebug(">>> Entering GetTemplateNoZip(fileName={FileName})", fileName);
            char[] separators = { '\\' };
            string[] components = fileName.Split(separators);

            for (int i = 0; i < components.Length; i++)
            {
                string component = components[i];
				Scope.LogDebug("GetTemplateNoZip(fileName={FileName}): component → {Component}", fileName, component);

                if (Path.GetExtension(component).Equals(".zip", StringComparison.InvariantCultureIgnoreCase))
                {
                    component = Path.GetFileNameWithoutExtension(component);
                    components[i] = component;
                }
            }

            // if first element is a drive, we need to combine the first and second.
            // Path.Combine does not add a directory separator between the drive and the
            // first directory.
            if (components.Length > 1)
            {
                if (Path.IsPathRooted(components[0]))
                {
                    components[0] = string.Format("{0}{1}{2}", components[0], Path.DirectorySeparatorChar, components[1]);
                    components[1] = string.Empty; // Path.Combine drops empty strings.
                }
            }

			Scope.LogDebug("<<< Exiting GetTemplateNoZip(fileName={FileName})", fileName);
            return Path.Combine(components);
        }
    }
}
