// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.FSharp.ProjectSystem.Automation;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell;
using System.Net;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;
using IOleDataObject = Microsoft.VisualStudio.OLE.Interop.IDataObject;
using VsCommands = Microsoft.VisualStudio.VSConstants.VSStd97CmdID;
using VsCommands2K = Microsoft.VisualStudio.VSConstants.VSStd2KCmdID;
using VSConstants = Microsoft.VisualStudio.VSConstants;
using ErrorHandler = Microsoft.VisualStudio.ErrorHandler;
using EnvDTE;

using Microsoft.Win32;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Build.Execution;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{

    internal delegate void MSBuildCoda(MSBuildResult result, ProjectInstance instance);

    // Abstracts over the most common differences between the Dev9 and Dev10 MSBuild project OM
    internal static class MSBuildProject
    {
        private static bool ItemIsVisible(Microsoft.Build.Evaluation.ProjectItem item)
        {
			myDebugLogger.LogDebug(">>> Entering ItemIsVisible(item={Item})", item);
            // MSBuilds tasks/targets can create items (such as object files),
            // such items are not part of the project per say, and should not be displayed.
            // so ignore those items.
            string strInProject = "";
			myDebugLogger.LogDebug("ItemIsVisible(item={Item}): strInProject → {StrInProject}", item, strInProject);
            string inProject = MSBuildItem.GetMetadataValue(item, "InProject");
            string isVisible = MSBuildItem.GetMetadataValue(item, "Visible");
            if (!string.IsNullOrEmpty(isVisible))
                strInProject = isVisible;
            else if (!string.IsNullOrEmpty(inProject))
                strInProject = inProject;

            bool invisible =
                ((item.IsImported && (0 != string.Compare(strInProject, "true", StringComparison.OrdinalIgnoreCase))) ||
                (!item.IsImported && (0 == string.Compare(strInProject, "false", StringComparison.OrdinalIgnoreCase))));
			myDebugLogger.LogDebug("<<< Exiting ItemIsVisible(item={Item})", item);
            return !invisible;
        }

        public static void FullyUnloadProject(Microsoft.Build.Evaluation.ProjectCollection buildEngine, Microsoft.Build.Evaluation.Project project)
        {
			myDebugLogger.LogDebug(">>> Entering FullyUnloadProject(buildEngine={BuildEngine},project={Project})", buildEngine, project);
            var xml = project.Xml;
            buildEngine.UnloadProject(project);  // unload evaluated project (Evaluation)
            try
            {
                buildEngine.UnloadProject(xml);      // unload Xml cache (Construction)
            }
            catch (InvalidOperationException)
            {
				myDebugLogger.LogError("Exception in FullyUnloadProject(buildEngine={BuildEngine},project={Project}): {Arg2}", buildEngine, project, InvalidOperationException.getMessage());
                // May throw
            }
			myDebugLogger.LogDebug("<<< Exiting FullyUnloadProject(buildEngine={BuildEngine},project={Project})", buildEngine, project);
        }
        public static string GetFullPath(Microsoft.Build.Evaluation.Project project)
        {
			myDebugLogger.LogDebug(">>> Entering GetFullPath(project={Project})", project);
			myDebugLogger.LogDebug("<<< Exiting GetFullPath(project={Project})", project);
            return project.FullPath;
        }
        public static System.Collections.Generic.IEnumerable<Microsoft.Build.Evaluation.ProjectItem> GetItems(Microsoft.Build.Evaluation.Project project)
        {
			myDebugLogger.LogDebug(">>> Entering GetItems(project={Project})", project);
			myDebugLogger.LogDebug("<<< Exiting GetItems(project={Project})", project);
			myDebugLogger.LogDebug("<<< Exiting GetItems(project={Project},name={Name})", project, name);
            return project.Items;
        }
        public static System.Collections.Generic.IEnumerable<Microsoft.Build.Evaluation.ProjectItem> GetItems(Microsoft.Build.Evaluation.Project project, string name)
        {
            return project.GetItems(name);
        }
        public static System.Collections.Generic.IEnumerable<Microsoft.Build.Evaluation.ProjectItem> GetStaticItemsInOrder(Microsoft.Build.Evaluation.Project project)
        {
			myDebugLogger.LogDebug(">>> Entering GetStaticItemsInOrder(project={Project})", project);
            project.ReevaluateIfNecessary();
			myDebugLogger.LogDebug("<<< Exiting GetStaticItemsInOrder(project={Project})", project);
            return project.AllEvaluatedItems;
        }
        public static void SetGlobalProperty(Microsoft.Build.Evaluation.Project project, string name, string value)
        {
			myDebugLogger.LogDebug(">>> Entering SetGlobalProperty(project={Project},name={Name},value={Value})", project, name, value);
            project.SetGlobalProperty(name, value);
			myDebugLogger.LogDebug("<<< Exiting SetGlobalProperty(project={Project},name={Name},value={Value})", project, name, value);
        }
        public static System.Collections.Generic.IEnumerable<Microsoft.Build.Evaluation.ProjectItem> GetStaticAndVisibleItemsInOrder(Microsoft.Build.Evaluation.Project project)
        {
			myDebugLogger.LogDebug(">>> Entering GetStaticAndVisibleItemsInOrder(project={Project})", project);
            // see corresponding comment for Dev9 side
            foreach (var item in MSBuildProject.GetStaticItemsInOrder(project))
            {
                if (!ItemIsVisible(item))
                    continue;
                yield return item;
            }
			myDebugLogger.LogDebug("<<< Exiting GetStaticAndVisibleItemsInOrder(project={Project})", project);
        }
    }

    internal class CannotOpenProjectsWithWildcardsException : Exception
    {
        public CannotOpenProjectsWithWildcardsException(string projectFileName, string itemType, string itemSpecification)
            : base(string.Format(SR.GetStringWithCR(SR.NoWildcardsInProject), projectFileName, itemType, itemSpecification))
        {
			myDebugLogger.LogDebug(">>> Entering CannotOpenProjectsWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification})", projectFileName, itemType, itemSpecification);
            this.ProjectFileName = projectFileName;
            this.ItemType = itemType;
			myDebugLogger.LogDebug("CannotOpenProjectsWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification}): this.ProjectFileName → {Arg3}", projectFileName, itemType, itemSpecification, this.ProjectFileName);
			myDebugLogger.LogDebug("CannotOpenProjectsWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification}): this.ItemType → {Arg3}", projectFileName, itemType, itemSpecification, this.ItemType);
            this.ItemSpecification = itemSpecification;
			myDebugLogger.LogDebug("<<< Exiting CannotOpenProjectsWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification})", projectFileName, itemType, itemSpecification);
        }

        public string ProjectFileName { private set; get; }

        public string ItemType { private set; get; }

        public string ItemSpecification { private set; get; }
    }

    internal class CannotAddItemToProjectWithWildcardsException : Exception
    {
        public CannotAddItemToProjectWithWildcardsException(string projectFileName, string itemType, string itemSpecification, string fileName)
            : base(string.Format(SR.GetStringWithCR(SR.CannotAddItemToProjectWithWildcards), projectFileName, itemType, itemSpecification, fileName))
        {
			myDebugLogger.LogDebug(">>> Entering CannotAddItemToProjectWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification},fileName={FileName})", projectFileName, itemType, itemSpecification, fileName);
            this.ProjectFileName = projectFileName;
            this.ItemType = itemType;
			myDebugLogger.LogDebug("CannotAddItemToProjectWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification},fileName={FileName}): this.ProjectFileName → {Arg4}", projectFileName, itemType, itemSpecification, fileName, this.ProjectFileName);
			myDebugLogger.LogDebug("CannotAddItemToProjectWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification},fileName={FileName}): this.ItemType → {Arg4}", projectFileName, itemType, itemSpecification, fileName, this.ItemType);
            this.ItemSpecification = itemSpecification;
            this.FileName = fileName;
			myDebugLogger.LogDebug("<<< Exiting CannotAddItemToProjectWithWildcardsException(projectFileName={ProjectFileName},itemType={ItemType},itemSpecification={ItemSpecification},fileName={FileName})", projectFileName, itemType, itemSpecification, fileName);
        }

        public string ProjectFileName { private set; get; }

        public string ItemType { private set; get; }

        public string ItemSpecification { private set; get; }

        public string FileName { private set; get; }
    }


    internal sealed class ExtensibilityEventsHelper
    {
        private readonly ProjectNode myProjectNode;
        private bool myCanFire;

        public ExtensibilityEventsHelper(ProjectNode projectNode)
        {
			myDebugLogger.LogDebug(">>> Entering ExtensibilityEventsHelper(projectNode={ProjectNode})", projectNode);
            myProjectNode = projectNode;
            myCanFire = true;
			myDebugLogger.LogDebug("ExtensibilityEventsHelper(projectNode={ProjectNode}): myProjectNode → {MyProjectNode}", projectNode, myProjectNode);
			myDebugLogger.LogDebug("ExtensibilityEventsHelper(projectNode={ProjectNode}): myCanFire → {MyCanFire}", projectNode, myCanFire);
			myDebugLogger.LogDebug("<<< Exiting ExtensibilityEventsHelper(projectNode={ProjectNode})", projectNode);
        }

        private class SafetyLock : IDisposable
        {
            private readonly bool myOld;
            private readonly ExtensibilityEventsHelper myOwner;

            public SafetyLock(ExtensibilityEventsHelper owner)
            {
				myDebugLogger.LogDebug(">>> Entering SafetyLock(owner={Owner})", owner);
                myOwner = owner;
                myOld = myOwner.myCanFire;
				myDebugLogger.LogDebug("SafetyLock(owner={Owner}): myOld → {MyOld}", owner, myOld);
				myDebugLogger.LogDebug("SafetyLock(owner={Owner}): myOwner → {MyOwner}", owner, myOwner);
				myDebugLogger.LogDebug("SafetyLock(owner={Owner}): myOwner.myCanFire → {Arg1}", owner, myOwner.myCanFire);
                myOwner.myCanFire = false;
				myDebugLogger.LogDebug("<<< Exiting SafetyLock(owner={Owner})", owner);
            }
            void IDisposable.Dispose() { myOwner.myCanFire = myOld; }

        }
        public IDisposable SuspendEvents()
        {
			myDebugLogger.LogDebug(">>> Entering SuspendEvents()");
			myDebugLogger.LogDebug("<<< Exiting SuspendEvents()");
            return new SafetyLock(this);
        }

        private void Fire(HierarchyNode node, Action<IVsExtensibility3, EnvDTE.ProjectItem> fireForProjectItem)
        {
			myDebugLogger.LogDebug(">>> Entering Fire(node={Node},fireForProjectItem={FireForProjectItem})", node, fireForProjectItem);
            if (!myCanFire) return;
            if (!myProjectNode.IsProjectOpened) return;

            // We do not fire for references, aligning with C#.
            // Those interested in references have to listen to our VSProject.Events.ReferencesEvent
            if (node is ReferenceNode) return; 

            // SVsExtensibility isn't exposed to managed code, but it's the same as EnvDTE.IVsExtensibility
            var ext = myProjectNode.GetService(typeof(IVsExtensibility)) as IVsExtensibility3;
			myDebugLogger.LogDebug("Fire(node={Node},fireForProjectItem={FireForProjectItem}): ext → {Ext}", node, fireForProjectItem, ext);
            if (ext != null)
            {
                object automationObject = node.GetAutomationObject();
				myDebugLogger.LogDebug("Fire(node={Node},fireForProjectItem={FireForProjectItem}): automationObject → {AutomationObject}", node, fireForProjectItem, automationObject);
                var projectItem = automationObject as EnvDTE.ProjectItem;
                if (projectItem!= null)
                    fireForProjectItem(ext, projectItem);
            }
			myDebugLogger.LogDebug("<<< Exiting Fire(node={Node},fireForProjectItem={FireForProjectItem})", node, fireForProjectItem);
        }

        public void FireItemAdded(HierarchyNode node)
        {
			myDebugLogger.LogDebug(">>> Entering FireItemAdded(node={Node})", node);
            Fire(node, (ext, pi) => ext.FireProjectItemsEvent_ItemAdded(pi));
			myDebugLogger.LogDebug("<<< Exiting FireItemAdded(node={Node})", node);
        }

        public void FireItemRemoved(HierarchyNode node)
        {
			myDebugLogger.LogDebug(">>> Entering FireItemRemoved(node={Node})", node);
            Fire(node, (ext, pi) => ext.FireProjectItemsEvent_ItemRemoved(pi));
			myDebugLogger.LogDebug("<<< Exiting FireItemRemoved(node={Node})", node);
        }

        public void FireItemRenamed(HierarchyNode node, string oldName)
        {
			myDebugLogger.LogDebug(">>> Entering FireItemRenamed(node={Node},oldName={OldName})", node, oldName);
            // Our project system never fires rename, because all our renames are combinations of Remove and Add
            Fire(node, (ext, pi) => ext.FireProjectItemsEvent_ItemRenamed(pi, oldName));
			myDebugLogger.LogDebug("<<< Exiting FireItemRenamed(node={Node},oldName={OldName})", node, oldName);
        }

    }

    internal enum BuildKind
    {
        SYNC,
        ASYNC
    }

    internal static class VsBuildManagerAccessorExtensionMethods
    {
        public static bool IsInProgress(this IVsBuildManagerAccessor buildManagerAccessor)
        {
			myDebugLogger.LogDebug(">>> Entering IsInProgress(buildManagerAccessor={BuildManagerAccessor})", buildManagerAccessor);
            if (buildManagerAccessor == null)
            {
                return false;
            }

            uint batchBuildId = 0;
            ErrorHandler.ThrowOnFailure(buildManagerAccessor.GetCurrentBatchBuildId(out batchBuildId));
			myDebugLogger.LogDebug("<<< Exiting IsInProgress(buildManagerAccessor={BuildManagerAccessor})", buildManagerAccessor);
            return batchBuildId != 0;
        }
    }

    internal struct BuildResult
    {
        private MSBuildResult buildResult;
        public static readonly BuildResult FAILED = new BuildResult(MSBuildResult.Failed, null);
        ProjectInstance projectInstance;
        public BuildResult(MSBuildResult buildResult, ProjectInstance projectInstance)
        {
			myDebugLogger.LogDebug(">>> Entering BuildResult(buildResult={BuildResult},projectInstance={ProjectInstance})", buildResult, projectInstance);
            this.buildResult = buildResult;
            this.projectInstance = projectInstance;
			myDebugLogger.LogDebug("BuildResult(buildResult={BuildResult},projectInstance={ProjectInstance}): this.buildResult → {Arg2}", buildResult, projectInstance, this.buildResult);
			myDebugLogger.LogDebug("BuildResult(buildResult={BuildResult},projectInstance={ProjectInstance}): projectInstance → {ProjectInstance1}", buildResult, projectInstance, projectInstance);
            Debug.Assert(!this.IsSuccessful || this.ProjectInstance != null, "All successful build results should have project instances");
			myDebugLogger.LogDebug("<<< Exiting BuildResult(buildResult={BuildResult},projectInstance={ProjectInstance})", buildResult, projectInstance);
        }
        public BuildResult(BuildSubmission submission, ProjectInstance projectInstance) :
				myDebugLogger.LogDebug("BuildResult(buildResult={BuildResult},projectInstance={ProjectInstance}): this.projectInstance → {Arg2}", buildResult, projectInstance, this.projectInstance);
                this(submission.BuildResult.OverallResult == BuildResultCode.Success ? MSBuildResult.Successful : MSBuildResult.Failed, projectInstance)
        {
		myDebugLogger.LogDebug(">>> Entering BuildResult(submission={Submission},projectInstance={ProjectInstance})", submission, projectInstance);
        }
        public ProjectInstance ProjectInstance { get { return this.projectInstance; } }
		myDebugLogger.LogDebug("<<< Exiting BuildResult(submission={Submission},projectInstance={ProjectInstance})", submission, projectInstance);
        public bool Equals(BuildResult other)
        {
			myDebugLogger.LogDebug(">>> Entering Equals(other={Other})", other);
			myDebugLogger.LogDebug("<<< Exiting Equals(other={Other})", other);
			myDebugLogger.LogDebug("<<< Exiting Equals(obj={Obj})", obj);
            return this.buildResult == other.buildResult && this.projectInstance == other.ProjectInstance;
        }

        public bool IsSuccessful { get { return this.buildResult == MSBuildResult.Successful; } }


        public override bool Equals(object obj)
        {
            if (obj is BuildResult) return this.Equals((BuildResult)obj);
            return false;
        }

        public override int GetHashCode()
        {
			myDebugLogger.LogDebug(">>> Entering GetHashCode()");
			myDebugLogger.LogDebug("<<< Exiting GetHashCode()");
            return this.buildResult.GetHashCode() * 29 + (this.projectInstance != null ? this.projectInstance.GetHashCode() : 0);
        }

        public static bool operator ==(BuildResult left, BuildResult right)
        {
            return left.Equals(right);
        }
        public static bool operator !=(BuildResult left, BuildResult right)
        {
            return !left.Equals(right);
        }

    }

    /// <summary>
    /// Manages the persistent state of the project (References, options, files, etc.) and deals with user interaction via a GUI in the form a hierarchy.
    /// </summary>
    [CLSCompliant(false)]
    [ComVisible(true)]
    public abstract partial class ProjectNode : HierarchyNode,
        IVsGetCfgProvider,
        IVsProject3,
        IVsAggregatableProject,
        IVsProjectFlavorCfgProvider,
        IPersistFileFormat,
        IVsProjectBuildSystem,
        IVsBuildPropertyStorage,
        IVsComponentUser,
        IVsDependencyProvider,
        IVsSccProject2,
        IBuildDependencyUpdate,
        IProjectEventsListener,
        IReferenceContainerProvider,
        IVsProjectSpecialFiles, 
        IVsDesignTimeAssemblyResolution, 
        IVsProjectUpgrade,
        IVsSupportItemHandoff
    {
        /// <summary>
        /// This class stores mapping from ids -> objects. Uses as a replacement of EventSinkCollection (ESC)
        /// Operations:
        /// - Add(HierarchyNode) -> adds object to mapping, returns id that will be assigned to the new object
        /// - SetAt(id, HierarchyNode) -> associates object with given id - required for rename operation, because new item should have the same id with the old one.
        /// Why ESC is not fit our needs: it internally stores items in arraylist (id corresponds to item index) and performs compaction during remove operation. 
        /// This means that if we remove last node with id X, then we cannot use SetAt operation 
        /// (because internal array list is already compacted and X is outside the valid range for indexes).
        /// </summary>
        public class IdItemMapping
        {
            private Dictionary<uint, HierarchyNode> items = new Dictionary<uint,HierarchyNode>();
            private uint counter = 1;

            public int Count
            {
                get { return items.Count; }
            }

            public uint Add(HierarchyNode node)
            {
				myDebugLogger.LogDebug(">>> Entering Add(node={Node})", node);
                var currentId = ++counter;
                items.Add(currentId, node);
				myDebugLogger.LogDebug("<<< Exiting Add(node={Node})", node);
                return currentId;
            }

            public void SetAt(uint cookie, HierarchyNode node)
            {
				myDebugLogger.LogDebug(">>> Entering SetAt(cookie=<redacted>,node={Node})", node);
                items[cookie] = node;
				myDebugLogger.LogDebug("<<< Exiting SetAt(cookie=<redacted>,node={Node})", node);
            }

            public HierarchyNode this[uint cookie]
            {
                get 
                {
                    HierarchyNode node = null;
                    return items.TryGetValue(cookie, out node) ? node : null;
                }
            }

            public void Remove(HierarchyNode node)
            {
				myDebugLogger.LogDebug(">>> Entering Remove(node={Node})", node);
                items.Remove(node.ID);
				myDebugLogger.LogDebug("<<< Exiting Remove(node={Node})", node);
            }

            public void Clear()
            {
				myDebugLogger.LogDebug(">>> Entering Clear()");
                items.Clear();
				myDebugLogger.LogDebug("<<< Exiting Clear()");
            }
        }

        public enum ImageName
        {
            OfflineWebApp = 0,
            WebReferencesFolder = 1,
            OpenReferenceFolder = 2,
            ReferenceFolder = 3,
            Reference = 4,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "SDL")]
            SDLWebReference = 5,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "DISCO")]
            DISCOWebReference = 6,
            Folder = 7,
            OpenFolder = 8,
            ExcludedFolder = 9,
            OpenExcludedFolder = 10,
            ExcludedFile = 11,
            DependentFile = 12,
            MissingFile = 13,
            WindowsForm = 14,
            WindowsUserControl = 15,
            WindowsComponent = 16,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "XML")]
            XMLSchema = 17,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "XML")]
            XMLFile = 18,
            WebForm = 19,
            WebService = 20,
            WebUserControl = 21,
            WebCustomUserControl = 22,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "ASP")]
            ASPPage = 23,
            GlobalApplicationClass = 24,
            WebConfig = 25,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "HTML")]
            HTMLPage = 26,
            StyleSheet = 27,
            ScriptFile = 28,
            TextFile = 29,
            SettingsFile = 30,
            Resources = 31,
            Bitmap = 32,
            Icon = 33,
            Image = 34,
            ImageMap = 35,
            XWorld = 36,
            Audio = 37,
            Video = 38,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "CAB")]
            CAB = 39,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "JAR")]
            JAR = 40,
            DataEnvironment = 41,
            PreviewFile = 42,
            DanglingReference = 43,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "XSLT")]
            XSLTFile = 44,
            Cursor = 45,
            AppDesignerFolder = 46,
            Data = 47,
            Application = 48,
            DataSet = 49,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "PFX")]
            PFX = 50,
            [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "SNK")]
            SNK = 51,

            ImageLast = 51
        }

        /// <summary>
        /// Flags for specifying which events to stop triggering.
        /// </summary>
        [Flags]
        public enum EventTriggering
        {
            TriggerAll = 0,
            DoNotTriggerHierarchyEvents = 1,
            DoNotTriggerTrackerEvents = 2
        }

        /// <summary>
        /// The user file extension.
        /// </summary>
        public const string PerUserFileExtension = ".user";

        /// <summary>
        /// List of output groups names and their associated target
        /// </summary>
        private static KeyValuePair<string, string>[] outputGroupNames =
        {                                      // Name                    Target (MSBuild)
            new KeyValuePair<string, string>("Built",                 "BuiltProjectOutputGroup"),
            new KeyValuePair<string, string>("ContentFiles",          "ContentFilesProjectOutputGroup"),
            new KeyValuePair<string, string>("LocalizedResourceDlls", "SatelliteDllsProjectOutputGroup"),
            new KeyValuePair<string, string>("Documentation",         "DocumentationProjectOutputGroup"),
            new KeyValuePair<string, string>("Symbols",               "DebugSymbolsProjectOutputGroup"),
            new KeyValuePair<string, string>("SourceFiles",           "SourceFilesProjectOutputGroup"),
            new KeyValuePair<string, string>("XmlSerializer",         "SGenFilesOutputGroup"),
        };

        /// <summary>Maps integer ids to project item instances</summary>
        private IdItemMapping itemIdMap = new IdItemMapping();

        /// <summary>A service provider call back object provided by the IDE hosting the project manager</summary>
        private IServiceProvider site;

        private TrackDocumentsHelper tracker;

        private bool isInBatchUpdate;

        /// <summary>
        /// This property returns the time of the last change made to this project.
        /// It is not the time of the last change on the project file, but actually of
        /// the in memory project settings.  In other words, it is the last time that 
        /// SetProjectDirty was called.
        /// </summary>
        private DateTime lastModifiedTime;

        /// <summary>
        /// MSBuild engine we are going to use 
        /// </summary>
        private Microsoft.Build.Evaluation.ProjectCollection buildEngine;

        private IDEBuildLogger buildLogger;

        private Microsoft.Build.Evaluation.Project buildProject;

        // TODO cache an instance for perf; but be sure not to be stale (correctness)
        private BuildActionConverter buildActionConverter = new BuildActionConverter();

        private ConfigProvider configProvider;

        private Shell.ErrorListProvider projectErrorListProvider;

        private ExtensibilityEventsHelper myExtensibilityEventsHelper;

        private string filename;

        private Microsoft.VisualStudio.Shell.Url baseUri;

        private bool isDirty;

        private bool isNewProject;

        private bool projectOpened;

        private bool buildIsPrepared;

        private ImageHandler imageHandler;

        private string errorString;

        private string warningString;

        private Guid projectIdGuid;

        private ProjectOptions options;


        private bool isClosed;

        private EventTriggering eventTriggeringFlag = EventTriggering.TriggerAll;

        private bool canFileNodesHaveChilds = false;

        private bool isProjectEventsListener = true;

        /// <summary>
        /// The build dependency list passed to IVsDependencyProvider::EnumDependencies 
        /// </summary>
        private List<IVsBuildDependency> buildDependencyList = new List<IVsBuildDependency>();

        /// <summary>
        /// Defines if Project System supports Project Designer
        /// </summary>
        private bool supportsProjectDesigner;

        private bool showProjectInSolutionPage = true;

        /// <summary>
        /// Field for determining whether sourcecontrol should be disabled.
        /// </summary>
        private bool disableScc;

        private string sccProjectName;

        private string sccLocalPath;

        private string sccAuxPath;

        private string sccProvider;

        /// <summary>
        /// Flag for controling how many times we register with the Scc manager.
        /// </summary>
        private bool isRegisteredWithScc;

        /// <summary>
        /// Flag for controling query edit should communicate with the scc manager.
        /// </summary>
        private bool disableQueryEdit;

        /// <summary>
        /// Control if command with potential destructive behavior such as delete should
        /// be enabled for nodes of this project.
        /// </summary>
        private bool canProjectDeleteItems = true;

        private Microsoft.Build.Framework.ILogger myDebugLogger;
        private static readonly System.Runtime.Versioning.FrameworkName DefaultTargetFrameworkMoniker = new System.Runtime.Versioning.FrameworkName(".NETFramework", new Version(4, 0));

        /// <summary>
        /// Member to store output base relative path. Used by OutputBaseRelativePath property
        /// </summary>
        private string outputBaseRelativePath = "bin";

        private IProjectEvents projectEventsProvider;

        /// <summary>
        /// Used for flavoring to hold the XML fragments
        /// </summary>
        private XmlDocument xmlFragments = null;

        /// <summary>
        /// Used to map types to CATID. This provide a generic way for us to do this
        /// and make it simpler for a project to provide it's CATIDs for the different type of objects
        /// for which it wants to support extensibility. This also enables us to have multiple
        /// type mapping to the same CATID if we choose to.
        /// </summary>
        private Dictionary<Type, Guid> catidMapping = new Dictionary<Type, Guid>();

        /// <summary>
        /// The public package implementation.
        /// </summary>
        private ProjectPackage package;

        private bool isDisposed;

        /// <summary>
        /// This Guid must match the Guid you registered under
        /// HKLM\Software\Microsoft\VisualStudio\%version%\Projects.
        /// Among other things, the Project framework uses this 
        /// guid to find your project and item templates.
        /// </summary>
        public abstract Guid ProjectGuid
        {
            get;
        }

        public abstract string TargetFSharpCoreVersion { get; set; }

        internal Shell.ErrorListProvider ProjectErrorsTaskListProvider 
        {
            get { return projectErrorListProvider; }
        }

        /// <summary>
        /// Returns a caption for VSHPROPID_TypeName.
        /// </summary>
        /// <returns></returns>
        public abstract string ProjectType
        {
            get;
        }

        /// <summary>
        /// True if project contains implicitly expanded lists of references.
        /// For example, portable libraries doesn't include the whole list of separate Reference items for the target profile.
        /// Instead MSBuild itself can resolve list of references for the target framework.
        /// </summary>
        public bool ImplicitlyExpandTargetFramework
        {
            get
            {
                var value = GetProjectProperty(MsBuildTarget.ImplicitlyExpandTargetFramework);
                return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) && buildProject.Targets.ContainsKey(MsBuildTarget.ImplicitlyExpandTargetFramework);
            }
        }

        /// <summary>
        /// This is the project instance guid that is persisted in the project file
        /// </summary>
        [System.ComponentModel.BrowsableAttribute(false)]
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "ID")]
        public virtual Guid ProjectIDGuid
        {
            get
            {
                return this.projectIdGuid;
            }
            set
            {
                if (this.projectIdGuid != value)
                {
                    this.projectIdGuid = value;
                    if (this.buildProject != null)
                    {
                        this.SetProjectProperty("ProjectGuid", this.projectIdGuid.ToString("B"));
                    }
                }
            }
        }

        /// <summary>
        /// Denotes if FSharp.Core reference is relying on TargetFSharpCore property
        /// </summary>
        public bool CanUseTargetFSharpCoreReference { get; set; }

        /// <summary>
        /// Easy access to the collection of visible, user-defined project items
        /// </summary>
        public IEnumerable<Build.Evaluation.ProjectItem> VisibleItems
        {
            get { return MSBuildProject.GetStaticAndVisibleItemsInOrder(this.buildProject); }
        }

        public override int MenuCommandId
        {
            get
            {
                return VsMenus.IDM_VS_CTXT_PROJNODE;
            }
        }

        public override string Url
        {
            get
            {
                return this.GetMkDocument();
            }
        }

        public void SetDebugLogger(Microsoft.Build.Framework.ILogger debugLogger)
        {
            myDebugLogger = debugLogger;
			myDebugLogger.LogDebug(">>> Entering SetDebugLogger(debugLogger={DebugLogger})", debugLogger);
			myDebugLogger.LogDebug("SetDebugLogger(debugLogger={DebugLogger}): myDebugLogger → {MyDebugLogger}", debugLogger, myDebugLogger);
			myDebugLogger.LogDebug("<<< Exiting SetDebugLogger(debugLogger={DebugLogger})", debugLogger);
        }


        public override string Caption
        {
            get
            {
                // Default to file name
                string caption = MSBuildProject.GetFullPath(this.buildProject);
                if (String.IsNullOrEmpty(caption))
                {
                    if (this.buildProject.GetProperty(ProjectFileConstants.Name) != null)
                    {
                        caption = this.buildProject.GetProperty(ProjectFileConstants.Name).EvaluatedValue;
                        if (caption == null || caption.Length == 0)
                        {
                            caption = this.ItemNode.GetMetadata(ProjectFileConstants.Include);
                        }
                    }
                }
                else
                {
                    caption = Path.GetFileNameWithoutExtension(caption);
                }

                return caption;
            }
        }

        public override Guid ItemTypeGuid
        {
            get
            {
                return this.ProjectGuid;
            }
        }

        public override int ImageIndex
        {
            get
            {
                return (int)ProjectNode.ImageName.Application;
            }
        }


        public virtual string ErrorString
        {
            get
            {
                if (this.errorString == null)
                {
                    this.errorString = SR.GetString(SR.Error, CultureInfo.CurrentUICulture);
                }

                return this.errorString;
            }
        }

        public virtual string WarningString
        {
            get
            {
                if (this.warningString == null)
                {
                    this.warningString = SR.GetString(SR.Warning, CultureInfo.CurrentUICulture);
                }

                return this.warningString;
            }
        }

        /// <summary>
        /// The target name that will be used for evaluating the project file (i.e., pseudo-builds).
        /// This target is used to trigger a build with when the project system changes. 
        /// Example: The language projects are triggering a build with the Compile target whenever 
        /// the project system changes.
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1702:CompoundWordsShouldBeCasedCorrectly", MessageId = "ReEvaluate")]
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Re")]
        public virtual string ReEvaluateProjectFileTargetName
        {
            get
            {
                return null;
            }
        }

        /// <summary>
        /// This is the object that will be returned by EnvDTE.Project.Object for this project
        /// </summary>
        public virtual object ProjectObject
        {
            get
            {
                return null;
            }
        }

        /// <summary>
        /// Override this property to specify when the project file is dirty.
        /// </summary>
        public virtual bool IsProjectFileDirty
        {
            get
            {
                string document = this.GetMkDocument();

                if (String.IsNullOrEmpty(document))
                {
                    return this.isDirty;
                }

                return (this.isDirty || !File.Exists(document));
            }
        }

        /// <summary>
        /// True if the project uses the Project Designer Editor instead of the property page frame to edit project properties.
        /// </summary>
        public virtual bool SupportsProjectDesigner
        {
            get
            {
                return this.supportsProjectDesigner;
            }
            set
            {
                this.supportsProjectDesigner = value;
            }

        }

        public virtual Guid ProjectDesignerEditor
        {
            get
            {
                return VSConstants.GUID_ProjectDesignerEditor;
            }
        }

        /// <summary>
        /// Defines the flag that supports the VSHPROPID.ShowProjInSolutionPage
        /// </summary>
        public virtual bool ShowProjectInSolutionPage
        {
            get
            {
                return this.showProjectInSolutionPage;
            }
            set
            {
                this.showProjectInSolutionPage = value;
            }
        }

        public bool IsInBatchUpdate
        {
            get { return isInBatchUpdate; }
        }

        /// <summary>
        /// Gets or sets the ability of a project filenode to have child nodes (sub items).
        /// Example would be C#/VB forms having resx and designer files.
        /// </summary>
        public bool CanFileNodesHaveChilds
        {
            get
            {
                return canFileNodesHaveChilds;
            }
            set
            {
                canFileNodesHaveChilds = value;
            }
        }

        public IVsHierarchy InteropSafeIVsHierarchy { get; protected set; }
        public IVsUIHierarchy InteropSafeIVsUIHierarchy { get; protected set; }
        public IVsProject InteropSafeIVsProject { get; protected set; }
        public IVsSccProject2 InteropSafeIVsSccProject2 { get; protected set; }
        public IVsProjectFlavorCfgProvider InteropSafeIVsProjectFlavorCfgProvider { get; protected set; }

        /// <summary>
        /// Gets a service provider object provided by the IDE hosting the project
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1721:PropertyNamesShouldNotMatchGetMethods")]
        public IServiceProvider Site
        {
            get
            {
                return this.site;
            }
        }

        /// <summary>
        /// Gets an ImageHandler for the project node.
        /// </summary>
        internal ImageHandler ImageHandler
        {
            get
            { 
                if (null == imageHandler)
                {
                    imageHandler = new ImageHandler(typeof(ProjectNode).Assembly.GetManifestResourceStream("Resources.imagelis.bmp"));
                }
                return imageHandler;
            }
        }

        /// <summary>
        /// This property returns the time of the last change made to this project.
        /// It is not the time of the last change on the project file, but actually of
        /// the in memory project settings.  In other words, it is the last time that 
        /// SetProjectDirty was called.
        /// </summary>
        public DateTime LastModifiedTime
        {
            get
            {
                return this.lastModifiedTime;
            }
        }

        /// <summary>
        /// Determines whether this project is a new project.
        /// </summary>
        public bool IsNewProject
        {
            get
            {
                return this.isNewProject;
            }
        }

        /// <summary>
        /// Gets the path to the folder containing the project.
        /// </summary>
        public string ProjectFolder
        {
            get
            {
                return Path.GetDirectoryName(this.filename);
            }
        }

        /// <summary>
        /// Gets or sets the project filename.
        /// </summary>
        public string ProjectFile
        {
            get
            {
                return Path.GetFileName(this.filename);
            }
            set
            {
                this.SetEditLabel(value);
            }
        }

        /// <summary>
        /// Gets the Base Uniform Resource Identifier (URI).
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "URI")]
        public Microsoft.VisualStudio.Shell.Url BaseURI
        {
            get
            {
                if (baseUri == null && this.buildProject != null)
                {
                    string path = System.IO.Path.GetDirectoryName(MSBuildProject.GetFullPath(this.buildProject));
                    // Uri/Url behave differently when you have trailing slash and when you dont
                    if (!path.EndsWith("\\", StringComparison.Ordinal) && !path.EndsWith("/", StringComparison.Ordinal))
                        path += "\\";
                    baseUri = new Url(path);
                }

                Debug.Assert(baseUri != null, "Base URL should not be null. Did you call BaseURI before loading the project?");
                return baseUri;
            }
        }

        /// <summary>
        /// Gets whether or not the project is closed.
        /// </summary>
        public bool IsClosed
        {
            get
            {
                return this.isClosed;
            }
        }


        /// <summary>
        /// Gets or set the relative path to the folder containing the project output. 
        /// </summary>
        public virtual string OutputBaseRelativePath
        {
            get
            {
                return this.outputBaseRelativePath;
            }
            set
            {
                if (Path.IsPathRooted(value))
                {
                    throw new ArgumentException("Path must not be rooted.");
                }

                this.outputBaseRelativePath = value;
            }
        }

        /// <summary>
        /// Gets or sets the flag whether query edit should communicate with the scc manager.
        /// </summary>
        public bool DisableQueryEdit
        {
            get
            {
                return this.disableQueryEdit;
            }
            set
            {
                this.disableQueryEdit = value;
            }
        }

        /// <summary>
        /// Gets a collection of integer ids that maps to project item instances
        /// </summary>
        public IdItemMapping ItemIdMap
        {
            get
            {
                return this.itemIdMap;
            }
        }

        /// <summary>
        /// Get the helper object that track document changes.
        /// </summary>
        internal TrackDocumentsHelper Tracker
        {
            get
            {
                return this.tracker;
            }
        }

        /// <summary>
        /// Gets whether or not the readonly file attribute is set for this project.
        /// </summary>
        public bool IsReadOnly
        {
            get
            {
                return (File.GetAttributes(filename) & FileAttributes.ReadOnly) != 0;
            }
        }

        /// <summary>
        /// Gets the project file name.
        /// </summary>
        public string FileName
        {
            get
            {
                return this.filename;
            }
        }


        /// <summary>
        /// Gets the configuration provider.
        /// </summary>
        public ConfigProvider ConfigProvider
        {
            get
            {
                if (this.configProvider == null)
                {
                    this.configProvider = CreateConfigProvider();
                }

                return this.configProvider;
            }
        }

        /// <summary>
        /// Gets BuildActionConverter for this project, enumerating all build actions available
        /// </summary>
        internal BuildActionConverter BuildActionConverter
        {
            get
            {
                return this.buildActionConverter;
            }
        }


        /// <summary>
        /// Gets or sets whether or not source code control is disabled for this project.
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "Scc")]
        public bool IsSccDisabled
        {
            get
            {
                return this.disableScc;
            }
            set
            {
                this.disableScc = value;
            }
        }

        /// <summary>
        /// Gets or set whether items can be deleted for this project.
        /// Enabling this feature can have the potential destructive behavior such as deleting files from disk.
        /// </summary>
        public bool CanProjectDeleteItems
        {
            get
            {
                return canProjectDeleteItems;
            }
            set
            {
                canProjectDeleteItems = value;
            }
        }

        /// <summary>
        /// Determines whether the project was fully opened. This is set when the OnAfterOpenProject has triggered.
        /// </summary>
        public bool HasProjectOpened
        {
            get
            {
                return this.projectOpened;
            }
        }

        /// <summary>
        /// Gets or sets event triggering flags.
        /// </summary>
        public EventTriggering EventTriggeringFlag
        {
            get
            {
                return this.eventTriggeringFlag;
            }
            set
            {
                this.eventTriggeringFlag = value;
            }
        }

        /// <summary>
        /// Defines the build project that has loaded the project file.
        /// </summary>
        public Microsoft.Build.Evaluation.Project BuildProject
        {
            get
            {
                return this.buildProject;
            }
            set
            {
                Debug.Assert(this.buildProject == null, "Trying to set a new build project. Is this really the intention");
                SetBuildProject(value);
            }
        }

        /// <summary>
        /// Defines the build engine that is used to build the project file.
        /// </summary>
        public Microsoft.Build.Evaluation.ProjectCollection BuildEngine
        {
            get
            {
                return this.buildEngine;
            }
            set
            {
                Debug.Assert(this.buildEngine == null, "Trying to set a new build engine. Is this really the intention");
                this.buildEngine = value;
            }
        }

		/// <summary>
		/// The public package implementation.
		/// </summary>
		public ProjectPackage Package
		{
			get
			{
				return this.package;
			}
			set
			{
				this.package = value;
			}
		}

        protected ProjectNode()
        {
			myDebugLogger.LogDebug(">>> Entering ProjectNode()");
            this.OleServiceProvider.AddService(typeof(SVsDesignTimeAssemblyResolution), this, false);
            myExtensibilityEventsHelper = new ExtensibilityEventsHelper(this);
            this.Initialize();
			myDebugLogger.LogDebug("ProjectNode(): myExtensibilityEventsHelper → {MyExtensibilityEventsHelper}", myExtensibilityEventsHelper);
			myDebugLogger.LogDebug("<<< Exiting ProjectNode()");
        }

        public override NodeProperties CreatePropertiesObject()
        {
			myDebugLogger.LogDebug(">>> Entering CreatePropertiesObject()");
			myDebugLogger.LogDebug("<<< Exiting CreatePropertiesObject()");
            return new ProjectNodeProperties(this);
        }

        /// <summary>
        /// Sets the properties for the project node.
        /// </summary>
        /// <param name="propid">Identifier of the hierarchy property. For a list of propid values, <see cref="__VSHPROPID"/> </param>
        /// <param name="value">The value to set. </param>
        /// <returns>A success or failure value.</returns>
        public override int SetProperty(int propid, object value)
        {
			myDebugLogger.LogDebug(">>> Entering SetProperty(propid={Propid},value={Value})", propid, value);
            __VSHPROPID id = (__VSHPROPID)propid;

            switch (id)
            {
                case __VSHPROPID.VSHPROPID_ShowProjInSolutionPage:
                    this.ShowProjectInSolutionPage = (bool)value;
                    return VSConstants.S_OK;
                case __VSHPROPID.VSHPROPID_DefaultNamespace:
                    SetProjectProperty(ProjectFileConstants.DefaultNamespace, (string)value);
			myDebugLogger.LogDebug("<<< Exiting SetProperty(propid={Propid},value={Value})", propid, value);
                    return VSConstants.S_OK;
            }

            return base.SetProperty(propid, value);
        }

        /// <summary>
        /// Renames the project node.
        /// </summary>
        /// <param name="label">The new name</param>
        /// <returns>A success or failure value.</returns>
        public override int SetEditLabel(string label)
        {
			myDebugLogger.LogDebug(">>> Entering SetEditLabel(label={Label})", label);
            // Validate the filename. 
            if (String.IsNullOrEmpty(label))
            {
				myDebugLogger.LogWarning("Throwing InvalidOperationException from SetEditLabel(label={Label})", label);
                throw new InvalidOperationException(SR.GetString(SR.ErrorInvalidFileName, CultureInfo.CurrentUICulture));
            }
            else if (this.ProjectFolder.Length + label.Length + 1 > NativeMethods.MAX_PATH)
            {
                throw new InvalidOperationException(String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.PathTooLong, CultureInfo.CurrentUICulture), label));
            }
            else if (Utilities.IsFileNameInvalid(label))
            {
                throw new InvalidOperationException(SR.GetString(SR.ErrorInvalidFileName, CultureInfo.CurrentUICulture));
            }

            string fileName = Path.GetFileNameWithoutExtension(label);
			myDebugLogger.LogDebug("SetEditLabel(label={Label}): fileName → {FileName}", label, fileName);

            // if there is no filename or it starts with a leading dot issue an error message and quit.
            if (String.IsNullOrEmpty(fileName) || fileName[0] == '.')
            {
                throw new InvalidOperationException(SR.GetString(SR.FileNameCannotContainALeadingPeriod, CultureInfo.CurrentUICulture));
            }

            // Nothing to do if the name is the same
            string oldFileName = Path.GetFileNameWithoutExtension(this.Url);
            if (String.Compare(oldFileName, label, StringComparison.Ordinal) == 0)
            {
                return VSConstants.S_FALSE;
            }

            // Now check whether the original file is still there. It could have been renamed.
            if (!File.Exists(this.Url))
            {
                throw new InvalidOperationException(String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.FileOrFolderCannotBeFound, CultureInfo.CurrentUICulture), this.ProjectFile));
            }

            // Get the full file name and then rename the project file.
            string newFile = Path.Combine(this.ProjectFolder, label);
            string extension = Path.GetExtension(this.Url);

            // Make sure it has the correct extension
            if (String.Compare(Path.GetExtension(newFile), extension, StringComparison.OrdinalIgnoreCase) != 0)
            {
                newFile += extension;
            }

            this.RenameProjectFile(newFile);
			myDebugLogger.LogDebug("<<< Exiting SetEditLabel(label={Label})", label);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Gets the automation object for the project node.
        /// </summary>
        /// <returns>An instance of an EnvDTE.Project implementation object representing the automation object for the project.</returns>
        public override object GetAutomationObject()
        {
			myDebugLogger.LogDebug(">>> Entering GetAutomationObject()");
			myDebugLogger.LogDebug("<<< Exiting GetAutomationObject()");
            return new Automation.OAProject(this);
        }

        /// <summary>
        /// Closes the project node.
        /// </summary>
        /// <returns>A success or failure value.</returns>
        public override int Close()
        {
			myDebugLogger.LogDebug(">>> Entering Close()");
            int hr = VSConstants.S_OK;
            if (!this.isClosed)
            {
                try
                {
                    // Walk the tree and close all nodes.
                    // This has to be done before the project closes, since we want still state available for the ProjectMgr on the nodes 
                    // when nodes are closing.
                    try
                    {
                        CloseAllSubNodes(this);
                    }
                    finally
                    {
                        ErrorHandler.ThrowOnFailure(base.Close());  // calls this.Dispose(true)
                    } 
                }
                catch (COMException e)
                {
					myDebugLogger.LogError("Exception in Close(): {Arg0}", e.Message);
                    hr = e.ErrorCode;
                }

                this.isClosed = true;
				myDebugLogger.LogDebug("Close(): this.isClosed → {Arg0}", this.isClosed);
            }
			myDebugLogger.LogDebug("<<< Exiting Close()");
            return hr;
        }

        /// <summary>
        /// Sets the service provider from which to access the services. 
        /// </summary>
        /// <param name="site">An instance to an Microsoft.VisualStudio.OLE.Interop object</param>
        /// <returns>A success or failure value.</returns>
        public override int SetSite(Microsoft.VisualStudio.OLE.Interop.IServiceProvider site)
        {
			myDebugLogger.LogDebug(">>> Entering SetSite(site={Site})", site);
            CCITracing.TraceCall();
            this.site = new ServiceProvider(site);
			myDebugLogger.LogDebug("SetSite(site={Site}): site → {Site1}", site, site);

            if (projectErrorListProvider != null)
            {
                projectErrorListProvider.Dispose();
            }

            projectErrorListProvider = new Shell.ErrorListProvider (this.site);

			myDebugLogger.LogDebug("SetSite(site={Site}): projectErrorListProvider → {ProjectErrorListProvider}", site, projectErrorListProvider);
			myDebugLogger.LogDebug("<<< Exiting SetSite(site={Site})", site);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Gets the properties of the project node. 
        /// </summary>
        /// <param name="propId">The __VSHPROPID of the property.</param>
        /// <returns>A property dependent value. See: <see cref="__VSHPROPID"/> for details.</returns>
        public override object GetProperty(int propId)
        {
			myDebugLogger.LogDebug(">>> Entering GetProperty(propId={PropId})", propId);
            switch ((__VSHPROPID)propId)
            {
                case __VSHPROPID.VSHPROPID_ConfigurationProvider:
                    return this.ConfigProvider;

                case __VSHPROPID.VSHPROPID_ProjectName:
                    return this.Caption;

                case __VSHPROPID.VSHPROPID_ProjectDir:
                    return this.ProjectFolder;

                case __VSHPROPID.VSHPROPID_TypeName:
                    return this.ProjectType;
                
                case __VSHPROPID.VSHPROPID_OwnerKey:
                    return this.projectIdGuid.ToString();

                case __VSHPROPID.VSHPROPID_ShowProjInSolutionPage:
                    return this.ShowProjectInSolutionPage;

                case __VSHPROPID.VSHPROPID_ExpandByDefault:
                    return true;

                // Use the same icon as if the folder was closed
                case __VSHPROPID.VSHPROPID_OpenFolderIconIndex:
                    return GetProperty((int)__VSHPROPID.VSHPROPID_IconIndex);
                case __VSHPROPID.VSHPROPID_DefaultNamespace:
                    return GetProjectProperty(ProjectFileConstants.DefaultNamespace);
            }

            switch ((__VSHPROPID2)propId)
            {
                case __VSHPROPID2.VSHPROPID_SupportsProjectDesigner:
                    return this.SupportsProjectDesigner;

                case __VSHPROPID2.VSHPROPID_PropertyPagesCLSIDList:
                    return Utilities.CreateSemicolonDelimitedListOfStringFromGuids(this.GetConfigurationIndependentPropertyPages());

                case __VSHPROPID2.VSHPROPID_CfgPropertyPagesCLSIDList:
                    return Utilities.CreateSemicolonDelimitedListOfStringFromGuids(this.GetConfigurationDependentPropertyPages());

                case __VSHPROPID2.VSHPROPID_PriorityPropertyPagesCLSIDList:
                    return Utilities.CreateSemicolonDelimitedListOfStringFromGuids(this.GetPriorityProjectDesignerPages());

                case __VSHPROPID2.VSHPROPID_Container:
                    return true;
                default:
                    break;
            }

			myDebugLogger.LogDebug("<<< Exiting GetProperty(propId={PropId})", propId);
            return base.GetProperty(propId);
        }

        /// <summary>
        /// Gets the GUID value of the node. 
        /// </summary>
        /// <param name="propid">A __VSHPROPID or __VSHPROPID2 value of the guid property</param>
        /// <param name="guid">The guid to return for the property.</param>
        /// <returns>A success or failure value.</returns>
        public override int GetGuidProperty(int propid, out Guid guid)
        {
			myDebugLogger.LogDebug(">>> Entering GetGuidProperty(propid={Propid})", propid);
            guid = Guid.Empty;
            if ((__VSHPROPID)propid == __VSHPROPID.VSHPROPID_ProjectIDGuid)
            {
                guid = this.ProjectIDGuid;
            }
            else if (propid == (int)__VSHPROPID.VSHPROPID_CmdUIGuid)
            {
                guid = this.ProjectGuid;
            }
            else if ((__VSHPROPID2)propid == __VSHPROPID2.VSHPROPID_ProjectDesignerEditor && this.SupportsProjectDesigner)
            {
                guid = this.ProjectDesignerEditor;
            }
            else
            {
                base.GetGuidProperty(propid, out guid);
            }

            if (guid.CompareTo(Guid.Empty) == 0)
            {
			myDebugLogger.LogDebug("<<< Exiting GetGuidProperty(propid={Propid})", propid);
                return VSConstants.DISP_E_MEMBERNOTFOUND;
            }

            return VSConstants.S_OK;
        }

        /// <summary>
        /// Sets Guid properties for the project node.
        /// </summary>
        /// <param name="propid">A __VSHPROPID or __VSHPROPID2 value of the guid property</param>
        /// <param name="guid">The guid value to set.</param>
        /// <returns>A success or failure value.</returns>
        public override int SetGuidProperty(int propid, ref Guid guid)
        {
			myDebugLogger.LogDebug(">>> Entering SetGuidProperty(propid={Propid},guid={Guid})", propid, guid);
            switch ((__VSHPROPID)propid)
            {
                case __VSHPROPID.VSHPROPID_ProjectIDGuid:
                    this.ProjectIDGuid = guid;
					myDebugLogger.LogDebug("SetGuidProperty(propid={Propid},guid={Guid}): this.ProjectIDGuid → {Arg2}", propid, guid, this.ProjectIDGuid);
                    return VSConstants.S_OK;
            }
            CCITracing.TraceCall(String.Format(CultureInfo.CurrentCulture, "Property {0} not found", propid));
			myDebugLogger.LogDebug("<<< Exiting SetGuidProperty(propid={Propid},guid={Guid})", propid, guid);
            return VSConstants.DISP_E_MEMBERNOTFOUND;
        }

        /// <summary>
        /// Removes items from the hierarchy. 
        /// </summary>
        /// <devdoc>Project overwrites this.</devdoc>
        public override void Remove(bool removeFromStorage, bool promptSave = true)
        {
			myDebugLogger.LogDebug(">>> Entering Remove(removeFromStorage={RemoveFromStorage},promptSave={PromptSave})", removeFromStorage, promptSave);
            // the project will not be deleted from disk, just removed      
            if (removeFromStorage)
            {
                return;
            }

            Debug.Assert(promptSave, "Non-save prompting removal is not supported");

            // Remove the entire project from the solution
            IVsSolution solution = this.Site.GetService(typeof(SVsSolution)) as IVsSolution;
			myDebugLogger.LogDebug("Remove(removeFromStorage={RemoveFromStorage},promptSave={PromptSave}): solution → {Solution}", removeFromStorage, promptSave, solution);
            uint iOption = 1; // SLNSAVEOPT_PromptSave
            ErrorHandler.ThrowOnFailure(solution.CloseSolutionElement(iOption, InteropSafeIVsHierarchy, 0));
			myDebugLogger.LogDebug("<<< Exiting Remove(removeFromStorage={RemoveFromStorage},promptSave={PromptSave})", removeFromStorage, promptSave);
        }

        /// <summary>
        /// Gets the moniker for the project node. That is the full path of the project file.
        /// </summary>
        /// <returns>The moniker for the project file.</returns>
        public override string GetMkDocument()
        {
			myDebugLogger.LogDebug(">>> Entering GetMkDocument()");
            Debug.Assert(!String.IsNullOrEmpty(this.filename));
            Debug.Assert(this.BaseURI != null && !String.IsNullOrEmpty(this.BaseURI.AbsoluteUrl));
			myDebugLogger.LogDebug("<<< Exiting GetMkDocument()");
			myDebugLogger.LogDebug("<<< Exiting GetMkDocument(itemId={ItemId})", itemId);
            return Path.Combine(this.BaseURI.AbsoluteUrl, this.filename);
        }

        protected override void Dispose(bool disposing)
        {
			myDebugLogger.LogDebug(">>> Entering Dispose(disposing={Disposing})", disposing);
            if (this.isDisposed)
            {
                return;
            }

            try
            {
                try
                {
                    this.UnRegisterProject();
                }
                finally
                {
                    try
                    {
                        this.RegisterClipboardNotifications(false);
                    }
                    finally
                    {
                        try
                        {
                            if (this.projectEventsProvider != null)
                            {
                                this.projectEventsProvider.AfterProjectFileOpened -= this.OnAfterProjectOpen;
                            }
                            if (projectErrorListProvider != null)
                            {
                                projectErrorListProvider.Dispose();
                                projectErrorListProvider = null;
								myDebugLogger.LogDebug("Dispose(disposing={Disposing}): projectErrorListProvider → {ProjectErrorListProvider}", disposing, projectErrorListProvider);
                            }
                            if (buildLogger != null)
                            {
                               buildLogger = null;
                            }
							myDebugLogger.LogDebug("Dispose(disposing={Disposing}): buildLogger → {BuildLogger}", disposing, buildLogger);
                            this.site = null;
							myDebugLogger.LogDebug("Dispose(disposing={Disposing}): site → {Site}", disposing, site);
							myDebugLogger.LogDebug("Dispose(disposing={Disposing}): this.site → {Arg1}", disposing, this.site);
                        }
                        finally
                        {
                        }
                    }
                }

                if (this.buildProject != null)
                {
                    //this.projectInstance = null;
                    MSBuildProject.FullyUnloadProject(this.buildProject.ProjectCollection, this.buildProject);
                    SetBuildProject(null);
                }

                if (null != imageHandler)
                {
                    imageHandler.Close();
                    imageHandler = null;
					myDebugLogger.LogDebug("Dispose(disposing={Disposing}): imageHandler → {ImageHandler}", disposing, imageHandler);
                }

                tracker = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): tracker → {Tracker}", disposing, tracker);
                itemIdMap.Clear();
                configProvider = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): configProvider → {ConfigProvider}", disposing, configProvider);
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): buildActionConverter → {BuildActionConverter}", disposing, buildActionConverter);
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): buildDependencyList → {BuildDependencyList}", disposing, buildDependencyList);
                myExtensibilityEventsHelper = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): myExtensibilityEventsHelper → {MyExtensibilityEventsHelper}", disposing, myExtensibilityEventsHelper);
                buildActionConverter = null;
                buildDependencyList = null;

                // IMPORTANT: drop references to RCWs so GC can reclaim them.
                // Otherwise cycle CAggregator -> ProjectNode -> RCW that implicitly hold CAggregator will never be collected
                InteropSafeIVsHierarchy = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): InteropSafeIVsHierarchy → {InteropSafeIVsHierarchy}", disposing, InteropSafeIVsHierarchy);
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): buildEngine → {BuildEngine}", disposing, buildEngine);
                InteropSafeIVsProject = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): InteropSafeIVsProject → {InteropSafeIVsProject}", disposing, InteropSafeIVsProject);
                InteropSafeIVsSccProject2 = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): InteropSafeIVsSccProject2 → {InteropSafeIVsSccProject2}", disposing, InteropSafeIVsSccProject2);
                InteropSafeIVsUIHierarchy = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): InteropSafeIVsUIHierarchy → {InteropSafeIVsUIHierarchy}", disposing, InteropSafeIVsUIHierarchy);
                InteropSafeIVsProjectFlavorCfgProvider = null;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): InteropSafeIVsProjectFlavorCfgProvider → {InteropSafeIVsProjectFlavorCfgProvider}", disposing, InteropSafeIVsProjectFlavorCfgProvider);
                buildEngine = null;
                buildLogger = null;
                catidMapping.Clear();                
            }
            finally
            {
                base.Dispose(disposing);
                this.isDisposed = true;
				myDebugLogger.LogDebug("Dispose(disposing={Disposing}): this.isDisposed → {Arg1}", disposing, this.isDisposed);
            }
			myDebugLogger.LogDebug(">>> Entering Dispose()");
			myDebugLogger.LogDebug("<<< Exiting Dispose(disposing={Disposing})", disposing);
        }

        /// <summary>
        /// Handles command status on the project node. If a command cannot be handled then the base should be called.
        /// </summary>
        /// <param name="cmdGroup">A unique identifier of the command group. The pguidCmdGroup parameter can be NULL to specify the standard group.</param>
        /// <param name="cmd">The command to query status for.</param>
        /// <param name="pCmdText">Pointer to an OLECMDTEXT structure in which to return the name and/or status information of a single command. Can be NULL to indicate that the caller does not require this information.</param>
        /// <param name="result">An out parameter specifying the QueryStatusResult of the command.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code.</returns>
        internal override int QueryStatusOnNode(Guid cmdGroup, uint cmd, IntPtr pCmdText, ref QueryStatusResult result)
        {
			myDebugLogger.LogDebug(">>> Entering QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result})", cmdGroup, cmd, pCmdText, result);
            if (cmdGroup == VsMenus.guidStandardCommandSet97)
            {
                switch ((VsCommands)cmd)
                {
                    case VsCommands.Copy:
                    case VsCommands.Paste:
                    case VsCommands.Cut:
                    case VsCommands.Rename:
                    case VsCommands.Exit:
                    case VsCommands.ProjectSettings:
                    case VsCommands.UnloadProject:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                        return VSConstants.S_OK;

                    case VsCommands.ViewForm:
                        if (this.HasDesigner)
                        {
                            result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                            return VSConstants.S_OK;
                        }
                        break;

                    case VsCommands.NewFolder:
                    case VsCommands.AddNewItem:
                    case VsCommands.AddExistingItem:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                        return VSConstants.S_OK;

                    case VsCommands.SetStartupProject:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                        return VSConstants.S_OK;
                }
            }
            else if (cmdGroup == VsMenus.guidStandardCommandSet2K)
            {

                switch ((VsCommands2K)cmd)
                {
                    case VsCommands2K.ADDREFERENCE:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.ENABLED;
                        return VSConstants.S_OK;

                    case VsCommands2K.EXCLUDEFROMPROJECT:
                        result |= QueryStatusResult.SUPPORTED | QueryStatusResult.INVISIBLE;
                        return VSConstants.S_OK;
                }
            }
            else if(cmdGroup == VSProjectConstants.FSharpSendProjectOutputToInteractiveCmd.Guid)
            {
                if (cmd == VSProjectConstants.FSharpSendProjectOutputToInteractiveCmd.ID)
                {
                    result |= QueryStatusResult.SUPPORTED;
                    if (options == null)
                    {
                        var currentConfigName = GetCurrentConfigurationName();
						myDebugLogger.LogDebug("QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result}): currentConfigName → {CurrentConfigName}", cmdGroup, cmd, pCmdText, result, currentConfigName);
                        if (currentConfigName != null)
                        {
                            GetProjectOptions(currentConfigName.Value);
                        }
                    }
                    if (options != null && File.Exists(options.OutputAssembly))
                    {
                        result |= QueryStatusResult.ENABLED;
                    }
                    return VSConstants.S_OK;
                }
            }
            else
            {
			myDebugLogger.LogDebug("<<< Exiting QueryStatusOnNode(cmdGroup={CmdGroup},cmd={Cmd},pCmdText={PCmdText},result={Result})", cmdGroup, cmd, pCmdText, result);
                return (int)OleConstants.OLECMDERR_E_UNKNOWNGROUP;
            }

            return base.QueryStatusOnNode(cmdGroup, cmd, pCmdText, ref result);
        }

        /// <summary>
        /// Handles command execution.
        /// </summary>
        /// <param name="cmdGroup">Unique identifier of the command group</param>
        /// <param name="cmd">The command to be executed.</param>
        /// <param name="nCmdexecopt">Values describe how the object should execute the command.</param>
        /// <param name="pvaIn">Pointer to a VARIANTARG structure containing input arguments. Can be NULL</param>
        /// <param name="pvaOut">VARIANTARG structure to receive command output. Can be NULL.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code.</returns>
        public override int ExecCommandOnNode(Guid cmdGroup, uint cmd, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
			myDebugLogger.LogDebug(">>> Entering ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
            if (cmdGroup == VsMenus.guidStandardCommandSet97)
            {
                switch ((VsCommands)cmd)
                {

                    case VsCommands.UnloadProject:
                        return this.UnloadProject();
                    case VsCommands.CleanSel:
                    case VsCommands.CleanCtx:
                        return this.CleanProject();
                }
            }
            else if (cmdGroup == VsMenus.guidStandardCommandSet2K)
            {
                switch ((VsCommands2K)cmd)
                {
                    case VsCommands2K.ADDREFERENCE:
                        return this.AddProjectReference();

                    case VsCommands2K.ADDWEBREFERENCE:
                    case VsCommands2K.ADDWEBREFERENCECTX:
                        return this.AddWebReference();
                }
            }
            else if (cmdGroup == VSProjectConstants.FSharpSendProjectOutputToInteractiveCmd.Guid)
            {
                if (cmd == VSProjectConstants.FSharpSendProjectOutputToInteractiveCmd.ID)
                {
                    if (options == null)
                    {
                        var currentConfigName = GetCurrentConfigurationName();
						myDebugLogger.LogDebug("ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut}): currentConfigName → {CurrentConfigName}", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut, currentConfigName);
                        if (currentConfigName != null)
                        {
                            GetProjectOptions(currentConfigName.Value);
                        }                        
                    }

                    if (options != null)
                    {
                        var path = options.OutputAssembly;
                        if (File.Exists(path))
                        {
                            SendReferencesToFSI(new[] { path });
                        }
                    }
                    return VSConstants.S_OK;
                }
            }

			myDebugLogger.LogDebug("<<< Exiting ExecCommandOnNode(cmdGroup={CmdGroup},cmd={Cmd},nCmdexecopt={NCmdexecopt},pvaIn={PvaIn},pvaOut={PvaOut})", cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
            return base.ExecCommandOnNode(cmdGroup, cmd, nCmdexecopt, pvaIn, pvaOut);
        }

        internal abstract void SendReferencesToFSI(string[] reference);

        /// <summary>
        /// Get the boolean value for the deletion of a project item
        /// </summary>
        /// <param name="deleteOperation">A flag that specifies the type of delete operation (delete from storage or remove from project)</param>
        /// <returns>true if item can be deleted from project</returns>
        public override bool CanDeleteItem(__VSDELETEITEMOPERATION deleteOperation)
        {
			myDebugLogger.LogDebug(">>> Entering CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
            if (deleteOperation == __VSDELETEITEMOPERATION.DELITEMOP_RemoveFromProject)
            {
			myDebugLogger.LogDebug("<<< Exiting CanDeleteItem(deleteOperation={DeleteOperation})", deleteOperation);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Returns a specific Document manager to handle opening and closing of the Project(Application) Designer if projectdesigner is supported.
        /// </summary>
        /// <returns>Document manager object</returns>
        internal override DocumentManager GetDocumentManager()
        {
			myDebugLogger.LogDebug(">>> Entering GetDocumentManager()");
            if (this.SupportsProjectDesigner)
            {
			myDebugLogger.LogDebug("<<< Exiting GetDocumentManager()");
                return new ProjectDesignerDocumentManager(this);
            }
            return null;
        }

        public void UpdateValueOfCanUseTargetFSharpCoreReferencePropertyIfNecessary(ReferenceNode node)
        {
			myDebugLogger.LogDebug(">>> Entering UpdateValueOfCanUseTargetFSharpCoreReferencePropertyIfNecessary(node={Node})", node);
            // property is already set, not need to make one more check
            if (CanUseTargetFSharpCoreReference)
                return;

            var element = node.ItemNode;
            if (AssemblyReferenceNode.IsFSharpCoreReference(node) && AssemblyReferenceNode.ContainsUsagesOfTargetFSharpCoreVersionProperty(node))
            {
                ProjectMgr.CanUseTargetFSharpCoreReference = true;
				myDebugLogger.LogDebug("UpdateValueOfCanUseTargetFSharpCoreReferencePropertyIfNecessary(node={Node}): ProjectMgr.CanUseTargetFSharpCoreReference → {Arg1}", node, ProjectMgr.CanUseTargetFSharpCoreReference);
            }
			myDebugLogger.LogDebug("<<< Exiting UpdateValueOfCanUseTargetFSharpCoreReferencePropertyIfNecessary(node={Node})", node);
        }

        /// <summary>
        /// Executes a wizard.
        /// </summary>
        /// <param name="parentNode">The node to which the wizard should add item(s).</param>
        /// <param name="itemName">The name of the file that the user typed in.</param>
        /// <param name="wizardToRun">The name of the wizard to run.</param>
        /// <param name="dlgOwner">The owner of the dialog box.</param>
        /// <returns>A VSADDRESULT enum value describing success or failure.</returns>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "dlg")]
        public virtual VSADDRESULT RunWizard(HierarchyNode parentNode, string itemName, string wizardToRun, IntPtr dlgOwner)
        {
			myDebugLogger.LogDebug(">>> Entering RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner})", parentNode, itemName, wizardToRun, dlgOwner);
            Debug.Assert(!String.IsNullOrEmpty(itemName), "The Add item dialog was passing in a null or empty item to be added to the hierarchy.");
            Debug.Assert(!String.IsNullOrEmpty(this.ProjectFolder), "The Project Folder is not specified for this project.");

            // We just validate for length, since we assume other validation has been performed by the dlgOwner.
            if (this.ProjectFolder.Length + itemName.Length + 1 > NativeMethods.MAX_PATH)
            {
                string errorMessage = String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.PathTooLong, CultureInfo.CurrentUICulture), itemName);
				myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): errorMessage → {ErrorMessage}", parentNode, itemName, wizardToRun, dlgOwner, errorMessage);
                if (!Utilities.IsInAutomationFunction(this.Site))
                {
                    string title = null;
                    OLEMSGICON icon = OLEMSGICON.OLEMSGICON_CRITICAL;
                    OLEMSGBUTTON buttons = OLEMSGBUTTON.OLEMSGBUTTON_OK;
                    OLEMSGDEFBUTTON defaultButton = OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST;
                    VsShellUtilities.ShowMessageBox(this.Site, title, errorMessage, icon, buttons, defaultButton);
                    return VSADDRESULT.ADDRESULT_Failure;
                }
                else
                {
					myDebugLogger.LogWarning("Throwing InvalidOperationException from RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner})", parentNode, itemName, wizardToRun, dlgOwner);
                    throw new InvalidOperationException(errorMessage);
                }
            }


            // Build up the ContextParams safearray
            //  [0] = Wizard type guid  (bstr)
            //  [1] = Project name  (bstr)
            //  [2] = ProjectItems collection (bstr)
            //  [3] = Local Directory (bstr)
            //  [4] = Filename the user typed (bstr)
            //  [5] = Product install Directory (bstr)
            //  [6] = Run silent (bool)

            object[] contextParams = new object[7];
            contextParams[0] = EnvDTE.Constants.vsWizardAddItem;
            contextParams[1] = this.Caption;
            object automationObject = parentNode.GetAutomationObject();
			myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): automationObject → {AutomationObject}", parentNode, itemName, wizardToRun, dlgOwner, automationObject);
            if (automationObject is EnvDTE.Project)
            {
                EnvDTE.Project project = (EnvDTE.Project)automationObject;
				myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): project → {Project}", parentNode, itemName, wizardToRun, dlgOwner, project);
                contextParams[2] = project.ProjectItems;
            }
            else
            {
                // This would normally be a folder unless it is an item with subitems
                ProjectItem item = (ProjectItem)automationObject;
				myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): item → {Item}", parentNode, itemName, wizardToRun, dlgOwner, item);
                contextParams[2] = item.ProjectItems;
            }

            contextParams[3] = this.ProjectFolder;

            contextParams[4] = itemName;

            object objInstallationDir = null;
            IVsShell shell = (IVsShell)this.GetService(typeof(IVsShell));
			myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): shell → {Shell}", parentNode, itemName, wizardToRun, dlgOwner, shell);
            ErrorHandler.ThrowOnFailure(shell.GetProperty((int)__VSSPROPID.VSSPROPID_InstallDirectory, out objInstallationDir));
            string installDir = (string)objInstallationDir;
			myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): installDir → {InstallDir}", parentNode, itemName, wizardToRun, dlgOwner, installDir);

            // append a '\' to the install dir to mimic what the shell does (though it doesn't add one to destination dir)
            if (!installDir.EndsWith("\\", StringComparison.Ordinal))
            {
                installDir += "\\";
            }

            contextParams[5] = installDir;

            contextParams[6] = true;

            IVsExtensibility3 ivsExtensibility = this.GetService(typeof(IVsExtensibility)) as IVsExtensibility3;
			myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): ivsExtensibility → {IvsExtensibility}", parentNode, itemName, wizardToRun, dlgOwner, ivsExtensibility);
            Debug.Assert(ivsExtensibility != null, "Failed to get IVsExtensibility3 service");
            if (ivsExtensibility == null)
            {
                return VSADDRESULT.ADDRESULT_Failure;
            }

            // Determine if we have the trust to run this wizard.
            IVsDetermineWizardTrust wizardTrust = this.GetService(typeof(SVsDetermineWizardTrust)) as IVsDetermineWizardTrust;
			myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): wizardTrust → {WizardTrust}", parentNode, itemName, wizardToRun, dlgOwner, wizardTrust);
            if (wizardTrust != null)
            {
                Guid guidProjectAdding = Guid.Empty;
                object guidProjectAddingAsObject = this.GetProperty((int)__VSHPROPID2.VSHPROPID_AddItemTemplatesGuid);
				myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): guidProjectAddingAsObject → {GuidProjectAddingAsObject}", parentNode, itemName, wizardToRun, dlgOwner, guidProjectAddingAsObject);
                wizardTrust.OnWizardInitiated(wizardToRun, ref guidProjectAdding);
            }

            int wizResultAsInt;
            try
            {
                Array contextParamsAsArray = contextParams;

                int result = ivsExtensibility.RunWizardFile(wizardToRun, dlgOwner, ref contextParamsAsArray, out wizResultAsInt);
				myDebugLogger.LogDebug("RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner}): result → {Result}", parentNode, itemName, wizardToRun, dlgOwner, result);

                if (!ErrorHandler.Succeeded(result) && result != VSConstants.OLE_E_PROMPTSAVECANCELLED)
                {
                    ErrorHandler.ThrowOnFailure(result);
                }
            }
            finally
            {
                if (wizardTrust != null)
                {
                    wizardTrust.OnWizardCompleted();
                }
            }

            EnvDTE.wizardResult wizardResult = (EnvDTE.wizardResult)wizResultAsInt;

            switch (wizardResult)
            {
                default:
                    return VSADDRESULT.ADDRESULT_Cancel;
                case wizardResult.wizardResultSuccess:
                    return VSADDRESULT.ADDRESULT_Success;
                case wizardResult.wizardResultFailure:
					myDebugLogger.LogDebug("<<< Exiting RunWizard(parentNode={ParentNode},itemName={ItemName},wizardToRun={WizardToRun},dlgOwner={DlgOwner})", parentNode, itemName, wizardToRun, dlgOwner);
                    return VSADDRESULT.ADDRESULT_Failure;
            }
        }

        /// <summary>
        /// Override this method if you want to modify the behavior of the Add Reference dialog
        /// By example you could change which pages are visible and which is visible by default.
        /// </summary>
        /// <returns></returns>
        public abstract int AddProjectReference();

        /// <summary>
        /// Returns the Compiler associated to the project 
        /// </summary>
        /// <returns>Null</returns>
        public virtual ICodeCompiler GetCompiler()
        {
		myDebugLogger.LogDebug(">>> Entering GetCompiler()");

			myDebugLogger.LogDebug("<<< Exiting GetCompiler()");
            return null;
        }

        /// <summary>
        /// Override this method if you have your own project specific
        /// subclass of ProjectOptions
        /// </summary>
        /// <returns>This method returns a new instance of the ProjectOptions base class.</returns>
        internal virtual ProjectOptions CreateProjectOptions(ConfigCanonicalName config)
        {
			myDebugLogger.LogDebug(">>> Entering CreateProjectOptions(config={Config})", config);
			myDebugLogger.LogDebug("<<< Exiting CreateProjectOptions(config={Config})", config);
            return new ProjectOptions(config);
        }

        /// <summary>
        /// Loads a project file. Called from the factory CreateProject to load the project.
        /// </summary>
        /// <param name="fileName">File name of the project that will be created. </param>
        /// <param name="location">Location where the project will be created.</param>
        /// <param name="name">If applicable, the name of the template to use when cloning a new project.</param>
        /// <param name="flags">Set of flag values taken from the VSCREATEPROJFLAGS enumeration.</param>
        /// <param name="iidProject">Identifier of the interface that the caller wants returned. </param>
        /// <param name="canceled">An out parameter specifying if the project creation was canceled</param>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "iid")]
        public virtual void Load(string fileName, string location, string name, uint flags, ref Guid iidProject, out int canceled)
        {
			myDebugLogger.LogDebug(">>> Entering Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject})", fileName, location, name, flags, iidProject);
            try
            {
                this.disableQueryEdit = true;
				myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): this.disableQueryEdit → {Arg5}", fileName, location, name, flags, iidProject, this.disableQueryEdit);

                // set up public members and icons
                canceled = 0;
				myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): canceled → {Canceled}", fileName, location, name, flags, iidProject, canceled);

                this.ProjectMgr = this;
				myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): this.ProjectMgr → {Arg5}", fileName, location, name, flags, iidProject, this.ProjectMgr);
                this.isNewProject = false;

				myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): this.isNewProject → {Arg5}", fileName, location, name, flags, iidProject, this.isNewProject);
                if ((flags & (uint)__VSCREATEPROJFLAGS.CPF_CLONEFILE) == (uint)__VSCREATEPROJFLAGS.CPF_CLONEFILE)
                {
                // we need to generate a new guid for the project
                    this.projectIdGuid = Guid.NewGuid();
					myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): projectIdGuid → {ProjectIdGuid}", fileName, location, name, flags, iidProject, projectIdGuid);
                }
                else
                {
                    this.SetProjectGuidFromProjectFile(false);
                }

                this.buildEngine = Utilities.InitializeMsBuildEngine(this.buildEngine);
				myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): buildEngine → {BuildEngine}", fileName, location, name, flags, iidProject, buildEngine);

                // based on the passed in flags, this either reloads/loads a project, or tries to create a new one
                // now we create a new project... we do that by loading the template and then saving under a new name
                // we also need to copy all the associated files with it.                    
                if ((flags & (uint)__VSCREATEPROJFLAGS.CPF_CLONEFILE) == (uint)__VSCREATEPROJFLAGS.CPF_CLONEFILE)
                {
                    Debug.Assert(!String.IsNullOrEmpty(fileName) && File.Exists(fileName), "Invalid filename passed to load the project. A valid filename is expected");

                    this.isNewProject = true;

                    // This should be a very fast operation if the build project is already initialized by the Factory.
                    SetBuildProject(Utilities.ReinitializeMsBuildProject(this.buildEngine, fileName, this.ProjectGlobalPropertiesThatAllProjectSystemsMustSet, this.buildProject));


                    // Compute the file name
                    // We try to solve two problems here. When input comes from a wizard in case of zipped based projects 
                    // the parameters are different.
                    // In that case the filename has the new filename in a temporary path.

                    // First get the extension from the template.
                    // Then get the filename from the name.
                    // Then create the new full path of the project.
                    string extension = Path.GetExtension(fileName);

                    string tempName = String.Empty;
					myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): tempName → {TempName}", fileName, location, name, flags, iidProject, tempName);

                    // We have to be sure that we are not going to loose data here. If the project name is a.b.c then for a project that was based on a zipped template(the wizard calls us) GetFileNameWithoutExtension will suppress "c".
                    // We are going to check if the parameter "name" is extension based and the extension is the same as the one from the "filename" parameter.
                    string tempExtension = Path.GetExtension(name);
                    if (!String.IsNullOrEmpty(tempExtension))
                    {
                        bool isSameExtension = (String.Compare(tempExtension, extension, StringComparison.OrdinalIgnoreCase) == 0);

                        if (isSameExtension)
                        {
                            tempName = Path.GetFileNameWithoutExtension(name);
                        }
                        // If the tempExtension is not the same as the extension that the project name comes from then assume that the project name is a dotted name.
                        else
                        {
                            tempName = Path.GetFileName(name);
                        }
                    }
                    else
                    {
                        tempName = Path.GetFileName(name);
                    }

                    Debug.Assert(!String.IsNullOrEmpty(tempName), "Could not compute project name");
                    string tempProjectFileName = tempName + extension;
                    this.filename = Path.Combine(location, tempProjectFileName);

                    // Initialize the common project properties.
                    this.InitializeProjectProperties();

                    ErrorHandler.ThrowOnFailure(this.Save(this.filename, 1, 0));

                    // now we do have the project file saved. we need to create embedded files.
                    foreach (var item in MSBuildProject.GetStaticAndVisibleItemsInOrder(this.buildProject))
                    {
                        // Ignore the item if it is a reference or folder
                        if (this.FilterItemTypeToBeAddedToHierarchy(MSBuildItem.GetItemType(item)))
                        {
                            continue;
                        }

                        string strRelFilePath = MSBuildItem.GetEvaluatedInclude(item);
                        string basePath = Path.GetDirectoryName(fileName);
                        string strPathToFile;
                        string newFileName;
                        // taking the base name from the project template + the relative pathname,
                        // and you get the filename
                        strPathToFile = Path.Combine(basePath, strRelFilePath);
                        // the new path should be the base dir of the new project (location) + the rel path of the file
						myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): strPathToFile → {StrPathToFile}", fileName, location, name, flags, iidProject, strPathToFile);
                        newFileName = Path.Combine(location, strRelFilePath);
                        // now the copy file
						myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): newFileName → {NewFileName}", fileName, location, name, flags, iidProject, newFileName);
                        AddFileFromTemplate(strPathToFile, newFileName);
                    }
                }
                else
                {
                    this.filename = fileName;
                }
				myDebugLogger.LogDebug("Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject}): this.filename → {Arg5}", fileName, location, name, flags, iidProject, this.filename);

                // now reload to fix up references
                this.Reload();
            }
            finally
            {
                this.disableQueryEdit = false;
            }
			myDebugLogger.LogDebug("<<< Exiting Load(fileName={FileName},location={Location},name={Name},flags={Flags},iidProject={IidProject})", fileName, location, name, flags, iidProject);
        }

        /// <summary>
        /// Called to add a file to the project from a template.
        /// Override to do it yourself if you want to customize the file
        /// </summary>
        /// <param name="source">Full path of template file</param>
        /// <param name="target">Full path of file once added to the project</param>
        public virtual void AddFileFromTemplate(string source, string target)
        {
			myDebugLogger.LogDebug(">>> Entering AddFileFromTemplate(source={Source},target={Target})", source, target);
            if (String.IsNullOrEmpty(source))
            {
				myDebugLogger.LogWarning("Throwing ArgumentNullException from AddFileFromTemplate(source={Source},target={Target})", source, target);
                throw new ArgumentNullException("source");
            }
            if (String.IsNullOrEmpty(target))
            {
                throw new ArgumentNullException("target");
            }

            try
            {
                string directory = Path.GetDirectoryName(target);
                if (!String.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                FileInfo fiOrg = new FileInfo(source);
				myDebugLogger.LogDebug("AddFileFromTemplate(source={Source},target={Target}): fiOrg → {FiOrg}", source, target, fiOrg);
                FileInfo fiNew = fiOrg.CopyTo(target, true);
				myDebugLogger.LogDebug("AddFileFromTemplate(source={Source},target={Target}): fiNew → {FiNew}", source, target, fiNew);

                fiNew.Attributes = FileAttributes.Normal; // remove any read only attributes.
				myDebugLogger.LogDebug("AddFileFromTemplate(source={Source},target={Target}): fiNew.Attributes → {Arg2}", source, target, fiNew.Attributes);
            }
            catch (IOException e)
            {
                Trace.WriteLine("Exception : " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                Trace.WriteLine("Exception : " + e.Message);
            }
            catch (ArgumentException e)
            {
                Trace.WriteLine("Exception : " + e.Message);
            }
            catch (NotSupportedException e)
            {
                Trace.WriteLine("Exception : " + e.Message);
            }
			myDebugLogger.LogDebug("<<< Exiting AddFileFromTemplate(source={Source},target={Target})", source, target);
        }

        /// <summary>
        /// Called when the project opens an editor window for the given file
        /// </summary>
        public virtual void OnOpenItem(string fullPathToSourceFile)
        {
		myDebugLogger.LogDebug(">>> Entering OnOpenItem(fullPathToSourceFile={FullPathToSourceFile})", fullPathToSourceFile);
		myDebugLogger.LogDebug("<<< Exiting OnOpenItem(fullPathToSourceFile={FullPathToSourceFile})", fullPathToSourceFile);
        }

        /// <summary>
        /// This is called from the main thread before the background build starts.
        ///  cleanBuild is not part of the vsopts, but passed down as the callpath is differently
        ///  PrepareBuild mainly creates directories and cleans house if cleanBuild is true
        /// </summary>
        /// <param name="config"></param>
        /// <param name="cleanBuild"></param>
        internal virtual void PrepareBuild(ConfigCanonicalName config, bool cleanBuild)
        {
			myDebugLogger.LogDebug(">>> Entering PrepareBuild(config={Config},cleanBuild={CleanBuild})", config, cleanBuild);
            if (this.buildIsPrepared && !cleanBuild) return;

            ProjectOptions options = this.GetProjectOptions(config);
			myDebugLogger.LogDebug("PrepareBuild(config={Config},cleanBuild={CleanBuild}): options → {Options}", config, cleanBuild, options);
            string outputPath = Path.GetDirectoryName(options.OutputAssembly);
			myDebugLogger.LogDebug("PrepareBuild(config={Config},cleanBuild={CleanBuild}): outputPath → {OutputPath}", config, cleanBuild, outputPath);

            if (cleanBuild && this.buildProject.Targets.ContainsKey(MsBuildTarget.Clean))
            {
                this.InvokeMsBuild(MsBuildTarget.Clean);
            }


            PackageUtilities.EnsureOutputPath(outputPath);
            if (!String.IsNullOrEmpty(options.XMLDocFileName))
            {
                PackageUtilities.EnsureOutputPath(Path.GetDirectoryName(options.XMLDocFileName));
            }

            this.buildIsPrepared = true;
			myDebugLogger.LogDebug("PrepareBuild(config={Config},cleanBuild={CleanBuild}): this.buildIsPrepared → {Arg2}", config, cleanBuild, this.buildIsPrepared);
			myDebugLogger.LogDebug("<<< Exiting PrepareBuild(config={Config},cleanBuild={CleanBuild})", config, cleanBuild);
        }

        // Helper for sharing common code between Build() and BuildAsync()
        private bool BuildPrelude(IVsOutputWindowPane output)
        {
			myDebugLogger.LogDebug(">>> Entering BuildPrelude(output={Output})", output);
            bool engineLogOnlyCritical = false;
            // If there is some output, then we can ask the build engine to log more than
			myDebugLogger.LogDebug("BuildPrelude(output={Output}): engineLogOnlyCritical → {EngineLogOnlyCritical}", output, engineLogOnlyCritical);
            // just the critical events.
            if (null != output)
            {
                engineLogOnlyCritical = BuildEngine.OnlyLogCriticalEvents;
                BuildEngine.OnlyLogCriticalEvents = false;
				myDebugLogger.LogDebug("BuildPrelude(output={Output}): BuildEngine.OnlyLogCriticalEvents → {Arg1}", output, BuildEngine.OnlyLogCriticalEvents);
            }
            this.SetOutputLogger(output);
			myDebugLogger.LogDebug("<<< Exiting BuildPrelude(output={Output})", output);
            return engineLogOnlyCritical;
        }
        // Helper for sharing common code between Build() and BuildAsync()
        private void BuildCoda(IVsOutputWindowPane output, bool engineLogOnlyCritical)
        {
			myDebugLogger.LogDebug(">>> Entering BuildCoda(output={Output},engineLogOnlyCritical={EngineLogOnlyCritical})", output, engineLogOnlyCritical);
            // Unless someone specifically request to use an output window pane, we should not output to it
            if (null != output)
            {
                this.SetOutputLogger(null);
                BuildEngine.OnlyLogCriticalEvents = engineLogOnlyCritical;
				myDebugLogger.LogDebug("BuildCoda(output={Output},engineLogOnlyCritical={EngineLogOnlyCritical}): BuildEngine.OnlyLogCriticalEvents → {Arg2}", output, engineLogOnlyCritical, BuildEngine.OnlyLogCriticalEvents);
            }
			myDebugLogger.LogDebug("<<< Exiting BuildCoda(output={Output},engineLogOnlyCritical={EngineLogOnlyCritical})", output, engineLogOnlyCritical);
        }
        internal virtual void Build(uint vsopts, ConfigCanonicalName configCanonicalName, IVsOutputWindowPane output, string target, MSBuildCoda coda)
        {
			myDebugLogger.LogDebug(">>> Entering Build(vsopts={Vsopts},configCanonicalName={ConfigCanonicalName},output={Output},target={Target},coda={Coda})", vsopts, configCanonicalName, output, target, coda);
            bool engineLogOnlyCritical = BuildPrelude(output);
            MSBuildCoda fullCoda = (res,instance) =>
                {
				myDebugLogger.LogDebug("Build(vsopts={Vsopts},configCanonicalName={ConfigCanonicalName},output={Output},target={Target},coda={Coda}): engineLogOnlyCritical → {EngineLogOnlyCritical}", vsopts, configCanonicalName, output, target, coda, engineLogOnlyCritical);
                    BuildCoda(output, engineLogOnlyCritical);
                    coda(res,instance);
                };
            try
            {
                this.SetBuildConfigurationProperties(configCanonicalName);
                ProjectInstance ignoreMeToo = null;
                this.DoMSBuildSubmission(BuildKind.ASYNC, target, ref ignoreMeToo, fullCoda);
            }
            catch (Exception)
            {
				myDebugLogger.LogError("Exception in Build(vsopts={Vsopts},configCanonicalName={ConfigCanonicalName},output={Output},target={Target},coda={Coda}): {Arg5}", vsopts, configCanonicalName, output, target, coda, Exception.Message);
                fullCoda(MSBuildResult.Failed, null);
			myDebugLogger.LogDebug("<<< Exiting Build(vsopts={Vsopts},configCanonicalName={ConfigCanonicalName},output={Output},target={Target},coda={Coda})", vsopts, configCanonicalName, output, target, coda);
                throw;
            }
        }
        /// <summary>
        /// Do the build by invoking msbuild
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "vsopts")]
        internal virtual BuildResult Build(ConfigCanonicalName configCanonicalName, IVsOutputWindowPane output, string target, IEnumerable<KeyValuePair<string, string>> extraProperties)
        {
			myDebugLogger.LogDebug(">>> Entering Build(configCanonicalName={ConfigCanonicalName},output={Output},target={Target},extraProperties={ExtraProperties})", configCanonicalName, output, target, extraProperties);
            bool engineLogOnlyCritical = BuildPrelude(output);
            BuildResult result = BuildResult.FAILED;
			myDebugLogger.LogDebug("Build(configCanonicalName={ConfigCanonicalName},output={Output},target={Target},extraProperties={ExtraProperties}): result → {Result}", configCanonicalName, output, target, extraProperties, result);
			myDebugLogger.LogDebug("Build(configCanonicalName={ConfigCanonicalName},output={Output},target={Target},extraProperties={ExtraProperties}): engineLogOnlyCritical → {EngineLogOnlyCritical}", configCanonicalName, output, target, extraProperties, engineLogOnlyCritical);

            try
            {
                this.SetBuildConfigurationProperties(configCanonicalName);
                result = this.InvokeMsBuild(target, extraProperties);
            }
            finally
            {
                BuildCoda(output, engineLogOnlyCritical);
            }

			myDebugLogger.LogDebug("<<< Exiting Build(configCanonicalName={ConfigCanonicalName},output={Output},target={Target},extraProperties={ExtraProperties})", configCanonicalName, output, target, extraProperties);
			myDebugLogger.LogDebug(">>> Entering Build(target={Target})", target);
			myDebugLogger.LogDebug("<<< Exiting Build(target={Target})", target);
            return result;
        }

        public string GetBuildMacroValue(string propertyName)
        {
			myDebugLogger.LogDebug(">>> Entering GetBuildMacroValue(propertyName={PropertyName})", propertyName);
            // This is performance optimization; only these two of build macro values require a build to get right
            if (ProjectFileConstants.TargetDir.Equals(propertyName, StringComparison.OrdinalIgnoreCase) ||
                ProjectFileConstants.TargetPath.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                this.SetCurrentConfiguration();
                this.UpdateMSBuildState();
                var result = this.InvokeMsBuild(ProjectFileConstants.AllProjectOutputGroups);
				myDebugLogger.LogDebug("GetBuildMacroValue(propertyName={PropertyName}): result → {Result}", propertyName, result);
                if (result.ProjectInstance != null) return result.ProjectInstance.GetPropertyValue(propertyName);
            };
			myDebugLogger.LogDebug("<<< Exiting GetBuildMacroValue(propertyName={PropertyName})", propertyName);
            return this.GetProjectProperty(propertyName, true);
        }

        /// <summary>
        /// Return the value of a project property
        /// </summary>
        /// <param name="propertyName">Name of the property to get</param>
        /// <param name="resetCache">True to avoid using the cache</param>
        /// <returns>null if property does not exist, otherwise value of the property</returns>
        public virtual string GetProjectProperty(string propertyName, bool resetCache)
        {
			myDebugLogger.LogDebug(">>> Entering GetProjectProperty(propertyName={PropertyName},resetCache={ResetCache})", propertyName, resetCache);
            Microsoft.Build.Evaluation.ProjectProperty property = GetMsBuildProperty(propertyName, resetCache);
            if (property == null)
                return null;

            return property.EvaluatedValue;
        }

        /// <summary>
        /// Return the value of a project property, unevaluated
        /// </summary>
        /// <param name="propertyName">Name of the property to get</param>
        /// <param name="resetCache">True to avoid using the cache</param>
        /// <returns>null if property does not exist, otherwise value of the property</returns>
        public virtual string GetUnevaluatedProjectProperty(string propertyName, bool resetCache)
        {
			myDebugLogger.LogDebug(">>> Entering GetUnevaluatedProjectProperty(propertyName={PropertyName},resetCache={ResetCache})", propertyName, resetCache);
            var property = GetMsBuildProperty(propertyName, resetCache);
            if (property == null)
                return null;

            return property.UnevaluatedValue;
        }

        /// <summary>
        /// Set value of project property
        /// </summary>
        /// <param name="propertyName">Name of property</param>
        /// <param name="propertyValue">Value of property</param>
        public virtual void SetProjectProperty(string propertyName, string propertyValue)
        {
			myDebugLogger.LogDebug(">>> Entering SetProjectProperty(propertyName={PropertyName},propertyValue={PropertyValue})", propertyName, propertyValue);
            if (propertyName == null)
				myDebugLogger.LogWarning("Throwing ArgumentNullException from SetProjectProperty(propertyName={PropertyName},propertyValue={PropertyValue})", propertyName, propertyValue);
                throw new ArgumentNullException("propertyName", "Cannot set a null project property");

            string oldValue = GetProjectProperty(propertyName, true);
            if (propertyValue == null)
            {
                // if property already null, do nothing
                if (oldValue == null)
                    return;
                // otherwise, set it to empty
                propertyValue = String.Empty;
            }

            // Only do the work if this is different to what we had before
            if (String.Compare(oldValue, propertyValue, StringComparison.Ordinal) != 0)
            {
                // Check out the project file.
                if (!this.ProjectMgr.QueryEditProjectFile(false))
                {
					myDebugLogger.LogWarning("Throwing GetExceptionForHR from SetProjectProperty(propertyName={PropertyName},propertyValue={PropertyValue})", propertyName, propertyValue);
                    throw Marshal.GetExceptionForHR(VSConstants.OLE_E_PROMPTSAVECANCELLED);
                }

                this.buildProject.SetProperty(propertyName, propertyValue);  

                // property cache will need to be updated
                //this.projectInstance = null;
                try
                {
                    this.SetProjectFileDirty(true);
                    RaiseProjectPropertyChanged(propertyName, oldValue, propertyValue);
                }
                catch (Microsoft.Build.Exceptions.InvalidProjectFileException)
                {
					myDebugLogger.LogError("Exception in SetProjectProperty(propertyName={PropertyName},propertyValue={PropertyValue}): {Arg2}", propertyName, propertyValue, InvalidProjectFileException.Message);
                    // they set some illegal value, such as '<'
                    // we must set things back to the old value to avoid getting caught in an infinite loop of exceptions
                    this.buildProject.SetProperty(propertyName, oldValue);
                    throw;
                }
            }
			myDebugLogger.LogDebug("<<< Exiting SetProjectProperty(propertyName={PropertyName},propertyValue={PropertyValue})", propertyName, propertyValue);
            return;
        }

        /// <summary>
        /// Utility routine to set or create build event properties.  Both must be 
        /// created at the end of the project file.
        /// </summary>
        /// <param name="propertyName"></param>
        /// <param name="propertyValue"></param>
        public virtual void SetOrCreateBuildEventProperty(string propertyName, string propertyValue)
        {
			myDebugLogger.LogDebug(">>> Entering SetOrCreateBuildEventProperty(propertyName={PropertyName},propertyValue={PropertyValue})", propertyName, propertyValue);
            if (string.IsNullOrEmpty(propertyName) == false)
            {
                string varXml = this.GetProjectProperty(propertyName, true);
                if (string.IsNullOrEmpty(varXml))
                {
                    Microsoft.Build.Construction.ProjectPropertyGroupElement newGroup = this.ProjectMgr.BuildProject.Xml.CreatePropertyGroupElement();
					myDebugLogger.LogDebug("SetOrCreateBuildEventProperty(propertyName={PropertyName},propertyValue={PropertyValue}): newGroup → {NewGroup}", propertyName, propertyValue, newGroup);
                    this.ProjectMgr.BuildProject.Xml.AppendChild(newGroup);  // must go last, see e.g. dev10 bug 757461
                    newGroup.AddProperty(propertyName, string.Empty);
                }

                this.SetProjectProperty(propertyName, propertyValue);
                SetProjectFileDirty(true);
            }
			myDebugLogger.LogDebug("<<< Exiting SetOrCreateBuildEventProperty(propertyName={PropertyName},propertyValue={PropertyValue})", propertyName, propertyValue);
        }

        /// <remarks>Support hex format (like 0xFF)</remarks>
        /// <exception cref="T:System.Exception">
        /// Raise if invalid format
        /// The inner exception contains the real exception, of type FormatException, StackOverflowException
        /// </exception>
        public static long? ParsePropertyValueToInt64(string s)
        {
			myDebugLogger.LogDebug(">>> Entering ParsePropertyValueToInt64(s={S})", s);
            if (string.IsNullOrWhiteSpace(s))
                return null;

            var converter = new System.ComponentModel.Int64Converter();
			myDebugLogger.LogDebug("ParsePropertyValueToInt64(s={S}): converter → {Converter}", s, converter);
            var result = converter.ConvertFromInvariantString(s);
			myDebugLogger.LogDebug("ParsePropertyValueToInt64(s={S}): result → {Result}", s, result);
            if (result == null)
                return null;

            return (long) result;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Globalization", "CA1308:NormalizeStringsToUppercase")]
        internal virtual ProjectOptions GetProjectOptions(ConfigCanonicalName configCanonicalName)
        {
			myDebugLogger.LogDebug(">>> Entering GetProjectOptions(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
            if (this.options != null && this.options.ConfigCanonicalName == configCanonicalName)
                return this.options;

            ProjectOptions options = this.options = CreateProjectOptions(configCanonicalName);

			myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options → {Options}", configCanonicalName, options);
			myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.GenerateExecutable → {Arg1}", configCanonicalName, options.GenerateExecutable);
            options.GenerateExecutable = true;

            this.SetConfiguration(configCanonicalName);

            string outputPath = this.GetOutputPath();
			myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): outputPath → {OutputPath}", configCanonicalName, outputPath);
            if (!String.IsNullOrEmpty(outputPath))
            {
                // absolutize relative to project folder location
                outputPath = Path.Combine(this.ProjectFolder, outputPath);
            }

            // Set some default values
            options.OutputAssembly = outputPath + this.Caption + ".exe";
			myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.OutputAssembly → {Arg1}", configCanonicalName, options.OutputAssembly);
			myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.ModuleKind → {Arg1}", configCanonicalName, options.ModuleKind);
            options.ModuleKind = ModuleKindFlags.ConsoleApplication;

            options.RootNamespace = GetProjectProperty(ProjectFileConstants.RootNamespace, false);
            options.OutputAssembly = outputPath + this.GetAssemblyName(configCanonicalName);

            string outputtype = GetProjectProperty(ProjectFileConstants.OutputType, false);
			myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): outputtype → {Outputtype}", configCanonicalName, outputtype);
            if (!string.IsNullOrEmpty(outputtype))
            {
                outputtype = outputtype.ToLower(CultureInfo.InvariantCulture);
            }

            if (outputtype == "library")
            {
                options.ModuleKind = ModuleKindFlags.DynamicallyLinkedLibrary;
                options.GenerateExecutable = false; // DLL's have no entry point.
            }
            else if (outputtype == "winexe")
                options.ModuleKind = ModuleKindFlags.WindowsApplication;
            else
                options.ModuleKind = ModuleKindFlags.ConsoleApplication;

            options.Win32Icon = GetProjectProperty("ApplicationIcon", false);
            options.MainClass = GetProjectProperty("StartupObject", false);

            string targetPlatform = GetProjectProperty("TargetPlatform", false);

            if (targetPlatform != null && targetPlatform.Length > 0)
            {
                try
                {
                    options.TargetPlatform = (PlatformType)Enum.Parse(typeof(PlatformType), targetPlatform);
                }
                catch (ArgumentException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                options.TargetPlatformLocation = GetProjectProperty("TargetPlatformLocation", false);
                this.SetTargetPlatform(options);
            }

            //    other settings from CSharp we may want to adopt at some point...
            //    AssemblyKeyContainerName = ""  //This is the key file used to sign the interop assembly generated when importing a com object via add reference
            //    AssemblyOriginatorKeyFile = ""
            //    DelaySign = "false"
            //    DefaultClientScript = "JScript"
            //    DefaultHTMLPageLayout = "Grid"
            //    DefaultTargetSchema = "IE50"
            //    PreBuildEvent = ""
            //    PostBuildEvent = ""
            //    RunPostBuildEvent = "OnBuildSuccess"

            // transfer all config build options...
            if (GetBoolAttr("AllowUnsafeBlocks"))
            {
                options.AllowUnsafeCode = true;
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.AllowUnsafeCode → {Arg1}", configCanonicalName, options.AllowUnsafeCode);
            }

            string baseAddressPropertyString = GetProjectProperty("BaseAddress", false);
            try
            {
                var result = ParsePropertyValueToInt64(baseAddressPropertyString);
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): result → {Result}", configCanonicalName, result);
                if (result.HasValue)
                    options.BaseAddress = result.Value;
					myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.BaseAddress → {Arg1}", configCanonicalName, options.BaseAddress);
            }
            catch (Exception e)
            {
                Trace.WriteLine(string.Format("Exception parsing property {0}='{1}': {2}", "BaseAddress", baseAddressPropertyString, e.Message));
            }

            if (GetBoolAttr("CheckForOverflowUnderflow"))
            {
                options.CheckedArithmetic = true;
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.CheckedArithmetic → {Arg1}", configCanonicalName, options.CheckedArithmetic);
            }

            if (GetProjectProperty("DefineConstants", false) != null)
            {
                options.DefinedPreProcessorSymbols = new StringCollection();
                foreach (string s in GetProjectProperty("DefineConstants", false).Replace(" \t\r\n", "").Split(';'))
                {
                    options.DefinedPreProcessorSymbols.Add(s);
					myDebugLogger.LogDebug(">>> Entering GetProjectProperty(propertyName={PropertyName})", propertyName);
                }
            }

            string docFile = GetProjectProperty("DocumentationFile", false);
            if (!String.IsNullOrEmpty(docFile))
            {
                options.XMLDocFileName = Path.Combine(this.ProjectFolder, docFile);
            }

            if (GetBoolAttr("DebugSymbols"))
            {
                options.IncludeDebugInformation = true;
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.IncludeDebugInformation → {Arg1}", configCanonicalName, options.IncludeDebugInformation);
            }

            if (GetProjectProperty("FileAlignment", false) != null)
            {
                try
                {
                    options.FileAlignment = Int32.Parse(GetProjectProperty("FileAlignment", false), CultureInfo.InvariantCulture);
                }
                catch (ArgumentNullException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                catch (ArgumentException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                catch (FormatException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                catch (OverflowException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
            }

            if (GetBoolAttr("IncrementalBuild"))
            {
                options.IncrementalCompile = true;
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.IncrementalCompile → {Arg1}", configCanonicalName, options.IncrementalCompile);
            }

            if (GetBoolAttr("Optimize"))
            {
                options.Optimize = true;
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.Optimize → {Arg1}", configCanonicalName, options.Optimize);
            }

            if (GetBoolAttr("RegisterForComInterop"))
            {
            }

            if (GetBoolAttr("RemoveIntegerChecks"))
            {
            }

            if (GetBoolAttr("TreatWarningsAsErrors"))
            {
                options.TreatWarningsAsErrors = true;
				myDebugLogger.LogDebug("GetProjectOptions(configCanonicalName={ConfigCanonicalName}): options.TreatWarningsAsErrors → {Arg1}", configCanonicalName, options.TreatWarningsAsErrors);
            }

            if (GetProjectProperty("WarningLevel", false) != null)
            {
                try
                {
                    options.WarningLevel = Int32.Parse(GetProjectProperty("WarningLevel", false), CultureInfo.InvariantCulture);
                }
                catch (ArgumentNullException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                catch (ArgumentException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                catch (FormatException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
                catch (OverflowException e)
                {
                    Trace.WriteLine("Exception : " + e.Message);
                }
            }

			myDebugLogger.LogDebug("<<< Exiting GetProjectOptions(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
            return options;
        }

        internal virtual void SetTargetPlatform(ProjectOptions options)
        {
		myDebugLogger.LogDebug(">>> Entering SetTargetPlatform(options={Options})", options);
		myDebugLogger.LogDebug("<<< Exiting SetTargetPlatform(options={Options})", options);
        }

        /// <summary>
        /// Get the assembly name for a give configuration
        /// </summary>
        /// <param name="config">the matching configuration in the msbuild file</param>
        /// <returns>assembly name</returns>
        internal virtual string GetAssemblyName(ConfigCanonicalName config)
        {
			myDebugLogger.LogDebug(">>> Entering GetAssemblyName(config={Config})", config);
            this.SetConfiguration(config);
			myDebugLogger.LogDebug("<<< Exiting GetAssemblyName(config={Config})", config);
			myDebugLogger.LogDebug("<<< Exiting GetAssemblyName()");
            return GetAssemblyName();
        }

        /// <summary>
        /// Create a file node based on an msbuild item.
        /// </summary>
        /// <param name="item">msbuild item</param>
        /// <returns>FileNode added</returns>
        internal virtual LinkedFileNode CreateFileNode(ProjectElement item, uint? newItemId = null)
        {
			myDebugLogger.LogDebug(">>> Entering CreateFileNode(item={Item},newItemId={NewItemId})", item, newItemId);
            return new LinkedFileNode(this, item, newItemId);
        }

        /// <summary>
        /// Create a file node based on a string.
        /// </summary>
        /// <param name="file">filename of the new filenode</param>
        /// <returns>File node added</returns>
        internal virtual LinkedFileNode CreateFileNode(string file, uint? newItemId = null)
        {
            ProjectElement item = this.AddFileToMsBuild(file);
            return this.CreateFileNode(item, newItemId);
        }

        /// <summary>
        /// Return an absolute path that is normalized (e.g. no ".." portions)
        /// </summary>
        /// <param name="includePath">Original path.  Can be relative (in which case relative to ProjectFolder) or absolute.</param>
        /// <returns></returns>
        public string NormalizePath(string includePath)
        {
			myDebugLogger.LogDebug(">>> Entering NormalizePath(includePath={IncludePath})", includePath);
            if (!Path.IsPathRooted(includePath))
            {
                includePath = Path.Combine(this.ProjectFolder, includePath);
				myDebugLogger.LogDebug("NormalizePath(includePath={IncludePath}): includePath → {IncludePath1}", includePath, includePath);
            }
            // now path is absolute

            Uri u = new Uri(includePath);  // normalize away the ".." parts
			myDebugLogger.LogDebug("NormalizePath(includePath={IncludePath}): u → {U}", includePath, u);
            includePath = u.LocalPath;
            // now path is normalized

			myDebugLogger.LogDebug("<<< Exiting NormalizePath(includePath={IncludePath})", includePath);
            return includePath;
        }

        public bool IsContainedWithinProjectDirectory(string includePath)
        {
			myDebugLogger.LogDebug(">>> Entering IsContainedWithinProjectDirectory(includePath={IncludePath})", includePath);
            includePath = NormalizePath(includePath);
			myDebugLogger.LogDebug("IsContainedWithinProjectDirectory(includePath={IncludePath}): includePath → {IncludePath1}", includePath, includePath);
			myDebugLogger.LogDebug("<<< Exiting IsContainedWithinProjectDirectory(includePath={IncludePath})", includePath);
            return String.Compare(this.ProjectFolder, 0, includePath, 0, this.ProjectFolder.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        /// <summary>
        /// Walks the subpaths of a project relative path and checks if the folder nodes hierarchy is already there, if not creates it.
        /// </summary>
        /// <param name="path">Path of the folder, can be relative to project or absolute</param>
        public virtual HierarchyNode CreateFolderNodes(string path)
        {
			myDebugLogger.LogDebug(">>> Entering CreateFolderNodes(path={Path})", path);
            if (String.IsNullOrEmpty(path))
            {
				myDebugLogger.LogWarning("Throwing ArgumentNullException from CreateFolderNodes(path={Path})", path);
                throw new ArgumentNullException("path");
            }

            if (Path.IsPathRooted(path))
            {
                // Ensure we are using a relative path
                if (String.Compare(this.ProjectFolder, 0, path, 0, this.ProjectFolder.Length, StringComparison.OrdinalIgnoreCase) != 0)
                    // TODO you get here if you have
                    //     <Folder Include="D:\Depot\staging\users\<{username}\Application19\Library1\" />
                    // and the folder is not 'under the project' - need a better error message here, as displays in VS dialog and project does not open
					myDebugLogger.LogWarning("Throwing ArgumentException from CreateFolderNodes(path={Path})", path);
                    throw new ArgumentException();

                path = path.Substring(this.ProjectFolder.Length);
				myDebugLogger.LogDebug("CreateFolderNodes(path={Path}): path → {Path1}", path, path);
            }

            string[] parts;
            HierarchyNode curParent;

            parts = path.Split(Path.DirectorySeparatorChar);
            path = String.Empty;
            curParent = this;

			myDebugLogger.LogDebug("CreateFolderNodes(path={Path}): parts → {Parts}", path, parts);
			myDebugLogger.LogDebug("CreateFolderNodes(path={Path}): curParent → {CurParent}", path, curParent);
            // now we have an array of subparts....
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length > 0)
                {
                    path += parts[i] + "\\";
                    curParent = VerifySubFolderExists(path, curParent);
                }
            }
			myDebugLogger.LogDebug("<<< Exiting CreateFolderNodes(path={Path})", path);
            return curParent;
        }

        /// <summary>
        /// Defines if Node has Designer. By default we do not support designers for nodes
        /// </summary>
        /// <param name="itemPath">Path to item to query for designer support</param>
        /// <returns>true if node has designer</returns>
        public virtual bool NodeHasDesigner(string itemPath)
        {
			myDebugLogger.LogDebug(">>> Entering NodeHasDesigner(itemPath={ItemPath})", itemPath);
			myDebugLogger.LogDebug("<<< Exiting NodeHasDesigner(itemPath={ItemPath})", itemPath);
            return false;
        }

        /// <summary>
		/// List of Guids of the config independent property pages. It is called by the GetProperty for VSHPROPID_PropertyPagesCLSIDList property.
		/// </summary>
		/// <returns></returns>
		public virtual Guid[] GetConfigurationIndependentPropertyPages()
		{
			myDebugLogger.LogDebug(">>> Entering GetConfigurationIndependentPropertyPages()");
			myDebugLogger.LogDebug("<<< Exiting GetConfigurationIndependentPropertyPages()");
			return new Guid[] { Guid.Empty };
		}

        /// <summary>
        /// Returns a list of Guids of the configuration dependent property pages. It is called by the GetProperty for VSHPROPID_CfgPropertyPagesCLSIDList property.
        /// </summary>
        /// <returns></returns>
        public virtual Guid[] GetConfigurationDependentPropertyPages()
        {
			myDebugLogger.LogDebug(">>> Entering GetConfigurationDependentPropertyPages()");
			myDebugLogger.LogDebug("<<< Exiting GetConfigurationDependentPropertyPages()");
            return new Guid[0];
        }

        /// <summary>
        /// An ordered list of guids of the prefered property pages. See <see cref="__VSHPROPID.VSHPROPID_PriorityPropertyPagesCLSIDList"/>
        /// </summary>
        /// <returns>An array of guids.</returns>
        public virtual Guid[] GetPriorityProjectDesignerPages()
        {
			myDebugLogger.LogDebug(">>> Entering GetPriorityProjectDesignerPages()");
			myDebugLogger.LogDebug("<<< Exiting GetPriorityProjectDesignerPages()");
            return new Guid[] { Guid.Empty };
        }

        /// <summary>
        /// Takes a path and verifies that we have a node with that name.
        /// It is meant to be a helper method for CreateFolderNodes().
        /// For some scenario it may be useful to override.
        /// </summary>
        /// <param name="path">full path to the subfolder we want to verify.</param>
        /// <param name="parent">the parent node where to add the subfolder if it does not exist.</param>
        /// <returns>the foldernode corresponding to the path.</returns>
        [SuppressMessage("Microsoft.Naming", "CA1702:CompoundWordsShouldBeCasedCorrectly", MessageId = "SubFolder")]
        public virtual FolderNode VerifySubFolderExists(string path, HierarchyNode parent)
        {
			myDebugLogger.LogDebug(">>> Entering VerifySubFolderExists(path={Path},parent={Parent})", path, parent);
            FolderNode folderNode = null;
            uint uiItemId;
			myDebugLogger.LogDebug("VerifySubFolderExists(path={Path},parent={Parent}): folderNode → {FolderNode}", path, parent, folderNode);
            Url url = new Url(this.BaseURI, path);
			myDebugLogger.LogDebug("VerifySubFolderExists(path={Path},parent={Parent}): url → {Url}", path, parent, url);
            string strFullPath = url.AbsoluteUrl;
            var hr = this.ParseCanonicalName(strFullPath, out uiItemId);
			myDebugLogger.LogDebug("VerifySubFolderExists(path={Path},parent={Parent}): hr → {Hr}", path, parent, hr);
            if (ErrorHandler.Succeeded(hr))
            {
                Debug.Assert(this.NodeFromItemId(uiItemId) is FolderNode, "Not a FolderNode");
                folderNode = (FolderNode)this.NodeFromItemId(uiItemId);
            }

            if (folderNode == null)
            {
                // folder does not exist yet...
                // We could be in the process of loading so see if msbuild knows about it
                ProjectElement item = null;
				myDebugLogger.LogDebug("VerifySubFolderExists(path={Path},parent={Parent}): item → {Item}", path, parent, item);
                foreach (Microsoft.Build.Evaluation.ProjectItem folder in MSBuildProject.GetItems(buildProject, ProjectFileConstants.Folder))
                {
                    if (String.Compare(MSBuildItem.GetEvaluatedInclude(folder).TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        item = new ProjectElement(this, folder, false);
                        break;
                    }
                }
                // If MSBuild did not know about it, create a virtual one
                if (item == null)
                    item = new ProjectElement(this, null, true);
                folderNode = this.CreateFolderNode(path, item);
                parent.AddChild(folderNode);
            }

			myDebugLogger.LogDebug("<<< Exiting VerifySubFolderExists(path={Path},parent={Parent})", path, parent);
            return folderNode;
        }

        /// <summary>
        /// To support virtual folders, override this method to return your own folder nodes
        /// </summary>
        /// <param name="path">Path to store for this folder</param>
        /// <param name="element">Element corresponding to the folder</param>
        /// <returns>A FolderNode that can then be added to the hierarchy</returns>
        internal virtual FolderNode CreateFolderNode(string path, ProjectElement element)
        {
			myDebugLogger.LogDebug(">>> Entering CreateFolderNode(path={Path},element={Element})", path, element);
            FolderNode folderNode = new FolderNode(this, path, element);
			myDebugLogger.LogDebug("CreateFolderNode(path={Path},element={Element}): folderNode → {FolderNode}", path, element, folderNode);
			myDebugLogger.LogDebug("<<< Exiting CreateFolderNode(path={Path},element={Element})", path, element);
			myDebugLogger.LogDebug("<<< Exiting CreateFolderNode(path={Path})", path);
            return folderNode;
        }

        /// <summary>
        /// Gets the list of selected HierarchyNode objects
        /// </summary>
        /// <returns>A list of HierarchyNode objects</returns>
        public virtual IList<HierarchyNode> GetSelectedNodes()
        {
			myDebugLogger.LogDebug(">>> Entering GetSelectedNodes()");
            // Retrieve shell interface in order to get current selection
            IVsMonitorSelection monitorSelection = this.GetService(typeof(IVsMonitorSelection)) as IVsMonitorSelection;
			myDebugLogger.LogDebug("GetSelectedNodes(): monitorSelection → {MonitorSelection}", monitorSelection);
            Debug.Assert(monitorSelection != null, "Could not get the IVsMonitorSelection object from the services exposed by this project");
            if (monitorSelection == null)
            {
				myDebugLogger.LogWarning("Throwing InvalidOperationException from GetSelectedNodes()");
                throw new InvalidOperationException();
            }

            List<HierarchyNode> selectedNodes = new List<HierarchyNode>();
			myDebugLogger.LogDebug("GetSelectedNodes(): selectedNodes → {SelectedNodes}", selectedNodes);
            IntPtr hierarchyPtr = IntPtr.Zero;
            IntPtr selectionContainer = IntPtr.Zero;
            try
            {
                // Get the current project hierarchy, project item, and selection container for the current selection
                // If the selection spans multiple hierarchies, hierarchyPtr is Zero
                uint itemid;
                IVsMultiItemSelect multiItemSelect = null;
                ErrorHandler.ThrowOnFailure(monitorSelection.GetCurrentSelection(out hierarchyPtr, out itemid, out multiItemSelect, out selectionContainer));

                // We only care if there are one or more nodes selected in the tree
                if (itemid != VSConstants.VSITEMID_NIL && hierarchyPtr != IntPtr.Zero)
                {
                    IVsHierarchy hierarchy = Marshal.GetObjectForIUnknown(hierarchyPtr) as IVsHierarchy;
					myDebugLogger.LogDebug("GetSelectedNodes(): hierarchy → {Hierarchy}", hierarchy);

                    if (itemid != VSConstants.VSITEMID_SELECTION)
                    {
                        // This is a single selection. Compare hierarchy with our hierarchy and get node from itemid
                        if (Utilities.IsSameComObject(this, hierarchy))
                        {
                            HierarchyNode node = this.NodeFromItemId(itemid);
							myDebugLogger.LogDebug("GetSelectedNodes(): node → {Node}", node);
                            if (node != null)
                            {
                                selectedNodes.Add(node);
                            }
                        }
                    }
                    else if (multiItemSelect != null)
                    {
                        // This is a multiple item selection.

                        //Get number of items selected and also determine if the items are located in more than one hierarchy
                        uint numberOfSelectedItems;
                        int isSingleHierarchyInt;
                        ErrorHandler.ThrowOnFailure(multiItemSelect.GetSelectionInfo(out numberOfSelectedItems, out isSingleHierarchyInt));
                        bool isSingleHierarchy = (isSingleHierarchyInt != 0);

                        // Now loop all selected items and add to the list only those that are selected within this hierarchy
                        if (!isSingleHierarchy || (isSingleHierarchy && Utilities.IsSameComObject(this, hierarchy)))
                        {
                            Debug.Assert(numberOfSelectedItems > 0, "Bad number of selected items");
                            VSITEMSELECTION[] vsItemSelections = new VSITEMSELECTION[numberOfSelectedItems];
                            uint flags = (isSingleHierarchy) ? (uint)__VSGSIFLAGS.GSI_fOmitHierPtrs : 0;
							myDebugLogger.LogDebug("GetSelectedNodes(): flags → {Flags}", flags);
                            ErrorHandler.ThrowOnFailure(multiItemSelect.GetSelectedItems(flags, numberOfSelectedItems, vsItemSelections));
                            foreach (VSITEMSELECTION vsItemSelection in vsItemSelections)
                            {
                                if (isSingleHierarchy || Utilities.IsSameComObject(this, vsItemSelection.pHier))
                                {
                                    HierarchyNode node = this.NodeFromItemId(vsItemSelection.itemid);
                                    if (node != null)
                                    {
                                        selectedNodes.Add(node);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                if (hierarchyPtr != IntPtr.Zero)
                {
                    Marshal.Release(hierarchyPtr);
                }
                if (selectionContainer != IntPtr.Zero)
                {
                    Marshal.Release(selectionContainer);
                }
            }

			myDebugLogger.LogDebug("<<< Exiting GetSelectedNodes()");
            return selectedNodes;
        }

        /// <summary>
        /// Recursively walks the hierarchy nodes and redraws the state icons
        /// </summary>
        public override void UpdateSccStateIcons()
        {
			myDebugLogger.LogDebug(">>> Entering UpdateSccStateIcons()");
            if (this.FirstChild == null)
            {
                return;
            }

            for (HierarchyNode n = this.FirstChild; n != null; n = n.NextSibling)
            {
                n.UpdateSccStateIcons();
            }
			myDebugLogger.LogDebug("<<< Exiting UpdateSccStateIcons()");
        }


        /// <summary>
        /// Handles the shows all objects command.
        /// </summary>
        /// <returns></returns>
        public virtual int ShowAllFiles()
        {
			myDebugLogger.LogDebug(">>> Entering ShowAllFiles()");
			myDebugLogger.LogDebug("<<< Exiting ShowAllFiles()");
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>
        /// Handles the Add web reference command.
        /// </summary>
        /// <returns></returns>
        public virtual int AddWebReference()
        {
			myDebugLogger.LogDebug(">>> Entering AddWebReference()");
			myDebugLogger.LogDebug("<<< Exiting AddWebReference()");
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>
        /// Unloads the project.
        /// </summary>
        /// <returns></returns>
        public virtual int UnloadProject()
        {
			myDebugLogger.LogDebug(">>> Entering UnloadProject()");
			myDebugLogger.LogDebug("<<< Exiting UnloadProject()");
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>
        /// Handles the clean project command.
        /// </summary>
        /// <returns></returns>
        public virtual int CleanProject()
        {
			myDebugLogger.LogDebug(">>> Entering CleanProject()");
			myDebugLogger.LogDebug("<<< Exiting CleanProject()");
            return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
        }

        /// <summary>
        /// Reload project from project file
        /// </summary>
        public virtual void Reload()
        {
			myDebugLogger.LogDebug(">>> Entering Reload()");
            Debug.Assert(this.buildEngine != null, "There is no build engine defined for this project");

            try
            {
                this.disableQueryEdit = true;
				myDebugLogger.LogDebug("Reload(): this.disableQueryEdit → {Arg0}", this.disableQueryEdit);
				myDebugLogger.LogDebug("Reload(): this.isClosed → {Arg0}", this.isClosed);
				myDebugLogger.LogDebug("Reload(): eventTriggeringFlag → {EventTriggeringFlag}", eventTriggeringFlag);
				myDebugLogger.LogDebug("Reload(): this.eventTriggeringFlag → {Arg0}", this.eventTriggeringFlag);

                this.isClosed = false;
                this.eventTriggeringFlag = ProjectNode.EventTriggering.DoNotTriggerHierarchyEvents | ProjectNode.EventTriggering.DoNotTriggerTrackerEvents;

                SetBuildProject(Utilities.ReinitializeMsBuildProject(this.buildEngine, this.filename, this.ProjectGlobalPropertiesThatAllProjectSystemsMustSet, this.buildProject));
                
                // Load the guid
                this.SetProjectGuidFromProjectFile(true);

                this.ProcessReferences();

                this.ProcessCustomBuildActions();

                this.ProcessFilesAndFolders();
                
                this.LoadNonBuildInformation();

                this.InitSccInfo();

                this.RegisterSccProject();
            }
            finally
            {
                this.SetProjectFileDirty(false);
                this.eventTriggeringFlag = ProjectNode.EventTriggering.TriggerAll;
                this.disableQueryEdit = false;
            }
			myDebugLogger.LogDebug("<<< Exiting Reload()");
        }

        /// <summary>
        /// Renames the project file
        /// </summary>
        /// <param name="newFile">The full path of the new project file.</param>
        public virtual void RenameProjectFile(string newFile)
        {
			myDebugLogger.LogDebug(">>> Entering RenameProjectFile(newFile={NewFile})", newFile);
            IVsUIShell shell = this.Site.GetService(typeof(SVsUIShell)) as IVsUIShell;
            Debug.Assert(shell != null, "Could not get the ui shell from the project");
			myDebugLogger.LogDebug("RenameProjectFile(newFile={NewFile}): shell → {Shell}", newFile, shell);
            if (shell == null)
            {
				myDebugLogger.LogWarning("Throwing InvalidOperationException from RenameProjectFile(newFile={NewFile})", newFile);
                throw new InvalidOperationException();
            }

            // Do some name validation
            if (Utilities.ContainsInvalidFileNameChars(newFile))
            {
                throw new InvalidOperationException(SR.GetString(SR.ErrorInvalidProjectName, CultureInfo.CurrentUICulture));
            }

            // Figure out what the new full name is
            string oldFile = this.Url;

            int canContinue = 0;
            IVsSolution vsSolution = (IVsSolution)this.GetService(typeof(SVsSolution));
			myDebugLogger.LogDebug("RenameProjectFile(newFile={NewFile}): vsSolution → {VsSolution}", newFile, vsSolution);
            if (ErrorHandler.Succeeded(vsSolution.QueryRenameProject(InteropSafeIVsProject, oldFile, newFile, 0, out canContinue))
                && canContinue != 0)
            {
                bool isFileSame = NativeMethods.IsSamePath(oldFile, newFile);

                // If file already exist and is not the same file with different casing
                if (!isFileSame && File.Exists(newFile))
                {
                    // Prompt the user for replace
                    string message = SR.GetString(SR.FileAlreadyExists, newFile);
					myDebugLogger.LogDebug("RenameProjectFile(newFile={NewFile}): message → {Message}", newFile, message);

                    if (!Utilities.IsInAutomationFunction(this.Site))
                    {
                        if (!VsShellUtilities.PromptYesNo(message, null, OLEMSGICON.OLEMSGICON_WARNING, shell))
                        {
							myDebugLogger.LogWarning("Throwing GetExceptionForHR from RenameProjectFile(newFile={NewFile})", newFile);
                            throw Marshal.GetExceptionForHR(VSConstants.OLE_E_PROMPTSAVECANCELLED);
                        }
                    }
                    else
                    {
                        throw new InvalidOperationException(message);
                    }

                    // Delete the destination file after making sure it is not read only
                    File.SetAttributes(newFile, FileAttributes.Normal);
                    File.Delete(newFile);
                }

                SuspendFileChanges fileChanges = new SuspendFileChanges(this.Site, this.filename);
				myDebugLogger.LogDebug("RenameProjectFile(newFile={NewFile}): fileChanges → {FileChanges}", newFile, fileChanges);
                fileChanges.Suspend();
                try
                {
                    // Actual file rename
                    this.SaveMSBuildProjectFileAs(newFile);

                    this.SetProjectFileDirty(false);

                    if (!isFileSame)
                    {
                        // Now that the new file name has been created delete the old one.
                        // TODO: Handle source control issues.
                        File.SetAttributes(oldFile, FileAttributes.Normal);
                        File.Delete(oldFile);
                    }

                    this.OnPropertyChanged(this, (int)__VSHPROPID.VSHPROPID_Caption, 0);

                    // Update solution
                    ErrorHandler.ThrowOnFailure(vsSolution.OnAfterRenameProject((IVsProject)this, oldFile, newFile, 0));

                    shell.RefreshPropertyBrowser(0);
                }
                finally
                {
                    fileChanges.Resume();
                }
            }
            else
            {
			myDebugLogger.LogDebug("<<< Exiting RenameProjectFile(newFile={NewFile})", newFile);
                throw Marshal.GetExceptionForHR(VSConstants.OLE_E_PROMPTSAVECANCELLED);
            }
        }

        /// <summary>
        /// Filter items that should not be processed as file items. Example: Folders and References.
        /// </summary>
        public virtual bool FilterItemTypeToBeAddedToHierarchy(string itemType)
        {
			myDebugLogger.LogDebug(">>> Entering FilterItemTypeToBeAddedToHierarchy(itemType={ItemType})", itemType);
			myDebugLogger.LogDebug("<<< Exiting FilterItemTypeToBeAddedToHierarchy(itemType={ItemType})", itemType);
            return (String.Compare(itemType, ProjectFileConstants.Reference, StringComparison.OrdinalIgnoreCase) == 0
                    || String.Compare(itemType, ProjectFileConstants.ProjectReference, StringComparison.OrdinalIgnoreCase) == 0
                    || String.Compare(itemType, ProjectFileConstants.COMReference, StringComparison.OrdinalIgnoreCase) == 0
                    || String.Compare(itemType, ProjectFileConstants.Folder, StringComparison.OrdinalIgnoreCase) == 0
                    || String.Compare(itemType, ProjectFileConstants.WebReference, StringComparison.OrdinalIgnoreCase) == 0
                    || String.Compare(itemType, ProjectFileConstants.WebReferenceFolder, StringComparison.OrdinalIgnoreCase) == 0);
        }

        /// <summary>
        /// Associate window output pane to the build logger
        /// </summary>
        /// <param name="output"></param>
        public virtual void SetOutputLogger(IVsOutputWindowPane output)
        {
			myDebugLogger.LogDebug(">>> Entering SetOutputLogger(output={Output})", output);
            var errorReporter = this.GetBuildErrorReporter();

			myDebugLogger.LogDebug("SetOutputLogger(output={Output}): errorReporter → {ErrorReporter}", output, errorReporter);
            // Create our logger, if it was not specified
            if (buildLogger == null)
            {
                // Because we may be aggregated, we need to make sure to get the outer IVsHierarchy
                // Create the logger
                buildLogger = new IDEBuildLogger(output, this.InteropSafeIVsHierarchy, errorReporter);

				myDebugLogger.LogDebug("SetOutputLogger(output={Output}): buildLogger → {BuildLogger}", output, buildLogger);
                // To retrieve the verbosity level, the build logger depends on the registry root 
                // (otherwise it will used an hardcoded default)
                ILocalRegistry2 registry = this.GetService(typeof(SLocalRegistry)) as ILocalRegistry2;
				myDebugLogger.LogDebug("SetOutputLogger(output={Output}): registry → {Registry}", output, registry);
                if (null != registry)
                {
                    string registryRoot;
                    registry.GetLocalRegistryRoot(out registryRoot);
                    if (!String.IsNullOrEmpty(registryRoot) && (buildLogger != null))
                    {
                        buildLogger.BuildVerbosityRegistryRoot = registryRoot;
						myDebugLogger.LogDebug("SetOutputLogger(output={Output}): buildLogger.BuildVerbosityRegistryRoot → {Arg1}", output, buildLogger.BuildVerbosityRegistryRoot);
						myDebugLogger.LogDebug("SetOutputLogger(output={Output}): buildLogger.ErrorString → {Arg1}", output, buildLogger.ErrorString);
						myDebugLogger.LogDebug("SetOutputLogger(output={Output}): buildLogger.WarningString → {Arg1}", output, buildLogger.WarningString);
                        buildLogger.ErrorString = this.ErrorString;
                        buildLogger.WarningString = this.WarningString;
                    }
                }
            }
            else
            {
                buildLogger.OutputWindowPane = output;
				myDebugLogger.LogDebug("SetOutputLogger(output={Output}): buildLogger.OutputWindowPane → {Arg1}", output, buildLogger.OutputWindowPane);
				myDebugLogger.LogDebug("SetOutputLogger(output={Output}): buildLogger.ErrorReporter → {Arg1}", output, buildLogger.ErrorReporter);
                buildLogger.ErrorReporter = errorReporter;
            }
			myDebugLogger.LogDebug("<<< Exiting SetOutputLogger(output={Output})", output);
        }

        public virtual void SetBuildProject(Microsoft.Build.Evaluation.Project newBuildProject)
        {
			myDebugLogger.LogDebug(">>> Entering SetBuildProject(newBuildProject={NewBuildProject})", newBuildProject);
            this.buildProject = newBuildProject;
            if (newBuildProject != null)
            {
                SetupProjectGlobalPropertiesThatAllProjectSystemsMustSet();
            }
            //this.projectInstance = null;
			myDebugLogger.LogDebug("<<< Exiting SetBuildProject(newBuildProject={NewBuildProject})", newBuildProject);
        }

        /// <summary>
        /// Set configuration properties for a specific configuration
        /// </summary>
        /// <param name="config">configuration name</param>
        internal virtual void SetBuildConfigurationProperties(ConfigCanonicalName config)
        {
			myDebugLogger.LogDebug(">>> Entering SetBuildConfigurationProperties(config={Config})", config);
            ProjectOptions options = null;

			myDebugLogger.LogDebug("SetBuildConfigurationProperties(config={Config}): options → {Options}", config, options);
            options = this.GetProjectOptions(config);


            if (options != null && this.buildProject != null)
            {
                // Make sure the project configuration is set properly
                this.SetConfiguration(config);
            }
			myDebugLogger.LogDebug("<<< Exiting SetBuildConfigurationProperties(config={Config})", config);
        }

        public abstract void ComputeSourcesAndFlags();

        public abstract IVsLanguageServiceBuildErrorReporter2 GetBuildErrorReporter();

        internal abstract int FixupAppConfigOnTargetFXChange(string newTargetFramework, string targetFSharpCoreVersion, bool autoGenerateBindingRedirects);

        /// <summary>
        /// This execute an MSBuild target.
        /// If you depend on the items/properties generated by the target
        /// you should be aware that any call to BuildTarget on any project
        /// will reset the list of generated items/properties
        /// </summary>
        /// <param name="target">Name of the MSBuild target to execute</param>
        /// <returns>Result from executing the target (success/failure)</returns>
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Ms")]
        internal virtual BuildResult InvokeMsBuild(string target, IEnumerable<KeyValuePair<string, string>> extraProperties = null)
        {
			myDebugLogger.LogDebug(">>> Entering InvokeMsBuild(target={Target},extraProperties={ExtraProperties})", target, extraProperties);
            UIThread.MustBeCalledFromUIThread();
            ProjectInstance projectInstance = null;

            BuildSubmission submission = DoMSBuildSubmission(BuildKind.SYNC, target, ref projectInstance, null, extraProperties);
			myDebugLogger.LogDebug("InvokeMsBuild(target={Target},extraProperties={ExtraProperties}): submission → {Submission}", target, extraProperties, submission);
            
            if (submission != null)
            {
                MSBuildResult result = (submission.BuildResult.OverallResult == BuildResultCode.Success) ? MSBuildResult.Successful : MSBuildResult.Failed;
				myDebugLogger.LogDebug("InvokeMsBuild(target={Target},extraProperties={ExtraProperties}): result → {Result}", target, extraProperties, result);
                return new BuildResult(result, projectInstance);
            }
            else
            {
				myDebugLogger.LogDebug("<<< Exiting InvokeMsBuild(target={Target},extraProperties={ExtraProperties})", target, extraProperties);
                return new BuildResult(MSBuildResult.Failed, null);
            }
        }

        internal IDictionary<string, string> ProjectGlobalPropertiesThatAllProjectSystemsMustSet { get; set; }

        void SetupProjectGlobalPropertiesThatAllProjectSystemsMustSet()
        {
            // Much of the code for this method is stolen from GlobalPropertyHandler.cs.  That file is dev-9 only;
            // whereas this code is for dev10 and specific to the actual contract for project systems in dev10.
            UIThread.MustBeCalledFromUIThread();

            // Solution properties
            IVsSolution solution = this.Site.GetService(typeof(SVsSolution)) as IVsSolution;
            Debug.Assert(solution != null, "Could not retrieve the solution service from the global service provider");

            string solutionDirectory, solutionPath, userOptionsFile;

            // We do not want to throw. If we cannot set the solution related constants we set them to empty string.
            solution.GetSolutionInfo(out solutionDirectory, out solutionPath, out userOptionsFile);

            if (solutionDirectory == null)
            {
                solutionDirectory = String.Empty;
            }


            if (solutionPath == null)
            {
                solutionPath = String.Empty;
            }


            string solutionFileName = (solutionPath.Length == 0) ? String.Empty : Path.GetFileName(solutionPath);

            string solutionName = (solutionPath.Length == 0) ? String.Empty : Path.GetFileNameWithoutExtension(solutionPath);

            string solutionExtension = String.Empty;
            if (solutionPath.Length > 0 && Path.HasExtension(solutionPath))
            {
                solutionExtension = Path.GetExtension(solutionPath);
            }

            this.buildProject.SetGlobalProperty(GlobalProperty.SolutionDir.ToString(), solutionDirectory);
            this.buildProject.SetGlobalProperty(GlobalProperty.SolutionPath.ToString(), solutionPath);
            this.buildProject.SetGlobalProperty(GlobalProperty.SolutionFileName.ToString(), solutionFileName);
            this.buildProject.SetGlobalProperty(GlobalProperty.SolutionName.ToString(), solutionName);
            this.buildProject.SetGlobalProperty(GlobalProperty.SolutionExt.ToString(), solutionExtension);

            // Other misc properties
            this.buildProject.SetGlobalProperty(GlobalProperty.BuildingInsideVisualStudio.ToString(), "true");
            this.buildProject.SetGlobalProperty(GlobalProperty.Configuration.ToString(), "");
            this.buildProject.SetGlobalProperty(GlobalProperty.Platform.ToString(), "");

            // DevEnvDir property
            IVsShell shell = this.Site.GetService(typeof(SVsShell)) as IVsShell;
            Debug.Assert(shell != null, "Could not retrieve the IVsShell service from the global service provider");

            object installDirAsObject;

            // We do not want to throw. If we cannot set the solution related constants we set them to empty string.
            shell.GetProperty((int)__VSSPROPID.VSSPROPID_InstallDirectory, out installDirAsObject);

            string installDir = ((string)installDirAsObject);

            if (String.IsNullOrEmpty(installDir))
            {
                installDir = String.Empty;
            }
            else 
            {
                // Ensure that we have trailing backslash as this is done for the langproj macros too.
                if (installDir[installDir.Length - 1] != Path.DirectorySeparatorChar)
                {
                    installDir += Path.DirectorySeparatorChar;
                }
            }

            this.buildProject.SetGlobalProperty(GlobalProperty.DevEnvDir.ToString(), installDir);

            this.ProjectGlobalPropertiesThatAllProjectSystemsMustSet = new Dictionary<string, string>()
            {
                { GlobalProperty.SolutionDir.ToString(), solutionDirectory },
                { GlobalProperty.SolutionPath.ToString(), solutionPath },
                { GlobalProperty.SolutionFileName.ToString(), solutionFileName },
                { GlobalProperty.SolutionName.ToString(), solutionName },
                { GlobalProperty.SolutionExt.ToString(), solutionExtension },
                { GlobalProperty.BuildingInsideVisualStudio.ToString(), "true" },
                { GlobalProperty.Configuration.ToString(), "" },
                { GlobalProperty.Platform.ToString(), "" },
                { GlobalProperty.DevEnvDir.ToString(), installDir }
            };
        }

        private class BuildAccessorAccess
        {
            private readonly BuildKind buildKind;
            private readonly bool uiThreadClaimed;
            private readonly bool designTimeBuildStarted;
            private readonly IVsBuildManagerAccessor accessor;
            public BuildAccessorAccess(BuildKind buildKind, IVsBuildManagerAccessor accessor) 
            {
				myDebugLogger.LogDebug(">>> Entering BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor})", buildKind, accessor);
                this.buildKind = buildKind;
                this.accessor = accessor;
				myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): this.buildKind → {Arg2}", buildKind, accessor, this.buildKind);
				myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): accessor → {Accessor1}", buildKind, accessor, accessor);
				myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): this.accessor → {Arg2}", buildKind, accessor, this.accessor);
                if (buildKind == BuildKind.SYNC)
                {
                    var claimResult = accessor.ClaimUIThreadForBuild();
					myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): claimResult → {ClaimResult}", buildKind, accessor, claimResult);
					myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): buildKind → {BuildKind1}", buildKind, accessor, buildKind);
                    if (ErrorHandler.Failed(claimResult)) return;
                    this.uiThreadClaimed = true;
					myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): this.uiThreadClaimed → {Arg2}", buildKind, accessor, this.uiThreadClaimed);
                    var designTimeStartResult = accessor.BeginDesignTimeBuild();
					myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): designTimeStartResult → {DesignTimeStartResult}", buildKind, accessor, designTimeStartResult);
                    if (ErrorHandler.Failed(designTimeStartResult)) return;
                    this.designTimeBuildStarted = true;
					myDebugLogger.LogDebug("BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor}): this.designTimeBuildStarted → {Arg2}", buildKind, accessor, this.designTimeBuildStarted);
                }
				myDebugLogger.LogDebug("<<< Exiting BuildAccessorAccess(buildKind={BuildKind},accessor={Accessor})", buildKind, accessor);
            }

            public bool IsOk { get { return this.buildKind == BuildKind.ASYNC || this.uiThreadClaimed && this.designTimeBuildStarted; } }
            public IVsBuildManagerAccessor Accessor { get { return this.accessor;  } }

            public void Dispose()
            {
                if (this.designTimeBuildStarted)
                {
                    accessor.EndDesignTimeBuild();
                }
                if (this.uiThreadClaimed)
                {
                    accessor.ReleaseUIThreadForBuild();
                }
            }
        }

        /// <summary>
        /// Start MSBuild build submission
        /// </summary>
        /// If buildKind is ASYNC, this method starts the submission ane returns. uiThreadCallback will be called on UI thread once submissions completes.
        /// if buildKind is SYNC, this method executes the submission and runs uiThreadCallback
        /// <param name="buildKind">Is it a SYNC or ASYNC build</param>
        /// <param name="target">target to build</param>
        /// <param name="projectInstance">project instance to build; if null, this.BuildProject.CreateProjectInstance() is used to populate</param>
        /// <param name="uiThreadCallback">callback to be run UI thread </param>
        /// <returns></returns>
        internal virtual BuildSubmission DoMSBuildSubmission(BuildKind buildKind, string target, ref ProjectInstance projectInstance, MSBuildCoda uiThreadCallback, IEnumerable<KeyValuePair<string, string>> extraProperties = null)
        {
			myDebugLogger.LogDebug(">>> Entering DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties})", buildKind, target, projectInstance, uiThreadCallback, extraProperties);
            UIThread.MustBeCalledFromUIThread();

            IVsBuildManagerAccessor accessor = null;
			myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): accessor → {Accessor}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, accessor);
            Microsoft.Build.Framework.ILogger[] loggers;
            BuildSubmission submission;
            BuildAccessorAccess buildAccessorAccess = null;
			myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): buildAccessorAccess → {BuildAccessorAccess}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, buildAccessorAccess);
            try
            {
                accessor = (IVsBuildManagerAccessor)this.Site.GetService(typeof(SVsBuildManagerAccessor));

                this.SetHostObject("CoreCompile", "Fsc", this);

                // Do the actual Build
                var loggerList = new System.Collections.Generic.List<Microsoft.Build.Framework.ILogger>();
				myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): loggerList → {LoggerList}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, loggerList);
                if (buildLogger != null) loggerList.Add(buildLogger);
                if (myDebugLogger != null) loggerList.Add(myDebugLogger);
                loggers = loggerList.ToArray();

				myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): loggers → {Loggers}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, loggers);
                var ba = new BuildAccessorAccess(buildKind, accessor);
				myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): ba → {Ba}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, ba);
                if (!ba.IsOk)
                {
                    ba.Dispose();
                    if (uiThreadCallback != null) uiThreadCallback(MSBuildResult.Failed, projectInstance);
                    return null;
                }
                buildAccessorAccess = ba;

                string[] targetsToBuild = new string[target != null ? 1 : 0];
                if (target != null)
                {
                    targetsToBuild[0] = target;
                }

                if (projectInstance == null)
                {
                    projectInstance = BuildProject.CreateProjectInstance();
					myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): projectInstance → {ProjectInstance1}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, projectInstance);
                }
                // F#-specific properties
                projectInstance.SetProperty(GlobalProperty.VisualStudioStyleErrors.ToString(), "true");
                
                if (extraProperties != null)
                {
                    foreach (var prop in extraProperties)
                    {
                        projectInstance.SetProperty(prop.Key, prop.Value);
                    }
                }
                
                projectInstance.SetProperty("UTFOutput", "true");

                // The CoreCLR build of FSC will use the CultureName since lcid doesn't apply very well
                // so that the errors reported by fsc.exe are in the right locale
                projectInstance.SetProperty("PREFERREDUILANG", System.Threading.Thread.CurrentThread.CurrentUICulture.Name);
                this.BuildProject.ProjectCollection.HostServices.SetNodeAffinity(projectInstance.FullPath, NodeAffinity.InProc);
                BuildRequestData requestData = new BuildRequestData(projectInstance, targetsToBuild, this.BuildProject.ProjectCollection.HostServices, BuildRequestDataFlags.ReplaceExistingProjectInstance);
				myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): requestData → {RequestData}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, requestData);
                submission = BuildManager.DefaultBuildManager.PendBuildRequest(requestData);
            }
            catch (Exception)
            {
				myDebugLogger.LogError("Exception in DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): {Arg5}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, Exception.Message);
                if (buildAccessorAccess != null)
                {
                    buildAccessorAccess.Dispose();
                }
                throw;
            }
            try
            {
                foreach (var logger in loggers)
                {
                    accessor.RegisterLogger(submission.SubmissionId, logger);
                }

                ProjectInstance tempProjectInstance = projectInstance;
                if (buildKind == BuildKind.ASYNC)
                {
                    submission.ExecuteAsync(sub =>
                    {
                        UIThread.Run(() =>
                        {
                            FinishSubmission(sub, buildAccessorAccess);
                            uiThreadCallback((sub.BuildResult.OverallResult == BuildResultCode.Success) ? MSBuildResult.Successful : MSBuildResult.Failed, tempProjectInstance);
                        });
                    }, null);
                }
                else
                {
                    submission.Execute();

                }
            }
            catch (Exception e)
            {
				myDebugLogger.LogError("Exception in DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): {Arg5}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, e.Message);
                Debug.Fail(e.ToString());
                // our callback may not have been registered, but must always do coda
                FinishSubmission(submission, buildAccessorAccess);
                if (uiThreadCallback != null)
                    uiThreadCallback(MSBuildResult.Failed, projectInstance);
                throw;
            }

            if (buildKind == BuildKind.SYNC)
            {
                FinishSubmission(submission, buildAccessorAccess);
                var msbuildResult = (submission.BuildResult.OverallResult == BuildResultCode.Success) ? MSBuildResult.Successful : MSBuildResult.Failed;
				myDebugLogger.LogDebug("DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties}): msbuildResult → {MsbuildResult}", buildKind, target, projectInstance, uiThreadCallback, extraProperties, msbuildResult);
                if (uiThreadCallback != null) uiThreadCallback(msbuildResult, projectInstance);
            }
			myDebugLogger.LogDebug("<<< Exiting DoMSBuildSubmission(buildKind={BuildKind},target={Target},projectInstance={ProjectInstance},uiThreadCallback={UiThreadCallback},extraProperties={ExtraProperties})", buildKind, target, projectInstance, uiThreadCallback, extraProperties);
            return submission;
        }

        private void FinishSubmission(BuildSubmission submission, BuildAccessorAccess buildAccessorAccess)
        {
			myDebugLogger.LogDebug(">>> Entering FinishSubmission(submission={Submission},buildAccessorAccess={BuildAccessorAccess})", submission, buildAccessorAccess);
            UIThread.MustBeCalledFromUIThread();
            Debug.Assert(submission.IsCompleted, "MSBuild submission was not completed");
            try
            {
                buildAccessorAccess.Accessor.UnregisterLoggers(submission.SubmissionId);
            }
            finally
            {
                buildAccessorAccess.Dispose();
            }
			myDebugLogger.LogDebug("<<< Exiting FinishSubmission(submission={Submission},buildAccessorAccess={BuildAccessorAccess})", submission, buildAccessorAccess);
        }

        /// <summary>
        /// Initialize common project properties with default value if they are empty
        /// </summary>
        /// <remarks>The following common project properties are defaulted to projectName (if empty):
        ///    AssemblyName, Name and RootNamespace.
        /// If the project filename is not set then no properties are set</remarks>
        public virtual void InitializeProjectProperties()
        {
			myDebugLogger.LogDebug(">>> Entering InitializeProjectProperties()");
            // Get projectName from project filename. Return if not set
            string projectName = Path.GetFileNameWithoutExtension(this.filename);
            if (String.IsNullOrEmpty(projectName))
            {
                return;
            }

            if (String.IsNullOrEmpty(GetProjectProperty(ProjectFileConstants.AssemblyName)))
            {
                SetProjectProperty(ProjectFileConstants.AssemblyName, projectName);
            }
            if (String.IsNullOrEmpty(GetProjectProperty(ProjectFileConstants.Name)))
            {
                SetProjectProperty(ProjectFileConstants.Name, projectName);
            }
            if (String.IsNullOrEmpty(GetProjectProperty(ProjectFileConstants.RootNamespace)))
            {
                SetProjectProperty(ProjectFileConstants.RootNamespace, projectName);
            }
			myDebugLogger.LogDebug("<<< Exiting InitializeProjectProperties()");
        }

        /// <summary>
        /// Factory method for configuration provider
        /// </summary>
        /// <returns>Configuration provider created</returns>
        public virtual ConfigProvider CreateConfigProvider()
        {
			myDebugLogger.LogDebug(">>> Entering CreateConfigProvider()");
			myDebugLogger.LogDebug("<<< Exiting CreateConfigProvider()");
            return new ConfigProvider(this);
        }

        /// <summary>
        /// Factory method for reference container node
        /// </summary>
        /// <returns>ReferenceContainerNode created</returns>
        public virtual ReferenceContainerNode CreateReferenceContainerNode()
        {
			myDebugLogger.LogDebug(">>> Entering CreateReferenceContainerNode()");
			myDebugLogger.LogDebug("<<< Exiting CreateReferenceContainerNode()");
            return new ReferenceContainerNode(this);
        }

        /// <summary>
        /// Saves the project file on a new name.
        /// </summary>
        /// <param name="newFileName">The new name of the project file.</param>
        /// <param name="saveCopyAs">if <c>true</c> - then SaveAs operation is performed on the copy of of current project file</param>
        /// <returns>Success value or an error code.</returns>
        public virtual int SaveAs(string newFileName, bool saveCopyAs)
        {
			myDebugLogger.LogDebug(">>> Entering SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs})", newFileName, saveCopyAs);
            Debug.Assert(!String.IsNullOrEmpty(newFileName), "Cannot save project file for an empty or null file name");

            newFileName = newFileName.Trim();
			myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): newFileName → {NewFileName1}", newFileName, saveCopyAs, newFileName);

            string errorMessage = String.Empty;
			myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): errorMessage → {ErrorMessage}", newFileName, saveCopyAs, errorMessage);

            if (newFileName.Length > NativeMethods.MAX_PATH)
            {
                errorMessage = String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.PathTooLong, CultureInfo.CurrentUICulture), newFileName);
            }
            else
            {
                string fileName = String.Empty;
				myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): fileName → {FileName}", newFileName, saveCopyAs, fileName);

                try
                {
                    fileName = Path.GetFileNameWithoutExtension(newFileName);
                }
                // We want to be consistent in the error message and exception we throw. fileName could be for example #?&%"?&"%  and that would trigger an ArgumentException on Path.IsRooted.
                catch (ArgumentException)
                {
					myDebugLogger.LogError("Exception in SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): {Arg2}", newFileName, saveCopyAs, ArgumentException.getMessage());
                    errorMessage = SR.GetString(SR.ErrorInvalidFileName, CultureInfo.CurrentUICulture);
                }

                if (errorMessage.Length == 0)
                {
                    // If there is no filename or it starts with a leading dot issue an error message and quit.
                    // For some reason the save as dialog box allows to save files like "......ext"
                    if (String.IsNullOrEmpty(fileName) || fileName[0] == '.')
                    {
                        errorMessage = SR.GetString(SR.FileNameCannotContainALeadingPeriod, CultureInfo.CurrentUICulture);
                    }
                    else if (Utilities.ContainsInvalidFileNameChars(newFileName))
                    {
                        errorMessage = SR.GetString(SR.ErrorInvalidFileName, CultureInfo.CurrentUICulture);
                    }
                    else if (!saveCopyAs)
                    {   
                        // verify folder only when we save project file itself, not its copy
                        string url = Path.GetDirectoryName(newFileName);
						myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): url → {Url}", newFileName, saveCopyAs, url);
                        string oldUrl = Path.GetDirectoryName(this.Url);

                        if (!NativeMethods.IsSamePath(oldUrl, url))
                        {
                            errorMessage = String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.SaveOfProjectFileOutsideCurrentDirectory, CultureInfo.CurrentUICulture), this.ProjectFolder);
                        }
                    }
                }
            }
            if (errorMessage.Length > 0)
            {
                // If it is not called from an automation method show a dialog box.
                if (!Utilities.IsInAutomationFunction(this.Site))
                {
                    string title = null;
                    OLEMSGICON icon = OLEMSGICON.OLEMSGICON_CRITICAL;
                    OLEMSGBUTTON buttons = OLEMSGBUTTON.OLEMSGBUTTON_OK;
                    OLEMSGDEFBUTTON defaultButton = OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST;
                    VsShellUtilities.ShowMessageBox(this.Site, title, errorMessage, icon, buttons, defaultButton);
				myDebugLogger.LogWarning("Throwing InvalidOperationException from SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs})", newFileName, saveCopyAs);
                    return VSConstants.OLE_E_PROMPTSAVECANCELLED;
                }

                throw new InvalidOperationException(errorMessage);
            }

            string oldName = this.filename;

            IVsSolution solution = this.Site.GetService(typeof(SVsSolution)) as IVsSolution;
			myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): solution → {Solution}", newFileName, saveCopyAs, solution);
            Debug.Assert(solution != null, "Could not retrieve the solution form the service provider");
            if (solution == null)
            {
                throw new InvalidOperationException();
            }

            SuspendFileChanges fileChanges = new SuspendFileChanges(this.Site, oldName);
			myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): fileChanges → {FileChanges}", newFileName, saveCopyAs, fileChanges);
            fileChanges.Suspend();
            try
            {
                if (saveCopyAs)
                {
                    // preserve encoding of BuildProject.
                    // if encoding of StreamWriter differs from encoding used by BuildProject then Save will change encoding in xml processing instruction
                    var targetEncoding = 
                        this.BuildProject.Xml.Encoding
                        ;
                    using (var writer = new StreamWriter(newFileName, false, targetEncoding))
                    {
                        // Save(TextWriter) overload is used to avoid internal modification of the FullName property
                        // all we need for 'saveCopyAs' is store content of this project file to another location without extra changes
                        this.BuildProject.Save(writer);
                    }
                }
                else
                {
                    int canRenameContinue = 0;
                    ErrorHandler.ThrowOnFailure(solution.QueryRenameProject(InteropSafeIVsProject, this.filename, newFileName, 0, out canRenameContinue));

                    if (canRenameContinue == 0)
                    {
                        return VSConstants.OLE_E_PROMPTSAVECANCELLED;
                    }

                    // Save the project file and project file related properties.
                    this.SaveMSBuildProjectFileAs(newFileName);

                    this.SetProjectFileDirty(false);


                    // TODO: If source control is enabled check out the project file.

                    //Redraw.
                    this.OnPropertyChanged(this, (int)__VSHPROPID.VSHPROPID_Caption, 0);

                    ErrorHandler.ThrowOnFailure(solution.OnAfterRenameProject(InteropSafeIVsProject, oldName, this.filename, 0));

                    IVsUIShell shell = this.Site.GetService(typeof(SVsUIShell)) as IVsUIShell;
					myDebugLogger.LogDebug("SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs}): shell → {Shell}", newFileName, saveCopyAs, shell);
                    Debug.Assert(shell != null, "Could not get the ui shell from the project");
                    if (shell == null)
                    {
                        throw new InvalidOperationException();
                    }
                    shell.RefreshPropertyBrowser(0);
                }

            }
            finally
            {
                fileChanges.Resume();
            }

			myDebugLogger.LogDebug("<<< Exiting SaveAs(newFileName={NewFileName},saveCopyAs={SaveCopyAs})", newFileName, saveCopyAs);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Saves project file related information to the new file name. It also calls msbuild API to save the project file.
        /// It is called by the SaveAs method and the SetEditLabel before the project file rename related events are triggered. 
        /// An implementer can override this method to provide specialized semantics on how the project file is renamed in the msbuild file.
        /// </summary>
        /// <param name="newFileName">The new full path of the project file</param>
        public virtual void SaveMSBuildProjectFileAs(string newFileName)
        {
			myDebugLogger.LogDebug(">>> Entering SaveMSBuildProjectFileAs(newFileName={NewFileName})", newFileName);
            Debug.Assert(!String.IsNullOrEmpty(newFileName), "Cannot save project file for an empty or null file name");

            this.buildProject.FullPath = newFileName;

            this.filename = newFileName;
			myDebugLogger.LogDebug("SaveMSBuildProjectFileAs(newFileName={NewFileName}): this.filename → {Arg1}", newFileName, this.filename);

            string newFileNameWithoutExtension = Path.GetFileNameWithoutExtension(newFileName);

            // Refresh solution explorer
            this.SetProjectProperty(ProjectFileConstants.Name, newFileNameWithoutExtension);

            // Saves the project file on disk.
			myDebugLogger.LogDebug("<<< Exiting SaveMSBuildProjectFileAs(newFileName={NewFileName})", newFileName);
            this.buildProject.Save(newFileName);

        }

        public virtual string DefaultBuildAction(string itemPath)
        {
			myDebugLogger.LogDebug(">>> Entering DefaultBuildAction(itemPath={ItemPath})", itemPath);
			myDebugLogger.LogDebug("<<< Exiting DefaultBuildAction(itemPath={ItemPath})", itemPath);
            return null;
        }

        /// <summary>
        /// Adds a file to the msbuild project.
        /// </summary>
        /// <param name="file">The file to be added.</param>
        /// <returns>A Projectelement describing the newly added file.</returns>
        [SuppressMessage("Microsoft.Naming", "CA1702:CompoundWordsShouldBeCasedCorrectly", MessageId = "ToMs")]
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Ms")]
        internal virtual ProjectElement AddFileToMsBuild(string file)
        {
			myDebugLogger.LogDebug(">>> Entering AddFileToMsBuild(file={File})", file);
            ProjectElement newItem;

            string itemPath = PackageUtilities.MakeRelative(this.BaseURI.AbsoluteUrl, file);
            Debug.Assert(!Path.IsPathRooted(itemPath), "Cannot add item with full path.");

            string defaultBuildAction = this.DefaultBuildAction(itemPath);
            Debug.Assert(!string.IsNullOrEmpty(defaultBuildAction), "ProjectNode.DefaultBuildAction() must be overridden");
            newItem = this.CreateMsBuildFileItem(itemPath, defaultBuildAction);

			myDebugLogger.LogDebug("AddFileToMsBuild(file={File}): newItem → {NewItem}", file, newItem);
			myDebugLogger.LogDebug("<<< Exiting AddFileToMsBuild(file={File})", file);
            return newItem;
        }

        /// <summary>
        /// Adds a folder to the msbuild project.
        /// </summary>
        /// <param name="folder">The folder to be added.</param>
        /// <returns>A Projectelement describing the newly added folder.</returns>
        [SuppressMessage("Microsoft.Naming", "CA1702:CompoundWordsShouldBeCasedCorrectly", MessageId = "ToMs")]
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Ms")]
        internal virtual ProjectElement AddFolderToMsBuild(string folder)
        {
			myDebugLogger.LogDebug(">>> Entering AddFolderToMsBuild(folder={Folder})", folder);
            ProjectElement newItem;

            string itemPath = PackageUtilities.MakeRelativeIfRooted(folder, this.BaseURI);
            Debug.Assert(!Path.IsPathRooted(itemPath), "Cannot add item with full path.");

            newItem = this.CreateMsBuildFileItem(itemPath, ProjectFileConstants.Folder);

			myDebugLogger.LogDebug("AddFolderToMsBuild(folder={Folder}): newItem → {NewItem}", folder, newItem);
			myDebugLogger.LogDebug("<<< Exiting AddFolderToMsBuild(folder={Folder})", folder);
            return newItem;
        }

        /// <summary>
        /// Determines whether an item can be overwritten in the hierarchy.
        /// </summary>
        /// <param name="originalFileName">The original filename.</param>
        /// <param name="computedNewFileName">The computed new file name, that will be copied to the project directory or into the folder .</param>
        /// <returns>S_OK for success, or an error message</returns>
        public virtual int CanOverwriteExistingItem(string originalFileName, string computedNewFileName)
        {
			myDebugLogger.LogDebug(">>> Entering CanOverwriteExistingItem(originalFileName={OriginalFileName},computedNewFileName={ComputedNewFileName})", originalFileName, computedNewFileName);
            if (String.IsNullOrEmpty(originalFileName) || String.IsNullOrEmpty(computedNewFileName))
            {
                return VSConstants.E_INVALIDARG;
            }

            string message = String.Empty;
			myDebugLogger.LogDebug("CanOverwriteExistingItem(originalFileName={OriginalFileName},computedNewFileName={ComputedNewFileName}): message → {Message}", originalFileName, computedNewFileName, message);
            string title = String.Empty;
            OLEMSGICON icon = OLEMSGICON.OLEMSGICON_CRITICAL;
			myDebugLogger.LogDebug("CanOverwriteExistingItem(originalFileName={OriginalFileName},computedNewFileName={ComputedNewFileName}): icon → {Icon}", originalFileName, computedNewFileName, icon);
            OLEMSGBUTTON buttons = OLEMSGBUTTON.OLEMSGBUTTON_OK;
			myDebugLogger.LogDebug("CanOverwriteExistingItem(originalFileName={OriginalFileName},computedNewFileName={ComputedNewFileName}): buttons → {Buttons}", originalFileName, computedNewFileName, buttons);
            OLEMSGDEFBUTTON defaultButton = OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST;

            // If the document is open then return error message.
            IVsUIHierarchy hier;
            IVsWindowFrame windowFrame;
            uint itemid = VSConstants.VSITEMID_NIL;

            bool isOpen = VsShellUtilities.IsDocumentOpen(this.Site, computedNewFileName, Guid.Empty, out hier, out itemid, out windowFrame);

            if (isOpen)
            {
                message = String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.CannotAddFileThatIsOpenInEditor, CultureInfo.CurrentUICulture), Path.GetFileName(computedNewFileName));
                VsShellUtilities.ShowMessageBox(this.Site, title, message, icon, buttons, defaultButton);
                return VSConstants.E_ABORT;
            }


            // File already exists in project... message box
            message = SR.GetString(SR.FileAlreadyInProject, CultureInfo.CurrentUICulture);
            icon = OLEMSGICON.OLEMSGICON_QUERY;
            buttons = OLEMSGBUTTON.OLEMSGBUTTON_YESNO;
            int msgboxResult = VsShellUtilities.ShowMessageBox(this.Site, title, message, icon, buttons, defaultButton);
			myDebugLogger.LogDebug("CanOverwriteExistingItem(originalFileName={OriginalFileName},computedNewFileName={ComputedNewFileName}): msgboxResult → {MsgboxResult}", originalFileName, computedNewFileName, msgboxResult);
            if (msgboxResult != NativeMethods.IDYES)
            {
                return (int)OleConstants.OLECMDERR_E_CANCELED;
            }

			myDebugLogger.LogDebug(">>> Entering OverwriteExistingItem(existingNode={ExistingNode})", existingNode);
			myDebugLogger.LogDebug("<<< Exiting OverwriteExistingItem(existingNode={ExistingNode})", existingNode);
			myDebugLogger.LogDebug("<<< Exiting CanOverwriteExistingItem(originalFileName={OriginalFileName},computedNewFileName={ComputedNewFileName})", originalFileName, computedNewFileName);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Handle overwriting of an existing item in the hierarchy.
        /// </summary>
        /// <param name="existingNode">The node that exists.</param>
        public virtual void OverwriteExistingItem(HierarchyNode existingNode)
        {

        }

        /// <summary>
        /// Adds a new file node to the hierarchy.
        /// </summary>
        /// <param name="parentNode">The parent of the new fileNode</param>
        /// <param name="fileName">The file name</param>
        public virtual HierarchyNode AddNewFileNodeToHierarchy(HierarchyNode parentNode, string fileName)
        {
			myDebugLogger.LogDebug(">>> Entering AddNewFileNodeToHierarchy(parentNode={ParentNode},fileName={FileName})", parentNode, fileName);
            var ret = AddNewFileNodeToHierarchyCore(parentNode, fileName);
            FireAddNodeEvent(fileName);
			myDebugLogger.LogDebug("AddNewFileNodeToHierarchy(parentNode={ParentNode},fileName={FileName}): ret → {Ret}", parentNode, fileName, ret);
			myDebugLogger.LogDebug("<<< Exiting AddNewFileNodeToHierarchy(parentNode={ParentNode},fileName={FileName})", parentNode, fileName);
            return ret;
        }

        private HierarchyNode AddNewFileNodeToHierarchyCore(HierarchyNode parentNode, string fileName, uint? newItemId = null)
        {
			myDebugLogger.LogDebug(">>> Entering AddNewFileNodeToHierarchyCore(parentNode={ParentNode},fileName={FileName},newItemId={NewItemId})", parentNode, fileName, newItemId);
            //Create and add new filenode to the project
            HierarchyNode child = this.CreateFileNode(fileName, newItemId);
			myDebugLogger.LogDebug("AddNewFileNodeToHierarchyCore(parentNode={ParentNode},fileName={FileName},newItemId={NewItemId}): child → {Child}", parentNode, fileName, newItemId, child);

            parentNode.AddChild(child);

			myDebugLogger.LogDebug("<<< Exiting AddNewFileNodeToHierarchyCore(parentNode={ParentNode},fileName={FileName},newItemId={NewItemId})", parentNode, fileName, newItemId);
            return child;
        }

        private void FireAddNodeEvent(string fileName)
        {
			myDebugLogger.LogDebug(">>> Entering FireAddNodeEvent(fileName={FileName})", fileName);
            // TODO : Revisit the VSADDFILEFLAGS here. Can it be a nested project?
            this.tracker.OnItemAdded(fileName, VSADDFILEFLAGS.VSADDFILEFLAGS_NoFlags);
			myDebugLogger.LogDebug("<<< Exiting FireAddNodeEvent(fileName={FileName})", fileName);
        }

        /// <summary>
        /// Defines whether the current mode of the project is in a suppress command mode.
        /// </summary>
        /// <returns></returns>
        public virtual bool IsCurrentStateASuppressCommandsMode()
        {
			myDebugLogger.LogDebug(">>> Entering IsCurrentStateASuppressCommandsMode()");
            if (VsShellUtilities.IsSolutionBuilding(this.Site))
            {
                return true;
            }

            DBGMODE dbgMode = VsShellUtilities.GetDebugMode(this.Site) & ~DBGMODE.DBGMODE_EncMask;
			myDebugLogger.LogDebug("IsCurrentStateASuppressCommandsMode(): dbgMode → {DbgMode}", dbgMode);
            if (dbgMode == DBGMODE.DBGMODE_Run || dbgMode == DBGMODE.DBGMODE_Break)
            {
			myDebugLogger.LogDebug("<<< Exiting IsCurrentStateASuppressCommandsMode()");
                return true;
            }

            return false;

        }


        /// <summary>
        /// This is the list of output groups that the configuration object should
        /// provide.
        /// The first string is the name of the group.
        /// The second string is the target name (MSBuild) for that group.
        /// 
        /// To add/remove OutputGroups, simply override this method and edit the list.
        /// 
        /// To get nice display names and description for your groups, override:
        ///        - GetOutputGroupDisplayName
        ///        - GetOutputGroupDescription
        /// </summary>
        /// <returns>List of output group name and corresponding MSBuild target</returns>
        public virtual IList<KeyValuePair<string, string>> GetOutputGroupNames()
        {
            return new List<KeyValuePair<string, string>>(outputGroupNames);
        }

        /// <summary>
        /// Get the display name of the given output group.
        /// </summary>
        /// <param name="canonicalName">Canonical name of the output group</param>
        /// <returns>Display name</returns>
        public virtual string GetOutputGroupDisplayName(string canonicalName)
        {
			myDebugLogger.LogDebug(">>> Entering GetOutputGroupDisplayName(canonicalName={CanonicalName})", canonicalName);
            string result = SR.GetString(String.Format(CultureInfo.InvariantCulture, "Output{0}", canonicalName), CultureInfo.CurrentUICulture);
            if (String.IsNullOrEmpty(result))
                result = canonicalName;
			myDebugLogger.LogDebug("<<< Exiting GetOutputGroupDisplayName(canonicalName={CanonicalName})", canonicalName);
            return result;
        }

        /// <summary>
        /// Get the description of the given output group.
        /// </summary>
        /// <param name="canonicalName">Canonical name of the output group</param>
        /// <returns>Description</returns>
        public virtual string GetOutputGroupDescription(string canonicalName)
        {
			myDebugLogger.LogDebug(">>> Entering GetOutputGroupDescription(canonicalName={CanonicalName})", canonicalName);
            string result = SR.GetString(String.Format(CultureInfo.InvariantCulture, "Output{0}Description", canonicalName), CultureInfo.CurrentUICulture);
            if (String.IsNullOrEmpty(result))
                result = canonicalName;
			myDebugLogger.LogDebug("<<< Exiting GetOutputGroupDescription(canonicalName={CanonicalName})", canonicalName);
            return result;
        }

        /// <summary>
        /// Set the configuration in MSBuild.
        /// This does not get persisted and is used to evaluate msbuild conditions
        /// which are based on the $(Configuration) property.
        /// </summary>
        public virtual void SetCurrentConfiguration()
        {
			myDebugLogger.LogDebug(">>> Entering SetCurrentConfiguration()");
            if ((this.GetService(typeof(SVsBuildManagerAccessor)) as IVsBuildManagerAccessor).IsInProgress())
            {
                // we are building so this should already be the current configuration
                return;
            }

            // Can't ask for the active config until the project is opened, so do nothing in that scenario
            if (!this.projectOpened)
                return;

            TellMSBuildCurrentSolutionConfiguration();
			myDebugLogger.LogDebug("<<< Exiting SetCurrentConfiguration()");
        }

        /// <summary>
        /// Set the configuration property in MSBuild.
        /// This does not get persisted and is used to evaluate msbuild conditions
        /// which are based on the $(Configuration) property.
        /// </summary>
        /// <param name="configCanonicalName">Configuration name</param>
        internal virtual void SetConfiguration(ConfigCanonicalName configCanonicalName)
        {
			myDebugLogger.LogDebug(">>> Entering SetConfiguration(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
            if (string.IsNullOrEmpty(configCanonicalName.ConfigName) || string.IsNullOrEmpty(configCanonicalName.MSBuildPlatform))
                return;  // see bugs 388784\577933

            // We cannot change properties during the build so if the config
            // we want to se is the current, we do nothing otherwise we fail.
            if ((this.GetService(typeof(SVsBuildManagerAccessor)) as IVsBuildManagerAccessor).IsInProgress())
            {
                if (this.projectOpened)
                {
                    // if the project is opened, the call may still succeed if the config is already set
                    // REVIEW/TODO: shall we abandon accessing automation here and just look at MSBuild state?
                    EnvDTE.Project automationObject = this.GetAutomationObject() as EnvDTE.Project;
					myDebugLogger.LogDebug("SetConfiguration(configCanonicalName={ConfigCanonicalName}): automationObject → {AutomationObject}", configCanonicalName, automationObject);
                    ConfigCanonicalName currentConfigName;
                    if (Utilities.TryGetActiveConfigurationAndPlatform(this.Site, this.ProjectIDGuid, out currentConfigName))
                    {
                        if (currentConfigName == configCanonicalName) return;
                    }
                }
				myDebugLogger.LogWarning("Throwing InvalidOperationException from SetConfiguration(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
                throw new InvalidOperationException(); 
            }

            MSBuildProject.SetGlobalProperty(this.buildProject, ProjectFileConstants.Configuration, configCanonicalName.ConfigName);
            MSBuildProject.SetGlobalProperty(this.buildProject, ProjectFileConstants.Platform, configCanonicalName.MSBuildPlatform);
            this.UpdateMSBuildState();
			myDebugLogger.LogDebug("<<< Exiting SetConfiguration(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
        }


        internal void UpdateMSBuildState()
        {
			myDebugLogger.LogDebug(">>> Entering UpdateMSBuildState()");
            this.buildProject.ReevaluateIfNecessary();
			myDebugLogger.LogDebug("<<< Exiting UpdateMSBuildState()");
        }

        /// <summary>
        /// Loads reference items from the project file into the hierarchy.
        /// </summary>
        public virtual void ProcessReferences()
        {
			myDebugLogger.LogDebug(">>> Entering ProcessReferences()");
            IReferenceContainer container = GetReferenceContainer();
            if (null == container)
            {
                // Process References
                ReferenceContainerNode referencesFolder = CreateReferenceContainerNode();
				myDebugLogger.LogDebug("ProcessReferences(): referencesFolder → {ReferencesFolder}", referencesFolder);
                if (null == referencesFolder)
                {
                    // This project type does not support references or there is a problem
                    // creating the reference container node.
                    // In both cases there is no point to try to process references, so exit.
                    return;
                }
                this.AddChild(referencesFolder);
                container = referencesFolder;
            }

            // Load the references.
            container.LoadReferencesFromBuildProject(buildProject);
			myDebugLogger.LogDebug("<<< Exiting ProcessReferences()");
        }
        /// <summary>
        /// Loads build actions for a project
        /// </summary>
        public virtual void ProcessCustomBuildActions()
        {
			myDebugLogger.LogDebug(">>> Entering ProcessCustomBuildActions()");
            // The buildActionConverter has a set of default actions that are always there:
            this.buildActionConverter.ResetBuildActionsToDefaults();
            // To that list, we need to add:
            // - any <AvailableItemName Include="CustomAction">s that the user added to the project:
            foreach (var item in MSBuildProject.GetItems(this.buildProject, ProjectFileConstants.AvailableItemName))
            {
                this.buildActionConverter.RegisterBuildAction(new BuildAction(MSBuildItem.GetEvaluatedInclude(item)));
            }
            // - any other <CustomAction Include="...">s that the user has in the project:
            foreach (var item in MSBuildProject.GetStaticAndVisibleItemsInOrder(this.buildProject))
            {
                this.buildActionConverter.RegisterBuildAction(new BuildAction(MSBuildItem.GetItemType(item)));
            }
            // Now that comprises the final list of item types that should be available.
			myDebugLogger.LogDebug("<<< Exiting ProcessCustomBuildActions()");
        }

        public void CheckForWildcards()
        {
			myDebugLogger.LogDebug(">>> Entering CheckForWildcards()");
            var dict = new Dictionary<Microsoft.Build.Construction.ProjectItemElement, Microsoft.Build.Evaluation.ProjectItem>();
            foreach (var item in MSBuildProject.GetStaticAndVisibleItemsInOrder(this.buildProject))
            {
			myDebugLogger.LogDebug("CheckForWildcards(): dict → {Dict}", dict);
                // File with "Content" or "None" build action is not compiled, so it's safe to use wildcard
                if (item.ItemType == "Content" || item.ItemType == "None") continue;

                Microsoft.Build.Evaluation.ProjectItem previousItem;
                var key = item.Xml;
				myDebugLogger.LogWarning("CheckForWildcards(): key → {Key}", key);
                if (dict.TryGetValue(key, out previousItem))
                {
					myDebugLogger.LogWarning("Throwing CannotOpenProjectsWithWildcardsException from CheckForWildcards()");
                    throw new CannotOpenProjectsWithWildcardsException(this.filename, item.ItemType, item.UnevaluatedInclude);
                }
                dict.Add(key, item);
            }
			myDebugLogger.LogDebug("<<< Exiting CheckForWildcards()");
        }

        /// <summary>
        /// Loads file items from the project file into the hierarchy.
        /// </summary>
        public virtual void ProcessFilesAndFolders()
        {
			myDebugLogger.LogDebug(">>> Entering ProcessFilesAndFolders()");
            List<String> subitemsKeys = new List<String>();
            Dictionary<String, Microsoft.Build.Evaluation.ProjectItem> subitems = new Dictionary<String, Microsoft.Build.Evaluation.ProjectItem>();
			myDebugLogger.LogDebug("ProcessFilesAndFolders(): subitems → {Subitems}", subitems);
			myDebugLogger.LogDebug("ProcessFilesAndFolders(): subitemsKeys → {SubitemsKeys}", subitemsKeys);

            // Define a set for our build items. The value does not really matter here.
            Dictionary<String, Microsoft.Build.Evaluation.ProjectItem> items = new Dictionary<String, Microsoft.Build.Evaluation.ProjectItem>();
			myDebugLogger.LogDebug("ProcessFilesAndFolders(): items → {Items}", items);

            // Process Files
            CheckForWildcards();

            foreach (var item in MSBuildProject.GetStaticAndVisibleItemsInOrder(this.buildProject))
            {
                if (string.Compare(MSBuildItem.GetItemType(item), ProjectFileConstants.Folder, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    this.CreateFolderNodes(MSBuildItem.GetEvaluatedInclude(item));
                    continue;
                }

                // Ignore the item if it is a reference
                if (this.FilterItemTypeToBeAddedToHierarchy(MSBuildItem.GetItemType(item)))
                    continue;

                // If the item is already contained do nothing.
                // TODO: possibly report in the error list that the item is already contained in the project file similar to Language projects.
                if (items.ContainsKey(MSBuildItem.GetEvaluatedInclude(item).ToUpperInvariant()))
                    continue;

                // Make sure that we do not want to add the item, dependent, or independent twice to the ui hierarchy
                items.Add(MSBuildItem.GetEvaluatedInclude(item).ToUpperInvariant(), item);

                string dependentOf = MSBuildItem.GetMetadataValue(item, ProjectFileConstants.DependentUpon);

                if (!this.CanFileNodesHaveChilds || String.IsNullOrEmpty(dependentOf))
                {
                    AddIndependentFileNode(item);
                }
                else
                {
                    // We will process dependent items later.
                    // Note that we use 2 lists as we want to remove elements from
                    // the collection as we loop through it
                    subitemsKeys.Add(MSBuildItem.GetEvaluatedInclude(item));
                    subitems.Add(MSBuildItem.GetEvaluatedInclude(item), item);
                }
            }
			myDebugLogger.LogDebug("<<< Exiting ProcessFilesAndFolders()");
        }

        /// <summary>
        /// For flavored projects which implement IPersistXMLFragment, load the information now
        /// </summary>
        public virtual void LoadNonBuildInformation()
        {
			myDebugLogger.LogDebug(">>> Entering LoadNonBuildInformation()");
            IVsHierarchy outerHierarchy = InteropSafeIVsHierarchy;
            if (outerHierarchy is IPersistXMLFragment)
            {
                this.LoadXmlFragment((IPersistXMLFragment)outerHierarchy, null);
            }
			myDebugLogger.LogDebug("<<< Exiting LoadNonBuildInformation()");
        }

        /// <summary>
        /// Used to sort nodes in the hierarchy.
        /// </summary>
        public abstract int CompareNodes(HierarchyNode node1, HierarchyNode node2);

        /// <summary>
        /// Handles global properties related to configuration and platform changes invoked by a change in the active configuration.
        /// </summary>
        /// <param name="sender">The sender of the event.</param>
        /// <param name="eventArgs">The event args</param>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Security", "CA2109:ReviewVisibleEventHandlers",
            Justification = "This method will give the opportunity to update global properties based on active configuration change. " +
            "There is no security threat that could otherwise not be reached by listening to configuration change events.")]
        internal virtual void OnHandleConfigurationRelatedGlobalProperties(object sender, ActiveConfigurationChangedEventArgs eventArgs)
        {
			myDebugLogger.LogDebug(">>> Entering OnHandleConfigurationRelatedGlobalProperties(sender={Sender},eventArgs={EventArgs})", sender, eventArgs);
            Debug.Assert(eventArgs != null, "Wrong hierarchy passed as event arg for the configuration change listener.");

            // If (eventArgs.Hierarchy == NULL) then we received this event because the solution configuration
            // was changed.
            // If it is not null we got the event because a project in the configuration manager has changed its active configuration.
            // We care only about our project in the default implementation.
            if (eventArgs.Hierarchy == null || !Utilities.IsSameComObject(eventArgs.Hierarchy, this))
            {
                return;
            }

            ConfigCanonicalName configCanonicalName;
            if (!Utilities.TryGetActiveConfigurationAndPlatform(this.Site, this.ProjectIDGuid, out configCanonicalName))
            {
				myDebugLogger.LogWarning("Throwing InvalidOperationException from OnHandleConfigurationRelatedGlobalProperties(sender={Sender},eventArgs={EventArgs})", sender, eventArgs);
                throw new InvalidOperationException();
            }

            MSBuildProject.SetGlobalProperty(this.buildProject, GlobalProperty.Configuration.ToString(), configCanonicalName.ConfigName);            

            MSBuildProject.SetGlobalProperty(this.buildProject, GlobalProperty.Platform.ToString(), configCanonicalName.MSBuildPlatform);
			myDebugLogger.LogDebug("<<< Exiting OnHandleConfigurationRelatedGlobalProperties(sender={Sender},eventArgs={EventArgs})", sender, eventArgs);
        }

        public void BeginBatchUpdate()
        {
			myDebugLogger.LogDebug(">>> Entering BeginBatchUpdate()");
            // refresh current state
            this.SetCurrentConfiguration();
            this.UpdateMSBuildState();

            isInBatchUpdate = true;
			myDebugLogger.LogDebug("BeginBatchUpdate(): isInBatchUpdate → {IsInBatchUpdate}", isInBatchUpdate);
            ((ReferenceContainerNode)GetReferenceContainer()).BeginBatchUpdate();
			myDebugLogger.LogDebug("<<< Exiting BeginBatchUpdate()");
        }

        public void EndBatchUpdate()
        {
			myDebugLogger.LogDebug(">>> Entering EndBatchUpdate()");
            try
            {
                ((ReferenceContainerNode)GetReferenceContainer()).EndBatchUpdate();
            }
            finally
            {
                // isBatchUpdate should be reset in any case to avoid 'stucking' in Batch Update Mode
                isInBatchUpdate = false;
				myDebugLogger.LogDebug("EndBatchUpdate(): isInBatchUpdate → {IsInBatchUpdate}", isInBatchUpdate);
            }
            // extra defensive check
            if (BuildProject != null)
                BuildProject.ReevaluateIfNecessary();

            ComputeSourcesAndFlags();
			myDebugLogger.LogDebug("<<< Exiting EndBatchUpdate()");
        }


        private string GetFilenameFromOutput(IVsOutput2 output)
        {
			myDebugLogger.LogDebug(">>> Entering GetFilenameFromOutput(output={Output})", output);
            object result;
            int hr = output.get_Property(ProjectSystemConstants.OUTPUTGROUP_PROPERTY_OUTPUTLOC, out result);
			myDebugLogger.LogDebug("GetFilenameFromOutput(output={Output}): hr → {Hr}", output, hr);
            string s = result as string;
            if (ErrorHandler.Succeeded(hr) && s != null)
                return s;
            string url;
            ErrorHandler.ThrowOnFailure(output.get_DeploySourceURL(out url));
			myDebugLogger.LogDebug("<<< Exiting GetFilenameFromOutput(output={Output})", output);
            return new Uri(url).LocalPath;
        }
        internal string GetKeyOutputForGroup(IVsHierarchy hier, string groupName)
        {
			myDebugLogger.LogDebug(">>> Entering GetKeyOutputForGroup(hier={Hier},groupName={GroupName})", hier, groupName);
            var buildMgr = this.Site.GetService(typeof(SVsSolutionBuildManager)) as IVsSolutionBuildManager;
            var activeCfg = new IVsProjectCfg[]{null};
			myDebugLogger.LogDebug("GetKeyOutputForGroup(hier={Hier},groupName={GroupName}): buildMgr → {BuildMgr}", hier, groupName, buildMgr);
            buildMgr.FindActiveProjectCfg(IntPtr.Zero, IntPtr.Zero, hier, activeCfg);
            var cfg2 = activeCfg[0] as IVsProjectCfg2;
            if (cfg2 != null)
            {
                IVsOutputGroup outputGroup;
                ErrorHandler.ThrowOnFailure(cfg2.OpenOutputGroup(groupName, out outputGroup));
                var outputGroup2 = outputGroup as IVsOutputGroup2;
                if (outputGroup2 != null)
                {
                    IVsOutput2 output2;
                    ErrorHandler.ThrowOnFailure(outputGroup2.get_KeyOutputObject(out output2));
                    if (output2 == null) return String.Empty;
                    return GetFilenameFromOutput(output2);
                }
                // if outputGroup does not support IVsOutputGroup2
                string keyOutputCanonicalName;
                ErrorHandler.ThrowOnFailure(outputGroup.get_KeyOutput(out keyOutputCanonicalName));
                var outputCount = new uint[]{0};
                ErrorHandler.ThrowOnFailure(outputGroup.get_Outputs(0u, null, outputCount));
                if (outputCount[0] == 0) return String.Empty;
                var outputs = new IVsOutput2[outputCount[0]];
                ErrorHandler.ThrowOnFailure(outputGroup.get_Outputs((uint)outputs.Length, outputs, null));
                for (uint i = 0; i < outputs.Length; i++)
                {
                    var output2 = outputs[i];
                    string canonicalName;
                    int hr = output2.get_CanonicalName(out canonicalName);
					myDebugLogger.LogDebug("GetKeyOutputForGroup(hier={Hier},groupName={GroupName}): hr → {Hr}", hier, groupName, hr);
                    if (!ErrorHandler.Succeeded(hr)) continue;
                    if (String.Equals(keyOutputCanonicalName, canonicalName, StringComparison.Ordinal))
                    {
                        return GetFilenameFromOutput(output2);
                    }
                }
                
            }
			myDebugLogger.LogDebug("<<< Exiting GetKeyOutputForGroup(hier={Hier},groupName={GroupName})", hier, groupName);
            return String.Empty;
        }

        private void TellMSBuildCurrentSolutionConfiguration()
        {
			myDebugLogger.LogDebug(">>> Entering TellMSBuildCurrentSolutionConfiguration()");
            var canonicalCfgNameOpt = GetCurrentConfigurationName();
            if (canonicalCfgNameOpt == null)
                return;
            var canonicalCfgName = canonicalCfgNameOpt.Value;
            if (String.IsNullOrEmpty(canonicalCfgName.Platform))
            {
                // cfgName is not conventional, just do something reasonable
                MSBuildProject.SetGlobalProperty(this.buildProject, ProjectFileConstants.Configuration, canonicalCfgName.ConfigName);
            }
            else
            {
                MSBuildProject.SetGlobalProperty(this.buildProject, ProjectFileConstants.Configuration, canonicalCfgName.ConfigName);
                MSBuildProject.SetGlobalProperty(this.buildProject, ProjectFileConstants.Platform, canonicalCfgName.MSBuildPlatform);
            }
            this.UpdateMSBuildState();
        }

        private ConfigCanonicalName? GetCurrentConfigurationName()
        {
			myDebugLogger.LogDebug(">>> Entering GetCurrentConfigurationName()");
            if (Site == null)
                return null;
            IVsSolutionBuildManager buildMgr = Site.GetService(typeof(SVsSolutionBuildManager)) as IVsSolutionBuildManager;
			myDebugLogger.LogDebug("GetCurrentConfigurationName(): buildMgr → {BuildMgr}", buildMgr);
            IVsProjectCfg[] cfgs = new IVsProjectCfg[] { null };
            buildMgr.FindActiveProjectCfg(System.IntPtr.Zero, System.IntPtr.Zero, InteropSafeIVsHierarchy, cfgs);
            if (cfgs[0] == null)
            {
                return null;
            }
            string cfgName = "";
            cfgs[0].get_CanonicalName(out cfgName);
            // cfgName conventionally has form "Configuration|Platform"
			myDebugLogger.LogDebug("<<< Exiting GetCurrentConfigurationName()");
            return new ConfigCanonicalName(cfgName);            
        }

        internal string GetCurrentOutputAssembly()
        {
			myDebugLogger.LogDebug(">>> Entering GetCurrentOutputAssembly()");
            var currentConfigName = GetCurrentConfigurationName();
            if (currentConfigName != null)
            {
                GetProjectOptions(currentConfigName.Value);
                if (options != null)
                    return options.OutputAssembly;
            }
            return null;
        }

        /// <summary>
        /// Overloaded method. Invokes MSBuild using the default configuration and does without logging on the output window pane.
        /// </summary>
        internal BuildResult Build(string target)
        {
            return this.Build(new ConfigCanonicalName(), null, target, null);
        }

        /// <summary>
        /// Overloaded method. Invokes MSBuild using the default configuration and does without logging on the output window pane.
        /// </summary>
        internal BuildResult BuildWithExtraProperties(string target, IEnumerable<KeyValuePair<string, string>> extraProperties)
        {
			myDebugLogger.LogDebug(">>> Entering BuildWithExtraProperties(target={Target},extraProperties={ExtraProperties})", target, extraProperties);
			myDebugLogger.LogDebug("<<< Exiting BuildWithExtraProperties(target={Target},extraProperties={ExtraProperties})", target, extraProperties);
            return this.Build(new ConfigCanonicalName(), null, target, extraProperties);
        }

        /// <summary>
        /// Overloaded method. Invokes MSBuild using the default configuration.
        /// </summary>
        internal BuildResult BuildToOutput(string target, IVsOutputWindowPane output, IEnumerable<KeyValuePair<string, string>> extraProperties)
        {
			myDebugLogger.LogDebug(">>> Entering BuildToOutput(target={Target},output={Output},extraProperties={ExtraProperties})", target, output, extraProperties);
			myDebugLogger.LogDebug("<<< Exiting BuildToOutput(target={Target},output={Output},extraProperties={ExtraProperties})", target, output, extraProperties);
            return this.Build(new ConfigCanonicalName(), output, target, extraProperties);
        }

        /// <summary>
        /// Get value of Project property
        /// </summary>
        /// <param name="propertyName">Name of Property to retrieve</param>
        /// <returns>Value of property</returns>
        public string GetProjectProperty(string propertyName)
        {
            return this.GetProjectProperty(propertyName, true);
        }

        public void ReevaluateBuildProjectIfNecessary()
        {
			myDebugLogger.LogDebug(">>> Entering ReevaluateBuildProjectIfNecessary()");
            // skip reevaluation when in BatchUpdate mode - ReevaluateIfNecessary will be called from EndBatchUpdate
            if (!isInBatchUpdate && BuildProject != null)
            {
                BuildProject.ReevaluateIfNecessary();
            }
			myDebugLogger.LogDebug("<<< Exiting ReevaluateBuildProjectIfNecessary()");
        }

        /// <summary>
        /// Set dirty state of project
        /// </summary>
        /// <param name="value">boolean value indicating dirty state</param>
        public void SetProjectFileDirty(bool value)
        {
			myDebugLogger.LogDebug(">>> Entering SetProjectFileDirty(value={Value})", value);
            this.options = null;
            //this.projectInstance = null;
			myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): this.options → {Arg1}", value, this.options);
			myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): options → {Options}", value, options);
            ReevaluateBuildProjectIfNecessary();
            this.isDirty = value;
			myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): isDirty → {IsDirty}", value, isDirty);
			myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): this.isDirty → {Arg1}", value, this.isDirty);
            if (this.isDirty)
            {
                this.lastModifiedTime = DateTime.UtcNow;
				myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): lastModifiedTime → {LastModifiedTime}", value, lastModifiedTime);
				myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): this.lastModifiedTime → {Arg1}", value, this.lastModifiedTime);
                this.buildIsPrepared = false;
            }
			myDebugLogger.LogDebug("SetProjectFileDirty(value={Value}): this.buildIsPrepared → {Arg1}", value, this.buildIsPrepared);
			myDebugLogger.LogDebug("<<< Exiting SetProjectFileDirty(value={Value})", value);
        }

        /// <summary>
        /// Get output assembly for a specific configuration name
        /// </summary>
        /// <param name="configCanonicalName">Name of configuration</param>
        /// <returns>Name of output assembly</returns>
        internal string GetOutputAssembly(ConfigCanonicalName configCanonicalName)
        {
			myDebugLogger.LogDebug(">>> Entering GetOutputAssembly(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
            ProjectOptions options = this.GetProjectOptions(configCanonicalName);

			myDebugLogger.LogDebug("GetOutputAssembly(configCanonicalName={ConfigCanonicalName}): options → {Options}", configCanonicalName, options);
			myDebugLogger.LogDebug("<<< Exiting GetOutputAssembly(configCanonicalName={ConfigCanonicalName})", configCanonicalName);
            return options.OutputAssembly;
        }

        /// <summary>
        /// Get Node from ItemID.
        /// </summary>
        /// <param name="itemId">ItemID for the requested node</param>
        /// <returns>Node if found</returns>
        public HierarchyNode NodeFromItemId(uint itemId)
        {
			myDebugLogger.LogDebug(">>> Entering NodeFromItemId(itemId={ItemId})", itemId);
            if (VSConstants.VSITEMID_ROOT == itemId)
            {
                return this;
            }
            else if (VSConstants.VSITEMID_NIL == itemId)
            {
                return null;
            }
            else if (VSConstants.VSITEMID_SELECTION == itemId)
            {
				myDebugLogger.LogWarning("Throwing NotImplementedException from NodeFromItemId(itemId={ItemId})", itemId);
			myDebugLogger.LogDebug("<<< Exiting NodeFromItemId(itemId={ItemId})", itemId);
                throw new NotImplementedException();
            }

            return (HierarchyNode)this.ItemIdMap[itemId];
        }

        /// <summary>
        /// This method return new project element, and add new MSBuild item to the project/build hierarchy
        /// </summary>
        /// <param name="file">file name</param>
        /// <param name="itemType">MSBuild item type</param>
        /// <returns>new project element</returns>
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Ms")]
        internal ProjectElement CreateMsBuildFileItem(string file, string itemType)
        {
			myDebugLogger.LogDebug(">>> Entering CreateMsBuildFileItem(file={File},itemType={ItemType})", file, itemType);
			myDebugLogger.LogDebug("<<< Exiting CreateMsBuildFileItem(file={File},itemType={ItemType})", file, itemType);
            return new ProjectElement(this, file, itemType);
        }

        /// <summary>
        /// This method returns new project element based on existing MSBuild item. It does not modify/add project/build hierarchy at all.
        /// </summary>
        /// <param name="item">MSBuild item instance</param>
        /// <returns>wrapping project element</returns>
        internal ProjectElement GetProjectElement(Microsoft.Build.Evaluation.ProjectItem item)
        {
			myDebugLogger.LogDebug(">>> Entering GetProjectElement(item={Item})", item);
			myDebugLogger.LogDebug("<<< Exiting GetProjectElement(item={Item})", item);
            return new ProjectElement(this, item, false);
        }

        /// <summary>
        /// Create FolderNode from Path
        /// </summary>
        /// <param name="path">Path to folder</param>
        /// <returns>FolderNode created that can be added to the hierarchy</returns>
        internal FolderNode CreateFolderNode(string path)
        {
            ProjectElement item = this.AddFolderToMsBuild(path);
            FolderNode folderNode = CreateFolderNode(path, item);
			myDebugLogger.LogDebug("CreateFolderNode(path={Path}): item → {Item}", path, item);
            return folderNode;
        }

        /// <summary>
        /// Verify if the file can be written to.
        /// Return false if the file is read only and/or not checked out
        /// and the user did not give permission to change it.
        /// Note that exact behavior can also be affected based on the SCC
        /// settings under Tools->Options.
        /// </summary>
        internal bool QueryEditProjectFile(bool suppressUI)
        {
			myDebugLogger.LogDebug(">>> Entering QueryEditProjectFile(suppressUI={SuppressUI})", suppressUI);
            bool result = true;
            if (this.site == null)
            {
                // We're already zombied. Better return FALSE.
                result = false;
            }
            else if (this.disableQueryEdit)
            {
                return true;
            }
            else
            {
                IVsQueryEditQuerySave2 queryEditQuerySave = this.GetService(typeof(SVsQueryEditQuerySave)) as IVsQueryEditQuerySave2;
				myDebugLogger.LogDebug("QueryEditProjectFile(suppressUI={SuppressUI}): queryEditQuerySave → {QueryEditQuerySave}", suppressUI, queryEditQuerySave);
                if (queryEditQuerySave != null)
                {   // Project path depends on server/client project
                    string path = this.filename;

                    tagVSQueryEditFlags qef = tagVSQueryEditFlags.QEF_AllowInMemoryEdits;
                    if (suppressUI)
                        qef |= tagVSQueryEditFlags.QEF_SilentMode;

                    // If we are debugging, we want to prevent our project from being reloaded. To 
                    // do this, we pass the QEF_NoReload flag
                    if (!Utilities.IsVisualStudioInDesignMode(this.Site))
                        qef |= tagVSQueryEditFlags.QEF_NoReload;

                    uint verdict;
                    uint moreInfo;
                    string[] files = new string[1];
                    files[0] = path;
                    uint[] flags = new uint[1];
                    VSQEQS_FILE_ATTRIBUTE_DATA[] attributes = new VSQEQS_FILE_ATTRIBUTE_DATA[1];
                    int hr = queryEditQuerySave.QueryEditFiles(
                                    (uint)qef,
                                    1, // 1 file
                                    files, // array of files
                                    flags, // no per file flags
                                    attributes, // no per file attributes
                                    out verdict,
                                    out moreInfo /* ignore additional results */);

                    tagVSQueryEditResult qer = (tagVSQueryEditResult)verdict;
                    if (ErrorHandler.Failed(hr) || (qer != tagVSQueryEditResult.QER_EditOK))
                    {
                        if (!suppressUI && !Utilities.IsInAutomationFunction(this.Site))
                        {
                            string message = SR.GetString(SR.CancelQueryEdit, path);
							myDebugLogger.LogDebug("QueryEditProjectFile(suppressUI={SuppressUI}): message → {Message}", suppressUI, message);
                            string title = string.Empty;
                            OLEMSGICON icon = OLEMSGICON.OLEMSGICON_CRITICAL;
                            OLEMSGBUTTON buttons = OLEMSGBUTTON.OLEMSGBUTTON_OK;
                            OLEMSGDEFBUTTON defaultButton = OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST;
                            VsShellUtilities.ShowMessageBox(this.Site, title, message, icon, buttons, defaultButton);
                        }
                        result = false;
                    }
                }
            }
			myDebugLogger.LogDebug("<<< Exiting QueryEditProjectFile(suppressUI={SuppressUI})", suppressUI);
            return result;
        }

        /// <summary>
        /// Given a node determines what is the directory that can accept files.
        /// If the node is a FolderNode than it is the Url of the Folder.
        /// If the node is a ProjectNode it is the project folder.
        /// Otherwise (such as FileNode subitem) it delegate the resolution to the parent node.
        /// </summary>
        public string GetBaseDirectoryForAddingFiles(HierarchyNode nodeToAddFile)
        {
			myDebugLogger.LogDebug(">>> Entering GetBaseDirectoryForAddingFiles(nodeToAddFile={NodeToAddFile})", nodeToAddFile);
            string baseDir = String.Empty;

			myDebugLogger.LogDebug("GetBaseDirectoryForAddingFiles(nodeToAddFile={NodeToAddFile}): baseDir → {BaseDir}", nodeToAddFile, baseDir);
            if (nodeToAddFile is FolderNode)
            {
                baseDir = nodeToAddFile.Url;
            }
            else if (nodeToAddFile is ProjectNode)
            {
                baseDir = this.ProjectFolder;
            }
            else if (nodeToAddFile != null)
            {
                baseDir = GetBaseDirectoryForAddingFiles(nodeToAddFile.Parent);
            }

			myDebugLogger.LogDebug("<<< Exiting GetBaseDirectoryForAddingFiles(nodeToAddFile={NodeToAddFile})", nodeToAddFile);
            return baseDir;
        }

        /// <summary>
        /// For public use only.
        /// This creates a copy of an existing configuration and add it to the project.
        /// Caller should change the condition on the PropertyGroup.
        /// If derived class want to accomplish this, they should call ConfigProvider.AddCfgsOfCfgName()
        /// It is expected that in the future MSBuild will have support for this so we don't have to
        /// do it manually.
        /// </summary>
        /// <param name="group">PropertyGroup to clone</param>
        /// <returns></returns>
        public Microsoft.Build.Construction.ProjectPropertyGroupElement ClonePropertyGroup(Microsoft.Build.Construction.ProjectPropertyGroupElement group)
        {
			myDebugLogger.LogDebug(">>> Entering ClonePropertyGroup(group={Group})", group);
            // Create a new (empty) PropertyGroup
            Microsoft.Build.Construction.ProjectPropertyGroupElement newPropertyGroup = this.buildProject.Xml.AddPropertyGroup();
			myDebugLogger.LogDebug("ClonePropertyGroup(group={Group}): newPropertyGroup → {NewPropertyGroup}", group, newPropertyGroup);

            // Now copy everything from the group we are trying to clone to the group we are creating
            if (!String.IsNullOrEmpty(group.Condition))
                newPropertyGroup.Condition = group.Condition;
				myDebugLogger.LogDebug("ClonePropertyGroup(group={Group}): newPropertyGroup.Condition → {Arg1}", group, newPropertyGroup.Condition);
            foreach (Microsoft.Build.Construction.ProjectPropertyElement prop in group.Properties)
            {
                Microsoft.Build.Construction.ProjectPropertyElement newProperty = newPropertyGroup.AddProperty(prop.Name, prop.Value);
				myDebugLogger.LogDebug("ClonePropertyGroup(group={Group}): newProperty → {NewProperty}", group, newProperty);
                if (!String.IsNullOrEmpty(prop.Condition))
                    newProperty.Condition = prop.Condition;
					myDebugLogger.LogDebug("ClonePropertyGroup(group={Group}): newProperty.Condition → {Arg1}", group, newProperty.Condition);
            }

            SetProjectFileDirty(true);

			myDebugLogger.LogDebug("<<< Exiting ClonePropertyGroup(group={Group})", group);
            return newPropertyGroup;
        }

        /// <summary>
        /// Register the project with the Scc manager.
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "Scc")]
        public void RegisterSccProject()
        {
		myDebugLogger.LogDebug(">>> Entering RegisterSccProject()");

            if (this.IsSccDisabled || this.isRegisteredWithScc || String.IsNullOrEmpty(this.sccProjectName))
            {
                return;
            }

            IVsSccManager2 sccManager = this.Site.GetService(typeof(SVsSccManager)) as IVsSccManager2;
			myDebugLogger.LogDebug("RegisterSccProject(): sccManager → {SccManager}", sccManager);

            if (sccManager != null)
            {
                ErrorHandler.ThrowOnFailure(sccManager.RegisterSccProject(this.InteropSafeIVsSccProject2, this.sccProjectName, this.sccAuxPath, this.sccLocalPath, this.sccProvider));

                this.isRegisteredWithScc = true;
				myDebugLogger.LogDebug("RegisterSccProject(): this.isRegisteredWithScc → {Arg0}", this.isRegisteredWithScc);
            }
			myDebugLogger.LogDebug("<<< Exiting RegisterSccProject()");
        }

        /// <summary>
        ///  Unregisters us from the SCC manager
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1702:CompoundWordsShouldBeCasedCorrectly", MessageId = "UnRegister")]
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Un")]
        public void UnRegisterProject()
        {
			myDebugLogger.LogDebug(">>> Entering UnRegisterProject()");
            if (this.IsSccDisabled || !this.isRegisteredWithScc)
            {
                return;
            }

            IVsSccManager2 sccManager = this.Site.GetService(typeof(SVsSccManager)) as IVsSccManager2;
			myDebugLogger.LogDebug("UnRegisterProject(): sccManager → {SccManager}", sccManager);

            if (sccManager != null)
            {
                ErrorHandler.ThrowOnFailure(sccManager.UnregisterSccProject(this.InteropSafeIVsSccProject2));
                this.isRegisteredWithScc = false;
				myDebugLogger.LogDebug("UnRegisterProject(): this.isRegisteredWithScc → {Arg0}", this.isRegisteredWithScc);
            }
			myDebugLogger.LogDebug("<<< Exiting UnRegisterProject()");
        }

        /// <summary>
        /// Get the CATID corresponding to the specified type.
        /// </summary>
        /// <param name="type">Type of the object for which you want the CATID</param>
        /// <returns>CATID</returns>
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "CATID")]
        public Guid GetCATIDForType(Type type)
        {
			myDebugLogger.LogDebug(">>> Entering GetCATIDForType(type={Type})", type);
            if (type == null)
				myDebugLogger.LogWarning("Throwing ArgumentNullException from GetCATIDForType(type={Type})", type);
                throw new ArgumentNullException("type");

            if (catidMapping.ContainsKey(type))
                return catidMapping[type];
            // If you get here and you want your object to be extensible, then add a call to AddCATIDMapping() in your project constructor
            return Guid.Empty;
        }

        /// <summary>
        /// This is used to specify a CATID corresponding to a BrowseObject or an ExtObject.
        /// The CATID can be any GUID you choose. For types which are your owns, you could use
        /// their type GUID, while for other types (such as those provided in the MPF) you should
        /// provide a different GUID.
        /// </summary>
        /// <param name="type">Type of the extensible object</param>
        /// <param name="catid">GUID that extender can use to uniquely identify your object type</param>
        [SuppressMessage("Microsoft.Naming", "CA1704:IdentifiersShouldBeSpelledCorrectly", MessageId = "catid")]
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "CATID")]
        public void AddCATIDMapping(Type type, Guid catid)
        {
			myDebugLogger.LogDebug(">>> Entering AddCATIDMapping(type={Type},catid={Catid})", type, catid);
            catidMapping.Add(type, catid);
			myDebugLogger.LogDebug("<<< Exiting AddCATIDMapping(type={Type},catid={Catid})", type, catid);
        }

        /// <summary>
        /// Initialize an object with an XML fragment.
        /// </summary>
        /// <param name="persistXmlFragment">Object that support being initialized with an XML fragment</param>
        /// <param name="configName">Name of the configuration being initialized, null if it is the project</param>
        public void LoadXmlFragment(IPersistXMLFragment persistXmlFragment, string configName)
        {
			myDebugLogger.LogDebug(">>> Entering LoadXmlFragment(persistXmlFragment={PersistXmlFragment},configName={ConfigName})", persistXmlFragment, configName);
            if (xmlFragments == null)
            {
                // Retrieve the xml fragments from MSBuild
                xmlFragments = new XmlDocument();
                xmlFragments.XmlResolver = null;
				myDebugLogger.LogDebug("LoadXmlFragment(persistXmlFragment={PersistXmlFragment},configName={ConfigName}): xmlFragments → {XmlFragments}", persistXmlFragment, configName, xmlFragments);
				myDebugLogger.LogDebug("LoadXmlFragment(persistXmlFragment={PersistXmlFragment},configName={ConfigName}): xmlFragments.XmlResolver → {Arg2}", persistXmlFragment, configName, xmlFragments.XmlResolver);
                var ext = GetProjectExtensions();
				myDebugLogger.LogDebug("LoadXmlFragment(persistXmlFragment={PersistXmlFragment},configName={ConfigName}): ext → {Ext}", persistXmlFragment, configName, ext);
                string fragments = ext != null ? ext[ProjectFileConstants.VisualStudio] : null; 
				myDebugLogger.LogDebug("LoadXmlFragment(persistXmlFragment={PersistXmlFragment},configName={ConfigName}): fragments → {Fragments}", persistXmlFragment, configName, fragments);
                if (!String.IsNullOrEmpty(fragments))
                {
                    fragments = String.Format(CultureInfo.InvariantCulture, "<root>{0}</root>", fragments);
					myDebugLogger.LogDebug("<<< Exiting LoadXmlFragment(persistXmlFragment={PersistXmlFragment},configName={ConfigName})", persistXmlFragment, configName);
                    using(StringReader stream = new StringReader(fragments))
                    using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    {
                        xmlFragments.Load(reader);
                    }
                }
            }

            // We need to loop through all the flavors
            string flavorsGuid;
            ErrorHandler.ThrowOnFailure(((IVsAggregatableProject)this).GetAggregateProjectTypeGuids(out flavorsGuid));
            foreach (Guid flavor in Utilities.GuidsArrayFromSemicolonDelimitedStringOfGuids(flavorsGuid))
            {
                // Look for a matching fragment
                string flavorGuidString = flavor.ToString("B");
                string fragment = null;
                XmlNode node = null;
                if (xmlFragments.FirstChild != null)
                {
                    foreach (XmlNode child in xmlFragments.FirstChild.ChildNodes)
                    {
                        if (child.Attributes.Count > 0)
                        {
                            string guid = String.Empty;
                            string configuration = String.Empty;
                            if (child.Attributes[ProjectFileConstants.Guid] != null)
                                guid = child.Attributes[ProjectFileConstants.Guid].Value;
                            if (child.Attributes[ProjectFileConstants.Configuration] != null)
                                configuration = child.Attributes[ProjectFileConstants.Configuration].Value;

                            if (String.Compare(child.Name, ProjectFileConstants.FlavorProperties, StringComparison.OrdinalIgnoreCase) == 0
                                    && String.Compare(guid, flavorGuidString, StringComparison.OrdinalIgnoreCase) == 0
                                    && ((String.IsNullOrEmpty(configName) && String.IsNullOrEmpty(configuration))
                                        || (String.Compare(configuration, configName, StringComparison.OrdinalIgnoreCase) == 0)))
                            {
                                // we found the matching fragment
                                fragment = child.InnerXml;
                                node = child;
                                break;
                            }
                        }
                    }
                }

                Guid flavorGuid = flavor;
                if (String.IsNullOrEmpty(fragment))
                {
                    // the fragment was not found so init with default values
                    ErrorHandler.ThrowOnFailure(persistXmlFragment.InitNew(ref flavorGuid, (uint)_PersistStorageType.PST_PROJECT_FILE));
                    // While we don't yet support user files, our flavors might, so we will store that in the project file until then
                    // TODO: Refactor this code when we support user files
                    ErrorHandler.ThrowOnFailure(persistXmlFragment.InitNew(ref flavorGuid, (uint)_PersistStorageType.PST_USER_FILE));
                }
                else
                {
                    ErrorHandler.ThrowOnFailure(persistXmlFragment.Load(ref flavorGuid, (uint)_PersistStorageType.PST_PROJECT_FILE, fragment));
                    // While we don't yet support user files, our flavors might, so we will store that in the project file until then
                    // TODO: Refactor this code when we support user files
                    if (node.NextSibling != null && node.NextSibling.Attributes[ProjectFileConstants.User] != null)
                        ErrorHandler.ThrowOnFailure(persistXmlFragment.Load(ref flavorGuid, (uint)_PersistStorageType.PST_USER_FILE, node.NextSibling.InnerXml));
                }
            }
        }

        /// <summary>
        /// Retrieve all XML fragments that need to be saved from the flavors and store the information in msbuild.
        /// </summary>
        [SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "XML")]
        public void PersistXMLFragments()
        {
			myDebugLogger.LogDebug(">>> Entering PersistXMLFragments()");
            if (this.IsFlavorDirty() != 0)
            {
                XmlDocument doc = new XmlDocument();
				myDebugLogger.LogDebug("PersistXMLFragments(): doc → {Doc}", doc);
                XmlElement root = doc.CreateElement("ROOT");
				myDebugLogger.LogWarning("PersistXMLFragments(): root → {Root}", root);

                // We will need the list of configuration inside the loop, so get it before entering the loop
                uint[] count = new uint[1];
                IVsCfg[] configs = null;
                int hr = this.ConfigProvider.GetCfgs(0, null, count, null);
				myDebugLogger.LogDebug("PersistXMLFragments(): hr → {Hr}", hr);
                if (ErrorHandler.Succeeded(hr) && count[0] > 0)
                {
                    configs = new IVsCfg[count[0]];
                    hr = this.ConfigProvider.GetCfgs((uint)configs.Length, configs, count, null);
                    if (ErrorHandler.Failed(hr))
                        count[0] = 0;
                }
                if (count[0] == 0)
                    configs = new IVsCfg[0];

                // We need to loop through all the flavors
                string flavorsGuid;
                ErrorHandler.ThrowOnFailure(((IVsAggregatableProject)this).GetAggregateProjectTypeGuids(out flavorsGuid));
                foreach (Guid flavor in Utilities.GuidsArrayFromSemicolonDelimitedStringOfGuids(flavorsGuid))
                {
                    IVsHierarchy outerHierarchy = this.InteropSafeIVsHierarchy;
                    // First check the project
                    if (outerHierarchy is IPersistXMLFragment)
                    {
                        // Retrieve the XML fragment
                        string fragment = string.Empty;
						myDebugLogger.LogDebug("PersistXMLFragments(): fragment → {Fragment}", fragment);
                        Guid flavorGuid = flavor;
                        ErrorHandler.ThrowOnFailure(((IPersistXMLFragment)outerHierarchy).Save(ref flavorGuid, (uint)_PersistStorageType.PST_PROJECT_FILE, out fragment, 1));
                        if (!String.IsNullOrEmpty(fragment))
                        {
                            // Add the fragment to our XML
                            WrapXmlFragment(doc, root, flavor, null, fragment);
                        }
                        // While we don't yet support user files, our flavors might, so we will store that in the project file until then
                        // TODO: Refactor this code when we support user files
                        fragment = String.Empty;
                        ErrorHandler.ThrowOnFailure(((IPersistXMLFragment)outerHierarchy).Save(ref flavorGuid, (uint)_PersistStorageType.PST_USER_FILE, out fragment, 1));
                        if (!String.IsNullOrEmpty(fragment))
                        {
                            // Add the fragment to our XML
                            XmlElement node = WrapXmlFragment(doc, root, flavor, null, fragment);
							myDebugLogger.LogDebug("PersistXMLFragments(): node → {Node}", node);
                            node.Attributes.Append(doc.CreateAttribute(ProjectFileConstants.User));
                        }
                    }

                    // Then look at the configurations
                    foreach (IVsCfg config in configs)
                    {
                        // Get the fragment for this flavor/config pair
                        string fragment;
                        ErrorHandler.ThrowOnFailure(((ProjectConfig)config).GetXmlFragment(flavor, _PersistStorageType.PST_PROJECT_FILE, out fragment));
                        if (!String.IsNullOrEmpty(fragment))
                        {
                            string configName;
                            config.get_DisplayName(out configName);
                            WrapXmlFragment(doc, root, flavor, configName, fragment);
                        }
                    }
                }
                if (root.ChildNodes != null && root.ChildNodes.Count > 0)
                {
                    // Save our XML (this is only the non-build information for each flavor) in msbuild
                    SetProjectExtensions(ProjectFileConstants.VisualStudio, root.InnerXml.ToString());
                }
            }
			myDebugLogger.LogDebug("<<< Exiting PersistXMLFragments()");
        }

        //=================================================================================

        public virtual int GetCfgProvider(out IVsCfgProvider p)
        {
			myDebugLogger.LogDebug(">>> Entering GetCfgProvider()");
            CCITracing.TraceCall();
            // Be sure to call the property here since that is doing a polymorphic ProjectConfig creation.
            p = this.ConfigProvider;
			myDebugLogger.LogDebug("<<< Exiting GetCfgProvider()");
            return (p == null ? VSConstants.E_NOTIMPL : VSConstants.S_OK);
        }

        public int GetClassID(out Guid clsid)
        {
			myDebugLogger.LogDebug(">>> Entering GetClassID()");
            clsid = this.ProjectGuid;
			myDebugLogger.LogDebug("GetClassID(): clsid → {Clsid}", clsid);
			myDebugLogger.LogDebug("<<< Exiting GetClassID()");
            return VSConstants.S_OK;
        }

        int IPersistFileFormat.GetClassID(out Guid clsid)
        {
            clsid = this.ProjectGuid;
            return VSConstants.S_OK;
        }

        public virtual int GetCurFile(out string name, out uint formatIndex)
        {
			myDebugLogger.LogDebug(">>> Entering GetCurFile()");
            name = this.filename;
            formatIndex = 0;
			myDebugLogger.LogDebug("GetCurFile(): name → {Name}", name);
			myDebugLogger.LogDebug("GetCurFile(): formatIndex → {FormatIndex}", formatIndex);
			myDebugLogger.LogDebug("<<< Exiting GetCurFile()");
            return VSConstants.S_OK;
        }

        public virtual int GetFormatList(out string formatlist)
        {
			myDebugLogger.LogDebug(">>> Entering GetFormatList()");
            formatlist = String.Empty;
			myDebugLogger.LogDebug("GetFormatList(): formatlist → {Formatlist}", formatlist);
			myDebugLogger.LogDebug("<<< Exiting GetFormatList()");
            return VSConstants.S_OK;
        }

        public virtual int InitNew(uint formatIndex)
        {
			myDebugLogger.LogDebug(">>> Entering InitNew(formatIndex={FormatIndex})", formatIndex);
			myDebugLogger.LogDebug("<<< Exiting InitNew(formatIndex={FormatIndex})", formatIndex);
            return VSConstants.S_OK;
        }

        public virtual int IsDirty(out int isDirty)
        {
			myDebugLogger.LogDebug(">>> Entering IsDirty()");
            isDirty = 0;
            if (this.buildProject.IsDirty || this.IsProjectFileDirty)
            {
                isDirty = 1;
                return VSConstants.S_OK;
            }

            isDirty = IsFlavorDirty();

			myDebugLogger.LogDebug("<<< Exiting IsDirty()");
            return VSConstants.S_OK;
        }

        public int IsFlavorDirty()
        {
			myDebugLogger.LogDebug(">>> Entering IsFlavorDirty()");
            int isDirty = 0;
            // See if one of our flavor consider us dirty
			myDebugLogger.LogDebug("IsFlavorDirty(): isDirty → {IsDirty}", isDirty);
            IVsHierarchy outerHierarchy = this.InteropSafeIVsHierarchy;
            if (outerHierarchy is IPersistXMLFragment)
            {
                // First check the project
                ((IPersistXMLFragment)outerHierarchy).IsFragmentDirty((uint)_PersistStorageType.PST_PROJECT_FILE, out isDirty);
                // While we don't yet support user files, our flavors might, so we will store that in the project file until then
                // TODO: Refactor this code when we support user files
                if (isDirty == 0)
                    ((IPersistXMLFragment)outerHierarchy).IsFragmentDirty((uint)_PersistStorageType.PST_USER_FILE, out isDirty);
            }
            if (isDirty == 0)
            {
                // Then look at the configurations
                uint[] count = new uint[1];
                int hr = this.ConfigProvider.GetCfgs(0, null, count, null);
				myDebugLogger.LogDebug("IsFlavorDirty(): hr → {Hr}", hr);
                if (ErrorHandler.Succeeded(hr) && count[0] > 0)
                {
                    // We need to loop through the configurations
                    IVsCfg[] configs = new IVsCfg[count[0]];
                    hr = this.ConfigProvider.GetCfgs((uint)configs.Length, configs, count, null);
                    Debug.Assert(ErrorHandler.Succeeded(hr), "failed to retrieve configurations");
                    foreach (IVsCfg config in configs)
                    {
                        isDirty = ((ProjectConfig)config).IsFlavorDirty(_PersistStorageType.PST_PROJECT_FILE);
                        if (isDirty != 0)
                            break;
                    }
                }
            }
			myDebugLogger.LogDebug("<<< Exiting IsFlavorDirty()");
            return isDirty;
        }

        public virtual int Load(string fileName, uint mode, int readOnly)
        {
			myDebugLogger.LogDebug(">>> Entering Load(fileName={FileName},mode={Mode},readOnly={ReadOnly})", fileName, mode, readOnly);
            this.filename = fileName;
            this.Reload();
			myDebugLogger.LogDebug("Load(fileName={FileName},mode={Mode},readOnly={ReadOnly}): this.filename → {Arg3}", fileName, mode, readOnly, this.filename);
			myDebugLogger.LogDebug("<<< Exiting Load(fileName={FileName},mode={Mode},readOnly={ReadOnly})", fileName, mode, readOnly);
            return VSConstants.S_OK;
        }

        public virtual int Save(string fileToBeSaved, int remember, uint formatIndex)
        {
		myDebugLogger.LogDebug(">>> Entering Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex})", fileToBeSaved, remember, formatIndex);

            // The file name can be null. Then try to use the Url.
            string tempFileToBeSaved = fileToBeSaved;
			myDebugLogger.LogDebug("Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex}): tempFileToBeSaved → {TempFileToBeSaved}", fileToBeSaved, remember, formatIndex, tempFileToBeSaved);
            if (String.IsNullOrEmpty(tempFileToBeSaved) && !String.IsNullOrEmpty(this.Url))
            {
                tempFileToBeSaved = this.Url;
            }

            if (String.IsNullOrEmpty(tempFileToBeSaved))
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex})", fileToBeSaved, remember, formatIndex);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "fileToBeSaved");
            }

            bool setProjectFileDirtyAfterSave = false;
			myDebugLogger.LogDebug("Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex}): setProjectFileDirtyAfterSave → {SetProjectFileDirtyAfterSave}", fileToBeSaved, remember, formatIndex, setProjectFileDirtyAfterSave);
            if (remember == 0)
            {
                setProjectFileDirtyAfterSave = this.IsProjectFileDirty;
            }

            // Update the project with the latest flavor data (if needed)
            PersistXMLFragments();

            int result = VSConstants.S_OK;
			myDebugLogger.LogDebug("Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex}): result → {Result}", fileToBeSaved, remember, formatIndex, result);
            bool saveAs = true;
			myDebugLogger.LogDebug("Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex}): saveAs → {SaveAs}", fileToBeSaved, remember, formatIndex, saveAs);
            if (NativeMethods.IsSamePath(tempFileToBeSaved, this.filename))
            {
                saveAs = false;
            }
            if (!saveAs)
            {
                SuspendFileChanges fileChanges = new SuspendFileChanges(this.Site, this.filename);
				myDebugLogger.LogDebug("Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex}): fileChanges → {FileChanges}", fileToBeSaved, remember, formatIndex, fileChanges);
                fileChanges.Suspend();
                try 
                {
                    this.buildProject.Save(tempFileToBeSaved);
                    this.SetProjectFileDirty(false);
                }
                finally
                {
                    fileChanges.Resume();
                }
            }
            else
            {
                result = this.SaveAs(tempFileToBeSaved, remember == 0);
                if (result != VSConstants.OLE_E_PROMPTSAVECANCELLED)
                {
                    ErrorHandler.ThrowOnFailure(result);
                }

            }

            if (setProjectFileDirtyAfterSave)
            {
                this.SetProjectFileDirty(true);
            }

			myDebugLogger.LogDebug("<<< Exiting Save(fileToBeSaved={FileToBeSaved},remember={Remember},formatIndex={FormatIndex})", fileToBeSaved, remember, formatIndex);
            return result;
        }

        public virtual int SaveCompleted(string filename)
        {
			myDebugLogger.LogDebug(">>> Entering SaveCompleted(filename={Filename})", filename);
            // TODO: turn file watcher back on.
			myDebugLogger.LogDebug("<<< Exiting SaveCompleted(filename={Filename})", filename);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Callback from the additem dialog. Deals with adding new and existing items
        /// </summary>
        public virtual int GetMkDocument(uint itemId, out string mkDoc)
        {
            mkDoc = null;
            if (itemId == VSConstants.VSITEMID_SELECTION)
            {
                return VSConstants.E_UNEXPECTED;
            }

            HierarchyNode n = this.NodeFromItemId(itemId);
            if (n == null)
            {
                return VSConstants.E_INVALIDARG;
            }

            mkDoc = n.GetMkDocument();

            if (String.IsNullOrEmpty(mkDoc))
            {
                return VSConstants.E_FAIL;
            }

            return VSConstants.S_OK;
        }

        public abstract void MoveFileToBottomIfNoOtherPendingMove(FileNode node);

        public int AddItem(uint itemIdLoc, VSADDITEMOPERATION op, string itemName, uint filesToOpen, string[] files, IntPtr dlgOwner, VSADDRESULT[] result)
        {
			myDebugLogger.LogDebug(">>> Entering AddItem(itemIdLoc={ItemIdLoc},op={Op},itemName={ItemName},filesToOpen={FilesToOpen},files={Files},dlgOwner={DlgOwner},result={Result})", itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, result);
			myDebugLogger.LogDebug("<<< Exiting AddItem(itemIdLoc={ItemIdLoc},op={Op},itemName={ItemName},filesToOpen={FilesToOpen},files={Files},dlgOwner={DlgOwner},result={Result})", itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, result);
            return DoAddItem(itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, result);
        }

        internal int DoAddItem(uint itemIdLoc, VSADDITEMOPERATION op, string itemName, uint filesToOpen, string[] files, IntPtr dlgOwner, VSADDRESULT[] result, AddItemContext addItemContext = AddItemContext.Unknown)
        {
			myDebugLogger.LogDebug(">>> Entering DoAddItem(itemIdLoc={ItemIdLoc},op={Op},itemName={ItemName},filesToOpen={FilesToOpen},files={Files},dlgOwner={DlgOwner},result={Result},addItemContext={AddItemContext})", itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, result, addItemContext);
            // Note that when executing UI actions from the F# project system, any pending 'moves' (for add/add above/add below) are already handled at another level (in Project.fs).
            Guid empty = Guid.Empty;

            // When Adding an item, pass true to let AddItemWithSpecific know to fire the tracker events.
			myDebugLogger.LogDebug("<<< Exiting DoAddItem(itemIdLoc={ItemIdLoc},op={Op},itemName={ItemName},filesToOpen={FilesToOpen},files={Files},dlgOwner={DlgOwner},result={Result},addItemContext={AddItemContext})", itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, result, addItemContext);
            return AddItemWithSpecific(itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, 0, ref empty, null, ref empty, result, true, context: addItemContext);
        }

        /// <summary>
        /// Creates new items in a project, adds existing files to a project, or causes Add Item wizards to be run
        /// </summary>
        /// <param name="itemIdLoc"></param>
        /// <param name="op"></param>
        /// <param name="itemName"></param>
        /// <param name="filesToOpen"></param>
        /// <param name="files">Array of file names. 
        /// If dwAddItemOperation is VSADDITEMOP_CLONEFILE the first item in the array is the name of the file to clone. 
        /// If dwAddItemOperation is VSADDITEMOP_OPENDIRECTORY, the first item in the array is the directory to open. 
        /// If dwAddItemOperation is VSADDITEMOP_RUNWIZARD, the first item is the name of the wizard to run, 
        /// and the second item is the file name the user supplied (same as itemName).</param>
        /// <param name="dlgOwner"></param>
        /// <param name="editorFlags"></param>
        /// <param name="editorType"></param>
        /// <param name="physicalView"></param>
        /// <param name="logicalView"></param>
        /// <param name="result"></param>
        /// <returns>S_OK if it succeeds </returns>
        /// <remarks>The result array is initialized to failure.</remarks>
        public virtual int AddItemWithSpecific(uint itemIdLoc, VSADDITEMOPERATION op, string itemName, uint filesToOpen, string[] files, IntPtr dlgOwner, uint editorFlags, ref Guid editorType, string physicalView, ref Guid logicalView, VSADDRESULT[] result)
        {
			myDebugLogger.LogDebug(">>> Entering AddItemWithSpecific(itemIdLoc={ItemIdLoc},op={Op},itemName={ItemName},filesToOpen={FilesToOpen},files={Files},dlgOwner={DlgOwner},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},result={Result})", itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, editorFlags, editorType, physicalView, logicalView, result);
            // When Adding an item, pass true to let AddItemWithSpecific know to fire the tracker events.
			myDebugLogger.LogDebug("<<< Exiting AddItemWithSpecific(itemIdLoc={ItemIdLoc},op={Op},itemName={ItemName},filesToOpen={FilesToOpen},files={Files},dlgOwner={DlgOwner},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},result={Result})", itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, editorFlags, editorType, physicalView, logicalView, result);
            return AddItemWithSpecific(itemIdLoc, op, itemName, filesToOpen, files, dlgOwner, editorFlags, ref editorType, physicalView, ref logicalView, result, true);
        }

        /// <summary>
        /// Generates Copy Of ... name for a given fileName. <c>baseDir</c> will be containing folder for the result file.
        /// Candidates will look like:
        /// - Copy of fileName
        /// - Copy (2) of fileName etc
        /// </summary>
        private string GenerateCopyOfFileName(string baseDir, string fileName)
        {
			myDebugLogger.LogDebug(">>> Entering GenerateCopyOfFileName(baseDir={BaseDir},fileName={FileName})", baseDir, fileName);
            var candidate = Path.Combine(baseDir, SR.GetString(SR.CopyOf, fileName));
            if (FindChild(candidate) == null)
                return candidate;

            for (var i = 2; ; ++i)
            {
                candidate = Path.Combine(baseDir, SR.GetString(SR.CopyOf2, i, fileName));
                if (FindChild(candidate) == null)
                    return candidate;
            } 
        }

        internal int AddItemWithSpecific(uint itemIdLoc, VSADDITEMOPERATION op, string itemName, uint filesToOpen, string[] files, IntPtr dlgOwner, uint editorFlags, ref Guid editorType, string physicalView, ref Guid logicalView, VSADDRESULT[] result, bool bTrackChanges, Func<uint> getIdOfExistingItem = null, AddItemContext context = AddItemContext.Unknown)
        {
            if (files == null || result == null || files.Length == 0 || result.Length == 0)
            {
                return VSConstants.E_INVALIDARG;
            }

            if (getIdOfExistingItem != null && files.Length != 1)
            {
                // only 1 file can participate in renaming
                return VSConstants.E_INVALIDARG;
            }

            // Locate the node to be the container node for the file(s) being added
            // only projectnode or foldernode and file nodes are valid container nodes
            // We need to locate the parent since the item wizard expects the parent to be passed.
            HierarchyNode n = this.NodeFromItemId(itemIdLoc);
            if (n == null)
            {
                return VSConstants.E_INVALIDARG;
            }

            while (!(n is ProjectNode) && !(n is FolderNode))
            {
                n = n.Parent;
            }
            Debug.Assert(n != null, "We should at this point have either a ProjectNode or FolderNode or a FileNode as a container for the new filenodes");

            // handle link and runwizard operations at this point
            switch (op)
            {
                case VSADDITEMOPERATION.VSADDITEMOP_LINKTOFILE:
                    return AddLinkedItem(n, files, result);

                case VSADDITEMOPERATION.VSADDITEMOP_RUNWIZARD:
                    result[0] = this.RunWizard(n, itemName, files[0], dlgOwner);
                    return VSConstants.S_OK;
            }

            string[] actualFiles = new string[files.Length];


            VSQUERYADDFILEFLAGS[] flags = this.GetQueryAddFileFlags(files);

            string baseDir = this.GetBaseDirectoryForAddingFiles(n);
            // If we did not get a directory for node that is the parent of the item then fail.
            if (String.IsNullOrEmpty(baseDir))
            {
                return VSConstants.E_FAIL;
            }

            // Pre-calculates some paths that we can use when calling CanAddItems
            List<string> filesToAdd = new List<string>();
            for (int index = 0; index < files.Length; index++)
            {
                string newFileName = String.Empty;

                string file = files[index];

                switch (op)
                {
                    case VSADDITEMOPERATION.VSADDITEMOP_CLONEFILE:
                        // New item added. Need to copy template to new location and then add new location 
                        newFileName = Path.Combine(baseDir, itemName);
                        break;

                    case VSADDITEMOPERATION.VSADDITEMOP_OPENFILE:
                        {
                            string fileName = Path.GetFileName(file);
                            
                            if (context == AddItemContext.Paste && FindChild(file) != null)
                            {
                                newFileName = Path.Combine(baseDir, fileName);
                                if (FindChild(newFileName) != null)
                                {
                                    // if we are doing 'Paste' and source file belongs to current project - generate fresh unique name
                                    newFileName = GenerateCopyOfFileName(baseDir, fileName);
                                }
                            }
                            else if (!IsContainedWithinProjectDirectory(file))
                            {
                                // if the file isn't contained within the project directory,
                                // copy it to be a child of the node we're adding to.
                                newFileName = Path.Combine(baseDir, fileName);
                            }
                            else
                            {
                                newFileName = file;
                            }
                        }
                        break;
                }
                filesToAdd.Add(newFileName);
            }

            // Ask tracker objects if we can add files
            if (!this.tracker.CanAddItems(filesToAdd.ToArray(), flags))
            {
                // We were not allowed to add the files
                return VSConstants.E_FAIL;
            }

            if (!this.ProjectMgr.QueryEditProjectFile(false))
            {
                throw Marshal.GetExceptionForHR(VSConstants.OLE_E_PROMPTSAVECANCELLED);
            }

            // Add the files to the hierarchy
            int actualFilesAddedIndex = 0;
            for (int index = 0; index < filesToAdd.Count; index++)
            {
                HierarchyNode child;
                bool overwrite = false;
                string newFileName = filesToAdd[index];

                string file = files[index];
                result[0] = VSADDRESULT.ADDRESULT_Failure;

                child = this.FindChild(newFileName);
                if (child != null)
                {
                    // If the file to be added is an existing file part of the hierarchy then continue.
                    if (NativeMethods.IsSamePath(file, newFileName))
                    {
                        result[0] = VSADDRESULT.ADDRESULT_Cancel;
                        continue;
                    }

                    int canOverWriteExistingItem = this.CanOverwriteExistingItem(file, newFileName);

                    if (canOverWriteExistingItem == (int)OleConstants.OLECMDERR_E_CANCELED)
                    {
                        result[0] = VSADDRESULT.ADDRESULT_Cancel;
                        return canOverWriteExistingItem;
                    }
                    else if (canOverWriteExistingItem == VSConstants.S_OK)
                    {
                        overwrite = true;
                    }
                    else
                    {
                        return canOverWriteExistingItem;
                    }
                }

                // If the file to be added is not in the same path copy it.
                if (NativeMethods.IsSamePath(file, newFileName) == false)
                {
                    if (!overwrite && File.Exists(newFileName))
                    {
                        string message = String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.FileAlreadyExists, CultureInfo.CurrentUICulture), newFileName);
                        string title = string.Empty;
                        OLEMSGICON icon = OLEMSGICON.OLEMSGICON_QUERY;
                        OLEMSGBUTTON buttons = OLEMSGBUTTON.OLEMSGBUTTON_YESNO;
                        OLEMSGDEFBUTTON defaultButton = OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST;
                        int messageboxResult = VsShellUtilities.ShowMessageBox(this.Site, title, message, icon, buttons, defaultButton);
                        if (messageboxResult == NativeMethods.IDNO)
                        {
                            result[0] = VSADDRESULT.ADDRESULT_Cancel;
                            return (int)OleConstants.OLECMDERR_E_CANCELED;
                        }
                    }

                    // Copy the file to the correct location.
                    // We will suppress the file change events to be triggered to this item, since we are going to copy over the existing file and thus we will trigger a file change event. 
                    // We do not want the filechange event to occur in this case, similar that we do not want a file change event to occur when saving a file.
                    IVsFileChangeEx fileChange = this.site.GetService(typeof(SVsFileChangeEx)) as IVsFileChangeEx;
                    if (fileChange == null)
                    {
                        throw new InvalidOperationException();
                    }

                    try
                    {
                        fileChange.IgnoreFile(VSConstants.VSCOOKIE_NIL, newFileName, 1);
                        if (op == VSADDITEMOPERATION.VSADDITEMOP_CLONEFILE)
                        {
                            this.AddFileFromTemplate(file, newFileName);
                        }
                        else
                        {
                            PackageUtilities.CopyUrlToLocal(new Uri(file), newFileName);
                        }
                    }
                    finally
                    {
                        fileChange.IgnoreFile(VSConstants.VSCOOKIE_NIL, newFileName, 0);
                    }
                }

                if (overwrite)
                {
                    this.OverwriteExistingItem(child);
                }
                else
                {
                    if (getIdOfExistingItem != null)
                    {
                        // this is rename operation
                        //Add new filenode/dependentfilenode
                        var existingId = getIdOfExistingItem();
                        this.AddNewFileNodeToHierarchyCore(n, newFileName, existingId);
                    }
                    else
                    {
                        // ordinary add
                        //Add new filenode/dependentfilenode
                        this.AddNewFileNodeToHierarchyCore(n, newFileName);
                    }

                    if (bTrackChanges)
                    {
                        FireAddNodeEvent(newFileName);
                    }
                }

                result[0] = VSADDRESULT.ADDRESULT_Success;
                actualFiles[actualFilesAddedIndex++] = newFileName;
            }

            // Notify listeners that items were appended.
            if (actualFilesAddedIndex > 0)
                n.OnItemsAppended(n);

            //Open files if this was requested through the editorFlags
            bool openFiles = (editorFlags & (uint)__VSSPECIFICEDITORFLAGS.VSSPECIFICEDITOR_DoOpen) != 0;
            if (openFiles && actualFiles.Length <= filesToOpen)
            {
                for (int i = 0; i < filesToOpen; i++)
                {
                    if (!String.IsNullOrEmpty(actualFiles[i]))
                    {
                        string name = actualFiles[i];
                        HierarchyNode child = this.FindChild(name);
                        Debug.Assert(child != null, "We should have been able to find the new element in the hierarchy");
                        if (child != null)
                        {
                            IVsWindowFrame frame;
                            if (editorType == Guid.Empty)
                            {
                                Guid view = Guid.Empty;
                                ErrorHandler.ThrowOnFailure(this.OpenItem(child.ID, ref view, IntPtr.Zero, out frame));
                            }
                            else
                            {
                                ErrorHandler.ThrowOnFailure(this.OpenItemWithSpecific(child.ID, editorFlags, ref editorType, physicalView, ref logicalView, IntPtr.Zero, out frame));
                            }

                            // Show the window frame in the UI and make it the active window
                            if (frame != null)
                            {
                                ErrorHandler.ThrowOnFailure(frame.Show());
                            }
                        }
                    }
                }
            }

            for (int i = 0; i < actualFilesAddedIndex; ++i)
            {
                string absolutePath = actualFiles[i];
                var fileNode = this.FindChild(absolutePath) as FileNode;
                Debug.Assert(fileNode != null, $"Unable to find added child node {absolutePath}");
                MoveFileToBottomIfNoOtherPendingMove(fileNode);
            }

            return VSConstants.S_OK;
        }

        public virtual int AddLinkedItem(HierarchyNode node, string[] files, VSADDRESULT[] result)
        {
			myDebugLogger.LogDebug(">>> Entering AddLinkedItem(node={Node},files={Files},result={Result})", node, files, result);
            // This is truely outside of our hierarchy so add the node as a link.

            // Check to verify this node isn't already in the hierarchy
            // files[index] will be the absolute location to the linked file
            for (int index = 0; index < files.Length; index++)
            {
                LinkedFileNode linkedNode = this.AddNewFileNodeToHierarchyCore(node, files[index]) as LinkedFileNode;
				myDebugLogger.LogDebug("AddLinkedItem(node={Node},files={Files},result={Result}): linkedNode → {LinkedNode}", node, files, result, linkedNode);
                if (linkedNode == null)
                {
                    return VSConstants.E_FAIL;
                }
                
                if (node == this)
                {
                    // parent we are adding to is project root
                    linkedNode.ItemNode.SetMetadata(ProjectFileConstants.Link, linkedNode.Caption);
                }
                else
                {
                    // parent we are adding to is a sub-folder of the project
                    string relativePathOfParent = node.Url.Substring(Path.GetDirectoryName(this.Url).Length + 1 /*trailing slash*/);
                    linkedNode.ItemNode.SetMetadata(ProjectFileConstants.Link, relativePathOfParent + linkedNode.Caption);
                }
                linkedNode.SetIsLinkedFile(true);
                linkedNode.OnInvalidateItems(node);

                // fire the node added event now that we've set the item metadata
                FireAddNodeEvent(files[index]);

                MoveFileToBottomIfNoOtherPendingMove(linkedNode);

                result[0] = VSADDRESULT.ADDRESULT_Success;
            }
			myDebugLogger.LogDebug("<<< Exiting AddLinkedItem(node={Node},files={Files},result={Result})", node, files, result);
            return VSConstants.S_OK;

        }

        /// <summary>
        /// for now used by add folder. Called on the ROOT, as only the project should need
        /// to implement this.
        /// for folders, called with parent folder, blank extension and blank suggested root
        /// </summary>
        public virtual int GenerateUniqueItemName(uint itemIdLoc, string ext, string suggestedRoot, out string itemName)
        {
			myDebugLogger.LogDebug(">>> Entering GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot})", itemIdLoc, ext, suggestedRoot);
            string rootName = "";
            string extToUse;
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): rootName → {RootName}", itemIdLoc, ext, suggestedRoot, rootName);
            int cb = 1;//force new items to have a number
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): cb → {Cb}", itemIdLoc, ext, suggestedRoot, cb);
            bool found = false;
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): found → {Found}", itemIdLoc, ext, suggestedRoot, found);
            bool fFolderCase = false;
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): fFolderCase → {FFolderCase}", itemIdLoc, ext, suggestedRoot, fFolderCase);
            HierarchyNode parent = this.NodeFromItemId(itemIdLoc);
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): parent → {Parent}", itemIdLoc, ext, suggestedRoot, parent);
            
            if (parent is FileNode)
                parent = parent.Parent;

            extToUse = ext.Trim();
            if (String.Compare(extToUse, ".config", StringComparison.OrdinalIgnoreCase) == 0 ||
                String.Compare(extToUse, ".manifest", StringComparison.OrdinalIgnoreCase) == 0)
            {
				myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): extToUse → {ExtToUse}", itemIdLoc, ext, suggestedRoot, extToUse);
                cb = 0; // For these two extensions, do not have a number.
            }

            suggestedRoot = suggestedRoot.Trim();
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): suggestedRoot → {SuggestedRoot1}", itemIdLoc, ext, suggestedRoot, suggestedRoot);
            if (suggestedRoot.Length == 0)
            {
                // foldercase, we assume... 
                suggestedRoot = "NewFolder";
                fFolderCase = true;
            }

            while (!found)
            {
                rootName = suggestedRoot;
                if (cb > 0)
                    rootName += cb.ToString(CultureInfo.CurrentCulture);

                if (extToUse.Length > 0)
                {
                    rootName += extToUse;
                }

                cb++;
                found = true;
                for (HierarchyNode n = parent.FirstChild; n != null; n = n.NextSibling)
                {
                    if (rootName == n.GetEditLabel())
                    {
                        found = false;
                        break;
                    }

                    //if parent is a folder, we need the whole url
                    string parentFolder = parent.Url;
					myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): parentFolder → {ParentFolder}", itemIdLoc, ext, suggestedRoot, parentFolder);
                    if (parent is ProjectNode)
                        parentFolder = Path.GetDirectoryName(parent.Url);

                    string checkFile = Path.Combine(parentFolder, rootName);

                    if (fFolderCase)
                    {
                        if (Directory.Exists(checkFile))
                        {
                            found = false;
                            break;
                        }
                    }
                    else
                    {
                        if (File.Exists(checkFile))
                        {
                            found = false;
                            break;
                        }
                    }
                }
            }

            itemName = rootName;
			myDebugLogger.LogDebug("GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot}): itemName → {ItemName}", itemIdLoc, ext, suggestedRoot, itemName);
			myDebugLogger.LogDebug("<<< Exiting GenerateUniqueItemName(itemIdLoc={ItemIdLoc},ext={Ext},suggestedRoot={SuggestedRoot})", itemIdLoc, ext, suggestedRoot);
            return VSConstants.S_OK;
        }


        public virtual int GetItemContext(uint itemId, out Microsoft.VisualStudio.OLE.Interop.IServiceProvider psp)
        {
			myDebugLogger.LogDebug(">>> Entering GetItemContext(itemId={ItemId})", itemId);
            CCITracing.TraceCall();
            psp = null;
            HierarchyNode child = this.NodeFromItemId(itemId);
			myDebugLogger.LogDebug("GetItemContext(itemId={ItemId}): child → {Child}", itemId, child);
			myDebugLogger.LogDebug("GetItemContext(itemId={ItemId}): psp → {Psp}", itemId, psp);
            if (child != null)
            {
                psp = child.OleServiceProvider as IOleServiceProvider;
            }
			myDebugLogger.LogDebug("<<< Exiting GetItemContext(itemId={ItemId})", itemId);
            return VSConstants.S_OK;
        }

        public virtual int IsDocumentInProject(string mkDoc, out int found, VSDOCUMENTPRIORITY[] pri, out uint itemId)
        {
			myDebugLogger.LogDebug(">>> Entering IsDocumentInProject(mkDoc={MkDoc},pri={Pri})", mkDoc, pri);
            CCITracing.TraceCall();
            if (pri != null && pri.Length >= 1)
            {
                pri[0] = VSDOCUMENTPRIORITY.DP_Unsupported;
            }
            found = 0;
            itemId = 0;

			myDebugLogger.LogDebug("IsDocumentInProject(mkDoc={MkDoc},pri={Pri}): found → {Found}", mkDoc, pri, found);
			myDebugLogger.LogDebug("IsDocumentInProject(mkDoc={MkDoc},pri={Pri}): itemId → {ItemId}", mkDoc, pri, itemId);
            // If it is the project file just return.
            if (NativeMethods.IsSamePath(mkDoc, this.GetMkDocument()))
            {
                found = 1;
                itemId = VSConstants.VSITEMID_ROOT;
            }
            else
            {
                HierarchyNode child = this.FindChild(mkDoc);
			myDebugLogger.LogDebug("<<< Exiting IsDocumentInProject(mkDoc={MkDoc},pri={Pri})", mkDoc, pri);
				myDebugLogger.LogDebug("IsDocumentInProject(mkDoc={MkDoc},pri={Pri}): child → {Child}", mkDoc, pri, child);

        // 3504: we should only claim nodes that can edit its documents as our documents, so that our OpenItem does not fail for them.
        // Here we needlessly create a document manager, but it looks that IsDocumentInProject is called rarely enough for this not to be a problem,
        // and DocumentManager is not IDisposable, so there is no cleanup involved.
        // REVIEW: Shall we change the monikers (as returned by HierarchyNode.GetMkDocument()) so that for references they are not the paths and are 
        // not equal to referenced assembly/project file path?
                if (child != null && child.GetDocumentManager() != null)
                {
                    found = 1;
                    itemId = child.ID;
                }
            }

            if (found == 1)
            {
                if (pri != null && pri.Length >= 1)
                {
                    pri[0] = VSDOCUMENTPRIORITY.DP_Standard;
                }
            }

            return VSConstants.S_OK;

        }


        public virtual int OpenItem(uint itemId, ref Guid logicalView, IntPtr punkDocDataExisting, out IVsWindowFrame frame)
        {
			myDebugLogger.LogDebug(">>> Entering OpenItem(itemId={ItemId},logicalView={LogicalView},punkDocDataExisting={PunkDocDataExisting})", itemId, logicalView, punkDocDataExisting);
            // Init output params
            frame = null;
			myDebugLogger.LogDebug("OpenItem(itemId={ItemId},logicalView={LogicalView},punkDocDataExisting={PunkDocDataExisting}): frame → {Frame}", itemId, logicalView, punkDocDataExisting, frame);

            HierarchyNode n = this.NodeFromItemId(itemId);
			myDebugLogger.LogDebug("OpenItem(itemId={ItemId},logicalView={LogicalView},punkDocDataExisting={PunkDocDataExisting}): n → {N}", itemId, logicalView, punkDocDataExisting, n);
            if (n == null)
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from OpenItem(itemId={ItemId},logicalView={LogicalView},punkDocDataExisting={PunkDocDataExisting})", itemId, logicalView, punkDocDataExisting);
                throw new ArgumentException(SR.GetString(SR.ParameterMustBeAValidItemId, CultureInfo.CurrentUICulture), "itemId");
            }

            // Delegate to the document manager object that knows how to open the item
            DocumentManager documentManager = n.GetDocumentManager();
			myDebugLogger.LogDebug("OpenItem(itemId={ItemId},logicalView={LogicalView},punkDocDataExisting={PunkDocDataExisting}): documentManager → {DocumentManager}", itemId, logicalView, punkDocDataExisting, documentManager);
            if (documentManager != null)
            {
                return documentManager.Open(ref logicalView, punkDocDataExisting, out frame, WindowFrameShowAction.DontShow);
            }

            // This node does not have an associated document manager and we must fail
			myDebugLogger.LogDebug("<<< Exiting OpenItem(itemId={ItemId},logicalView={LogicalView},punkDocDataExisting={PunkDocDataExisting})", itemId, logicalView, punkDocDataExisting);
            return VSConstants.E_FAIL;
        }


        public virtual int OpenItemWithSpecific(uint itemId, uint editorFlags, ref Guid editorType, string physicalView, ref Guid logicalView, IntPtr docDataExisting, out IVsWindowFrame frame)
        {
			myDebugLogger.LogDebug(">>> Entering OpenItemWithSpecific(itemId={ItemId},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting})", itemId, editorFlags, editorType, physicalView, logicalView, docDataExisting);
            // Init output params
            frame = null;
			myDebugLogger.LogDebug("OpenItemWithSpecific(itemId={ItemId},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting}): frame → {Frame}", itemId, editorFlags, editorType, physicalView, logicalView, docDataExisting, frame);

            HierarchyNode n = this.NodeFromItemId(itemId);
			myDebugLogger.LogDebug("OpenItemWithSpecific(itemId={ItemId},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting}): n → {N}", itemId, editorFlags, editorType, physicalView, logicalView, docDataExisting, n);
            if (n == null)
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from OpenItemWithSpecific(itemId={ItemId},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting})", itemId, editorFlags, editorType, physicalView, logicalView, docDataExisting);
                throw new ArgumentException(SR.GetString(SR.ParameterMustBeAValidItemId, CultureInfo.CurrentUICulture), "itemId");
            }

            // Delegate to the document manager object that knows how to open the item
            DocumentManager documentManager = n.GetDocumentManager();
			myDebugLogger.LogDebug("OpenItemWithSpecific(itemId={ItemId},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting}): documentManager → {DocumentManager}", itemId, editorFlags, editorType, physicalView, logicalView, docDataExisting, documentManager);
            if (documentManager != null)
            {
			myDebugLogger.LogDebug("<<< Exiting OpenItemWithSpecific(itemId={ItemId},editorFlags={EditorFlags},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting})", itemId, editorFlags, editorType, physicalView, logicalView, docDataExisting);
                return documentManager.OpenWithSpecific(editorFlags, ref editorType, physicalView, ref logicalView, docDataExisting, out frame, WindowFrameShowAction.DontShow);
            }

            // This node does not have an associated document manager and we must fail
            return VSConstants.E_FAIL;
        }


        public virtual int RemoveItem(uint reserved, uint itemId, out int result)
        {
			myDebugLogger.LogDebug(">>> Entering RemoveItem(reserved={Reserved},itemId={ItemId})", reserved, itemId);
            HierarchyNode n = this.NodeFromItemId(itemId);
            if (n == null)
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from RemoveItem(reserved={Reserved},itemId={ItemId})", reserved, itemId);
                throw new ArgumentException(SR.GetString(SR.ParameterMustBeAValidItemId, CultureInfo.CurrentUICulture), "itemId");
            }
            n.Remove(removeFromStorage: true, promptSave: false);
            result = 1;
			myDebugLogger.LogDebug("RemoveItem(reserved={Reserved},itemId={ItemId}): result → {Result}", reserved, itemId, result);
			myDebugLogger.LogDebug("<<< Exiting RemoveItem(reserved={Reserved},itemId={ItemId})", reserved, itemId);
            return VSConstants.S_OK;
        }


        public virtual int ReopenItem(uint itemId, ref Guid editorType, string physicalView, ref Guid logicalView, IntPtr docDataExisting, out IVsWindowFrame frame)
        {
			myDebugLogger.LogDebug(">>> Entering ReopenItem(itemId={ItemId},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting})", itemId, editorType, physicalView, logicalView, docDataExisting);
            // Init output params
            frame = null;
			myDebugLogger.LogDebug("ReopenItem(itemId={ItemId},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting}): frame → {Frame}", itemId, editorType, physicalView, logicalView, docDataExisting, frame);

            HierarchyNode n = this.NodeFromItemId(itemId);
			myDebugLogger.LogDebug("ReopenItem(itemId={ItemId},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting}): n → {N}", itemId, editorType, physicalView, logicalView, docDataExisting, n);
            if (n == null)
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from ReopenItem(itemId={ItemId},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting})", itemId, editorType, physicalView, logicalView, docDataExisting);
                throw new ArgumentException(SR.GetString(SR.ParameterMustBeAValidItemId, CultureInfo.CurrentUICulture), "itemId");
            }

            // Delegate to the document manager object that knows how to open the item
            DocumentManager documentManager = n.GetDocumentManager();
			myDebugLogger.LogDebug("ReopenItem(itemId={ItemId},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting}): documentManager → {DocumentManager}", itemId, editorType, physicalView, logicalView, docDataExisting, documentManager);
            if (documentManager != null)
            {
			myDebugLogger.LogDebug("<<< Exiting ReopenItem(itemId={ItemId},editorType={EditorType},physicalView={PhysicalView},logicalView={LogicalView},docDataExisting={DocDataExisting})", itemId, editorType, physicalView, logicalView, docDataExisting);
                return documentManager.OpenWithSpecific(0, ref editorType, physicalView, ref logicalView, docDataExisting, out frame, WindowFrameShowAction.DontShow);
            }

            // This node does not have an associated document manager and we must fail
            return VSConstants.E_FAIL;
        }


        /// <summary>
        /// Implements IVsProject3::TransferItem
        /// This function is called when an open miscellaneous file is being transferred
        /// to our project. The sequence is for the shell to call AddItemWithSpecific and
        /// then use TransferItem to transfer the open document to our project.
        /// </summary>
        /// <param name="oldMkDoc">Old document name</param>
        /// <param name="newMkDoc">New document name</param>
        /// <param name="frame">Optional frame if the document is open</param>
        /// <returns></returns>
        public virtual int TransferItem(string oldMkDoc, string newMkDoc, IVsWindowFrame frame)
        {
			myDebugLogger.LogDebug(">>> Entering TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame})", oldMkDoc, newMkDoc, frame);
            // Fail if hierarchy already closed
            if (this.ProjectMgr == null || this.ProjectMgr.IsClosed)
            {
                return VSConstants.E_FAIL;
            }
            
            // Fail if the document names passed are null.
            if (oldMkDoc == null || newMkDoc == null)
                return VSConstants.E_INVALIDARG;

            int hr = VSConstants.S_OK;
			myDebugLogger.LogDebug("TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame}): hr → {Hr}", oldMkDoc, newMkDoc, frame, hr);
            VSDOCUMENTPRIORITY[] priority = new VSDOCUMENTPRIORITY[1];
            uint itemid = VSConstants.VSITEMID_NIL;
            uint cookie = 0;
            uint grfFlags = 0;

            IVsRunningDocumentTable pRdt = GetService(typeof(IVsRunningDocumentTable)) as IVsRunningDocumentTable;
			myDebugLogger.LogDebug("TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame}): pRdt → {PRdt}", oldMkDoc, newMkDoc, frame, pRdt);
            if (pRdt == null)
                return VSConstants.E_ABORT;

            string doc;
            int found;
            IVsHierarchy pHier;
            uint id, readLocks, editLocks;
            IntPtr docdataForCookiePtr = IntPtr.Zero;
			myDebugLogger.LogDebug("TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame}): docdataForCookiePtr → {DocdataForCookiePtr}", oldMkDoc, newMkDoc, frame, docdataForCookiePtr);
            IntPtr docDataPtr = IntPtr.Zero;
            IntPtr hierPtr = IntPtr.Zero;
			myDebugLogger.LogDebug("TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame}): hierPtr → {HierPtr}", oldMkDoc, newMkDoc, frame, hierPtr);

            // We get the document from the running doc table so that we can see if it is transient
            try
            {
                ErrorHandler.ThrowOnFailure(pRdt.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, oldMkDoc, out pHier, out id, out docdataForCookiePtr, out cookie));
            }
            finally
            {
                if (docdataForCookiePtr != IntPtr.Zero)
                    Marshal.Release(docdataForCookiePtr);
            }

            //Get the document info
            try
            {
                ErrorHandler.ThrowOnFailure(pRdt.GetDocumentInfo(cookie, out grfFlags, out readLocks, out editLocks, out doc, out pHier, out id, out docDataPtr));
            }
            finally
            {
                if (docDataPtr != IntPtr.Zero)
                    Marshal.Release(docDataPtr);
            }

            // Now see if the document is in the project. If not, we fail
            try
            {
                ErrorHandler.ThrowOnFailure(IsDocumentInProject(newMkDoc, out found, priority, out itemid));
                Debug.Assert(itemid != VSConstants.VSITEMID_NIL && itemid != VSConstants.VSITEMID_ROOT);
                hierPtr = Marshal.GetComInterfaceForObject(this, typeof(IVsUIHierarchy));
                // Now rename the document
                ErrorHandler.ThrowOnFailure(pRdt.RenameDocument(oldMkDoc, newMkDoc, hierPtr, itemid));
            }
            finally
            {
                if (hierPtr != IntPtr.Zero)
                    Marshal.Release(hierPtr);
            }

            //Change the caption if we are passed a window frame
            if (frame != null)
            {
                string caption = "%2";
				myDebugLogger.LogDebug("TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame}): caption → {Caption}", oldMkDoc, newMkDoc, frame, caption);
                hr = frame.SetProperty((int)(__VSFPROPID.VSFPROPID_OwnerCaption), caption);
            }
			myDebugLogger.LogDebug("<<< Exiting TransferItem(oldMkDoc={OldMkDoc},newMkDoc={NewMkDoc},frame={Frame})", oldMkDoc, newMkDoc, frame);
            return hr;
        }

        public virtual int SetHostObject(string targetName, string taskName, object hostObject)
        {
			myDebugLogger.LogDebug(">>> Entering SetHostObject(targetName={TargetName},taskName={TaskName},hostObject={HostObject})", targetName, taskName, hostObject);
            Debug.Assert(targetName != null && taskName != null && this.buildProject != null && this.buildProject.Targets != null);

            if (targetName == null || taskName == null || this.buildProject == null || this.buildProject.Targets == null)
            {
                return VSConstants.E_INVALIDARG;
            }


            var prjColl = this.buildProject.ProjectCollection;
            var hostSvc = prjColl.HostServices;
			myDebugLogger.LogDebug("SetHostObject(targetName={TargetName},taskName={TaskName},hostObject={HostObject}): hostSvc → {HostSvc}", targetName, taskName, hostObject, hostSvc);
            hostSvc.RegisterHostObject(this.BuildProject.FullPath, targetName, taskName, (Microsoft.Build.Framework.ITaskHost)hostObject);
			myDebugLogger.LogDebug("<<< Exiting SetHostObject(targetName={TargetName},taskName={TaskName},hostObject={HostObject})", targetName, taskName, hostObject);
            return VSConstants.S_OK;
        }

        public int BuildTarget(string targetName, out bool success)
        {
			myDebugLogger.LogDebug(">>> Entering BuildTarget(targetName={TargetName})", targetName);
            success = false;

			myDebugLogger.LogDebug("BuildTarget(targetName={TargetName}): success → {Success}", targetName, success);
            var result = this.Build(targetName);
			myDebugLogger.LogDebug("BuildTarget(targetName={TargetName}): result → {Result}", targetName, result);

            if (result.IsSuccessful)
            {
                success = true;
            }

			myDebugLogger.LogDebug("<<< Exiting BuildTarget(targetName={TargetName})", targetName);
            return VSConstants.S_OK;
        }

        public virtual int CancelBatchEdit()
        {
			myDebugLogger.LogDebug(">>> Entering CancelBatchEdit()");
			myDebugLogger.LogDebug("<<< Exiting CancelBatchEdit()");
            return VSConstants.E_NOTIMPL;
        }

        public virtual int EndBatchEdit()
        {
			myDebugLogger.LogDebug(">>> Entering EndBatchEdit()");
			myDebugLogger.LogDebug("<<< Exiting EndBatchEdit()");
            return VSConstants.E_NOTIMPL;
        }

        public virtual int StartBatchEdit()
        {
			myDebugLogger.LogDebug(">>> Entering StartBatchEdit()");
			myDebugLogger.LogDebug("<<< Exiting StartBatchEdit()");
            return VSConstants.E_NOTIMPL;
        }

        /// <summary>
        /// Used to determine the kind of build system; BSK_MSBUILD_VS10 maps to 
        /// MSBuild 4.0
        /// </summary>
        /// <param name="kind"></param>
        /// <returns></returns>
        public virtual int GetBuildSystemKind(out uint kind)
        {
			myDebugLogger.LogDebug(">>> Entering GetBuildSystemKind()");
            kind = (uint)_BuildSystemKindFlags2.BSK_MSBUILD_VS10;
			myDebugLogger.LogDebug("GetBuildSystemKind(): kind → {Kind}", kind);
			myDebugLogger.LogDebug("<<< Exiting GetBuildSystemKind()");
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Add Components to the Project.
        /// Used by the environment to add components specified by the user in the Component Selector dialog 
        /// to the specified project
        /// </summary>
        /// <param name="dwAddCompOperation">The component operation to be performed.</param>
        /// <param name="cComponents">Number of components to be added</param>
        /// <param name="rgpcsdComponents">array of component selector data</param>
        /// <param name="hwndDialog">Handle to the component picker dialog</param>
        /// <param name="pResult">Result to be returned to the caller</param>
        public virtual int AddComponent(VSADDCOMPOPERATION dwAddCompOperation, uint cComponents, System.IntPtr[] rgpcsdComponents, System.IntPtr hwndDialog, VSADDCOMPRESULT[] pResult)
        {
			myDebugLogger.LogDebug(">>> Entering AddComponent(dwAddCompOperation={DwAddCompOperation},cComponents={CComponents},rgpcsdComponents={RgpcsdComponents},hwndDialog={HwndDialog},pResult={PResult})", dwAddCompOperation, cComponents, rgpcsdComponents, hwndDialog, pResult);
            //initialize the out parameter
            pResult[0] = VSADDCOMPRESULT.ADDCOMPRESULT_Success;

            IReferenceContainer references = GetReferenceContainer();
			myDebugLogger.LogDebug("AddComponent(dwAddCompOperation={DwAddCompOperation},cComponents={CComponents},rgpcsdComponents={RgpcsdComponents},hwndDialog={HwndDialog},pResult={PResult}): references → {References}", dwAddCompOperation, cComponents, rgpcsdComponents, hwndDialog, pResult, references);
            if (null == references)
            {
                // This project does not support references or the reference container was not created.
                // In both cases this operation is not supported.
                return VSConstants.E_NOTIMPL;
            }
            for (int cCount = 0; cCount < cComponents; cCount++)
            {
                VSCOMPONENTSELECTORDATA selectorData = new VSCOMPONENTSELECTORDATA();
				myDebugLogger.LogDebug("AddComponent(dwAddCompOperation={DwAddCompOperation},cComponents={CComponents},rgpcsdComponents={RgpcsdComponents},hwndDialog={HwndDialog},pResult={PResult}): selectorData → {SelectorData}", dwAddCompOperation, cComponents, rgpcsdComponents, hwndDialog, pResult, selectorData);
                IntPtr ptr = rgpcsdComponents[cCount];
                selectorData = (VSCOMPONENTSELECTORDATA)Marshal.PtrToStructure(ptr, typeof(VSCOMPONENTSELECTORDATA));
                if (null == references.AddReferenceFromSelectorData(selectorData))
                {
                    //Skip further processing since a reference has to be added
                    pResult[0] = VSADDCOMPRESULT.ADDCOMPRESULT_Failure;
                    return VSConstants.S_OK;
                }
            }
			myDebugLogger.LogDebug("<<< Exiting AddComponent(dwAddCompOperation={DwAddCompOperation},cComponents={CComponents},rgpcsdComponents={RgpcsdComponents},hwndDialog={HwndDialog},pResult={PResult})", dwAddCompOperation, cComponents, rgpcsdComponents, hwndDialog, pResult);
            return VSConstants.S_OK;
        }

        public int EnumDependencies(out IVsEnumDependencies enumDependencies)
        {
			myDebugLogger.LogDebug(">>> Entering EnumDependencies()");
            enumDependencies = new EnumDependencies(this.buildDependencyList);
			myDebugLogger.LogDebug("EnumDependencies(): enumDependencies → {EnumDependencies}", enumDependencies);
			myDebugLogger.LogDebug("<<< Exiting EnumDependencies()");
            return VSConstants.S_OK;
        }

        public int OpenDependency(string szDependencyCanonicalName, out IVsDependency dependency)
        {
			myDebugLogger.LogDebug(">>> Entering OpenDependency(szDependencyCanonicalName={SzDependencyCanonicalName})", szDependencyCanonicalName);
            dependency = null;
			myDebugLogger.LogDebug("OpenDependency(szDependencyCanonicalName={SzDependencyCanonicalName}): dependency → {Dependency}", szDependencyCanonicalName, dependency);
			myDebugLogger.LogDebug("<<< Exiting OpenDependency(szDependencyCanonicalName={SzDependencyCanonicalName})", szDependencyCanonicalName);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// This method is called to determine which files should be placed under source control for a given VSITEMID within this hierarchy.
        /// </summary>
        /// <param name="itemid">Identifier for the VSITEMID being queried.</param>
        /// <param name="stringsOut">Pointer to an array of CALPOLESTR strings containing the file names for this item.</param>
        /// <param name="flagsOut">Pointer to a CADWORD array of flags stored in DWORDs indicating that some of the files have special behaviors.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code. </returns>
        public virtual int GetSccFiles(uint itemid, CALPOLESTR[] stringsOut, CADWORD[] flagsOut)
        {
			myDebugLogger.LogDebug(">>> Entering GetSccFiles(itemid={Itemid},stringsOut={StringsOut},flagsOut={FlagsOut})", itemid, stringsOut, flagsOut);
            if (itemid == VSConstants.VSITEMID_SELECTION)
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from GetSccFiles(itemid={Itemid},stringsOut={StringsOut},flagsOut={FlagsOut})", itemid, stringsOut, flagsOut);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "itemid");
            }

            HierarchyNode n = this.NodeFromItemId(itemid);
			myDebugLogger.LogDebug("GetSccFiles(itemid={Itemid},stringsOut={StringsOut},flagsOut={FlagsOut}): n → {N}", itemid, stringsOut, flagsOut, n);
            if (n == null)
            {
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "itemid");
            }

            List<string> files = new List<string>();
			myDebugLogger.LogDebug("GetSccFiles(itemid={Itemid},stringsOut={StringsOut},flagsOut={FlagsOut}): files → {Files}", itemid, stringsOut, flagsOut, files);
            List<tagVsSccFilesFlags> flags = new List<tagVsSccFilesFlags>();
			myDebugLogger.LogDebug("GetSccFiles(itemid={Itemid},stringsOut={StringsOut},flagsOut={FlagsOut}): flags → {Flags}", itemid, stringsOut, flagsOut, flags);

            n.GetSccFiles(files, flags);

            if (stringsOut != null && stringsOut.Length > 0)
            {
                stringsOut[0] = Utilities.CreateCALPOLESTR(files);
            }

            if (flagsOut != null && flagsOut.Length > 0)
            {
                flagsOut[0] = Utilities.CreateCADWORD(flags);
            }

			myDebugLogger.LogDebug("<<< Exiting GetSccFiles(itemid={Itemid},stringsOut={StringsOut},flagsOut={FlagsOut})", itemid, stringsOut, flagsOut);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// This method is called to discover special (hidden files) associated with a given VSITEMID within this hierarchy. 
        /// </summary>
        /// <param name="itemid">Identifier for the VSITEMID being queried.</param>
        /// <param name="sccFile">One of the files associated with the node</param>
        /// <param name="stringsOut">Pointer to an array of CALPOLESTR strings containing the file names for this item.</param>
        /// <param name="flagsOut">Pointer to a CADWORD array of flags stored in DWORDs indicating that some of the files have special behaviors.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code. </returns>
        /// <remarks>This method is called to discover any special or hidden files associated with an item in the project hierarchy. It is called when GetSccFiles returns with the SFF_HasSpecialFiles flag set for any of the files associated with the node.</remarks>
        public virtual int GetSccSpecialFiles(uint itemid, string sccFile, CALPOLESTR[] stringsOut, CADWORD[] flagsOut)
        {
			myDebugLogger.LogDebug(">>> Entering GetSccSpecialFiles(itemid={Itemid},sccFile={SccFile},stringsOut={StringsOut},flagsOut={FlagsOut})", itemid, sccFile, stringsOut, flagsOut);
            if (itemid == VSConstants.VSITEMID_SELECTION)
            {
				myDebugLogger.LogWarning("Throwing ArgumentException from GetSccSpecialFiles(itemid={Itemid},sccFile={SccFile},stringsOut={StringsOut},flagsOut={FlagsOut})", itemid, sccFile, stringsOut, flagsOut);
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "itemid");
            }

            HierarchyNode n = this.NodeFromItemId(itemid);
			myDebugLogger.LogDebug("GetSccSpecialFiles(itemid={Itemid},sccFile={SccFile},stringsOut={StringsOut},flagsOut={FlagsOut}): n → {N}", itemid, sccFile, stringsOut, flagsOut, n);
            if (n == null)
            {
                throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "itemid");
            }

            List<string> files = new List<string>();
			myDebugLogger.LogDebug("GetSccSpecialFiles(itemid={Itemid},sccFile={SccFile},stringsOut={StringsOut},flagsOut={FlagsOut}): files → {Files}", itemid, sccFile, stringsOut, flagsOut, files);

            List<tagVsSccFilesFlags> flags = new List<tagVsSccFilesFlags>();
			myDebugLogger.LogDebug("GetSccSpecialFiles(itemid={Itemid},sccFile={SccFile},stringsOut={StringsOut},flagsOut={FlagsOut}): flags → {Flags}", itemid, sccFile, stringsOut, flagsOut, flags);

            n.GetSccSpecialFiles(sccFile, files, flags);

            if (stringsOut != null && stringsOut.Length > 0)
            {
                stringsOut[0] = Utilities.CreateCALPOLESTR(files);
            }

            if (flagsOut != null && flagsOut.Length > 0)
            {
                flagsOut[0] = Utilities.CreateCADWORD(flags);
            }

			myDebugLogger.LogDebug("<<< Exiting GetSccSpecialFiles(itemid={Itemid},sccFile={SccFile},stringsOut={StringsOut},flagsOut={FlagsOut})", itemid, sccFile, stringsOut, flagsOut);
            return VSConstants.S_OK;

        }

        /// <summary>
        /// This method is called by the source control portion of the environment to inform the project of changes to the source control glyph on various nodes. 
        /// </summary>
        /// <param name="affectedNodes">Count of changed nodes.</param>
        /// <param name="itemidAffectedNodes">An array of VSITEMID identifiers of the changed nodes.</param>
        /// <param name="newGlyphs">An array of VsStateIcon glyphs representing the new state of the corresponding item in rgitemidAffectedNodes.</param>
        /// <param name="newSccStatus">An array of status flags from SccStatus corresponding to rgitemidAffectedNodes. </param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code. </returns>
        public virtual int SccGlyphChanged(int affectedNodes, uint[] itemidAffectedNodes, VsStateIcon[] newGlyphs, uint[] newSccStatus)
        {
			myDebugLogger.LogDebug(">>> Entering SccGlyphChanged(affectedNodes={AffectedNodes},itemidAffectedNodes={ItemidAffectedNodes},newGlyphs={NewGlyphs},newSccStatus={NewSccStatus})", affectedNodes, itemidAffectedNodes, newGlyphs, newSccStatus);
            // if all the parameters are null adn the count is 0, it means scc wants us to updated everything
            if (affectedNodes == 0 && itemidAffectedNodes == null && newGlyphs == null && newSccStatus == null)
            {
                this.ReDraw(UIHierarchyElement.SccState);
                this.UpdateSccStateIcons();
            }
            else if (affectedNodes > 0 && itemidAffectedNodes != null && newGlyphs != null && newSccStatus != null)
            {
                for (int i = 0; i < affectedNodes; i++)
                {
                    HierarchyNode n = this.NodeFromItemId(itemidAffectedNodes[i]);
					myDebugLogger.LogDebug("SccGlyphChanged(affectedNodes={AffectedNodes},itemidAffectedNodes={ItemidAffectedNodes},newGlyphs={NewGlyphs},newSccStatus={NewSccStatus}): n → {N}", affectedNodes, itemidAffectedNodes, newGlyphs, newSccStatus, n);
                    if (n == null)
                    {
						myDebugLogger.LogWarning("Throwing ArgumentException from SccGlyphChanged(affectedNodes={AffectedNodes},itemidAffectedNodes={ItemidAffectedNodes},newGlyphs={NewGlyphs},newSccStatus={NewSccStatus})", affectedNodes, itemidAffectedNodes, newGlyphs, newSccStatus);
                        throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "itemidAffectedNodes");
                    }

                    n.ReDraw(UIHierarchyElement.SccState);
                }
            }
			myDebugLogger.LogDebug("<<< Exiting SccGlyphChanged(affectedNodes={AffectedNodes},itemidAffectedNodes={ItemidAffectedNodes},newGlyphs={NewGlyphs},newSccStatus={NewSccStatus})", affectedNodes, itemidAffectedNodes, newGlyphs, newSccStatus);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// This method is called by the source control portion of the environment when a project is initially added to source control, or to change some of the project's settings.
        /// </summary>
        /// <param name="sccProjectName">String, opaque to the project, that identifies the project location on the server. Persist this string in the project file. </param>
        /// <param name="sccLocalPath">String, opaque to the project, that identifies the path to the server. Persist this string in the project file.</param>
        /// <param name="sccAuxPath">String, opaque to the project, that identifies the local path to the project. Persist this string in the project file.</param>
        /// <param name="sccProvider">String, opaque to the project, that identifies the source control package. Persist this string in the project file.</param>
        /// <returns>If the method succeeds, it returns S_OK. If it fails, it returns an error code.</returns>
        public virtual int SetSccLocation(string sccProjectName, string sccAuxPath, string sccLocalPath, string sccProvider)
        {
			myDebugLogger.LogDebug(">>> Entering SetSccLocation(sccProjectName={SccProjectName},sccAuxPath={SccAuxPath},sccLocalPath={SccLocalPath},sccProvider={SccProvider})", sccProjectName, sccAuxPath, sccLocalPath, sccProvider);
            if (this.IsSccDisabled)
            {
				myDebugLogger.LogWarning("Throwing NotImplementedException from SetSccLocation(sccProjectName={SccProjectName},sccAuxPath={SccAuxPath},sccLocalPath={SccLocalPath},sccProvider={SccProvider})", sccProjectName, sccAuxPath, sccLocalPath, sccProvider);
                throw new NotImplementedException();
            }

            if (sccProjectName == null)
            {
				myDebugLogger.LogWarning("Throwing ArgumentNullException from SetSccLocation(sccProjectName={SccProjectName},sccAuxPath={SccAuxPath},sccLocalPath={SccLocalPath},sccProvider={SccProvider})", sccProjectName, sccAuxPath, sccLocalPath, sccProvider);
                throw new ArgumentNullException("sccProjectName");
            }

            if (sccAuxPath == null)
            {
                throw new ArgumentNullException("sccAuxPath");
            }

            if (sccLocalPath == null)
            {
                throw new ArgumentNullException("sccLocalPath");
            }

            if (sccProvider == null)
            {
                throw new ArgumentNullException("sccProvider");
            }

            // Save our settings (returns true if something changed)
            if (!this.SetSccSettings(sccProjectName, sccLocalPath, sccAuxPath, sccProvider))
            {
                return VSConstants.S_OK;
            }

            bool unbinding = (sccProjectName.Length == 0 && sccProvider.Length == 0);

            if (unbinding || this.QueryEditProjectFile(false))
            {
                this.buildProject.SetProperty(ProjectFileConstants.SccProjectName, sccProjectName);
                this.buildProject.SetProperty(ProjectFileConstants.SccProvider, sccProvider);
                this.buildProject.SetProperty(ProjectFileConstants.SccAuxPath, sccAuxPath);
                this.buildProject.SetProperty(ProjectFileConstants.SccLocalPath, sccLocalPath);
            }

            this.isRegisteredWithScc = true;
			myDebugLogger.LogDebug("SetSccLocation(sccProjectName={SccProjectName},sccAuxPath={SccAuxPath},sccLocalPath={SccLocalPath},sccProvider={SccProvider}): this.isRegisteredWithScc → {Arg4}", sccProjectName, sccAuxPath, sccLocalPath, sccProvider, this.isRegisteredWithScc);

			myDebugLogger.LogDebug("<<< Exiting SetSccLocation(sccProjectName={SccProjectName},sccAuxPath={SccAuxPath},sccLocalPath={SccLocalPath},sccProvider={SccProvider})", sccProjectName, sccAuxPath, sccLocalPath, sccProvider);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Allows you to query the project for special files and optionally create them. 
        /// </summary>
        /// <param name="fileId">__PSFFILEID of the file</param>
        /// <param name="flags">__PSFFLAGS flags for the file</param>
        /// <param name="itemid">The itemid of the node in the hierarchy</param>
        /// <param name="fileName">The file name of the special file.</param>
        /// <returns></returns>
        public virtual int GetFile(int fileId, uint flags, out uint itemid, out string fileName)
        {
			myDebugLogger.LogDebug(">>> Entering GetFile(fileId={FileId},flags={Flags})", fileId, flags);
            itemid = VSConstants.VSITEMID_NIL;
            fileName = String.Empty;

			myDebugLogger.LogDebug("GetFile(fileId={FileId},flags={Flags}): itemid → {Itemid}", fileId, flags, itemid);
			myDebugLogger.LogDebug("GetFile(fileId={FileId},flags={Flags}): fileName → {FileName}", fileId, flags, fileName);
            // right now we only handle app.config

            if (fileId == (int)__PSFFILEID.PSFFILEID_AppConfig)
            {
                for (HierarchyNode x = this.FirstChild; x != null; x = x.NextSibling)
                {
                    if (x is FileNode)
                    {
                        FileNode y = (FileNode)x;
						myDebugLogger.LogDebug("GetFile(fileId={FileId},flags={Flags}): y → {Y}", fileId, flags, y);
                        if (String.Equals(y.FileName, "app.config", StringComparison.OrdinalIgnoreCase))
                        {
                            itemid = y.ID;
                            fileName = y.Url;
                            return VSConstants.S_OK;
                        }
                    }
                }

                // ok, we couldn't find one - did they want us to create one?

                if ((flags & (uint)__PSFFLAGS.PSFF_CreateIfNotExist) > 0)
                {
                    string defaultValue = "<?xml version=\"1.0\" encoding=\"utf-8\" ?>\r\n<configuration>\r\n</configuration>";
                    string pathToAppConfig = Path.Combine(this.ProjectFolder, "App.config");
                    File.WriteAllText(pathToAppConfig, defaultValue);
                    HierarchyNode appConfig = this.AddNewFileNodeToHierarchy(this, pathToAppConfig);
					myDebugLogger.LogDebug("GetFile(fileId={FileId},flags={Flags}): appConfig → {AppConfig}", fileId, flags, appConfig);
                    Debug.Assert(appConfig is FileNode, "App.config is not a file?");
                    if (appConfig is FileNode)
                    {
                        FileNode y = (FileNode)appConfig;
                        itemid = y.ID;
                        fileName = y.Url;
                        FileNodeProperties props = y.NodeProperties as FileNodeProperties;
                        if (props != null)
                        {
                            props.CopyToOutputDirectory = CopyToOutputDirectory.Always;
							myDebugLogger.LogDebug("GetFile(fileId={FileId},flags={Flags}): props.CopyToOutputDirectory → {Arg2}", fileId, flags, props.CopyToOutputDirectory);
                        }
                        return VSConstants.S_OK;
                    }
                }
            }

            // We need to return S_OK, otherwise the property page tabs will not be shown.
			myDebugLogger.LogDebug("<<< Exiting GetFile(fileId={FileId},flags={Flags})", fileId, flags);
            return VSConstants.E_NOTIMPL;
        }

        /// <summary>
        /// Get the inner object of an aggregated hierarchy
        /// </summary>
        /// <returns>A HierarchyNode</returns>
        public virtual HierarchyNode GetInner()
        {
			myDebugLogger.LogDebug(">>> Entering GetInner()");
			myDebugLogger.LogDebug("<<< Exiting GetInner()");
            return this;
        }

        public virtual IVsBuildDependency[] BuildDependencies
        {
            get
            {
                return this.buildDependencyList.ToArray();
            }
        }

        public virtual void AddBuildDependency(IVsBuildDependency dependency)
        {
			myDebugLogger.LogDebug(">>> Entering AddBuildDependency(dependency={Dependency})", dependency);
            if (this.isClosed || dependency == null)
            {
                return;
            }

            if (!this.buildDependencyList.Contains(dependency))
            {
                this.buildDependencyList.Add(dependency);
            }
			myDebugLogger.LogDebug("<<< Exiting AddBuildDependency(dependency={Dependency})", dependency);
        }

        public virtual void RemoveBuildDependency(IVsBuildDependency dependency)
        {
			myDebugLogger.LogDebug(">>> Entering RemoveBuildDependency(dependency={Dependency})", dependency);
            if (this.isClosed || dependency == null)
            {
                return;
            }

            if (this.buildDependencyList.Contains(dependency))
            {
                this.buildDependencyList.Remove(dependency);
            }
			myDebugLogger.LogDebug("<<< Exiting RemoveBuildDependency(dependency={Dependency})", dependency);
        }

        /// <summary>
        /// Returns the reference container node.
        /// </summary>
        /// <returns></returns>
        public IReferenceContainer GetReferenceContainer()
        {
			myDebugLogger.LogDebug(">>> Entering GetReferenceContainer()");
			myDebugLogger.LogDebug("<<< Exiting GetReferenceContainer()");
            return this.FindChild(ReferenceContainerNode.ReferencesNodeVirtualName) as IReferenceContainer;
        }

        public bool IsProjectEventsListener
        {
            get { return this.isProjectEventsListener; }
            set { this.isProjectEventsListener = value; }
        }

        /// <summary>
        /// Defines the provider for the project events
        /// </summary>
        internal IProjectEvents ProjectEventsProvider
        {
            get
            {
                return this.projectEventsProvider;
            }
            set
            {
                if (null != this.projectEventsProvider)
                {
                    this.projectEventsProvider.AfterProjectFileOpened -= this.OnAfterProjectOpen;
                }
                this.projectEventsProvider = value;
                if (null != this.projectEventsProvider)
                {
                    this.projectEventsProvider.AfterProjectFileOpened += this.OnAfterProjectOpen;
                }
            }
        }

        /// <summary>
        /// Retrieve the list of project GUIDs that are aggregated together to make this project.
        /// </summary>
        /// <param name="projectTypeGuids">Semi colon separated list of Guids. Typically, the last GUID would be the GUID of the base project factory</param>
        /// <returns>HResult</returns>
        public int GetAggregateProjectTypeGuids(out string projectTypeGuids)
        {
			myDebugLogger.LogDebug(">>> Entering GetAggregateProjectTypeGuids()");
            projectTypeGuids = this.GetProjectProperty(ProjectFileConstants.ProjectTypeGuids);
            // In case someone manually removed this from our project file, default to our project without flavors
			myDebugLogger.LogDebug("GetAggregateProjectTypeGuids(): projectTypeGuids → {ProjectTypeGuids}", projectTypeGuids);
            if (String.IsNullOrEmpty(projectTypeGuids))
                projectTypeGuids = this.ProjectGuid.ToString("B");
			myDebugLogger.LogDebug("<<< Exiting GetAggregateProjectTypeGuids()");
            return VSConstants.S_OK;
        }

        /// <summary>
        /// This is where the initialization occurs.
        /// </summary>
        public virtual int InitializeForOuter(string filename, string location, string name, uint flags, ref Guid iid, out IntPtr projectPointer, out int canceled)
        {
			myDebugLogger.LogDebug(">>> Entering InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid})", filename, location, name, flags, iid);
            canceled = 0;
            projectPointer = IntPtr.Zero;
			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): projectPointer → {ProjectPointer}", filename, location, name, flags, iid, projectPointer);
			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): canceled → {Canceled}", filename, location, name, flags, iid, canceled);

            // initialize interop-safe properties that points to the outer object.
            // instance of project node should never be passed to the unmanaged code,
            // these properties should be used instead
            InteropSafeIVsHierarchy = GetOuterAs<IVsHierarchy>();
            InteropSafeIVsUIHierarchy = GetOuterAs<IVsUIHierarchy>();
            InteropSafeIVsProject = GetOuterAs<IVsProject>();
            InteropSafeIVsSccProject2 = GetOuterAs<IVsSccProject2>();
            InteropSafeIVsProjectFlavorCfgProvider = GetOuterAs<IVsProjectFlavorCfgProvider>();

			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): InteropSafeIVsHierarchy → {InteropSafeIVsHierarchy}", filename, location, name, flags, iid, InteropSafeIVsHierarchy);
			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): InteropSafeIVsUIHierarchy → {InteropSafeIVsUIHierarchy}", filename, location, name, flags, iid, InteropSafeIVsUIHierarchy);
			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): InteropSafeIVsProject → {InteropSafeIVsProject}", filename, location, name, flags, iid, InteropSafeIVsProject);
			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): InteropSafeIVsSccProject2 → {InteropSafeIVsSccProject2}", filename, location, name, flags, iid, InteropSafeIVsSccProject2);
			myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): InteropSafeIVsProjectFlavorCfgProvider → {InteropSafeIVsProjectFlavorCfgProvider}", filename, location, name, flags, iid, InteropSafeIVsProjectFlavorCfgProvider);
            // Initialize the project
            this.Load(filename, location, name, flags, ref iid, out canceled);

            if (canceled != 1)
            {
                var pUnk = Marshal.GetIUnknownForObject(this);
				myDebugLogger.LogDebug("InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid}): pUnk → {PUnk}", filename, location, name, flags, iid, pUnk);
                // Set ourself as the project
                try
                {
                    return Marshal.QueryInterface(pUnk, ref iid, out projectPointer);
                }
                finally
                {
                    if (pUnk != IntPtr.Zero) Marshal.Release(pUnk);
                }
            }

			myDebugLogger.LogDebug("<<< Exiting InitializeForOuter(filename={Filename},location={Location},name={Name},flags={Flags},iid={Iid})", filename, location, name, flags, iid);
            return VSConstants.OLE_E_PROMPTSAVECANCELLED;
        }

        /// <summary>
        /// This is called after the project is done initializing the different layer of the aggregations
        /// </summary>
        /// <returns>HResult</returns>
        public virtual int OnAggregationComplete()
        {
			myDebugLogger.LogDebug(">>> Entering OnAggregationComplete()");
			myDebugLogger.LogDebug("<<< Exiting OnAggregationComplete()");
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Set the list of GUIDs that are aggregated together to create this project.
        /// </summary>
        /// <param name="projectTypeGuids">Semi-colon separated list of GUIDs, the last one is usually the project factory of the base project factory</param>
        /// <returns>HResult</returns>
        public int SetAggregateProjectTypeGuids(string projectTypeGuids)
        {
			myDebugLogger.LogDebug(">>> Entering SetAggregateProjectTypeGuids(projectTypeGuids={ProjectTypeGuids})", projectTypeGuids);
            this.SetProjectProperty(ProjectFileConstants.ProjectTypeGuids, projectTypeGuids);
			myDebugLogger.LogDebug("<<< Exiting SetAggregateProjectTypeGuids(projectTypeGuids={ProjectTypeGuids})", projectTypeGuids);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// We are always the inner most part of the aggregation
        /// and as such we don't support setting an inner project
        /// </summary>
        public int SetInnerProject(object innerProject)
        {
			myDebugLogger.LogDebug(">>> Entering SetInnerProject(innerProject={InnerProject})", innerProject);
			myDebugLogger.LogDebug("<<< Exiting SetInnerProject(innerProject={InnerProject})", innerProject);
            return VSConstants.E_NOTIMPL;
        }

        int IVsProjectFlavorCfgProvider.CreateProjectFlavorCfg(IVsCfg pBaseProjectCfg, out IVsProjectFlavorCfg ppFlavorCfg)
        {
            // Our config object is also our IVsProjectFlavorCfg object
            ppFlavorCfg = pBaseProjectCfg as IVsProjectFlavorCfg;

            return VSConstants.S_OK;
        }

        /// <summary>
        /// Get the property of an item
        /// </summary>
        /// <param name="item">ItemID</param>
        /// <param name="attributeName">Name of the property</param>
        /// <param name="attributeValue">Value of the property (out parameter)</param>
        /// <returns>HRESULT</returns>
        int IVsBuildPropertyStorage.GetItemAttribute(uint item, string attributeName, out string attributeValue)
        {
            attributeValue = null;

            HierarchyNode node = NodeFromItemId(item);
            if (node == null)
                throw new ArgumentException("item");

            attributeValue = node.ItemNode.GetMetadata(attributeName);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Get the value of the property in the project file
        /// </summary>
        /// <param name="propertyName">Name of the property to remove</param>
        /// <param name="configName">Configuration for which to remove the property</param>
        /// <param name="storage">Project or user file (_PersistStorageType)</param>
        /// <param name="propertyValue">Value of the property (out parameter)</param>
        /// <returns>HRESULT</returns>
        int IVsBuildPropertyStorage.GetPropertyValue(string propertyName, string configName, uint storage, out string propertyValue)
        {
            // TODO: when adding support for User files, we need to update this method
            propertyValue = null;
            if (string.IsNullOrEmpty(configName))
            {
                propertyValue = this.GetProjectProperty(propertyName);
                if (propertyValue == null)
                    return unchecked((int)0x8004C738); // ERR_XML_ATTRIBUTE_NOT_FOUND
            }
            else
            {
                IVsCfg configurationInterface;
                string onlyConfigName, platformName;
                ConfigCanonicalName.TrySplitConfigurationCanonicalName(configName, out onlyConfigName, out platformName);
                ErrorHandler.ThrowOnFailure(this.ConfigProvider.GetCfgOfName(onlyConfigName, platformName, out configurationInterface));
                ProjectConfig config = (ProjectConfig)configurationInterface;
                propertyValue = config.GetConfigurationProperty(propertyName, true);
            }
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Delete a property
        /// In our case this simply mean defining it as null
        /// </summary>
        /// <param name="propertyName">Name of the property to remove</param>
        /// <param name="configName">Configuration for which to remove the property</param>
        /// <param name="storage">Project or user file (_PersistStorageType)</param>
        /// <returns>HRESULT</returns>
        int IVsBuildPropertyStorage.RemoveProperty(string propertyName, string configName, uint storage)
        {
            return ((IVsBuildPropertyStorage)this).SetPropertyValue(propertyName, configName, storage, null);
        }

        /// <summary>
        /// Set a property on an item
        /// </summary>
        /// <param name="item">ItemID</param>
        /// <param name="attributeName">Name of the property</param>
        /// <param name="attributeValue">New value for the property</param>
        /// <returns>HRESULT</returns>
        int IVsBuildPropertyStorage.SetItemAttribute(uint item, string attributeName, string attributeValue)
        {
            HierarchyNode node = NodeFromItemId(item);

            if (node == null)
                throw new ArgumentException("item");

            node.ItemNode.SetMetadata(attributeName, attributeValue);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Set a project property
        /// </summary>
        /// <param name="propertyName">Name of the property to set</param>
        /// <param name="configName">Configuration for which to set the property</param>
        /// <param name="storage">Project file or user file (_PersistStorageType)</param>
        /// <param name="propertyValue">New value for that property</param>
        /// <returns>HRESULT</returns>
        int IVsBuildPropertyStorage.SetPropertyValue(string propertyName, string configName, uint storage, string propertyValue)
        {
            // TODO: when adding support for User files, we need to update this method
            if (string.IsNullOrEmpty(configName))
            {
                this.SetProjectProperty(propertyName, propertyValue);
            }
            else
            {
                var canonicalConfigName = new ConfigCanonicalName(configName);
                IVsCfg configurationInterface;
                ErrorHandler.ThrowOnFailure(this.ConfigProvider.GetCfgOfName(canonicalConfigName.ConfigName, canonicalConfigName.Platform, out configurationInterface));
                ProjectConfig config = (ProjectConfig)configurationInterface;
                config.SetConfigurationProperty(propertyName, propertyValue);
            }
            return VSConstants.S_OK;
        }

        public bool IsUsingMicrosoftNetSdk()
        {
			myDebugLogger.LogDebug(">>> Entering IsUsingMicrosoftNetSdk()");
            // Nasty hack to see if we are using dotnet sdk, the SDK team will add a property in the future.
            var c = GetProjectProperty("MSBuildAllProjects");
			myDebugLogger.LogDebug("IsUsingMicrosoftNetSdk(): c → {C}", c);
            if (!string.IsNullOrWhiteSpace(c))
            {
			myDebugLogger.LogDebug("<<< Exiting IsUsingMicrosoftNetSdk()");
                return c.Contains("Microsoft.NET.Sdk.props");
            }
            return false;
        }

        public int UpgradeProject(uint grfUpgradeFlags)
        {
			myDebugLogger.LogDebug(">>> Entering UpgradeProject(grfUpgradeFlags={GrfUpgradeFlags})", grfUpgradeFlags);
            if (!IsUsingMicrosoftNetSdk())
            {
                var hasTargetFramework = IsTargetFrameworkInstalled();
				myDebugLogger.LogDebug("UpgradeProject(grfUpgradeFlags={GrfUpgradeFlags}): hasTargetFramework → {HasTargetFramework}", grfUpgradeFlags, hasTargetFramework);
                if (!hasTargetFramework)
                {
                    hasTargetFramework = ShowRetargetingDialog();
                }
                // VSConstants.OLE_E_PROMPTSAVECANCELLED causes the shell to leave project unloaded
			myDebugLogger.LogDebug("<<< Exiting UpgradeProject(grfUpgradeFlags={GrfUpgradeFlags})", grfUpgradeFlags);
                return hasTargetFramework ? VSConstants.S_OK : VSConstants.OLE_E_PROMPTSAVECANCELLED;
            }
            return VSConstants.S_OK;
}

        /// <summary>
        /// Initialize projectNode
        /// </summary>
        private void Initialize()
        {
			myDebugLogger.LogDebug(">>> Entering Initialize()");
            this.ID = VSConstants.VSITEMID_ROOT;
            this.tracker = new TrackDocumentsHelper(this);
			myDebugLogger.LogDebug("Initialize(): tracker → {Tracker}", tracker);
			myDebugLogger.LogDebug("Initialize(): this.ID → {Arg0}", this.ID);
			myDebugLogger.LogDebug("<<< Exiting Initialize()");
        }

        /// <summary>
        /// Add an item to the hierarchy based on the item path
        /// </summary>
        /// <param name="item">Item to add</param>
        /// <returns>Added node</returns>
        private HierarchyNode AddIndependentFileNode(Microsoft.Build.Evaluation.ProjectItem item)
        {
			myDebugLogger.LogDebug(">>> Entering AddIndependentFileNode(item={Item})", item);
            bool hasLink = !string.IsNullOrEmpty(MSBuildItem.GetMetadataValue(item, ProjectFileConstants.Link));
            if (!hasLink && !IsContainedWithinProjectDirectory(MSBuildItem.GetEvaluatedInclude(item)))
            {
                MSBuildItem.SetMetadataValue(item, ProjectFileConstants.Link, Path.GetFileName(MSBuildItem.GetEvaluatedInclude(item)));
                hasLink = true;
            }
            HierarchyNode currentParent = GetItemParentNode(item);
			myDebugLogger.LogDebug("AddIndependentFileNode(item={Item}): currentParent → {CurrentParent}", item, currentParent);
            LinkedFileNode node = AddFileNodeToNode(item, currentParent);
			myDebugLogger.LogDebug("AddIndependentFileNode(item={Item}): node → {Node}", item, node);
            node.SetIsLinkedFile(hasLink);
			myDebugLogger.LogDebug("<<< Exiting AddIndependentFileNode(item={Item})", item);
            return node;
        }

        /// <summary>
        /// Add a file node to the hierarchy
        /// </summary>
        /// <param name="item">msbuild item to add</param>
        /// <param name="parentNode">Parent Node</param>
        /// <returns>Added node</returns>
        private LinkedFileNode AddFileNodeToNode(Microsoft.Build.Evaluation.ProjectItem item, HierarchyNode parentNode)
        {
			myDebugLogger.LogDebug(">>> Entering AddFileNodeToNode(item={Item},parentNode={ParentNode})", item, parentNode);
            LinkedFileNode node = this.CreateFileNode(new ProjectElement(this, item, false));
            parentNode.AddChild(node);
			myDebugLogger.LogDebug("AddFileNodeToNode(item={Item},parentNode={ParentNode}): node → {Node}", item, parentNode, node);
			myDebugLogger.LogDebug("<<< Exiting AddFileNodeToNode(item={Item},parentNode={ParentNode})", item, parentNode);
            return node; 
        }

        /// <summary>
        /// Get the parent node of an msbuild item
        /// </summary>
        /// <param name="item">msbuild item</param>
        /// <returns>parent node</returns>
        private HierarchyNode GetItemParentNode(Microsoft.Build.Evaluation.ProjectItem item)
        {
			myDebugLogger.LogDebug(">>> Entering GetItemParentNode(item={Item})", item);
            HierarchyNode currentParent = this;
            string strPath = MSBuildItem.GetMetadataValue(item, ProjectFileConstants.Link);
			myDebugLogger.LogDebug("GetItemParentNode(item={Item}): strPath → {StrPath}", item, strPath);
			myDebugLogger.LogDebug("GetItemParentNode(item={Item}): currentParent → {CurrentParent}", item, currentParent);
            if (string.IsNullOrEmpty(strPath))
            {
                strPath = MSBuildItem.GetEvaluatedInclude(item);
            }

            strPath = Path.GetDirectoryName(strPath);
            if (strPath.Length > 0)
            {
                // Use the relative to verify the folders...
                currentParent = this.CreateFolderNodes(strPath);
            }
			myDebugLogger.LogDebug("<<< Exiting GetItemParentNode(item={Item})", item);
            return currentParent;
        }

        private Microsoft.Build.Evaluation.ProjectProperty GetMsBuildProperty(string propertyName, bool resetCache)
        {
			myDebugLogger.LogDebug(">>> Entering GetMsBuildProperty(propertyName={PropertyName},resetCache={ResetCache})", propertyName, resetCache);
            if (this.buildProject == null)
				myDebugLogger.LogWarning("Throwing Exception from GetMsBuildProperty(propertyName={PropertyName},resetCache={ResetCache})", propertyName, resetCache);
                throw new Exception(String.Format(CultureInfo.CurrentCulture, SR.GetString(SR.FailedToRetrieveProperties, CultureInfo.CurrentUICulture), propertyName));

            if (resetCache && !isInBatchUpdate)
            {
                // Get properties from project file and cache it
                this.SetCurrentConfiguration();
                this.UpdateMSBuildState();
            }

            ReevaluateBuildProjectIfNecessary();

            // return property asked for
			myDebugLogger.LogDebug("<<< Exiting GetMsBuildProperty(propertyName={PropertyName},resetCache={ResetCache})", propertyName, resetCache);
            return this.buildProject.GetProperty(propertyName);
        }

        private string GetOutputPath()
        {
			myDebugLogger.LogDebug(">>> Entering GetOutputPath()");
            string outputPath = GetProjectProperty("OutputPath");

			myDebugLogger.LogDebug("GetOutputPath(): outputPath → {OutputPath}", outputPath);
            if (!String.IsNullOrEmpty(outputPath))
            {
                outputPath = outputPath.Replace('/', Path.DirectorySeparatorChar);
                if (outputPath[outputPath.Length - 1] != Path.DirectorySeparatorChar)
                    outputPath += Path.DirectorySeparatorChar;
            }

			myDebugLogger.LogDebug("<<< Exiting GetOutputPath()");
            return outputPath;
        }

        private bool GetBoolAttr(string name)
        {
			myDebugLogger.LogDebug(">>> Entering GetBoolAttr(name={Name})", name);
            string s = GetProjectProperty(name);

			myDebugLogger.LogDebug("<<< Exiting GetBoolAttr(name={Name})", name);
            return (s != null && s.ToUpperInvariant().Trim() == "TRUE");
        }

        private string GetAssemblyName()
        {
            string name = null;

            name = GetProjectProperty(ProjectFileConstants.AssemblyName);
            if (name == null)
                name = this.Caption;

            string outputtype = GetProjectProperty(ProjectFileConstants.OutputType, false);

            if (string.Equals(outputtype, "library", StringComparison.OrdinalIgnoreCase))
            {
                name += ".dll";
            }
            else
            {
                name += ".exe";
            }

            return name;
        }

        /// <summary>
        /// Updates our scc project settings. 
        /// </summary>
        /// <param name="sccProjectName">String, opaque to the project, that identifies the project location on the server. Persist this string in the project file. </param>
        /// <param name="sccLocalPath">String, opaque to the project, that identifies the path to the server. Persist this string in the project file.</param>
        /// <param name="sccAuxPath">String, opaque to the project, that identifies the local path to the project. Persist this string in the project file.</param>
        /// <param name="sccProvider">String, opaque to the project, that identifies the source control package. Persist this string in the project file.</param>
        /// <returns>Returns true if something changed.</returns>
        private bool SetSccSettings(string sccProjectName, string sccLocalPath, string sccAuxPath, string sccProvider)
        {
			myDebugLogger.LogDebug(">>> Entering SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider})", sccProjectName, sccLocalPath, sccAuxPath, sccProvider);
            bool changed = false;
            Debug.Assert(sccProjectName != null && sccLocalPath != null && sccAuxPath != null && sccProvider != null);
			myDebugLogger.LogDebug("SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider}): changed → {Changed}", sccProjectName, sccLocalPath, sccAuxPath, sccProvider, changed);
            if (String.Compare(sccProjectName, this.sccProjectName, StringComparison.OrdinalIgnoreCase) != 0 ||
                String.Compare(sccLocalPath, this.sccLocalPath, StringComparison.OrdinalIgnoreCase) != 0 ||
                String.Compare(sccAuxPath, this.sccAuxPath, StringComparison.OrdinalIgnoreCase) != 0 ||
                String.Compare(sccProvider, this.sccProvider, StringComparison.OrdinalIgnoreCase) != 0)
            {
                changed = true;
                this.sccProjectName = sccProjectName;
				myDebugLogger.LogDebug("SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider}): this.sccProjectName → {Arg4}", sccProjectName, sccLocalPath, sccAuxPath, sccProvider, this.sccProjectName);
                this.sccLocalPath = sccLocalPath;
                this.sccAuxPath = sccAuxPath;
				myDebugLogger.LogDebug("SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider}): this.sccLocalPath → {Arg4}", sccProjectName, sccLocalPath, sccAuxPath, sccProvider, this.sccLocalPath);
				myDebugLogger.LogDebug("SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider}): this.sccAuxPath → {Arg4}", sccProjectName, sccLocalPath, sccAuxPath, sccProvider, this.sccAuxPath);
                this.sccProvider = sccProvider;
            }


			myDebugLogger.LogDebug("SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider}): this.sccProvider → {Arg4}", sccProjectName, sccLocalPath, sccAuxPath, sccProvider, this.sccProvider);
			myDebugLogger.LogDebug("<<< Exiting SetSccSettings(sccProjectName={SccProjectName},sccLocalPath={SccLocalPath},sccAuxPath={SccAuxPath},sccProvider={SccProvider})", sccProjectName, sccLocalPath, sccAuxPath, sccProvider);
            return changed;
        }

        /// <summary>
        /// Sets the scc info from the project file.
        /// </summary>
        private void InitSccInfo()
        {
			myDebugLogger.LogDebug(">>> Entering InitSccInfo()");
            this.sccProjectName = this.GetProjectProperty(ProjectFileConstants.SccProjectName);
            this.sccLocalPath = this.GetProjectProperty(ProjectFileConstants.SccLocalPath);
            this.sccProvider = this.GetProjectProperty(ProjectFileConstants.SccProvider);
            this.sccAuxPath = this.GetProjectProperty(ProjectFileConstants.SccAuxPath);
			myDebugLogger.LogDebug("<<< Exiting InitSccInfo()");
        }

        private void OnAfterProjectOpen(object sender, AfterProjectFileOpenedEventArgs e)
        {
			myDebugLogger.LogDebug(">>> Entering OnAfterProjectOpen(sender={Sender},e={E})", sender, e);
            this.projectOpened = true;
			myDebugLogger.LogDebug("OnAfterProjectOpen(sender={Sender},e={E}): this.projectOpened → {Arg2}", sender, e, this.projectOpened);
			myDebugLogger.LogDebug("<<< Exiting OnAfterProjectOpen(sender={Sender},e={E})", sender, e);
        }

        private static XmlElement WrapXmlFragment(XmlDocument document, XmlElement root, Guid flavor, string configuration, string fragment)
        {
			myDebugLogger.LogDebug(">>> Entering WrapXmlFragment(document={Document},root={Root},flavor={Flavor},configuration={Configuration},fragment={Fragment})", document, root, flavor, configuration, fragment);
            XmlElement node = document.CreateElement(ProjectFileConstants.FlavorProperties);
            XmlAttribute attribute = document.CreateAttribute(ProjectFileConstants.Guid);
			myDebugLogger.LogDebug("WrapXmlFragment(document={Document},root={Root},flavor={Flavor},configuration={Configuration},fragment={Fragment}): attribute → {Attribute}", document, root, flavor, configuration, fragment, attribute);
			myDebugLogger.LogDebug("WrapXmlFragment(document={Document},root={Root},flavor={Flavor},configuration={Configuration},fragment={Fragment}): node → {Node}", document, root, flavor, configuration, fragment, node);
            attribute.Value = flavor.ToString("B");
            node.Attributes.Append(attribute);
            if (!String.IsNullOrEmpty(configuration))
            {
                attribute = document.CreateAttribute(ProjectFileConstants.Configuration);
                attribute.Value = configuration;
				myDebugLogger.LogDebug("WrapXmlFragment(document={Document},root={Root},flavor={Flavor},configuration={Configuration},fragment={Fragment}): attribute.Value → {Arg5}", document, root, flavor, configuration, fragment, attribute.Value);
                node.Attributes.Append(attribute);
            }
            node.InnerXml = fragment;
			myDebugLogger.LogDebug("WrapXmlFragment(document={Document},root={Root},flavor={Flavor},configuration={Configuration},fragment={Fragment}): node.InnerXml → {Arg5}", document, root, flavor, configuration, fragment, node.InnerXml);
            root.AppendChild(node);
			myDebugLogger.LogDebug("<<< Exiting WrapXmlFragment(document={Document},root={Root},flavor={Flavor},configuration={Configuration},fragment={Fragment})", document, root, flavor, configuration, fragment);
            return node;
        }

        internal int AddReferenceCouldNotBeAddedErrorMessage(string pathToReference)
        {
			myDebugLogger.LogDebug(">>> Entering AddReferenceCouldNotBeAddedErrorMessage(pathToReference={PathToReference})", pathToReference);
            string errorMessage = SR.GetString(SR.ErrorReferenceCouldNotBeAdded, pathToReference);
			myDebugLogger.LogDebug("<<< Exiting AddReferenceCouldNotBeAddedErrorMessage(pathToReference={PathToReference})", pathToReference);
			myDebugLogger.LogDebug("AddReferenceCouldNotBeAddedErrorMessage(pathToReference={PathToReference}): errorMessage → {ErrorMessage}", pathToReference, errorMessage);
			myDebugLogger.LogWarning("Throwing InvalidOperationException from AddReferenceCouldNotBeAddedErrorMessage(pathToReference={PathToReference})", pathToReference);
            throw new InvalidOperationException(errorMessage);
        }

        /// <summary>
        /// Sets the project guid from the project file. If no guid is found in the file, 
        /// and we're loading for the first time, a new guid is created and assigned for the instance project guid.
        /// </summary>
        private void SetProjectGuidFromProjectFile(bool reloading)
        {
			myDebugLogger.LogDebug(">>> Entering SetProjectGuidFromProjectFile(reloading={Reloading})", reloading);
            string projectGuid = this.GetProjectProperty(ProjectFileConstants.ProjectGuid);
            if (String.IsNullOrEmpty(projectGuid))
            {
                if (!reloading)  // don't change the existing Guid if 'Reload' and no guid in the .fsproj file
                {
                    this.projectIdGuid = Guid.NewGuid();
					myDebugLogger.LogDebug("SetProjectGuidFromProjectFile(reloading={Reloading}): projectIdGuid → {ProjectIdGuid}", reloading, projectIdGuid);
                }
            }
            else
            {
                Guid guid = new Guid(projectGuid);
				myDebugLogger.LogDebug("SetProjectGuidFromProjectFile(reloading={Reloading}): guid → {Guid}", reloading, guid);
                if (guid != this.projectIdGuid)
                {
                    this.projectIdGuid = guid;
                }
				myDebugLogger.LogDebug("SetProjectGuidFromProjectFile(reloading={Reloading}): this.projectIdGuid → {Arg1}", reloading, this.projectIdGuid);
            }
			myDebugLogger.LogDebug("<<< Exiting SetProjectGuidFromProjectFile(reloading={Reloading})", reloading);
        }

        /// <summary>
        /// Recursively parses the tree and closes all nodes, including "node".
        /// </summary>
        /// <param name="node">The subtree to close.</param>
        private static void CloseAllNodes(HierarchyNode node)
        {
			myDebugLogger.LogDebug(">>> Entering CloseAllNodes(node={Node})", node);
            for (HierarchyNode n = node.FirstChild; n != null; n = n.NextSibling)
            {
                CloseAllNodes(n);
            }

            node.Close();
			myDebugLogger.LogDebug("<<< Exiting CloseAllNodes(node={Node})", node);
        }
        /// <summary>
        /// Recursively parses the tree and closes all nodes below "node", but don't close "node".
        /// </summary>
        /// <param name="node">The subtree to close.</param>
        private static void CloseAllSubNodes(HierarchyNode node)
        {
			myDebugLogger.LogDebug(">>> Entering CloseAllSubNodes(node={Node})", node);
            for (HierarchyNode n = node.FirstChild; n != null; n = n.NextSibling)
            {
                CloseAllNodes(n);
            }
			myDebugLogger.LogDebug("<<< Exiting CloseAllSubNodes(node={Node})", node);
        }

        /// <summary>
        /// Debug method to assert that the project file and the solution explorer are in sync.
        /// </summary>
        [Conditional("DEBUG")]
        public virtual void EnsureMSBuildAndSolutionExplorerAreInSync()
        {
		myDebugLogger.LogDebug(">>> Entering EnsureMSBuildAndSolutionExplorerAreInSync()");
		myDebugLogger.LogDebug("<<< Exiting EnsureMSBuildAndSolutionExplorerAreInSync()");
        }

        /// <summary>
        /// Get the project extensions
        /// </summary>
        /// <returns></returns>
        internal Microsoft.Build.Construction.ProjectExtensionsElement GetProjectExtensions()
        {
			myDebugLogger.LogDebug(">>> Entering GetProjectExtensions()");
            foreach (Microsoft.Build.Construction.ProjectElement child in this.buildProject.Xml.ChildrenReversed)
            {
                Microsoft.Build.Construction.ProjectExtensionsElement extensions = child as Microsoft.Build.Construction.ProjectExtensionsElement;

                if (extensions != null)
                {
                    return extensions;
                }
            }

			myDebugLogger.LogDebug("<<< Exiting GetProjectExtensions()");
            return null;
        }

        public void SetProjectExtensions(string id, string xmlText)
        {
			myDebugLogger.LogDebug(">>> Entering SetProjectExtensions(id={Id},xmlText={XmlText})", id, xmlText);
            Microsoft.Build.Construction.ProjectExtensionsElement element = GetProjectExtensions();

			myDebugLogger.LogDebug("SetProjectExtensions(id={Id},xmlText={XmlText}): element → {Element}", id, xmlText, element);
            // If it doesn't already have a value and we're asked to set it to
            // nothing, don't do anything. Same as old OM. Keeps project neat.
            if (element == null)
            {
                if (xmlText.Length == 0)
                {
                    return;
                }

                element = this.buildProject.Xml.CreateProjectExtensionsElement();
                this.buildProject.Xml.AppendChild(element);
            }

            element[id] = xmlText;
			myDebugLogger.LogDebug("<<< Exiting SetProjectExtensions(id={Id},xmlText={XmlText})", id, xmlText);
        }

        public bool IsProjectOpened { get { return this.projectOpened;  } }
        internal ExtensibilityEventsHelper ExtensibilityEventsHelper 
        {
            get { return myExtensibilityEventsHelper; }
        }


        private bool IsTargetFrameworkInstalled()
        {
		myDebugLogger.LogDebug(">>> Entering IsTargetFrameworkInstalled()");
           var targetFrameworkMoniker = new System.Runtime.Versioning.FrameworkName(GetTargetFrameworkMoniker());
           //Only check for .NetFramework. The expectation is that other frameworks will perform any checks themselves.
		myDebugLogger.LogDebug("IsTargetFrameworkInstalled(): targetFrameworkMoniker → {TargetFrameworkMoniker}", targetFrameworkMoniker);
           if (targetFrameworkMoniker.Identifier != ".NetFramework")
              return true;

           var multiTargeting = this.site.GetService(typeof(SVsFrameworkMultiTargeting)) as IVsFrameworkMultiTargeting;
		myDebugLogger.LogDebug("IsTargetFrameworkInstalled(): multiTargeting → {MultiTargeting}", multiTargeting);
           Array frameworks;
           Marshal.ThrowExceptionForHR(multiTargeting.GetSupportedFrameworks(out frameworks));
           foreach (string fx in frameworks)
           {
               uint compat;
               int hr = multiTargeting.CheckFrameworkCompatibility(targetFrameworkMoniker.FullName, fx, out compat);
			myDebugLogger.LogDebug("IsTargetFrameworkInstalled(): hr → {Hr}", hr);
               if (hr < 0)
               {
                   break;
               }
    
               if ((__VSFRAMEWORKCOMPATIBILITY)compat == __VSFRAMEWORKCOMPATIBILITY.VSFRAMEWORKCOMPATIBILITY_COMPATIBLE)
               {
                   return true;
               }
           }
    
		myDebugLogger.LogDebug("<<< Exiting IsTargetFrameworkInstalled()");
           return false;
        }

        private bool IsIdeInCommandLineMode()
        {
			myDebugLogger.LogDebug(">>> Entering IsIdeInCommandLineMode()");
            bool cmdline = false;
            var shell = this.site.GetService(typeof(SVsShell)) as IVsShell;
			myDebugLogger.LogDebug("IsIdeInCommandLineMode(): shell → {Shell}", shell);
			myDebugLogger.LogDebug("IsIdeInCommandLineMode(): cmdline → {Cmdline}", cmdline);
            if (shell != null)
            {
                object obj;
                Marshal.ThrowExceptionForHR(shell.GetProperty((int)__VSSPROPID.VSSPROPID_IsInCommandLineMode, out obj));
                cmdline = (bool)obj;
            }
			myDebugLogger.LogDebug("<<< Exiting IsIdeInCommandLineMode()");
            return cmdline;
        }

        private bool ShowRetargetingDialog()
        {
			myDebugLogger.LogDebug(">>> Entering ShowRetargetingDialog()");
            var retargetDialog = this.site.GetService(typeof(SVsFrameworkRetargetingDlg)) as IVsFrameworkRetargetingDlg;
            var targetFrameworkMoniker = new System.Runtime.Versioning.FrameworkName(GetTargetFrameworkMoniker());
			myDebugLogger.LogDebug("ShowRetargetingDialog(): targetFrameworkMoniker → {TargetFrameworkMoniker}", targetFrameworkMoniker);
            if (retargetDialog == null)
            {
				myDebugLogger.LogWarning("Throwing InvalidOperationException from ShowRetargetingDialog()");
                throw new InvalidOperationException("Missing SVsFrameworkRetargetingDlg service.");
            }
 
            // We can only display the retargeting dialog if the IDE is not in command-line mode.
            if (IsIdeInCommandLineMode())
            {
                string message = SR.GetString(SR.CannotLoadUnknownTargetFrameworkProject, this.ProjectFile, targetFrameworkMoniker);
				myDebugLogger.LogDebug("ShowRetargetingDialog(): message → {Message}", message);
                var outputWindow = this.site.GetService(typeof(SVsOutputWindow)) as IVsOutputWindow;
				myDebugLogger.LogDebug("ShowRetargetingDialog(): outputWindow → {OutputWindow}", outputWindow);
                if (outputWindow != null)
                {
                    IVsOutputWindowPane outputPane;
                    Guid outputPaneGuid = VSConstants.GUID_BuildOutputWindowPane;
                    if (outputWindow.GetPane(ref outputPaneGuid, out outputPane) >= 0 && outputPane != null)
                    {
                        Marshal.ThrowExceptionForHR(outputPane.OutputStringThreadSafe(message));
                    }
                }
 
                throw new InvalidOperationException(message);
            }
            else
            {
                uint outcome;
                int dontShowAgain;
                Marshal.ThrowExceptionForHR(retargetDialog.ShowFrameworkRetargetingDlg(
                    SR.GetString(SR.ProductName),
                    this.ProjectFile,
                    targetFrameworkMoniker.FullName,
                    (uint)__FRD_FLAGS.FRDF_DEFAULT,
                    out outcome,
                    out dontShowAgain));
                switch ((__FRD_OUTCOME)outcome)
                {
                    case __FRD_OUTCOME.FRDO_GOTO_DOWNLOAD_SITE:
                        Marshal.ThrowExceptionForHR(retargetDialog.NavigateToFrameworkDownloadUrl());
                        return false;
                    case __FRD_OUTCOME.FRDO_LEAVE_UNLOADED:
                        return false;
                    case __FRD_OUTCOME.FRDO_RETARGET_TO_40:
                        // If we are retargeting to 4.0, then set the flag to set the appropriate Target Framework.
                        // This will dirty the project file, so we check it out of source control now -- so that
                        // the user can associate getting the checkout prompt with the "No Framework" dialog.
                        if (QueryEditProjectFile(false /* bSuppressUI */))
                        {
                            var retargetingService = this.site.GetService(typeof(SVsTrackProjectRetargeting)) as IVsTrackProjectRetargeting;
							myDebugLogger.LogDebug("ShowRetargetingDialog(): retargetingService → {RetargetingService}", retargetingService);
                            // We surround our batch retargeting request with begin/end because in individual project load
                            // scenarios the solution load context hasn't done it for us.
                            Marshal.ThrowExceptionForHR(retargetingService.BeginRetargetingBatch());
                            Marshal.ThrowExceptionForHR(retargetingService.BatchRetargetProject(this.InteropSafeIVsHierarchy, DefaultTargetFrameworkMoniker.FullName, true));
                            Marshal.ThrowExceptionForHR(retargetingService.EndRetargetingBatch());

                            return true;
                        }
                        else
                        {
                            return false;
                        }
                    default:
						myDebugLogger.LogWarning("Throwing ArgumentException from ShowRetargetingDialog()");
                        throw new ArgumentException("Unexpected outcome from retargeting dialog.");
                }
            }
			myDebugLogger.LogDebug("<<< Exiting ShowRetargetingDialog()");
        }

        int IVsDesignTimeAssemblyResolution.GetTargetFramework(out string targetFramework)
        {
            targetFramework = GetTargetFrameworkMoniker();
            return VSConstants.S_OK;
        }

        Tuple<uint, int> ResolveAssemblyPathInTargetFxImpl(string[] prgAssemblySpecs, uint cAssembliesToResolve, VsResolvedAssemblyPath[] prgResolvedAssemblyPaths)
        {
            string target = "DesignTimeResolveAssemblyReferences";  // a.k.a. "DTAR"
            if (!this.buildProject.Targets.ContainsKey(target))
            {
                return new Tuple<uint, int>(0, VSConstants.E_FAIL);
            }

            var projectInstance = this.buildProject.CreateProjectInstance();
            var extraProperties = new KeyValuePair<string,string>[] 
            {
                new KeyValuePair<string, string>("DesignTimeBuild", "true"),
                new KeyValuePair<string, string>("DesignTimeReference", String.Join(";", prgAssemblySpecs))
            }.AsEnumerable();

            BuildSubmission submission = DoMSBuildSubmission(BuildKind.SYNC, target, ref projectInstance, null, extraProperties);
            if (submission.BuildResult.OverallResult != BuildResultCode.Success)
            {
                // can fail, e.g. if call happens during project unload/close, in which case failure is ok
                return new Tuple<uint, int>(0, VSConstants.E_FAIL);
            }
            uint count = 0u;
            foreach (var item in projectInstance.GetItems("DesignTimeReferencePath"))
            {
                GetResolvedAssemblyReferencePathForDesignTime(item, count, prgResolvedAssemblyPaths);
                count++;
            }
            return new Tuple<uint, int>(count, VSConstants.S_OK);
            
        }
        // all of the logic for the following methods
        //     ResolveAssemblyPathInTargetFx
        //     GetResolvedAssemblyReferencePathForDesignTime
        //     ValidateResolvedAssembly
        //     ValidateResolvedAsmVersion
        // comes from ResolveReferencesForDesignTime() et al. in
        //     \\ddindex2\sources_tfs\Dev10_Main\vsproject\langbuild\langref.cpp
        int IVsDesignTimeAssemblyResolution.ResolveAssemblyPathInTargetFx(string[] prgAssemblySpecs, uint cAssembliesToResolve, VsResolvedAssemblyPath[] prgResolvedAssemblyPaths, out uint pcResolvedAssemblyPaths)
        {
            Tuple<uint, int> result = UIThread.DoOnUIThread(() => ResolveAssemblyPathInTargetFxImpl(prgAssemblySpecs, cAssembliesToResolve, prgResolvedAssemblyPaths));
            pcResolvedAssemblyPaths = result.Item1;
            return result.Item2;
        }
        void GetResolvedAssemblyReferencePathForDesignTime(Microsoft.Build.Execution.ProjectItemInstance item, uint count, VsResolvedAssemblyPath[] prgResolvedAssemblyPaths)
        {
            prgResolvedAssemblyPaths[count].bstrOrigAssemblySpec = item.GetMetadataValue("OriginalItemSpec");
            if (ValidateResolvedAssembly(item))
            {
                prgResolvedAssemblyPaths[count].bstrResolvedAssemblyPath = item.EvaluatedInclude;
            }
            else
            {
                prgResolvedAssemblyPaths[count].bstrResolvedAssemblyPath = null;
            }
        }
        bool ValidateResolvedAssembly(Microsoft.Build.Execution.ProjectItemInstance item)
        {
            if (!ValidateResolvedAsmVersion(item))
                return false;
            string oord = item.GetMetadataValue("OutOfRangeDependencies");
            if (!String.IsNullOrEmpty(oord))
            {
                // This metadata is a semi-colon delimited list of dependent assembly names which target
                // a higher framework. If this metadata is NOT EMPTY then
                // the current assembly does have dependencies which are greater than the current target framework

                // so let's exclude this assembly
                return false;
            }
            return true;
        }
        bool ValidateResolvedAsmVersion(Microsoft.Build.Execution.ProjectItemInstance item)
        {
            string highestRedistVer = item.GetMetadataValue("HighestVersionInRedist");
            if (!string.IsNullOrEmpty(highestRedistVer))
            {
                string asmVer = item.GetMetadataValue("Version");
                if (!string.IsNullOrEmpty(asmVer))
                {
                    //if assembly version is greater than highest redist version then the assembly version is invalid for the redist
                    if ((new System.Version(asmVer)).CompareTo(new System.Version(highestRedistVer)) > 0)
                        return false;
                }
            }
            return true; //if metadata is not available then consider valid
        }

        /// <summary>
        /// Get the outer T implementation.
        /// </summary>
        private T GetOuterAs<T>()
            where T : class
        {
			myDebugLogger.LogDebug(">>> Entering GetOuterAs()");
            T hierarchy = null;
            // The hierarchy of a node is its project node hierarchy
			myDebugLogger.LogDebug("GetOuterAs(): hierarchy → {Hierarchy}", hierarchy);
            IntPtr projectUnknown =  Marshal.GetIUnknownForObject(this);
			myDebugLogger.LogDebug("GetOuterAs(): projectUnknown → {ProjectUnknown}", projectUnknown);
            try
            {
                hierarchy = (T)Marshal.GetTypedObjectForIUnknown(projectUnknown, typeof(T));
            }
            finally
            {
                if (projectUnknown != IntPtr.Zero)
                {
                    Marshal.Release(projectUnknown);
                }
            }
			myDebugLogger.LogDebug("<<< Exiting GetOuterAs()");
            return hierarchy;
        }

        public int HandoffItem(uint itemid, IVsProject3 pProjDest, string pszMkDocumentOld, string pszMkDocumentNew, IVsWindowFrame punkWindowFrame)
        {
			myDebugLogger.LogDebug(">>> Entering HandoffItem(itemid={Itemid},pProjDest={PProjDest},pszMkDocumentOld={PszMkDocumentOld},pszMkDocumentNew={PszMkDocumentNew},punkWindowFrame={PunkWindowFrame})", itemid, pProjDest, pszMkDocumentOld, pszMkDocumentNew, punkWindowFrame);
            if (pProjDest == null)
            {
			myDebugLogger.LogDebug("<<< Exiting HandoffItem(itemid={Itemid},pProjDest={PProjDest},pszMkDocumentOld={PszMkDocumentOld},pszMkDocumentNew={PszMkDocumentNew},punkWindowFrame={PunkWindowFrame})", itemid, pProjDest, pszMkDocumentOld, pszMkDocumentNew, punkWindowFrame);
                return VSConstants.E_POINTER;
            }

            return pProjDest.TransferItem(pszMkDocumentOld, pszMkDocumentNew, punkWindowFrame);
        }
    }
    internal enum AddItemContext
    {
        Unknown = 0,
        Paste = 1
    }

}
