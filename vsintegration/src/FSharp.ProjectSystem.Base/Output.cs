// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class Output : IVsOutput2
    {
        private Microsoft.Build.Execution.ProjectItemInstance output;
        private ProjectNode project;

        /// <summary>
        /// Easy access to canonical name
        /// </summary>
        internal string CanonicalName
        {
            get
            {
                string canonicalName;
                return ErrorHandler.Succeeded(get_CanonicalName(out canonicalName)) ? canonicalName : null;
            }
        }

        /// <summary>
        /// Constructor for IVSOutput2 implementation
        /// </summary>
        /// <param name="projectManager">Project that produce this output</param>
        /// <param name="outputAssembly">MSBuild generated item corresponding to the output assembly (by default, these would be of type MainAssembly</param>
        public Output(ProjectNode projectManager, Microsoft.Build.Execution.ProjectItemInstance outputAssembly)
        {
			Scope.LogDebug(">>> Entering Output(projectManager={ProjectManager},outputAssembly={OutputAssembly})", projectManager, outputAssembly);
            if (projectManager == null)
				Scope.LogWarning("Throwing ArgumentNullException from Output(projectManager={ProjectManager},outputAssembly={OutputAssembly})", projectManager, outputAssembly);
                throw new ArgumentNullException("projectManager");
            if (outputAssembly == null)
                throw new ArgumentNullException("outputAssembly");

            project = projectManager;
			Scope.LogDebug("Output(projectManager={ProjectManager},outputAssembly={OutputAssembly}): project → {Project}", projectManager, outputAssembly, project);
            output = outputAssembly;
			Scope.LogDebug("Output(projectManager={ProjectManager},outputAssembly={OutputAssembly}): output → {Output}", projectManager, outputAssembly, output);
        }

        /// <summary>
        /// Easy access to output properties
        /// </summary>
        internal string GetMetadata(string name)
        {
			Scope.LogDebug(">>> Entering GetMetadata(name={Name})", name);
            object value;
			Scope.LogDebug("<<< Exiting GetMetadata(name={Name})", name);
            return ErrorHandler.Succeeded(get_Property(name, out value)) ? value as string : null;
        }

        public int get_CanonicalName(out string pbstrCanonicalName)
        {
			Scope.LogDebug(">>> Entering get_CanonicalName()");
            pbstrCanonicalName = MSBuildItem.GetEvaluatedInclude(output);
            // Make sure we have a full path
			Scope.LogDebug("get_CanonicalName(): pbstrCanonicalName → {PbstrCanonicalName}", pbstrCanonicalName);
            if (!System.IO.Path.IsPathRooted(pbstrCanonicalName))
            {
                pbstrCanonicalName = new Url(project.BaseURI, pbstrCanonicalName).AbsoluteUrl;
            }
			Scope.LogDebug("<<< Exiting get_CanonicalName()");
            return VSConstants.S_OK;
        }

        /// <summary>
        /// This path must start with file:/// if it wants other project
        /// to be able to reference the output on disk.
        /// If the output is not on disk, then this requirement does not
        /// apply as other projects probably don't know how to access it.
        /// </summary>
        public virtual int get_DeploySourceURL(out string pbstrDeploySourceURL)
        {
			Scope.LogDebug(">>> Entering get_DeploySourceURL()");
            string path = MSBuildItem.GetEvaluatedInclude(output);
            if (string.IsNullOrEmpty(path))
            {
				Scope.LogWarning("Throwing InvalidOperationException from get_DeploySourceURL()");
                throw new InvalidOperationException();
            }
            if (path.Length < 9 || String.Compare(path.Substring(0, 8), "file:///", StringComparison.OrdinalIgnoreCase) != 0)
                path = "file:///" + path;  // Does not work with '#' char.
            pbstrDeploySourceURL = path;
			Scope.LogDebug("get_DeploySourceURL(): pbstrDeploySourceURL → {PbstrDeploySourceURL}", pbstrDeploySourceURL);
			Scope.LogDebug("<<< Exiting get_DeploySourceURL()");
            return VSConstants.S_OK;
        }

        public int get_DisplayName(out string pbstrDisplayName)
        {
			Scope.LogDebug(">>> Entering get_DisplayName()");
			Scope.LogDebug("<<< Exiting get_DisplayName()");
            return this.get_CanonicalName(out pbstrDisplayName);
        }

        public virtual int get_Property(string szProperty, out object pvar)
        {
			Scope.LogDebug(">>> Entering get_Property(szProperty={SzProperty})", szProperty);
            pvar = null;
            var stringToQuery = szProperty;
			Scope.LogDebug("get_Property(szProperty={SzProperty}): stringToQuery → {StringToQuery}", szProperty, stringToQuery);
			Scope.LogDebug("get_Property(szProperty={SzProperty}): pvar → {Pvar}", szProperty, pvar);
            if (String.Equals(szProperty, "OUTPUTLOC", StringComparison.OrdinalIgnoreCase))
            {
                stringToQuery = "FinalOutputPath";
            }
            String value = output.GetMetadataValue(stringToQuery);
			Scope.LogDebug("get_Property(szProperty={SzProperty}): value → {Value}", szProperty, value);
            // If we don't have a value, we are expected to return unimplemented
            if (String.IsNullOrEmpty(value))
                return VSConstants.E_NOTIMPL;
            if (String.Equals(szProperty, "COM2REG", StringComparison.OrdinalIgnoreCase))
            {
                pvar = true;
            }
            else
            {
                pvar = value;
            }
			Scope.LogDebug("<<< Exiting get_Property(szProperty={SzProperty})", szProperty);
            return VSConstants.S_OK;

        }

        public int get_RootRelativeURL(out string pbstrRelativePath)
        {
			Scope.LogDebug(">>> Entering get_RootRelativeURL()");
            pbstrRelativePath = String.Empty;
            object variant;
			Scope.LogDebug("get_RootRelativeURL(): pbstrRelativePath → {PbstrRelativePath}", pbstrRelativePath);
            // get the corresponding property
            if (ErrorHandler.Succeeded(this.get_Property("TargetPath", out variant))
                && variant != null && variant is string)
            {
                pbstrRelativePath = (string)variant;
            }
			Scope.LogDebug("<<< Exiting get_RootRelativeURL()");
            return VSConstants.S_OK;
        }

        public virtual int get_Type(out Guid pguidType)
        {
			Scope.LogDebug(">>> Entering get_Type()");
            pguidType = Guid.Empty;
			Scope.LogDebug("<<< Exiting get_Type()");
			Scope.LogDebug("get_Type(): pguidType → {PguidType}", pguidType);
			Scope.LogWarning("Throwing NotImplementedException from get_Type()");
            throw new NotImplementedException();
        }
}
}
