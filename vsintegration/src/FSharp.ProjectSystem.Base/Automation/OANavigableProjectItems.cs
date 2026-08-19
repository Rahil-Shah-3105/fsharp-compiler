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
using System.Diagnostics.CodeAnalysis;
using Microsoft.VisualStudio.FSharp.ProjectSystem;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
    /// <summary>
    /// This can navigate a collection object only (partial implementation of ProjectItems interface)
    /// </summary>
    [SuppressMessage("Microsoft.Naming", "CA1710:IdentifiersShouldHaveCorrectSuffix")]
    [ComVisible(true), CLSCompliant(false)]
    public class OANavigableProjectItems : EnvDTE.ProjectItems
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private OAProject project;
        private IList<EnvDTE.ProjectItem> items;
        private HierarchyNode nodeWithItems;

        /// <summary>
        /// Defines an public list of project items
        /// </summary>
        public IList<EnvDTE.ProjectItem> Items
        {
            get
            {
                return this.items;
            }
        }

        /// <summary>
        /// Defines a relationship to the associated project.
        /// </summary>
        public OAProject Project
        {
            get
            {
                return this.project;
            }
        }

        /// <summary>
        /// Defines the node that contains the items
        /// </summary>
        public HierarchyNode NodeWithItems
        {
            get
            {
                return this.nodeWithItems;
            }
        }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="project">The associated project.</param>
        /// <param name="nodeWithItems">The node that defines the items.</param>
        internal OANavigableProjectItems(OAProject project, HierarchyNode nodeWithItems)
        {
			Scope.LogDebug(">>> Entering OANavigableProjectItems(project={Project},nodeWithItems={NodeWithItems})", project, nodeWithItems);
            this.project = project;
            this.nodeWithItems = nodeWithItems;
			Scope.LogDebug("OANavigableProjectItems(project={Project},nodeWithItems={NodeWithItems}): this.project → {Arg2}", project, nodeWithItems, this.project);
			Scope.LogDebug("OANavigableProjectItems(project={Project},nodeWithItems={NodeWithItems}): this.nodeWithItems → {Arg2}", project, nodeWithItems, this.nodeWithItems);
			Scope.LogDebug("OANavigableProjectItems(project={Project},nodeWithItems={NodeWithItems}): nodeWithItems → {NodeWithItems1}", project, nodeWithItems, nodeWithItems);
			Scope.LogDebug("OANavigableProjectItems(project={Project},items={Items},nodeWithItems={NodeWithItems}): this.project → {Arg3}", project, items, nodeWithItems, this.project);
            this.items = this.GetListOfProjectItems();
			Scope.LogDebug("<<< Exiting OANavigableProjectItems(project={Project},nodeWithItems={NodeWithItems})", project, nodeWithItems);
        }

        /// <summary>
		Scope.LogDebug("<<< Exiting OANavigableProjectItems(project={Project},nodeWithItems={NodeWithItems})", project, nodeWithItems);
        /// Constructor.
        /// </summary>
        /// <param name="project">The associated project.</param>
        /// <param name="items">A list of items that will make up the items defined by this object.</param>
        /// <param name="nodeWithItems">The node that defines the items.</param>
        internal OANavigableProjectItems(OAProject project, IList<EnvDTE.ProjectItem> items, HierarchyNode nodeWithItems)
        {
			Scope.LogDebug(">>> Entering OANavigableProjectItems(project={Project},items={Items},nodeWithItems={NodeWithItems})", project, items, nodeWithItems);
            this.items = items;
            this.project = project;
			Scope.LogDebug("OANavigableProjectItems(project={Project},items={Items},nodeWithItems={NodeWithItems}): this.items → {Arg3}", project, items, nodeWithItems, this.items);
			Scope.LogDebug("OANavigableProjectItems(project={Project},items={Items},nodeWithItems={NodeWithItems}): project → {Project1}", project, items, nodeWithItems, project);
            this.nodeWithItems = nodeWithItems;
        }

        /// <summary>
        /// Gets a value indicating the number of objects in the collection.
        /// </summary>
        public virtual int Count
        {
            get
            {
                return items.Count;
            }
        }

        public virtual object Parent
        {
            get
            {
                return this.nodeWithItems.GetAutomationObject();
            }
        }

        /// <summary>
        /// Gets an enumeration indicating the type of object.
        /// </summary>
        public virtual string Kind
        {
            get
            {
                // TODO:  Add OAProjectItems.Kind getter implementation
                return null;
            }
        }

        /// <summary>
        /// Gets the top-level extensibility object.
        /// </summary>
        public virtual EnvDTE.DTE DTE
        {
            get
            {
                return (EnvDTE.DTE)this.project.DTE;
            }
        }

        /// <summary>
        /// Gets the project hosting the project item or items.
        /// </summary>
        public virtual EnvDTE.Project ContainingProject
        {
            get
            {
                return this.project;
            }
        }

        /// <summary>
        /// Adds one or more ProjectItem objects from a directory to the ProjectItems collection. 
        /// </summary>
        /// <param name="directory">The directory from which to add the project item.</param>
        /// <returns>A ProjectItem object.</returns>
        public virtual EnvDTE.ProjectItem AddFromDirectory(string directory)
        {
			Scope.LogDebug(">>> Entering AddFromDirectory(directory={Directory})", directory);
			Scope.LogWarning("Throwing NotImplementedException from AddFromDirectory(directory={Directory})", directory);
			Scope.LogDebug("<<< Exiting AddFromDirectory(directory={Directory})", directory);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Creates a new project item from an existing item template file and adds it to the project. 
        /// </summary>
        /// <param name="fileName">The full path and file name of the template project file.</param>
        /// <param name="name">The file name to use for the new project item.</param>
        /// <returns>A ProjectItem object. </returns>
        public virtual EnvDTE.ProjectItem AddFromTemplate(string fileName, string name)
        {
			Scope.LogDebug(">>> Entering AddFromTemplate(fileName={FileName},name={Name})", fileName, name);
			Scope.LogWarning("Throwing NotImplementedException from AddFromTemplate(fileName={FileName},name={Name})", fileName, name);
			Scope.LogDebug("<<< Exiting AddFromTemplate(fileName={FileName},name={Name})", fileName, name);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Creates a new folder in Solution Explorer. 
        /// </summary>
        /// <param name="name">The name of the folder node in Solution Explorer.</param>
        /// <param name="kind">The type of folder to add. The available values are based on vsProjectItemsKindConstants and vsProjectItemKindConstants</param>
        /// <returns>A ProjectItem object.</returns>
        public virtual EnvDTE.ProjectItem AddFolder(string name, string kind)
        {
			Scope.LogDebug(">>> Entering AddFolder(name={Name},kind={Kind})", name, kind);
			Scope.LogWarning("Throwing NotImplementedException from AddFolder(name={Name},kind={Kind})", name, kind);
			Scope.LogDebug("<<< Exiting AddFolder(name={Name},kind={Kind})", name, kind);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Copies a source file and adds it to the project. 
        /// </summary>
        /// <param name="filePath">The path and file name of the project item to be added.</param>
        /// <returns>A ProjectItem object. </returns>
        public virtual EnvDTE.ProjectItem AddFromFileCopy(string filePath)
        {
			Scope.LogDebug(">>> Entering AddFromFileCopy(filePath={FilePath})", filePath);
			Scope.LogWarning("Throwing NotImplementedException from AddFromFileCopy(filePath={FilePath})", filePath);
			Scope.LogDebug("<<< Exiting AddFromFileCopy(filePath={FilePath})", filePath);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Adds a project item from a file that is installed in a project directory structure. 
        /// </summary>
        /// <param name="fileName">The file name of the item to add as a project item. </param>
        /// <returns>A ProjectItem object. </returns>
        public virtual EnvDTE.ProjectItem AddFromFile(string fileName)
        {
			Scope.LogDebug(">>> Entering AddFromFile(fileName={FileName})", fileName);
			Scope.LogWarning("Throwing NotImplementedException from AddFromFile(fileName={FileName})", fileName);
			Scope.LogDebug("<<< Exiting AddFromFile(fileName={FileName})", fileName);
            throw new NotImplementedException();
        }

        /// <summary>
        /// Get Project Item from index
        /// </summary>
        /// <param name="index">Either index by number (1-based) or by name can be used to get the item</param>
        /// <returns>Project Item. null is return if invalid index is specified</returns>
        public virtual EnvDTE.ProjectItem Item(object index)
        {
			Scope.LogDebug(">>> Entering Item(index={Index})", index);
            if (index is int)
            {
                int realIndex = (int)index - 1;
				Scope.LogDebug("Item(index={Index}): realIndex → {RealIndex}", index, realIndex);
                if (realIndex >= 0 && realIndex < this.items.Count)
                {
                    return (EnvDTE.ProjectItem)items[realIndex];
                }
                return null;
            }
            else if (index is string)
            {
                string name = (string)index;
                foreach (EnvDTE.ProjectItem item in items)
                {
                    if (String.Compare(item.Name, name, StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        return item;
                    }
                }
            }
			Scope.LogDebug("<<< Exiting Item(index={Index})", index);
            return null;
        }

        public virtual IEnumerator GetEnumerator()
        {
			Scope.LogDebug(">>> Entering GetEnumerator()");
            if (this.items == null)
            {
                yield return null;
                yield break;
            }

            int count = items.Count;
			Scope.LogDebug("GetEnumerator(): count → {Count}", count);
            for (int i = 0; i < count; i++)
            {
                yield return items[i];
            }
			Scope.LogDebug("<<< Exiting GetEnumerator()");
        }

        /// <summary>
        /// Retrieves a list of items associated with the current node.
        /// </summary>
        /// <returns>A List of project items</returns>
        public IList<EnvDTE.ProjectItem> GetListOfProjectItems()
        {
			Scope.LogDebug(">>> Entering GetListOfProjectItems()");
            return UIThread.DoOnUIThread(delegate() {
                List<EnvDTE.ProjectItem> list = new List<EnvDTE.ProjectItem>();
				Scope.LogDebug("GetListOfProjectItems(): list → {List}", list);
                for (HierarchyNode child = this.NodeWithItems.FirstChild; child != null; child = child.NextSibling)
                {
                    if (!(child is ReferenceContainerNode))  // skip 'references' node when navigating over project items, to behave more like C#/VB
                    {
                        EnvDTE.ProjectItem item = child.GetAutomationObject() as EnvDTE.ProjectItem;
						Scope.LogDebug("GetListOfProjectItems(): item → {Item}", item);
                        if (null != item)
                        {
                            list.Add(item);
                        }
                    }
                }

			Scope.LogDebug("<<< Exiting GetListOfProjectItems()");
                return list;
            });
        }
    }
}
