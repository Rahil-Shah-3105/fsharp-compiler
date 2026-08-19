// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
    using System;
    using System.Diagnostics;
    using Microsoft.VisualStudio.Shell.Interop;

    public partial class ProjectNode
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private EventHandler<ProjectPropertyChangedArgs> projectPropertiesListeners;

        internal event EventHandler<ProjectPropertyChangedArgs> OnProjectPropertyChanged
        {
            add { projectPropertiesListeners += value; }
            remove { projectPropertiesListeners -= value; }
        }

        internal void RaiseProjectPropertyChanged(string propertyName, string oldValue, string newValue)
        {
			Scope.LogDebug(">>> Entering RaiseProjectPropertyChanged(propertyName={PropertyName},oldValue={OldValue},newValue={NewValue})", propertyName, oldValue, newValue);
            if (null != projectPropertiesListeners)
            {
                projectPropertiesListeners(this, new ProjectPropertyChangedArgs(propertyName, oldValue, newValue));
            }
			Scope.LogDebug("<<< Exiting RaiseProjectPropertyChanged(propertyName={PropertyName},oldValue={OldValue},newValue={NewValue})", propertyName, oldValue, newValue);
        }
    }

}
