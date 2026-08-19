// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Designer.Interfaces;
using System;
using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Diagnostics;

using ErrorHandler = Microsoft.VisualStudio.ErrorHandler;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    /// <summary>
    /// This class is used to enable launching the project properties
    /// editor from the Properties Browser.
    /// </summary>
    internal class PropertiesEditorLauncher : ComponentEditor
    {
        private ServiceProvider serviceProvider;

        public PropertiesEditorLauncher(ServiceProvider serviceProvider)
        {
			Scope.LogDebug(">>> Entering PropertiesEditorLauncher(serviceProvider={ServiceProvider})", serviceProvider);
            if (serviceProvider == null)
				Scope.LogWarning("Throwing ArgumentNullException from PropertiesEditorLauncher(serviceProvider={ServiceProvider})", serviceProvider);
                throw new ArgumentNullException("serviceProvider");

            this.serviceProvider = serviceProvider;
			Scope.LogDebug("PropertiesEditorLauncher(serviceProvider={ServiceProvider}): this.serviceProvider → {Arg1}", serviceProvider, this.serviceProvider);
			Scope.LogDebug("PropertiesEditorLauncher(serviceProvider={ServiceProvider}): serviceProvider → {ServiceProvider1}", serviceProvider, serviceProvider);
        }

        /// <summary>
        /// Launch the Project Properties Editor (properties pages)
        /// </summary>
        /// <returns>If we succeeded or not</returns>
        public override bool EditComponent(ITypeDescriptorContext context, object component)
        {
			Scope.LogDebug(">>> Entering EditComponent(context={Context},component={Component})", context, component);
            if (component is ProjectNodeProperties)
            {
                IVsPropertyPageFrame propertyPageFrame = (IVsPropertyPageFrame)serviceProvider.GetService((typeof(SVsPropertyPageFrame)));
				Scope.LogDebug("EditComponent(context={Context},component={Component}): propertyPageFrame → {PropertyPageFrame}", context, component, propertyPageFrame);

                int hr = propertyPageFrame.ShowFrame(Guid.Empty);
				Scope.LogDebug("EditComponent(context={Context},component={Component}): hr → {Hr}", context, component, hr);
                if (ErrorHandler.Succeeded(hr))
                    return true;
                else
                    propertyPageFrame.ReportError(hr);
            }

			Scope.LogDebug("<<< Exiting EditComponent(context={Context},component={Component})", context, component);
            return false;
        }

    }
}
