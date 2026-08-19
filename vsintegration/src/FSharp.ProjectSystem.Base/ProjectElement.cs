// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Build.Evaluation;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    // Abstracts over the most common differences between the Dev9 and Dev10 MSBuild item OM
    internal static class MSBuildItem
    {
        public static string GetItemType(Microsoft.Build.Evaluation.ProjectItem item)
        {
			Scope.LogDebug(">>> Entering GetItemType(item={Item})", item);
			Scope.LogDebug("<<< Exiting GetItemType(item={Item})", item);
            return item.ItemType;
        }
        public static string GetMetadataValue(Microsoft.Build.Evaluation.ProjectItem item, string name)
        {
			Scope.LogDebug(">>> Entering GetMetadataValue(item={Item},name={Name})", item, name);
			Scope.LogDebug("<<< Exiting GetMetadataValue(item={Item},name={Name})", item, name);
            return item.GetMetadataValue(name);
        }
        public static string GetMetadataValue(Microsoft.Build.Execution.ProjectItemInstance item, string name)
        {
            return item.GetMetadataValue(name);
        }
        public static void SetMetadataValue(Microsoft.Build.Evaluation.ProjectItem item, string name, string value)
        {
			Scope.LogDebug(">>> Entering SetMetadataValue(item={Item},name={Name},value={Value})", item, name, value);
            item.SetMetadataValue(name, value);
			Scope.LogDebug("<<< Exiting SetMetadataValue(item={Item},name={Name},value={Value})", item, name, value);
        }
        public static string GetEvaluatedInclude(Microsoft.Build.Evaluation.ProjectItem item)
        {
			Scope.LogDebug(">>> Entering GetEvaluatedInclude(item={Item})", item);
			Scope.LogDebug("<<< Exiting GetEvaluatedInclude(item={Item})", item);
            return item.EvaluatedInclude;
        }
        public static string GetEvaluatedInclude(Microsoft.Build.Execution.ProjectItemInstance item)
        {
            return item.EvaluatedInclude;
        }
    }

    /// <summary>
    /// This class represent a project item (usually a file) and allow getting and
    /// setting attribute on it.
    /// This class allow us to keep the public details of our items hidden from
    /// our derived classes.
    /// While the class itself is public so it can be manipulated by derived classes,
    /// its public constructors make sure it can only be created from within the assembly.
    /// </summary>
    internal sealed class ProjectElement
    {
        private Microsoft.Build.Evaluation.ProjectItem item;
        private ProjectNode itemProject;
        private bool deleted = false;
        private bool isVirtual = false;
        private Dictionary<string, string> virtualProperties;

        public string ItemName
        {
            get
            {
                if (this.HasItemBeenDeleted())
                {
                    return String.Empty;
                }
                else
                {
                    return MSBuildItem.GetItemType(this.item);
                }
            }
            set
            {
                if (!this.HasItemBeenDeleted())
                {
                    // Check out the project file.
                    if (!this.itemProject.QueryEditProjectFile(false))
                    {
                        throw Marshal.GetExceptionForHR(VSConstants.OLE_E_PROMPTSAVECANCELLED);
                    }

                    this.item.ItemType = value;
                    this.itemProject.SetProjectFileDirty(true);
                }
            }
        }

        public Microsoft.Build.Evaluation.ProjectItem Item
        {
            get
            {
                return this.item;
            }
        }

        public bool IsVirtual
        {
            get
            {
                return this.isVirtual;
            }
        }

        /// <summary>
        /// Constructor to create a new MSBuild.BuildItem and add it to the project
        /// Only have public constructors as the only one who should be creating
        /// such object is the project itself (see Project.CreateFileNode()).
        /// </summary>
        public ProjectElement(ProjectNode project, string itemPath, string itemType)
        {
			Scope.LogDebug(">>> Entering ProjectElement(project={Project},itemPath={ItemPath},itemType={ItemType})", project, itemPath, itemType);
            if (project == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from ProjectElement(project={Project},itemPath={ItemPath},itemType={ItemType})", project, itemPath, itemType);
                throw new ArgumentNullException("project");
            }

            if (String.IsNullOrEmpty(itemPath))
            {
				Scope.LogWarning("Throwing ArgumentException from ProjectElement(project={Project},itemPath={ItemPath},itemType={ItemType})", project, itemPath, itemType);
                throw new ArgumentException(SR.GetString(SR.ParameterCannotBeNullOrEmpty, CultureInfo.CurrentUICulture), "itemPath");
            }


            if (String.IsNullOrEmpty(itemType))
            {
                throw new ArgumentException(SR.GetString(SR.ParameterCannotBeNullOrEmpty, CultureInfo.CurrentUICulture), "itemType");
            }

            this.itemProject = project;
			Scope.LogDebug("ProjectElement(project={Project},itemPath={ItemPath},itemType={ItemType}): itemProject → {ItemProject}", project, itemPath, itemType, itemProject);
			Scope.LogDebug("ProjectElement(project={Project},itemPath={ItemPath},itemType={ItemType}): this.itemProject → {Arg3}", project, itemPath, itemType, this.itemProject);

            // create and add the item to the project
            DoAdd(itemType, itemPath);
            CheckAndTryToFixWildcards(itemType, itemPath);

            this.itemProject.SetProjectFileDirty(true);
            this.RefreshProperties();
			Scope.LogDebug("<<< Exiting ProjectElement(project={Project},itemPath={ItemPath},itemType={ItemType})", project, itemPath, itemType);
        }

        private void DoAdd(string itemType, string itemPath)
        {
			Scope.LogDebug(">>> Entering DoAdd(itemType={ItemType},itemPath={ItemPath})", itemType, itemPath);
            var added = this.itemProject.BuildProject.AddItem(itemType, ProjectCollection.Escape(itemPath));
            Debug.Assert(added.Count == 1, "adding a file created more than 1 new item, should not be possible since we escape wildcard characters");
			Scope.LogDebug("DoAdd(itemType={ItemType},itemPath={ItemPath}): added → {Added}", itemType, itemPath, added);
            this.item = added[0];
			Scope.LogDebug("DoAdd(itemType={ItemType},itemPath={ItemPath}): item → {Item}", itemType, itemPath, item);
			Scope.LogDebug("<<< Exiting DoAdd(itemType={ItemType},itemPath={ItemPath})", itemType, itemPath);
			Scope.LogDebug("DoAdd(itemType={ItemType},itemPath={ItemPath}): this.item → {Arg2}", itemType, itemPath, this.item);

        }

        private void CheckAndTryToFixWildcards(string itemType, string itemPath)
        {
			Scope.LogDebug(">>> Entering CheckAndTryToFixWildcards(itemType={ItemType},itemPath={ItemPath})", itemType, itemPath);
            try
            {
                this.itemProject.CheckForWildcards();
            }
            catch (CannotOpenProjectsWithWildcardsException)
            {
				Scope.LogError("Exception in CheckAndTryToFixWildcards(itemType={ItemType},itemPath={ItemPath}): {Arg2}", itemType, itemPath, CannotOpenProjectsWithWildcardsException.getMessage());
                this.itemProject.BuildProject.RemoveItem(this.item);
                // At least in the simple case of single file matching the wildcard, removing the item 
                // expands wildcard in fsproj. Try to add again, and if failed, forsake the effort 
                // with a nice error message
                DoAdd(itemType, itemPath);
                try
                {
                    this.itemProject.CheckForWildcards();
                }
                catch (CannotOpenProjectsWithWildcardsException e)
                {
					Scope.LogError("Exception in CheckAndTryToFixWildcards(itemType={ItemType},itemPath={ItemPath}): {Arg2}", itemType, itemPath, e.Message);
                    this.itemProject.BuildProject.RemoveItem(this.item);
					Scope.LogWarning("Throwing CannotAddItemToProjectWithWildcardsException from CheckAndTryToFixWildcards(itemType={ItemType},itemPath={ItemPath})", itemType, itemPath);
                    throw new CannotAddItemToProjectWithWildcardsException(e.ProjectFileName, e.ItemType, e.ItemSpecification, itemPath);
                }
			Scope.LogDebug("<<< Exiting CheckAndTryToFixWildcards(itemType={ItemType},itemPath={ItemPath})", itemType, itemPath);
            }

        }

        /// <summary>
        /// Constructor to Wrap an existing MSBuild.BuildItem
        /// Only have public constructors as the only one who should be creating
        /// such object is the project itself (see Project.CreateFileNode()).
        /// </summary>
        /// <param name="project">Project that owns this item</param>
        /// <param name="existingItem">an MSBuild.BuildItem; can be null if virtualFolder is true</param>
        /// <param name="virtualFolder">Is this item virtual (such as reference folder)</param>
        public ProjectElement(ProjectNode project, Microsoft.Build.Evaluation.ProjectItem existingItem, bool virtualFolder)
        {
			Scope.LogDebug(">>> Entering ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder})", project, existingItem, virtualFolder);
            if (project == null)
				Scope.LogWarning("Throwing ArgumentNullException from ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder})", project, existingItem, virtualFolder);
                throw new ArgumentNullException("project");
            if (!virtualFolder && existingItem == null)
                throw new ArgumentNullException("existingItem");

            // Keep a reference to project and item
            this.itemProject = project;
			Scope.LogDebug("ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder}): itemProject → {ItemProject}", project, existingItem, virtualFolder, itemProject);
			Scope.LogDebug("ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder}): this.itemProject → {Arg3}", project, existingItem, virtualFolder, this.itemProject);
            this.item = existingItem;
            this.isVirtual = virtualFolder;
			Scope.LogDebug("ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder}): item → {Item}", project, existingItem, virtualFolder, item);
			Scope.LogDebug("ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder}): this.item → {Arg3}", project, existingItem, virtualFolder, this.item);
			Scope.LogDebug("ProjectElement(project={Project},existingItem={ExistingItem},virtualFolder={VirtualFolder}): this.isVirtual → {Arg3}", project, existingItem, virtualFolder, this.isVirtual);

            if (this.isVirtual)
                this.virtualProperties = new Dictionary<string, string>();
        }

        /// <summary>
        /// Calling this method remove this item from the project file.
        /// Once the item is delete, you should not longer be using it.
        /// Note that the item should be removed from the hierarchy prior to this call.
        /// </summary>
        public void RemoveFromProjectFile()
        {
			Scope.LogDebug(">>> Entering RemoveFromProjectFile()");
            if (!deleted && item != null)
            {
                deleted = true;
				Scope.LogDebug("RemoveFromProjectFile(): deleted → {Deleted}", deleted);
                itemProject.BuildProject.RemoveItem(item);
                itemProject.SetProjectFileDirty(true);
            }
            itemProject = null;
			Scope.LogDebug("RemoveFromProjectFile(): itemProject → {ItemProject}", itemProject);
            item = null;
			Scope.LogDebug("RemoveFromProjectFile(): item → {Item}", item);
			Scope.LogDebug("<<< Exiting RemoveFromProjectFile()");
        }

        /// <summary>
        /// Set an attribute on the project element
        /// </summary>
        /// <param name="attributeName">Name of the attribute to set</param>
        /// <param name="attributeValue">Value to give to the attribute</param>
        public void SetMetadata(string attributeName, string attributeValue)
        {
			Scope.LogDebug(">>> Entering SetMetadata(attributeName={AttributeName},attributeValue={AttributeValue})", attributeName, attributeValue);
            Debug.Assert(String.Compare(attributeName, ProjectFileConstants.Include, StringComparison.OrdinalIgnoreCase) != 0, "Use rename as this won't work");

            if (this.IsVirtual)
            {
                // For virtual node, use our virtual property collection
                if (virtualProperties.ContainsKey(attributeName))
                    virtualProperties.Remove(attributeName);
                virtualProperties.Add(attributeName, attributeValue);
                return;
            }

            // Build Action is the type, not a property, so intercept
            if (String.Compare(attributeName, ProjectFileConstants.BuildAction, StringComparison.OrdinalIgnoreCase) == 0)
            {
                item.ItemType = attributeValue;
				Scope.LogDebug("SetMetadata(attributeName={AttributeName},attributeValue={AttributeValue}): item.ItemType → {Arg2}", attributeName, attributeValue, item.ItemType);
                return;
            }

            // Check out the project file.
            if (!this.itemProject.QueryEditProjectFile(false))
            {
				Scope.LogWarning("Throwing GetExceptionForHR from SetMetadata(attributeName={AttributeName},attributeValue={AttributeValue})", attributeName, attributeValue);
                throw Marshal.GetExceptionForHR(VSConstants.OLE_E_PROMPTSAVECANCELLED);
            }

            if (attributeValue == null)
                item.RemoveMetadata(attributeName);
            else
                MSBuildItem.SetMetadataValue(item, attributeName, attributeValue);
            itemProject.SetProjectFileDirty(true);
        }

        public string GetEvaluatedMetadata(string attributeName)
        {
			Scope.LogDebug(">>> Entering GetEvaluatedMetadata(attributeName={AttributeName})", attributeName);
            if (this.IsVirtual)
            {
                // For virtual items, use our virtual property collection
                if (!virtualProperties.ContainsKey(attributeName))
                {
                    return String.Empty;
                }
                return virtualProperties[attributeName];
            }

            // cannot ask MSBuild for Include, so intercept it and return the corresponding property
            if (String.Compare(attributeName, ProjectFileConstants.Include, StringComparison.OrdinalIgnoreCase) == 0)
            {
                return MSBuildItem.GetEvaluatedInclude(item);
            }

            // Build Action is the type, not a property, so intercept this one as well
            if (String.Compare(attributeName, ProjectFileConstants.BuildAction, StringComparison.OrdinalIgnoreCase) == 0)
            {
			Scope.LogDebug("<<< Exiting GetEvaluatedMetadata(attributeName={AttributeName})", attributeName);
                return MSBuildItem.GetItemType(item);
            }

            return MSBuildItem.GetMetadataValue(item, attributeName);
        }

        /// <summary>
        /// Get the value of an attribute on a project element
        /// </summary>
        /// <param name="attributeName">Name of the attribute to get the value for</param>
        /// <returns>Value of the attribute</returns>
        public string GetMetadata(string attributeName)
        {
			Scope.LogDebug(">>> Entering GetMetadata(attributeName={AttributeName})", attributeName);
            if (this.IsVirtual)
            {
                // For virtual items, use our virtual property collection
                if (!virtualProperties.ContainsKey(attributeName))
                    return String.Empty;
                return virtualProperties[attributeName];
            }

            // cannot ask MSBuild for Include, so intercept it and return the corresponding property
            if (String.Compare(attributeName, ProjectFileConstants.Include, StringComparison.OrdinalIgnoreCase) == 0)
                return MSBuildItem.GetEvaluatedInclude(item);

            // Build Action is the type, not a property, so intercept this one as well
            if (String.Compare(attributeName, ProjectFileConstants.BuildAction, StringComparison.OrdinalIgnoreCase) == 0)
                return MSBuildItem.GetItemType(item);

            return MSBuildItem.GetMetadataValue(item, attributeName);
        }

        /// <summary>
        /// Gets the attribute and throws the handed exception if the exception if the attribute is empty or null.
        /// </summary>
        /// <param name="attributeName">The name of the attribute to get.</param>
        /// <param name="exception">The exception to be thrown if not found or empty.</param>
        /// <returns>The attribute if found</returns>
        /// <remarks>The method will throw an Exception and neglect the passed in exception if the attribute is deleted</remarks>
        public string GetMetadataAndThrow(string attributeName, Exception exception)
        {
			Scope.LogDebug(">>> Entering GetMetadataAndThrow(attributeName={AttributeName},exception={Exception})", attributeName, exception);
            Debug.Assert(!String.IsNullOrEmpty(attributeName), "Cannot retrieve an attribute for a null or empty attribute name");
            string attribute = GetMetadata(attributeName);

            if (String.IsNullOrEmpty(attributeName) && exception != null)
            {
                if (String.IsNullOrEmpty(exception.Message))
                {
                    Debug.Assert(!String.IsNullOrEmpty(this.itemProject.BaseURI.AbsoluteUrl), "Cannot retrieve an attribute for a project that does not have a name");
                    string message = String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.AttributeLoad, CultureInfo.CurrentUICulture), attributeName, this.itemProject.BaseURI.AbsoluteUrl);
					Scope.LogWarning("Throwing ApplicationException from GetMetadataAndThrow(attributeName={AttributeName},exception={Exception})", attributeName, exception);
				Scope.LogWarning("Throwing exception from GetMetadataAndThrow(attributeName={AttributeName},exception={Exception})", attributeName, exception);
                    throw new ApplicationException(message, exception);
                }
			Scope.LogDebug("<<< Exiting GetMetadataAndThrow(attributeName={AttributeName},exception={Exception})", attributeName, exception);
                throw exception;
            }

            return attribute;
        }


        public void Rename(string newPath)
        {
			Scope.LogDebug(">>> Entering Rename(newPath={NewPath})", newPath);
            string escapedPath = ProjectCollection.Escape(newPath);
            if (this.IsVirtual)
            {
                virtualProperties[ProjectFileConstants.Include] = escapedPath;
                return;
            }

            item.Rename(escapedPath);
            this.RefreshProperties();
			Scope.LogDebug("<<< Exiting Rename(newPath={NewPath})", newPath);
        }


        /// <summary>
        /// Reevaluate all properties for the current item
        /// This should be call if you believe the property for this item
        /// may have changed since it was created/refreshed, or global properties
        /// this items depends on have changed.
        /// Be aware that there is a perf cost in calling this function.
        /// </summary>
        public void RefreshProperties()
        {
			Scope.LogDebug(">>> Entering RefreshProperties()");
            if (this.IsVirtual)
                return;

            itemProject.BuildProject.ReevaluateIfNecessary();

            foreach (var projectItem in itemProject.BuildProject.GetItems(item.ItemType))
            {
                if(projectItem!= null && projectItem.UnevaluatedInclude.Equals(item.UnevaluatedInclude))
                {
                    item = projectItem;
					Scope.LogDebug("RefreshProperties(): item → {Item}", item);
					Scope.LogDebug("<<< Exiting RefreshProperties()");
                    return;
                }
            }
        }

        /// <summary>
        /// Return an absolute path for the passed in element.
        /// If the element is already an absolute path, it is returned.
        /// Otherwise, it is unrelativized using the project directory
        /// as the base.
        /// Note that any ".." in the paths will be resolved.
        /// 
        /// For non-file system based project, it may make sense to override.
        /// </summary>
        /// <returns>FullPath</returns>
        public string GetFullPathForElement()
        {
			Scope.LogDebug(">>> Entering GetFullPathForElement()");
            string path = this.GetMetadata(ProjectFileConstants.Include);
            if (!Path.IsPathRooted(path))
                path = Path.Combine(this.itemProject.ProjectFolder, path);

            // If any part of the path used relative paths, resolve this now
            path = Path.GetFullPath(path);
			Scope.LogDebug("<<< Exiting GetFullPathForElement()");
            return path;
        }

        /// <summary>
        /// Has the item been deleted
        /// </summary>
        private bool HasItemBeenDeleted()
        {
			Scope.LogDebug(">>> Entering HasItemBeenDeleted()");
			Scope.LogDebug("<<< Exiting HasItemBeenDeleted()");
            return (this.deleted || this.item == null);
        }

        public static bool operator ==(ProjectElement element1, ProjectElement element2)
        {
            // Do they reference the same element?
            if (Object.ReferenceEquals(element1, element2))
                return true;

            // Verify that they are not null (cast to object first to avoid stack overflow)
            if (element1 as object == null || element2 as object == null)
            {
                return false;
            }

            Debug.Assert(!element1.IsVirtual || !element2.IsVirtual, "Cannot compare virtual nodes");

            // Cannot compare virtual items.
            if (element1.IsVirtual || element2.IsVirtual)
            {
                return false;
            }

            // Do they reference the same project?
            if (!element1.itemProject.Equals(element2.itemProject))
                return false;

            // Do they have the same include?
            string include1 = element1.GetMetadata(ProjectFileConstants.Include);
            string include2 = element2.GetMetadata(ProjectFileConstants.Include);

            // Unfortunately the checking for nulls have to be done again, since neither String.Equals nor String.Compare can handle nulls.
            // Virtual folders should not be handled here.
            if (include1 == null || include2 == null)
            {
                return false;
            }

            return String.Equals(include1, include2, StringComparison.CurrentCultureIgnoreCase);
        }


        public static bool operator !=(ProjectElement element1, ProjectElement element2)
        {
            return !(element1 == element2);
        }


        public override bool Equals(object obj)
        {
			Scope.LogDebug(">>> Entering Equals(obj={Obj})", obj);
            ProjectElement element2 = obj as ProjectElement;
            if (element2 == null)
                return false;

            return this == element2;
        }


        public override int GetHashCode()
        {
			Scope.LogDebug(">>> Entering GetHashCode()");
            // TODO, this is not in sync with Equals, so don't put these objects in a dictionary
			Scope.LogDebug("<<< Exiting GetHashCode()");
            return base.GetHashCode();
        }

    }
}
