// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Runtime.InteropServices;
using System.Collections;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.Build.Utilities;
using System.Diagnostics.CodeAnalysis;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using Microsoft.Build.Execution;
using System.Linq;
using Microsoft.Internal.VisualStudio.PlatformUI;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{

    [CLSCompliant(false)]
    [ComVisible(true)]
    public class AssemblyReferenceNode : ReferenceNode
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private struct AssemblyResolvedInfo
        {
            public AssemblyName AssemblyName;
            public AssemblyName ResolvedAssemblyName;
            public bool CopyLocalDefault;
            public bool IsNoPIA; // <EmbedInteropTypes> is true
            public bool IsPlatformAssembly; // simple name resolution resolved to {TargetFrameworkDirectory}
            public bool WasSuccessfullyResolved;
        }
        private struct AssemblyMSBuildProjectionInfo
        {
            public bool WantHintPath;
            public bool WantFusionName; // as opposed to simple name
            public bool? WantSpecificVersion;  // null -> nothing in .fsproj, true/false mean serialize that value to .fsproj
        }

        private string myAssemblyPath = String.Empty;
        private FileChangeManager myFileChangeListener;
        private bool myIsDisposed = false;
        private AssemblyResolvedInfo resolvedInfo;
        private AssemblyMSBuildProjectionInfo msbuildProjectionInfo;
        private bool fsprojIncludeHasFilename = false;

        /// <summary>
        /// The name of the assembly this reference represents.
        /// </summary>
        /// <value></value>
        public System.Reflection.AssemblyName AssemblyName
        {
            get
            {
                return this.resolvedInfo.AssemblyName;
            }
        }

        /// <summary>
        /// Returns the name of the assembly this reference refers to on this specific
        /// machine. It can be different from the AssemblyName property because it can
        /// be more specific.
        /// </summary>
        public System.Reflection.AssemblyName ResolvedAssembly
        {
            get { return this.resolvedInfo.ResolvedAssemblyName; }
        }

        public override string Url
        {
            get
            {
                return this.myAssemblyPath;
            }
        }

        public override string SimpleName
        {
            get
            {
                if (this.resolvedInfo.WasSuccessfullyResolved)
                {
                    return this.resolvedInfo.AssemblyName.Name;
                }
                else
                {
                    return string.Empty;
                }
            }
        }

        public override string Caption
        {
            get
            {
                if (fsprojIncludeHasFilename)
                {
                    return MSBuildItem.GetEvaluatedInclude(this.ItemNode.Item);
                }
                if (this.resolvedInfo.AssemblyName != null)
                {
                    return this.resolvedInfo.AssemblyName.Name;
                }
                return MSBuildItem.GetEvaluatedInclude(this.ItemNode.Item);
            }
        }

        private Automation.OAAssemblyReference assemblyRef;
        public override object Object
        {
            get
            {
                if (null == assemblyRef)
                {
                    assemblyRef = new Automation.OAAssemblyReference(this);
                }
                return assemblyRef;
            }
        }

        internal static AssemblyReferenceNode CreateFromProjectFile(ProjectNode root, ProjectElement element, BuildResult buildResult)
        { return new AssemblyReferenceNode(root, element, buildResult); }

        internal static AssemblyReferenceNode CreateFromFullPathViaUIAddReference(ProjectNode root, string assemblyFullPath, AddReferenceDialogTab tab)
        { return new AssemblyReferenceNode(root, assemblyFullPath, tab); }
        internal static AssemblyReferenceNode CreateFromAssemblyNameViaUIAutomation(ProjectNode root, string assemblyName)
        { return new AssemblyReferenceNode(0, root, assemblyName); }

        /// <summary>
        /// Creating AssemblyReferenceNode from fsproj element
        /// </summary>
        private AssemblyReferenceNode(ProjectNode root, ProjectElement element, BuildResult buildResult)
            : base(root, element)
        {
			Scope.LogDebug(">>> Entering AssemblyReferenceNode(root={Root},element={Element},buildResult={BuildResult})", root, element, buildResult);
			Scope.LogDebug("<<< Exiting AssemblyReferenceNode(root={Root},element={Element},buildResult={BuildResult})", root, element, buildResult);
            BindFromBuildResult(element.Item, buildResult);
        }

        /// <summary>
        /// Creating AssemblyReferenceNode via VS UI ("Add Reference" or otherwise)
        /// </summary>
        private AssemblyReferenceNode(ProjectNode root, string assemblyFullPath, AddReferenceDialogTab tab)
            : base(root)
        {
            // Validate the input parameters.
            if (null == root)
            {
				Scope.LogWarning("Throwing ArgumentNullException from AssemblyReferenceNode(root={Root},assemblyFullPath={AssemblyFullPath},tab={Tab})", root, assemblyFullPath, tab);
                throw new ArgumentNullException("root");
            }
            if (string.IsNullOrEmpty(assemblyFullPath))
            {
                throw new ArgumentNullException("assemblyFullPath");
            }
            ResolveAssemblyReferenceByFullPath(assemblyFullPath, tab);
            this.InitializeFileChangeEvents();
			Scope.LogWarning("Throwing ArgumentNullException from AssemblyReferenceNode(dummy={Dummy},root={Root},assemblyName={AssemblyName})", dummy, root, assemblyName);
        }

        /// <summary>
        /// Creating AssemblyReferenceNode via automation (Cider case)
        /// </summary>
        private AssemblyReferenceNode(int dummy, ProjectNode root, string assemblyName)
            : base(root)
        {
            // Validate the input parameters.
            if (null == root)
            {
				Scope.LogWarning("Throwing ArgumentNullException from AssemblyReferenceNode(dummy={Dummy},root={Root},assemblyName={AssemblyName})", dummy, root, assemblyName);
                throw new ArgumentNullException("root");
            }
            if (string.IsNullOrEmpty(assemblyName))
            {
                throw new ArgumentNullException("assemblyName");
            }
            AddToProjectFileAndTryResolve(assemblyName);
            InitializeAssemblyName(assemblyName);

            if (!this.resolvedInfo.WasSuccessfullyResolved)
            {
                this.ProjectMgr.AddReferenceCouldNotBeAddedErrorMessage(assemblyName);
            }

            if (!resolvedInfo.IsPlatformAssembly)
            {
                this.msbuildProjectionInfo.WantFusionName = true;
            }

            this.InitializeFileChangeEvents();
        }

        internal static bool IsFSharpCoreReference(ReferenceNode node)
        {
			Scope.LogDebug(">>> Entering IsFSharpCoreReference(node={Node})", node);
            var isFSharpCore = false;
            try
			Scope.LogDebug("IsFSharpCoreReference(node={Node}): isFSharpCore → {IsFSharpCore}", node, isFSharpCore);
            {
                var assemblyName = new AssemblyName(node.ItemNode.Item.EvaluatedInclude);
				Scope.LogDebug("IsFSharpCoreReference(node={Node}): assemblyName → {AssemblyName}", node, assemblyName);
                isFSharpCore = assemblyName.Name == "FSharp.Core";
            }
            catch (FileLoadException)
            {
				Scope.LogError("Exception in IsFSharpCoreReference(node={Node}): {Arg1}", node, FileLoadException.getMessage());
                // constructor of AssemblyName raises FileNotFoundException if supplied name cannot be parsed as valid assembly name
            }
			Scope.LogDebug("<<< Exiting IsFSharpCoreReference(node={Node})", node);
            return isFSharpCore;
        }

        internal static bool ContainsUsagesOfTargetFSharpCoreVersionProperty(ReferenceNode node)
        {
			Scope.LogDebug(">>> Entering ContainsUsagesOfTargetFSharpCoreVersionProperty(node={Node})", node);
            Debug.Assert(IsFSharpCoreReference(node));
            if (node.ItemNode.Item.UnevaluatedInclude.Contains(ProjectFileConstants.TargetFSharpCoreVersionProperty))
                return true;

            var hintPath = node.ItemNode.Item.GetMetadata(ProjectFileConstants.HintPath);
			Scope.LogDebug("ContainsUsagesOfTargetFSharpCoreVersionProperty(node={Node}): hintPath → {HintPath}", node, hintPath);
			Scope.LogDebug("<<< Exiting ContainsUsagesOfTargetFSharpCoreVersionProperty(node={Node})", node);
            return hintPath != null && hintPath.UnevaluatedValue.Contains(ProjectFileConstants.TargetFSharpCoreVersionProperty);
        }

        internal void RebindFSharpCoreAfterUpdatingVersion(BuildResult buildResult)
        {
			Scope.LogDebug(">>> Entering RebindFSharpCoreAfterUpdatingVersion(buildResult={BuildResult})", buildResult);
            Debug.Assert(IsFSharpCoreReference(this));
            if (!ContainsUsagesOfTargetFSharpCoreVersionProperty(this))
                return;

            UnregisterFromFileChangeService();
            ItemNode.RefreshProperties();

            fsprojIncludeHasFilename = false;
			Scope.LogDebug("RebindFSharpCoreAfterUpdatingVersion(buildResult={BuildResult}): fsprojIncludeHasFilename → {FsprojIncludeHasFilename}", buildResult, fsprojIncludeHasFilename);
            resolvedInfo = default(AssemblyResolvedInfo);
            myAssemblyPath = string.Empty;
			Scope.LogDebug("RebindFSharpCoreAfterUpdatingVersion(buildResult={BuildResult}): resolvedInfo → {ResolvedInfo}", buildResult, resolvedInfo);
            msbuildProjectionInfo = default(AssemblyMSBuildProjectionInfo);

			Scope.LogDebug("RebindFSharpCoreAfterUpdatingVersion(buildResult={BuildResult}): myAssemblyPath → {MyAssemblyPath}", buildResult, myAssemblyPath);
			Scope.LogDebug("RebindFSharpCoreAfterUpdatingVersion(buildResult={BuildResult}): msbuildProjectionInfo → {MsbuildProjectionInfo}", buildResult, msbuildProjectionInfo);
            BindFromBuildResult(ItemNode.Item, buildResult);

            this.ReDraw(UIHierarchyElement.Icon);
            this.ReDraw(UIHierarchyElement.Caption);
			Scope.LogDebug("<<< Exiting RebindFSharpCoreAfterUpdatingVersion(buildResult={BuildResult})", buildResult);
        }

        private void BindFromBuildResult(Build.Evaluation.ProjectItem element, BuildResult buildResult)
        {
			Scope.LogDebug(">>> Entering BindFromBuildResult(element={Element},buildResult={BuildResult})", element, buildResult);
            var include = MSBuildItem.GetEvaluatedInclude(element);
            fsprojIncludeHasFilename = (include.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                                             include.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
											Scope.LogDebug("BindFromBuildResult(element={Element},buildResult={BuildResult}): include → {Include}", element, buildResult, include);
											Scope.LogDebug("BindFromBuildResult(element={Element},buildResult={BuildResult}): fsprojIncludeHasFilename → {FsprojIncludeHasFilename}", element, buildResult, fsprojIncludeHasFilename);

            ResolveFromBuiltProject(include, buildResult);
            if (!fsprojIncludeHasFilename)
            {
                InitializeAssemblyName(include);
            }
            InitializeFileChangeEvents();
			Scope.LogDebug("<<< Exiting BindFromBuildResult(element={Element},buildResult={BuildResult})", element, buildResult);
        }

        private void InitializeAssemblyName(string assemblyName)
        {
			Scope.LogDebug(">>> Entering InitializeAssemblyName(assemblyName={AssemblyName})", assemblyName);
            // AssemblyName may be less specific than ResolvedAssemblyName (e.g. not have version/publickey)
            if (this.resolvedInfo.WasSuccessfullyResolved)
            {
                System.Reflection.AssemblyName name = null;
				Scope.LogDebug("InitializeAssemblyName(assemblyName={AssemblyName}): name → {Name}", assemblyName, name);
                try
                {
                    name = new System.Reflection.AssemblyName(assemblyName);
                }
                catch (Exception)
                {
				Scope.LogError("Exception in InitializeAssemblyName(assemblyName={AssemblyName}): {Arg1}", assemblyName, Exception.Message);
                }
                if (name != null)
                {
                    this.resolvedInfo.AssemblyName = name;
                }
            }
			Scope.LogDebug("<<< Exiting InitializeAssemblyName(assemblyName={AssemblyName})", assemblyName);
        }

        public override int Close()
        {
			Scope.LogDebug(">>> Entering Close()");
            try
            {
                this.Dispose(true);
            }
            finally
            {
                base.Close();
            }

			Scope.LogDebug("<<< Exiting Close()");
            return VSConstants.S_OK;
        }

        public override bool CanBeReferencedFromFSI()
        {
			Scope.LogDebug(">>> Entering CanBeReferencedFromFSI()");
            // prohibit adding references to mscorlib\FSharp.Core
            if (IsFSharpCoreReference(this) || (resolvedInfo.WasSuccessfullyResolved && resolvedInfo.AssemblyName != null && resolvedInfo.AssemblyName.Name == "mscorlib"))
            {
			Scope.LogDebug("<<< Exiting CanBeReferencedFromFSI()");
                return false;
            }
            return true;            
        }

        public override string GetReferenceForFSI()
        {
			Scope.LogDebug(">>> Entering GetReferenceForFSI()");
            if (resolvedInfo.WasSuccessfullyResolved && File.Exists(Url))
            {
			Scope.LogDebug("<<< Exiting GetReferenceForFSI()");
                return Url;
            }
            return null;
        }

        private bool IsSpecialFSharpCoreReference
        {
            get { return ProjectMgr.CanUseTargetFSharpCoreReference && IsFSharpCoreReference(this) && ContainsUsagesOfTargetFSharpCoreVersionProperty(this); }
        }

        public override NodeProperties CreatePropertiesObject()
        {
			Scope.LogDebug(">>> Entering CreatePropertiesObject()");
            if (IsSpecialFSharpCoreReference)
            {
			Scope.LogDebug("<<< Exiting CreatePropertiesObject()");
                return new FSharpCoreAssemblyReferenceProperties(this, resolvedInfo.CopyLocalDefault);
            }

            return new AssemblyReferenceProperties(this, this.resolvedInfo.CopyLocalDefault);
        }

        /// <summary>
        /// Links a reference node to the project and hierarchy.
        /// </summary>
        public override void BindReferenceData()
        {
			Scope.LogDebug(">>> Entering BindReferenceData()");
            // BindReferenceData only happens for newly created AssemblyReferenceNodes (as opposed to loaded from fsproj)
            Debug.Assert(this.resolvedInfo.WasSuccessfullyResolved, "assembly was not resolved, we should not be trying to link a node to put in .fsproj file");

            // Logic here follows that of
            // \\ddindex2\sources_tfs\Dev10_Main\vsproject\langbuild\langref.cpp
            // AddMSBuildItem()

            this.ItemNode = new ProjectElement(this.ProjectMgr, this.msbuildProjectionInfo.WantFusionName ? this.resolvedInfo.AssemblyName.FullName : this.resolvedInfo.AssemblyName.Name, ProjectFileConstants.Reference);

            if (this.msbuildProjectionInfo.WantSpecificVersion != null)
            {
                if (this.msbuildProjectionInfo.WantSpecificVersion.Value)
                {
                    // Note that we should never set <SpecificVersion>True from 
                    // UI 'add reference', as it breaks multi-targeting.  User must manually 
                    // opt in to changing SV to get 'true' if desired.
                }
                else
                {
                    if (this.msbuildProjectionInfo.WantFusionName)
                    {
                        this.ItemNode.SetMetadata(ProjectFileConstants.SpecificVersion, "False");
                    }
                }
            }
            if (this.resolvedInfo.IsNoPIA)
            {
                this.ItemNode.SetMetadata(ProjectFileConstants.EmbedInteropTypes, "True");
            }
            if (this.msbuildProjectionInfo.WantHintPath)
            {
                this.ItemNode.SetMetadata(ProjectFileConstants.HintPath, PackageUtilities.MakeRelative(this.ProjectMgr.ProjectFolder + "\\", this.myAssemblyPath));
            }
            if (this.resolvedInfo.CopyLocalDefault)
            {
                // In fact this is only set if CopyLocal 'is overridden', which is only as a result of explicit user action (or automation).
                // So simply 'add reference' should never set the metadata value ProjectFileConstants.Private
            }
            // TODO - Note that we don't currently support any logic for
            // LBXML_KEY_REFERENCE_ALIAS           "Name"
            // LBXML_KEY_REFERENCE_EXTENSION       "ExecutableExtension"
			Scope.LogDebug("<<< Exiting BindReferenceData()");
        }

        protected override void Dispose(bool disposing)
        {
			Scope.LogDebug(">>> Entering Dispose(disposing={Disposing})", disposing);
            if (this.myIsDisposed)
            {
                return;
            }

            try
            {
                this.UnregisterFromFileChangeService();
            }
            finally
            {
                base.Dispose(disposing);
                this.myIsDisposed = true;
				Scope.LogDebug("Dispose(disposing={Disposing}): this.myIsDisposed → {Arg1}", disposing, this.myIsDisposed);
            }
			Scope.LogDebug("<<< Exiting Dispose(disposing={Disposing})", disposing);
        }

        public override bool CanDeleteItem(__VSDELETEITEMOPERATION deleteOperation)
        {
			Scope.LogDebug(">>> Entering CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
            // this is reference to FSharp.Core that uses value of TargetFSharpCoreVersion property - prohibit deletion
            if (IsSpecialFSharpCoreReference)
            {
			Scope.LogDebug("<<< Exiting CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
                return false;
            }
            return base.CanDeleteItem(deleteOperation);
        }

        public override void Remove(bool removeFromStorage, bool promptSave = true)
        {
			Scope.LogDebug(">>> Entering Remove(removeFromStorage={RemoveFromStorage},promptSave={PromptSave})", removeFromStorage, promptSave);
            // AssemblyReference doesn't backed by the document - its removal is simply modification of the project file
            // we disable IVsTrackProjectDocuments2 events to avoid confusing messages from SCC
            var oldFlag = ProjectMgr.EventTriggeringFlag;
            try
            {
                ProjectMgr.EventTriggeringFlag = oldFlag | ProjectNode.EventTriggering.DoNotTriggerTrackerEvents;
				Scope.LogDebug("Remove(removeFromStorage={RemoveFromStorage},promptSave={PromptSave}): ProjectMgr.EventTriggeringFlag → {Arg2}", removeFromStorage, promptSave, ProjectMgr.EventTriggeringFlag);

                base.Remove(removeFromStorage, promptSave);

                // invoke ComputeSourcesAndFlags to refresh compiler flags
                // it was the only useful thing performed by one of IVsTrackProjectDocuments2 listeners
                ProjectMgr.ComputeSourcesAndFlags();
            }
            finally
            {
                ProjectMgr.EventTriggeringFlag = oldFlag;
            }
			Scope.LogDebug("<<< Exiting Remove(removeFromStorage={RemoveFromStorage},promptSave={PromptSave})", removeFromStorage, promptSave);
        }

	    /// <summary>
	    /// Determines if this is node a valid node for painting the default reference icon.
	    /// </summary>
	    /// <returns></returns>
	    public override bool CanShowDefaultIcon()
 	    {
			Scope.LogDebug(">>> Entering CanShowDefaultIcon()");
		    if (String.IsNullOrEmpty(this.myAssemblyPath) || !File.Exists(this.myAssemblyPath))
		    {
			Scope.LogDebug("<<< Exiting CanShowDefaultIcon()");
			   return false;
		    }

            return true;
        }

        private string GetFullPathFromPath(string path)
        {
			Scope.LogDebug(">>> Entering GetFullPathFromPath(path={Path})", path);
            if (Path.IsPathRooted(path))
            {
                return path;
            }
            else
            {
                Uri uri = new Uri(this.ProjectMgr.BaseURI.Uri, path);
				Scope.LogDebug("GetFullPathFromPath(path={Path}): uri → {Uri}", path, uri);

                if (uri != null)
                {
                    return Microsoft.VisualStudio.Shell.Url.Unescape(uri.LocalPath, true);
                }
            }

			Scope.LogDebug("<<< Exiting GetFullPathFromPath(path={Path})", path);
            return String.Empty;
        }

        public void DoOneOffResolve()
        {
			Scope.LogDebug(">>> Entering DoOneOffResolve()");
            var result = this.ProjectMgr.Build(MsBuildTarget.ResolveAssemblyReferences);
            this.ResolveReference(result);
			Scope.LogDebug("DoOneOffResolve(): result → {Result}", result);
			Scope.LogDebug("<<< Exiting DoOneOffResolve()");
        }
        internal override void ResolveReference(BuildResult buildResult)
        {
			Scope.LogDebug(">>> Entering ResolveReference(buildResult={BuildResult})", buildResult);
            Debug.Assert(this.ItemNode != null && this.ItemNode.Item != null, "called ResolveReference before initializing ItemNode");
            this.ResolveFromBuiltProject(MSBuildItem.GetEvaluatedInclude(this.ItemNode.Item), buildResult);
			Scope.LogDebug("<<< Exiting ResolveReference(buildResult={BuildResult})", buildResult);
        }

        internal static BuildResult BuildInstance(ProjectNode projectNode, ref ProjectInstance instance, string target)
        {
			Scope.LogDebug(">>> Entering BuildInstance(projectNode={ProjectNode},instance={Instance},target={Target})", projectNode, instance, target);
            var submission = projectNode.DoMSBuildSubmission(BuildKind.SYNC, target, ref instance, null);
			Scope.LogDebug("BuildInstance(projectNode={ProjectNode},instance={Instance},target={Target}): submission → {Submission}", projectNode, instance, target, submission);
			Scope.LogDebug("<<< Exiting BuildInstance(projectNode={ProjectNode},instance={Instance},target={Target})", projectNode, instance, target);
            return new BuildResult(submission, instance);
        }

        private void ResolveAssemblyReferenceByFullPath(string assemblyFullPath, AddReferenceDialogTab tab)
        {
			Scope.LogDebug(">>> Entering ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab})", assemblyFullPath, tab);
            if (this.ProjectMgr == null || this.ProjectMgr.IsClosed)
            {
                return;
            }

            bool isValidPath = false;
			Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): isValidPath → {IsValidPath}", assemblyFullPath, tab, isValidPath);
            try
            {
                isValidPath = Path.IsPathRooted(assemblyFullPath);
            }
            catch (ArgumentException)
            {
			Scope.LogError("Exception in ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): {Arg2}", assemblyFullPath, tab, ArgumentException.getMessage());
            }
            Debug.Assert(isValidPath, string.Format("Expected assemblyFullPath to be a full path, but it was {0}", assemblyFullPath));

            this.msbuildProjectionInfo.WantHintPath = false;
            this.msbuildProjectionInfo.WantFusionName = false;
            this.msbuildProjectionInfo.WantSpecificVersion = null;

            try
            {
                var simpleName = System.IO.Path.GetFileNameWithoutExtension(assemblyFullPath);
				Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): simpleName → {SimpleName}", assemblyFullPath, tab, simpleName);
                AddToProjectFileAndTryResolve(simpleName);
            }
            catch (Exception)
            {
			Scope.LogError("Exception in ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): {Arg2}", assemblyFullPath, tab, Exception.Message);
            }
            if (!this.resolvedInfo.WasSuccessfullyResolved)
            {
                this.msbuildProjectionInfo.WantHintPath = true;
                AddToProjectFileAndTryResolve(assemblyFullPath);
            }
            else
            {
                this.myAssemblyPath = assemblyFullPath;
				Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): myAssemblyPath → {MyAssemblyPath}", assemblyFullPath, tab, myAssemblyPath);
				Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): this.myAssemblyPath → {Arg2}", assemblyFullPath, tab, this.myAssemblyPath);
                // we successfully resolved it via simple name
                if (!this.resolvedInfo.IsPlatformAssembly)
                {
                    // not a platform assembly
                    if (resolvedInfo.AssemblyName != null)
                    {
                        // Project file contains different reference than picked/shown in UI
                        // code in this class tries to mimic the behavior in vsproject\langbuild\langref.cpp\785480\langref.cpp
                        // it also uses simple name for initial resolution attempt 
                        // however after that it repopulates ComPlus attributes from the source assembly via SetComPlusAttributesFromFullPath
                        // this part was previously skipped - as a result AssemblyName contained invalid data
                        var assemblyName = AssemblyName.GetAssemblyName(assemblyFullPath);
						Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): assemblyName → {AssemblyName}", assemblyFullPath, tab, assemblyName);
						Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): resolvedInfo.AssemblyName → {Arg2}", assemblyFullPath, tab, resolvedInfo.AssemblyName);
						Scope.LogDebug("ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab}): resolvedInfo.ResolvedAssemblyName → {Arg2}", assemblyFullPath, tab, resolvedInfo.ResolvedAssemblyName);
                        resolvedInfo.AssemblyName = assemblyName;
                        resolvedInfo.ResolvedAssemblyName = assemblyName;
                    }

                    if (tab == AddReferenceDialogTab.DotNetTab)
                    {
                        // from .Net tab
                        this.msbuildProjectionInfo.WantFusionName = true;
                        this.msbuildProjectionInfo.WantSpecificVersion = true;
                    }
                    else
                    {
                        Debug.Assert(tab == AddReferenceDialogTab.BrowseTab);
                        // not from .Net tab
                        this.msbuildProjectionInfo.WantHintPath = true;
                    }
                }
                else
                {
                    // platform assemblies can just resolve to simple name
                    // it was a platform assembly
                }
            }
            // TODO - not accounting for case described below
            // if <re-resolving fusion name with SpecificVersion fails> then
            // {
            // this is possible if this reference is being added through automation
            // in which case the file passed may have a different fusion name than
            // the assembly in the target framework/fx extensions.
            // in that case just add with a hint path
            // wantHintPath = true;
            // }
            if (this.msbuildProjectionInfo.WantHintPath)
            {
                this.msbuildProjectionInfo.WantSpecificVersion = false;
            }
            if (this.myAssemblyPath == null)
            {
                this.myAssemblyPath = assemblyFullPath;
            }
            if (!this.resolvedInfo.WasSuccessfullyResolved)
            {
                this.ProjectMgr.AddReferenceCouldNotBeAddedErrorMessage(assemblyFullPath);
            }
            // "finished: assemblyFullPath 
			Scope.LogDebug("<<< Exiting ResolveAssemblyReferenceByFullPath(assemblyFullPath={AssemblyFullPath},tab={Tab})", assemblyFullPath, tab);
        }

        /// <summary>
        /// Initialize 'resolvedInfo' by having MSBuild resolve the assembly in the context of the current project
        /// </summary>
        /// <param name="assemblyInclude">Either a full path to a file on disk, or a simple name or fusion name</param>
        private void AddToProjectFileAndTryResolve(string assemblyInclude)
        {
			Scope.LogDebug(">>> Entering AddToProjectFileAndTryResolve(assemblyInclude={AssemblyInclude})", assemblyInclude);
            // starting: assemblyInclude 
            ProjectInstance instance = null;
			Scope.LogDebug("AddToProjectFileAndTryResolve(assemblyInclude={AssemblyInclude}): instance → {Instance}", assemblyInclude, instance);
            instance = this.ProjectMgr.BuildProject.CreateProjectInstance();   // use a fresh instance...
            instance.AddItem(ProjectFileConstants.Reference, assemblyInclude); // ...and mutate it as through there were another <Reference Include="blah"> there
            var result = BuildInstance(this.ProjectMgr, ref instance, MsBuildTarget.ResolveAssemblyReferences);
			Scope.LogDebug("AddToProjectFileAndTryResolve(assemblyInclude={AssemblyInclude}): result → {Result}", assemblyInclude, result);
            this.ResolveFromBuiltProject(assemblyInclude, result);
			Scope.LogDebug("<<< Exiting AddToProjectFileAndTryResolve(assemblyInclude={AssemblyInclude})", assemblyInclude);
        }

        private void ResolveFromBuiltProject(string assemblyInclude, BuildResult buildResult)
        {
			Scope.LogDebug(">>> Entering ResolveFromBuiltProject(assemblyInclude={AssemblyInclude},buildResult={BuildResult})", assemblyInclude, buildResult);
            if (!buildResult.IsSuccessful)
            {
                // ResolveAssemblyReferences build failed.
                return;
            }
            System.Collections.Generic.IEnumerable<ProjectItemInstance> group = buildResult.ProjectInstance.GetItems(ProjectFileConstants.ReferencePath);
			Scope.LogDebug("ResolveFromBuiltProject(assemblyInclude={AssemblyInclude},buildResult={BuildResult}): group → {Group}", assemblyInclude, buildResult, group);
            if (group != null)
            {
                foreach (var item in group)
                {
                    // TODO, the logic here is too brittle - if a user adds a 'logical duplicate' assembly with a different name, it may not find resolution
                    // and then wind up with wrong diagnostic later because it failed to resolve (when in fact it would resolve if not for duplicate)
                    if (0 == string.Compare(assemblyInclude, MSBuildItem.GetMetadataValue(item, "OriginalItemSpec"), StringComparison.Ordinal))
                    {
                        var fusionName = MSBuildItem.GetMetadataValue(item, "FusionName");
						Scope.LogDebug("ResolveFromBuiltProject(assemblyInclude={AssemblyInclude},buildResult={BuildResult}): fusionName → {FusionName}", assemblyInclude, buildResult, fusionName);
                        if (!string.IsNullOrEmpty(fusionName))
                        {
                            this.resolvedInfo.ResolvedAssemblyName = new System.Reflection.AssemblyName(fusionName);
                            this.resolvedInfo.AssemblyName = this.resolvedInfo.ResolvedAssemblyName;
                        }
                        this.resolvedInfo.IsPlatformAssembly = 0 == string.Compare(MSBuildItem.GetMetadataValue(item, ProjectFileConstants.ResolvedFrom), "{TargetFrameworkDirectory}", StringComparison.OrdinalIgnoreCase);
                        this.resolvedInfo.IsNoPIA = 0 == string.Compare(MSBuildItem.GetMetadataValue(item, ProjectFileConstants.EmbedInteropTypes), "true", StringComparison.OrdinalIgnoreCase);
                        this.resolvedInfo.CopyLocalDefault = 0 == string.Compare(MSBuildItem.GetMetadataValue(item, ProjectFileConstants.CopyLocal), "true", StringComparison.OrdinalIgnoreCase);
                        this.resolvedInfo.WasSuccessfullyResolved = true;
                        this.myAssemblyPath = MSBuildItem.GetEvaluatedInclude(item);
						Scope.LogDebug("ResolveFromBuiltProject(assemblyInclude={AssemblyInclude},buildResult={BuildResult}): myAssemblyPath → {MyAssemblyPath}", assemblyInclude, buildResult, myAssemblyPath);

                        if (!Path.IsPathRooted(this.myAssemblyPath))
                        {
                            this.myAssemblyPath = Path.Combine(this.ProjectMgr.ProjectFolder, this.myAssemblyPath);
                        }
                        // finished and found original item
						Scope.LogDebug("<<< Exiting ResolveFromBuiltProject(assemblyInclude={AssemblyInclude},buildResult={BuildResult})", assemblyInclude, buildResult);
                        return;
                    }
                }
            }
            // finished without finding original item
        }

        /// <summary>
        /// Registers with File change events
        /// </summary>
        private void InitializeFileChangeEvents()
        {
			Scope.LogDebug(">>> Entering InitializeFileChangeEvents()");
            this.myFileChangeListener = new FileChangeManager(this.ProjectMgr.Site);
            this.myFileChangeListener.FileChangedOnDisk += this.OnAssemblyReferenceChangedOnDisk;
			Scope.LogDebug("InitializeFileChangeEvents(): myFileChangeListener → {MyFileChangeListener}", myFileChangeListener);
			Scope.LogDebug("<<< Exiting InitializeFileChangeEvents()");
        }

        /// <summary>
        /// Unregisters this node from file change notifications.
        /// </summary>
        private void UnregisterFromFileChangeService()
        {
			Scope.LogDebug(">>> Entering UnregisterFromFileChangeService()");
            this.myFileChangeListener.FileChangedOnDisk -= this.OnAssemblyReferenceChangedOnDisk;
            this.myFileChangeListener.Dispose();
			Scope.LogDebug("<<< Exiting UnregisterFromFileChangeService()");
        }

        /// <summary>
        /// Event callback. Called when one of the assembly file is changed.
        /// </summary>
        /// <param name="sender">The FileChangeManager object.</param>
        /// <param name="e">Event args containing the file name that was updated.</param>
        private void OnAssemblyReferenceChangedOnDisk(object sender, FileChangedOnDiskEventArgs e)
        {
			Scope.LogDebug(">>> Entering OnAssemblyReferenceChangedOnDisk(sender={Sender},e={E})", sender, e);
            Debug.Assert(e != null, "No event args specified for the FileChangedOnDisk event");

            // We only care about file deletes, so check for one before enumerating references.            
            if ((e.FileChangeFlag & _VSFILECHANGEFLAGS.VSFILECHG_Del) == 0)
            {
                return;
            }


            if (NativeMethods.IsSamePath(e.FileName, this.myAssemblyPath))
            {
                this.OnInvalidateItems(this.Parent);
            }
			Scope.LogDebug("<<< Exiting OnAssemblyReferenceChangedOnDisk(sender={Sender},e={E})", sender, e);
        }

        public override Guid GetBrowseLibraryGuid()
        {
			Scope.LogDebug(">>> Entering GetBrowseLibraryGuid()");
			Scope.LogDebug("<<< Exiting GetBrowseLibraryGuid()");
            return VSConstants.guidCOMPLUSLibrary;
        }

        public override object GetProperty(int propId)
        {
			Scope.LogDebug(">>> Entering GetProperty(propId={PropId})", propId);
            if (propId == (int)__VSHPROPID5.VSHPROPID_ProvisionalViewingStatus)
            {
                var objectBrowserGuid = VSProjectConstants.guidObjectBrowser;
                var logicalViewGuid = VSConstants.LOGVIEWID.Primary_guid;
                IVsUIShellOpenDocument3 shellOpenDocument3 = Microsoft.VisualStudio.Shell.Package.GetGlobalService(typeof(SVsUIShellOpenDocument)) as IVsUIShellOpenDocument3;
				Scope.LogDebug("GetProperty(propId={PropId}): shellOpenDocument3 → {ShellOpenDocument3}", propId, shellOpenDocument3);
			Scope.LogDebug("<<< Exiting GetProperty(propId={PropId})", propId);
                return shellOpenDocument3.GetProvisionalViewingStatusForEditor(ref objectBrowserGuid, ref logicalViewGuid);
            }

            return base.GetProperty(propId);
        }
    }
}
