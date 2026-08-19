// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.FSharp.ProjectSystem;
using VSLangProj;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class OABuildManager : ConnectionPointContainer,
                                    IEventSource<_dispBuildManagerEvents>,
                                    BuildManager, 
                                    BuildManagerEvents
    {
        private ProjectNode projectManager;

        internal OABuildManager(ProjectNode project)
        {
			Scope.LogDebug(">>> Entering OABuildManager(project={Project})", project);
            projectManager = project;
            AddEventSource<_dispBuildManagerEvents>(this as IEventSource<_dispBuildManagerEvents>);
			Scope.LogDebug("OABuildManager(project={Project}): projectManager → {ProjectManager}", project, projectManager);
			Scope.LogDebug("<<< Exiting OABuildManager(project={Project})", project);
        }


        public string BuildDesignTimeOutput(string bstrOutputMoniker)
        {
			Scope.LogDebug(">>> Entering BuildDesignTimeOutput(bstrOutputMoniker={BstrOutputMoniker})", bstrOutputMoniker);
			Scope.LogWarning("Throwing NotImplementedException from BuildDesignTimeOutput(bstrOutputMoniker={BstrOutputMoniker})", bstrOutputMoniker);
			Scope.LogDebug("<<< Exiting BuildDesignTimeOutput(bstrOutputMoniker={BstrOutputMoniker})", bstrOutputMoniker);
            throw new NotImplementedException();
        }

        public EnvDTE.Project ContainingProject
        {
            get { return projectManager.GetAutomationObject() as EnvDTE.Project; }
        }

        public EnvDTE.DTE DTE
        {
            get { return projectManager.Site.GetService(typeof(EnvDTE.DTE)) as EnvDTE.DTE; }
        }

        public object DesignTimeOutputMonikers
        {
            // Notes:
            // Called by .xaml designer to get project design-time outputs (generated files). F# project system doesn't have any generated files.
            get { return new object[0] { }; }
        }

        public object Parent
        {
            get { throw new NotImplementedException(); }
        }

        public event _dispBuildManagerEvents_DesignTimeOutputDeletedEventHandler DesignTimeOutputDeleted;

        public event _dispBuildManagerEvents_DesignTimeOutputDirtyEventHandler DesignTimeOutputDirty;

        private void OnDesignTimeOutputDeleted(object sender, EventArgs args)
        {
			Scope.LogDebug(">>> Entering OnDesignTimeOutputDeleted(sender={Sender},args={Args})", sender, args);
            if (DesignTimeOutputDeleted == null)
                return;

            string moniker = OABuildManager.GetOutputMoniker(sender);
            if (!String.IsNullOrEmpty(moniker))
                DesignTimeOutputDeleted(moniker);
				Scope.LogDebug("<<< Exiting OnDesignTimeOutputDeleted(sender={Sender},args={Args})", sender, args);
        }

        private void OnDesignTimeOutputDirty(object sender, EventArgs args)
        {
			Scope.LogDebug(">>> Entering OnDesignTimeOutputDirty(sender={Sender},args={Args})", sender, args);
            if (DesignTimeOutputDirty == null)
            {
                return;
            }

            string moniker = GetOutputMoniker(sender);
            if (!String.IsNullOrEmpty(moniker))
            {
                DesignTimeOutputDirty(moniker);
            }
			Scope.LogDebug("<<< Exiting OnDesignTimeOutputDirty(sender={Sender},args={Args})", sender, args);
        }

        private static string GetOutputMoniker(object sender)
        {
			Scope.LogDebug(">>> Entering GetOutputMoniker(sender={Sender})", sender);
            IVsOutput2 output = sender as IVsOutput2;
            if (output == null)
                return null;
            string moniker;
            output.get_CanonicalName(out moniker);
			Scope.LogDebug("<<< Exiting GetOutputMoniker(sender={Sender})", sender);
            return moniker;
        }

        void IEventSource<_dispBuildManagerEvents>.OnSinkAdded(_dispBuildManagerEvents sink)
        {
            DesignTimeOutputDeleted += new _dispBuildManagerEvents_DesignTimeOutputDeletedEventHandler(sink.DesignTimeOutputDeleted);
            DesignTimeOutputDirty += new _dispBuildManagerEvents_DesignTimeOutputDirtyEventHandler(sink.DesignTimeOutputDirty);
        }

        void IEventSource<_dispBuildManagerEvents>.OnSinkRemoved(_dispBuildManagerEvents sink)
        {
            DesignTimeOutputDeleted -= new _dispBuildManagerEvents_DesignTimeOutputDeletedEventHandler(sink.DesignTimeOutputDeleted);
            DesignTimeOutputDirty -= new _dispBuildManagerEvents_DesignTimeOutputDirtyEventHandler(sink.DesignTimeOutputDirty);
        }
    }
}
