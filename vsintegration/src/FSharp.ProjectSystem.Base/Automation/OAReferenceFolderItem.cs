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
    /// Contains OAReferenceItem objects 
    /// </summary>
    [SuppressMessage("Microsoft.Interoperability", "CA1405:ComVisibleTypeBaseTypesShouldBeComVisible")]
    [ComVisible(true), CLSCompliant(false)]
    public class OAReferenceFolderItem : OAProjectItem<ReferenceContainerNode>
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        internal OAReferenceFolderItem(OAProject project, ReferenceContainerNode node)
            : base(project, node)
        {
		Scope.LogDebug(">>> Entering OAReferenceFolderItem(project={Project},node={Node})", project, node);
		Scope.LogDebug("<<< Exiting OAReferenceFolderItem(project={Project},node={Node})", project, node);
        }

        /// <summary>
        /// Returns the project items collection of all the references defined for this project.
        /// </summary>
        public override EnvDTE.ProjectItems ProjectItems
        {
            get
            {
                return new OANavigableProjectItems(this.Project, this.GetListOfProjectItems(), this.Node);
            }
        }

        private List<EnvDTE.ProjectItem> GetListOfProjectItems()
        {
			Scope.LogDebug(">>> Entering GetListOfProjectItems()");
            List<EnvDTE.ProjectItem> list = new List<EnvDTE.ProjectItem>();
            for (HierarchyNode child = this.Node.FirstChild; child != null; child = child.NextSibling)
            {
                if (child is ReferenceNode)
                {
                    list.Add(new OAReferenceItem(this.Project, child as ReferenceNode));
                }
            }

			Scope.LogDebug("<<< Exiting GetListOfProjectItems()");
            return list;
        }
    }
}
