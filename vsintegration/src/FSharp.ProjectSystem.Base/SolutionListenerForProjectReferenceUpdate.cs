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
using System.Linq;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class SolutionListenerForProjectReferenceUpdate : SolutionListener
    {
        public SolutionListenerForProjectReferenceUpdate(IServiceProvider serviceProvider)
            : base(serviceProvider)
        {
		Scope.LogDebug(">>> Entering SolutionListenerForProjectReferenceUpdate(serviceProvider={ServiceProvider})", serviceProvider);
		Scope.LogDebug("<<< Exiting SolutionListenerForProjectReferenceUpdate(serviceProvider={ServiceProvider})", serviceProvider);
        }

        /// <summary>
        /// Notifies listening clients that the project has been opened. 
        /// This method is called when on opening solution and when project is reloaded.
        /// If project was modified before opening (i.e. target framework moniker was changed) then it can:
        ///   1) have bad references - new version of target framework is lower than version of target framework in one of project references
        ///   2) be the cause of bad references - current project A was referenced by project B and new version of target framework in A is higher than in B
        /// To deal with this situation we renew state of error in:
        ///   - project references of current project (solve 1)
        ///   - project references of all project that point to current project (solve 2)
        /// </summary>
        public override int OnAfterOpenProject(IVsHierarchy hierarchy, int added)
        {
			Scope.LogDebug(">>> Entering OnAfterOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
            var projectReferences = GetProjectReferencesContainingThisProject(hierarchy);
            foreach (var projRef in projectReferences)
            {
			Scope.LogDebug("OnAfterOpenProject(hierarchy={Hierarchy},added={Added}): projectReferences → {ProjectReferences}", hierarchy, added, projectReferences);
                // refresh all references to specified project
                projRef.RefreshProjectReferenceErrorState();
            }

            var refContainerProvider = hierarchy as IReferenceContainerProvider;
            if (refContainerProvider != null)
            {
                var refContainer = refContainerProvider.GetReferenceContainer();
				Scope.LogDebug("OnAfterOpenProject(hierarchy={Hierarchy},added={Added}): refContainer → {RefContainer}", hierarchy, added, refContainer);
                foreach (var projRef in refContainer.EnumReferences().OfType<ProjectReferenceNode>())
                {
                    projRef.RefreshProjectReferenceErrorState();
                }
            }

			Scope.LogDebug("<<< Exiting OnAfterOpenProject(hierarchy={Hierarchy},added={Added})", hierarchy, added);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Delete this project from the references of projects of this type, if it is found.
        /// </summary>
        /// <param name="hierarchy"></param>
        /// <param name="removed"></param>
        /// <returns></returns>
        public override int OnBeforeCloseProject(IVsHierarchy hierarchy, int removed)
        {
			Scope.LogDebug(">>> Entering OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed})", hierarchy, removed);
            if (removed != 0)
            {
                List<ProjectReferenceNode> projectReferences = this.GetProjectReferencesContainingThisProject(hierarchy);
				Scope.LogDebug("OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed}): projectReferences → {ProjectReferences}", hierarchy, removed, projectReferences);

                foreach (ProjectReferenceNode projectReference in projectReferences)
                {
                    // Remove will delete error associated with reference
                    projectReference.Remove(false);
                    // Set back the remove state on the project reference. The reason why we are doing this is that the OnBeforeUnloadProject immediately calls
                    // OnBeforeCloseProject, thus we would be deleting references when we should not. Unload should not remove references.
                    projectReference.CanRemoveReference = true;
					Scope.LogDebug("OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed}): projectReference.CanRemoveReference → {Arg2}", hierarchy, removed, projectReference.CanRemoveReference);
                }
            }

			Scope.LogDebug("<<< Exiting OnBeforeCloseProject(hierarchy={Hierarchy},removed={Removed})", hierarchy, removed);
            return VSConstants.S_OK;
        }


        /// <summary>
        /// Needs to update the dangling reference on projects that contain this hierarchy as project reference.
        /// </summary>
        /// <param name="stubHierarchy"></param>
        /// <param name="realHierarchy"></param>
        /// <returns></returns>
        public override int OnAfterLoadProject(IVsHierarchy stubHierarchy, IVsHierarchy realHierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterLoadProject(stubHierarchy={StubHierarchy},realHierarchy={RealHierarchy})", stubHierarchy, realHierarchy);
            List<ProjectReferenceNode> projectReferences = this.GetProjectReferencesContainingThisProject(realHierarchy);

			Scope.LogDebug("OnAfterLoadProject(stubHierarchy={StubHierarchy},realHierarchy={RealHierarchy}): projectReferences → {ProjectReferences}", stubHierarchy, realHierarchy, projectReferences);
            // Refresh the project reference node. That should trigger the drawing of the normal project reference icon.
            foreach (ProjectReferenceNode projectReference in projectReferences)
            {
                projectReference.CanRemoveReference = true;
				Scope.LogDebug("OnAfterLoadProject(stubHierarchy={StubHierarchy},realHierarchy={RealHierarchy}): projectReference.CanRemoveReference → {Arg2}", stubHierarchy, realHierarchy, projectReference.CanRemoveReference);

                projectReference.OnInvalidateItems(projectReference.Parent);
            }

			Scope.LogDebug("<<< Exiting OnAfterLoadProject(stubHierarchy={StubHierarchy},realHierarchy={RealHierarchy})", stubHierarchy, realHierarchy);
            return VSConstants.S_OK;
        }


        public override int OnAfterRenameProject(IVsHierarchy hierarchy)
        {
			Scope.LogDebug(">>> Entering OnAfterRenameProject(hierarchy={Hierarchy})", hierarchy);
            if (hierarchy == null)
            {
                return VSConstants.E_INVALIDARG;
            }

            try
            {
                List<ProjectReferenceNode> projectReferences = this.GetProjectReferencesContainingThisProject(hierarchy);
				Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): projectReferences → {ProjectReferences}", hierarchy, projectReferences);

                // Collect data that is needed to initialize the new project reference node.
                string projectRef;
                ErrorHandler.ThrowOnFailure(this.Solution.GetProjrefOfProject(hierarchy, out projectRef));

                object nameAsObject;
                ErrorHandler.ThrowOnFailure(hierarchy.GetProperty(VSConstants.VSITEMID_ROOT, (int)__VSHPROPID.VSHPROPID_Name, out nameAsObject));
                string projectName = (string)nameAsObject;

                string projectPath = String.Empty;

                if (hierarchy is IVsProject3)
                {
                    IVsProject3 project = (IVsProject3)hierarchy;
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): project → {Project}", hierarchy, project);

                    ErrorHandler.ThrowOnFailure(project.GetMkDocument(VSConstants.VSITEMID_ROOT, out projectPath));
                }

                // Remove and re add the node.
                foreach (ProjectReferenceNode projectReference in projectReferences)
                {
                    ProjectNode projectMgr = projectReference.ProjectMgr;
                    IReferenceContainer refContainer = projectMgr.GetReferenceContainer();
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): refContainer → {RefContainer}", hierarchy, refContainer);
                    projectReference.Remove(false);

                    VSCOMPONENTSELECTORDATA selectorData = new VSCOMPONENTSELECTORDATA();
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): selectorData → {SelectorData}", hierarchy, selectorData);
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): selectorData.type → {Arg1}", hierarchy, selectorData.type);
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): selectorData.bstrTitle → {Arg1}", hierarchy, selectorData.bstrTitle);
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): selectorData.bstrFile → {Arg1}", hierarchy, selectorData.bstrFile);
					Scope.LogDebug("OnAfterRenameProject(hierarchy={Hierarchy}): selectorData.bstrProjRef → {Arg1}", hierarchy, selectorData.bstrProjRef);
                    selectorData.type = VSCOMPONENTTYPE.VSCOMPONENTTYPE_Project;
                    selectorData.bstrTitle = projectName;
                    selectorData.bstrFile = projectPath;
                    selectorData.bstrProjRef = projectRef;
                    refContainer.AddReferenceFromSelectorData(selectorData);
                }
            }
            catch (COMException e)
            {
                Trace.WriteLine("Exception :" + e.Message);
			Scope.LogDebug("<<< Exiting OnAfterRenameProject(hierarchy={Hierarchy})", hierarchy);
                return e.ErrorCode;
            }

            return VSConstants.S_OK;
        }


        public override int OnBeforeUnloadProject(IVsHierarchy realHierarchy, IVsHierarchy stubHierarchy)
        {
			Scope.LogDebug(">>> Entering OnBeforeUnloadProject(realHierarchy={RealHierarchy},stubHierarchy={StubHierarchy})", realHierarchy, stubHierarchy);
            List<ProjectReferenceNode> projectReferences = this.GetProjectReferencesContainingThisProject(realHierarchy);

			Scope.LogDebug("OnBeforeUnloadProject(realHierarchy={RealHierarchy},stubHierarchy={StubHierarchy}): projectReferences → {ProjectReferences}", realHierarchy, stubHierarchy, projectReferences);
            // Refresh the project reference node. That should trigger the drawing of the dangling project reference icon.
            foreach (ProjectReferenceNode projectReference in projectReferences)
            {
                projectReference.IsNodeValid = true;
				Scope.LogDebug("OnBeforeUnloadProject(realHierarchy={RealHierarchy},stubHierarchy={StubHierarchy}): projectReference.IsNodeValid → {Arg2}", realHierarchy, stubHierarchy, projectReference.IsNodeValid);
                projectReference.OnInvalidateItems(projectReference.Parent);
                projectReference.CanRemoveReference = false;
				Scope.LogDebug("OnBeforeUnloadProject(realHierarchy={RealHierarchy},stubHierarchy={StubHierarchy}): projectReference.CanRemoveReference → {Arg2}", realHierarchy, stubHierarchy, projectReference.CanRemoveReference);
                projectReference.IsNodeValid = false;
                projectReference.DropReferencedProjectCache();

                // delete any 'reference' related errors that were induced by this project
                projectReference.CleanProjectReferenceErrorState();
            }

			Scope.LogDebug("<<< Exiting OnBeforeUnloadProject(realHierarchy={RealHierarchy},stubHierarchy={StubHierarchy})", realHierarchy, stubHierarchy);
            return VSConstants.S_OK;

        }

        private List<ProjectReferenceNode> GetProjectReferencesContainingThisProject(IVsHierarchy inputHierarchy)
        {
			Scope.LogDebug(">>> Entering GetProjectReferencesContainingThisProject(inputHierarchy={InputHierarchy})", inputHierarchy);
            List<ProjectReferenceNode> projectReferences = new List<ProjectReferenceNode>();
            if (this.Solution == null || inputHierarchy == null)
            {
                return projectReferences;
            }

            uint flags = (uint)(__VSENUMPROJFLAGS.EPF_ALLPROJECTS | __VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION);
            Guid enumOnlyThisType = Guid.Empty;
            IEnumHierarchies enumHierarchies = null;

            ErrorHandler.ThrowOnFailure(this.Solution.GetProjectEnum(flags, ref enumOnlyThisType, out enumHierarchies));
            Debug.Assert(enumHierarchies != null, "Could not get list of hierarchies in solution");

            IVsHierarchy[] hierarchies = new IVsHierarchy[1];
            uint fetched;
            int returnValue = VSConstants.S_OK;
			Scope.LogDebug("GetProjectReferencesContainingThisProject(inputHierarchy={InputHierarchy}): returnValue → {ReturnValue}", inputHierarchy, returnValue);
            do
            {
                returnValue = enumHierarchies.Next(1, hierarchies, out fetched);
                Debug.Assert(fetched <= 1, "We asked one project to be fetched VSCore gave more than one. We cannot handle that");
                if (returnValue == VSConstants.S_OK && fetched == 1)
                {
                    IVsHierarchy hierarchy = hierarchies[0];
                    Debug.Assert(hierarchy != null, "Could not retrieve a hierarchy");
                    IReferenceContainerProvider provider = hierarchy as IReferenceContainerProvider;
                    if (provider != null)
                    {
                        IReferenceContainer referenceContainer = provider.GetReferenceContainer();
						Scope.LogDebug("GetProjectReferencesContainingThisProject(inputHierarchy={InputHierarchy}): referenceContainer → {ReferenceContainer}", inputHierarchy, referenceContainer);

                        Debug.Assert(referenceContainer != null, "Could not found the References virtual node");
                        ProjectReferenceNode projectReferenceNode = this.GetProjectReferenceOnNodeForHierarchy(referenceContainer.EnumReferences(), inputHierarchy);
						Scope.LogDebug("GetProjectReferencesContainingThisProject(inputHierarchy={InputHierarchy}): projectReferenceNode → {ProjectReferenceNode}", inputHierarchy, projectReferenceNode);
                        if (projectReferenceNode != null)
                        {
                            projectReferences.Add(projectReferenceNode);
                        }
                    }
                }
            } while (returnValue == VSConstants.S_OK && fetched == 1);

			Scope.LogDebug("<<< Exiting GetProjectReferencesContainingThisProject(inputHierarchy={InputHierarchy})", inputHierarchy);
            return projectReferences;
        }

        private ProjectReferenceNode GetProjectReferenceOnNodeForHierarchy(IList<ReferenceNode> references, IVsHierarchy inputHierarchy)
        {
			Scope.LogDebug(">>> Entering GetProjectReferenceOnNodeForHierarchy(references={References},inputHierarchy={InputHierarchy})", references, inputHierarchy);
            if (references == null)
            {
                return null;
            }

            Guid projectGuid;
            inputHierarchy.GetGuidProperty(VSConstants.VSITEMID_ROOT, (int)__VSHPROPID.VSHPROPID_ProjectIDGuid, out projectGuid);

            string canonicalName;
            inputHierarchy.GetCanonicalName(VSConstants.VSITEMID_ROOT, out canonicalName);
            foreach (ReferenceNode refNode in references)
            {
                ProjectReferenceNode projRefNode = refNode as ProjectReferenceNode;
                if (projRefNode != null)
                {
                    if (projRefNode.ReferencedProjectGuid == projectGuid)
                    {
                        return projRefNode;
                    }

                    // Try with canonical names, if the project that is removed is an unloaded project than the above criteria will not pass.
                    if (!String.IsNullOrEmpty(projRefNode.Url) && NativeMethods.IsSamePath(projRefNode.Url, canonicalName))
                    {
                        return projRefNode;
                    }
                }
            }

			Scope.LogDebug("<<< Exiting GetProjectReferenceOnNodeForHierarchy(references={References},inputHierarchy={InputHierarchy})", references, inputHierarchy);
            return null;

        }
    }
}
