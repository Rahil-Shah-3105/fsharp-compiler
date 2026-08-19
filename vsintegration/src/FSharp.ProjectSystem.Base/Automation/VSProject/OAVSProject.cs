// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.IO;
using IServiceProvider = System.IServiceProvider;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.FSharp.ProjectSystem;
using EnvDTE;
using VSLangProj;
using System.Diagnostics.CodeAnalysis;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
    /// <summary>
    /// Represents an automation friendly version of a language-specific project.
    /// </summary>
    [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "OAVS")]
    [ComVisible(true), CLSCompliant(false)]
    public class OAVSProject : VSProject
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private ProjectNode project;
        private OAVSProjectEvents events;

        internal OAVSProject(ProjectNode project)
        {
			Scope.LogDebug(">>> Entering OAVSProject(project={Project})", project);
            this.project = project;
			Scope.LogDebug("OAVSProject(project={Project}): project → {Project1}", project, project);
			Scope.LogDebug("OAVSProject(project={Project}): this.project → {Arg1}", project, this.project);
			Scope.LogDebug("<<< Exiting OAVSProject(project={Project})", project);
        }

        public ProjectItem AddWebReference(string bstrUrl)
        {
			Scope.LogDebug(">>> Entering AddWebReference(bstrUrl={BstrUrl})", bstrUrl);
            Debug.Fail("VSProject.AddWebReference not implemented");
			Scope.LogDebug("<<< Exiting AddWebReference(bstrUrl={BstrUrl})", bstrUrl);
			Scope.LogWarning("Throwing NotImplementedException from AddWebReference(bstrUrl={BstrUrl})", bstrUrl);
            throw new NotImplementedException();
        }

        public BuildManager BuildManager
        {
            get
            {
                return new OABuildManager(this.project);
            }
        }

        public void CopyProject(string bstrDestFolder, string bstrDestUNCPath, prjCopyProjectOption copyProjectOption, string bstrUsername, string bstrPassword)
        {
			Scope.LogDebug(">>> Entering CopyProject(bstrDestFolder={BstrDestFolder},bstrDestUNCPath={BstrDestUNCPath},copyProjectOption={CopyProjectOption},bstrUsername={BstrUsername},bstrPassword=<redacted>)", bstrDestFolder, bstrDestUNCPath, copyProjectOption, bstrUsername);
            Debug.Fail("VSProject.CopyProject not implemented");
			Scope.LogDebug("<<< Exiting CopyProject(bstrDestFolder={BstrDestFolder},bstrDestUNCPath={BstrDestUNCPath},copyProjectOption={CopyProjectOption},bstrUsername={BstrUsername},bstrPassword=<redacted>)", bstrDestFolder, bstrDestUNCPath, copyProjectOption, bstrUsername);
			Scope.LogWarning("Throwing NotImplementedException from CopyProject(bstrDestFolder={BstrDestFolder},bstrDestUNCPath={BstrDestUNCPath},copyProjectOption={CopyProjectOption},bstrUsername={BstrUsername},bstrPassword=<redacted>)", bstrDestFolder, bstrDestUNCPath, copyProjectOption, bstrUsername);
            throw new NotImplementedException();
        }

        public ProjectItem CreateWebReferencesFolder()
        {
			Scope.LogDebug(">>> Entering CreateWebReferencesFolder()");
            Debug.Fail("VSProject.CreateWebReferencesFolder not implemented");
			Scope.LogDebug("<<< Exiting CreateWebReferencesFolder()");
			Scope.LogWarning("Throwing NotImplementedException from CreateWebReferencesFolder()");
            throw new NotImplementedException();
        }

        public DTE DTE
        {
            get
            {
                return (EnvDTE.DTE)this.project.Site.GetService(typeof(EnvDTE.DTE));
            }
        }

        public VSProjectEvents Events
        {
            get
            {
                if (events == null)
                    events = new OAVSProjectEvents(this);
                return events;
            }
        }

        public void Exec(prjExecCommand command, int bSuppressUI, object varIn, out object pVarOut)
        {
			Scope.LogDebug(">>> Entering Exec(command={Command},bSuppressUI={BSuppressUI},varIn={VarIn})", command, bSuppressUI, varIn);
            Debug.Fail("VSProject.Exec not implemented");
			Scope.LogDebug("<<< Exiting Exec(command={Command},bSuppressUI={BSuppressUI},varIn={VarIn})", command, bSuppressUI, varIn);
			Scope.LogWarning("Throwing NotImplementedException from Exec(command={Command},bSuppressUI={BSuppressUI},varIn={VarIn})", command, bSuppressUI, varIn);
            throw new NotImplementedException();
        }

        public void GenerateKeyPairFiles(string strPublicPrivateFile, string strPublicOnlyFile)
        {
			Scope.LogDebug(">>> Entering GenerateKeyPairFiles(strPublicPrivateFile={StrPublicPrivateFile},strPublicOnlyFile={StrPublicOnlyFile})", strPublicPrivateFile, strPublicOnlyFile);
            Debug.Fail("VSProject.GenerateKeyPairFiles not implemented");
			Scope.LogDebug("<<< Exiting GenerateKeyPairFiles(strPublicPrivateFile={StrPublicPrivateFile},strPublicOnlyFile={StrPublicOnlyFile})", strPublicPrivateFile, strPublicOnlyFile);
			Scope.LogWarning("Throwing NotImplementedException from GenerateKeyPairFiles(strPublicPrivateFile={StrPublicPrivateFile},strPublicOnlyFile={StrPublicOnlyFile})", strPublicPrivateFile, strPublicOnlyFile);
            throw new NotImplementedException();
        }

        public string GetUniqueFilename(object pDispatch, string bstrRoot, string bstrDesiredExt)
        {
			Scope.LogDebug(">>> Entering GetUniqueFilename(pDispatch={PDispatch},bstrRoot={BstrRoot},bstrDesiredExt={BstrDesiredExt})", pDispatch, bstrRoot, bstrDesiredExt);
            Debug.Fail("VSProject.GetUniqueFilename not implemented");
			Scope.LogDebug("<<< Exiting GetUniqueFilename(pDispatch={PDispatch},bstrRoot={BstrRoot},bstrDesiredExt={BstrDesiredExt})", pDispatch, bstrRoot, bstrDesiredExt);
			Scope.LogWarning("Throwing NotImplementedException from GetUniqueFilename(pDispatch={PDispatch},bstrRoot={BstrRoot},bstrDesiredExt={BstrDesiredExt})", pDispatch, bstrRoot, bstrDesiredExt);
            throw new NotImplementedException();
        }

        public Imports Imports
        {
            get
            {
                Debug.Fail("VSProject.Imports not implemented");
                throw new NotImplementedException();
            }
        }

        public Project Project
        {
            get
            {
                return this.project.GetAutomationObject() as Project;
            }
        }

        public References References
        {
            get
            {
                ReferenceContainerNode references = project.GetReferenceContainer() as ReferenceContainerNode;
                if (null == references)
                {
                    return null;
                }
                return references.Object as References;
            }
        }

        /// <summary>
        /// Automation may call this function but nothing to do here.
        /// </summary>
        public void Refresh()
        {
		Scope.LogDebug(">>> Entering Refresh()");
		Scope.LogDebug("<<< Exiting Refresh()");
        }

        public string TemplatePath
        {
            get
            {
                Debug.Fail("VSProject.TemplatePath not implemented");
                throw new NotImplementedException();
            }
        }

        public ProjectItem WebReferencesFolder
        {
            get
            {
                Debug.Fail("VSProject.WebReferencesFolder not implemented");
                throw new NotImplementedException();
            }
        }

        public bool WorkOffline
        {
            get
            {
                Debug.Fail("VSProject.WorkOffLine not implemented");
                throw new NotImplementedException();
            }
            set
            {
                Debug.Fail("VSProject.Set_WorkOffLine not implemented");
                throw new NotImplementedException();
            }
        }
    }

    /// <summary>
    /// Provides access to language-specific project events
    /// </summary>
    [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "OAVS")]
    [ComVisible(true), CLSCompliant(false)]
    public class OAVSProjectEvents : VSProjectEvents
    {
        private OAVSProject vsProject;

        internal OAVSProjectEvents(OAVSProject vsProject)
        {
			Scope.LogDebug(">>> Entering OAVSProjectEvents(vsProject={VsProject})", vsProject);
            this.vsProject = vsProject;
			Scope.LogDebug("OAVSProjectEvents(vsProject={VsProject}): this.vsProject → {Arg1}", vsProject, this.vsProject);
			Scope.LogDebug("OAVSProjectEvents(vsProject={VsProject}): vsProject → {VsProject1}", vsProject, vsProject);
			Scope.LogDebug("<<< Exiting OAVSProjectEvents(vsProject={VsProject})", vsProject);
        }

        public BuildManagerEvents BuildManagerEvents
        {
            get
            {
                return vsProject.BuildManager as BuildManagerEvents;
            }
        }

        public ImportsEvents ImportsEvents
        {
            get
            {
                Debug.Fail("VSProjectEvents.ImportsEvents not implemented");
                throw new NotImplementedException();
            }
        }

        public ReferencesEvents ReferencesEvents
        {
            get
            {
                return vsProject.References as ReferencesEvents;
            }
        }
    }

}
