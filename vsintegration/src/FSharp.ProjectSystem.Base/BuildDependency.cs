// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using System.Diagnostics;
using System.Globalization;
using System.Collections;
using System.IO;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class BuildDependency : IVsBuildDependency
    {
        Guid referencedProjectGuid = Guid.Empty;
        ProjectNode projectMgr = null;

        public BuildDependency(ProjectNode projectMgr, Guid projectReference)
        {
			Scope.LogDebug(">>> Entering BuildDependency(projectMgr={ProjectMgr},projectReference={ProjectReference})", projectMgr, projectReference);
            this.referencedProjectGuid = projectReference;
            this.projectMgr = projectMgr;
			Scope.LogDebug("BuildDependency(projectMgr={ProjectMgr},projectReference={ProjectReference}): projectMgr → {ProjectMgr1}", projectMgr, projectReference, projectMgr);
			Scope.LogDebug("BuildDependency(projectMgr={ProjectMgr},projectReference={ProjectReference}): this.referencedProjectGuid → {Arg2}", projectMgr, projectReference, this.referencedProjectGuid);
			Scope.LogDebug("<<< Exiting BuildDependency(projectMgr={ProjectMgr},projectReference={ProjectReference})", projectMgr, projectReference);
        }

        public int get_CanonicalName(out string canonicalName)
        {
			Scope.LogDebug(">>> Entering get_CanonicalName()");
            canonicalName = null;
			Scope.LogDebug("get_CanonicalName(): canonicalName → {CanonicalName}", canonicalName);
			Scope.LogDebug("<<< Exiting get_CanonicalName()");
            return VSConstants.S_OK;
        }

        public int get_Type(out System.Guid guidType)
        {
			Scope.LogDebug(">>> Entering get_Type()");
            // All our dependencies are build projects
            guidType = VSConstants.GUID_VS_DEPTYPE_BUILD_PROJECT;
			Scope.LogDebug("get_Type(): guidType → {GuidType}", guidType);
			Scope.LogDebug("<<< Exiting get_Type()");
            return VSConstants.S_OK;
        }

        public int get_Description(out string description)
        {
			Scope.LogDebug(">>> Entering get_Description()");
            description = null;
			Scope.LogDebug("get_Description(): description → {Description}", description);
			Scope.LogDebug("<<< Exiting get_Description()");
            return VSConstants.S_OK;
        }

        public int get_HelpContext(out uint helpContext)
        {
			Scope.LogDebug(">>> Entering get_HelpContext()");
            helpContext = 0;
			Scope.LogDebug("get_HelpContext(): helpContext → {HelpContext}", helpContext);
			Scope.LogDebug("<<< Exiting get_HelpContext()");
            return VSConstants.E_NOTIMPL;
        }

        public int get_HelpFile(out string helpFile)
        {
			Scope.LogDebug(">>> Entering get_HelpFile()");
            helpFile = null;
			Scope.LogDebug("get_HelpFile(): helpFile → {HelpFile}", helpFile);
			Scope.LogDebug("<<< Exiting get_HelpFile()");
            return VSConstants.E_NOTIMPL;
        }

        public int get_MustUpdateBefore(out int mustUpdateBefore)
        {
			Scope.LogDebug(">>> Entering get_MustUpdateBefore()");
            // Must always update dependencies
            mustUpdateBefore = 1;
			Scope.LogDebug("get_MustUpdateBefore(): mustUpdateBefore → {MustUpdateBefore}", mustUpdateBefore);

			Scope.LogDebug("<<< Exiting get_MustUpdateBefore()");
            return VSConstants.S_OK;
        }

        public int get_ReferredProject(out object unknownProject)
        {
			Scope.LogDebug(">>> Entering get_ReferredProject()");
            unknownProject = null;
            
			Scope.LogDebug("get_ReferredProject(): unknownProject → {UnknownProject}", unknownProject);
            unknownProject = this.GetReferencedHierarchy();

            // If we cannot find the referenced hierarchy return S_FALSE.
			Scope.LogDebug("<<< Exiting get_ReferredProject()");
            return (unknownProject == null) ? VSConstants.S_FALSE : VSConstants.S_OK;
        }

        private IVsHierarchy GetReferencedHierarchy()
        {
			Scope.LogDebug(">>> Entering GetReferencedHierarchy()");
            IVsHierarchy hierarchy = null;

            if (this.referencedProjectGuid == Guid.Empty || this.projectMgr == null || this.projectMgr.IsClosed)
            {
			Scope.LogDebug("<<< Exiting GetReferencedHierarchy()");
                return hierarchy;
            }

            return VsShellUtilities.GetHierarchy(this.projectMgr.Site, this.referencedProjectGuid);

        }

    }
}
