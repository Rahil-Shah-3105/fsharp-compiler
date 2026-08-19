// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.FSharp.ProjectSystem;
using ErrorHandler = Microsoft.VisualStudio.ErrorHandler;

using VSLangProj;
using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
    /// <summary>
    /// Represents the automation object for the equivalent ReferenceContainerNode object
    /// </summary>
    [SuppressMessage("Microsoft.Naming", "CA1710:IdentifiersShouldHaveCorrectSuffix")]
    [ComVisible(true)]
    public class OAReferences : ConnectionPointContainer,
                                IEventSource<_dispReferencesEvents>,
                                References,
                                ReferencesEvents
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private ReferenceContainerNode container;
        internal OAReferences(ReferenceContainerNode containerNode)
        {
			Scope.LogDebug(">>> Entering OAReferences(containerNode={ContainerNode})", containerNode);
            container = containerNode;
            AddEventSource<_dispReferencesEvents>(this as IEventSource<_dispReferencesEvents>);
			Scope.LogDebug("OAReferences(containerNode={ContainerNode}): container → {Container}", containerNode, container);
            container.OnChildAdded += new EventHandler<HierarchyNodeEventArgs>(OnReferenceAdded);
            container.OnChildRemoved += new EventHandler<HierarchyNodeEventArgs>(OnReferenceRemoved);
			Scope.LogDebug("<<< Exiting OAReferences(containerNode={ContainerNode})", containerNode);
        }

        private Reference AddFromSelectorData(VSCOMPONENTSELECTORDATA selector)
        {
			Scope.LogDebug(">>> Entering AddFromSelectorData(selector={Selector})", selector);
            ReferenceNode refNode = container.AddReferenceFromSelectorData(selector);
            if (null == refNode)
            {
			Scope.LogDebug("<<< Exiting AddFromSelectorData(selector={Selector})", selector);
                return null;
            }

            return refNode.Object as Reference;
        }

        private Reference FindByName(string stringIndex)
        {
			Scope.LogDebug(">>> Entering FindByName(stringIndex={StringIndex})", stringIndex);
            foreach (Reference refNode in this)
            {
                if (0 == string.Compare(refNode.Name, stringIndex, StringComparison.Ordinal))
                {
                    return refNode;
                }
            }
			Scope.LogDebug("<<< Exiting FindByName(stringIndex={StringIndex})", stringIndex);
            return null;
        }

        public Reference Add(string bstrPath)
        {
			Scope.LogDebug(">>> Entering Add(bstrPath={BstrPath})", bstrPath);
            if (string.IsNullOrEmpty(bstrPath))
            {
                return null;
            }
            return UIThread.DoOnUIThread(delegate(){
                // approximate the C#/VB logic found in vsproject\vsproject\vsextrefs.cpp: STDMETHODIMP CVsProjExtRefMgr::Add(BSTR bstrPath, Reference** ppRefExtObject)
                bool isFusionName = bstrPath[0] == '*' || bstrPath.Contains(",");
                var isFullPath = false;
				Scope.LogDebug("Add(bstrPath={BstrPath}): isFullPath → {IsFullPath}", bstrPath, isFullPath);
                VSCOMPONENTTYPE selectorType = VSCOMPONENTTYPE.VSCOMPONENTTYPE_ComPlus;
				Scope.LogDebug("Add(bstrPath={BstrPath}): selectorType → {SelectorType}", bstrPath, selectorType);
                // now we mimic behavior of CVsProjExtRefMgr::Add more precisely:
                // if bstrFile is absolute path and file exists - add file reference
                if (!isFusionName) 
                {
                    try
                    {
                        if (System.IO.Path.IsPathRooted(bstrPath))
                        {
                            isFullPath = true;
                            if (System.IO.File.Exists(bstrPath))
                            {
                                selectorType = VSCOMPONENTTYPE.VSCOMPONENTTYPE_File;
                            }
                        }
                    }
                    catch (ArgumentException)
                    {
					Scope.LogError("Exception in Add(bstrPath={BstrPath}): {Arg1}", bstrPath, ArgumentException.getMessage());
                    }
                }
                if (!isFullPath && bstrPath[0] != '*')
                {
                    bstrPath = "*" + bstrPath; // may be e.g. just System.Xml, '*' will cause us to resolve it like MSBuild would
					Scope.LogDebug("Add(bstrPath={BstrPath}): bstrPath → {BstrPath1}", bstrPath, bstrPath);
                }
                VSCOMPONENTSELECTORDATA selector = new VSCOMPONENTSELECTORDATA();
				Scope.LogDebug("Add(bstrPath={BstrPath}): selector → {Selector}", bstrPath, selector);
				Scope.LogDebug("Add(bstrPath={BstrPath}): selector.type → {Arg1}", bstrPath, selector.type);
				Scope.LogDebug("Add(bstrPath={BstrPath}): selector.bstrFile → {Arg1}", bstrPath, selector.bstrFile);
                selector.type = selectorType;
                selector.bstrFile = bstrPath;
                return AddFromSelectorData(selector);
            });
        }

        public Reference AddActiveX(string bstrTypeLibGuid, int lMajorVer, int lMinorVer, int lLocaleId, string bstrWrapperTool)
        {
			Scope.LogDebug(">>> Entering AddActiveX(bstrTypeLibGuid={BstrTypeLibGuid},lMajorVer={LMajorVer},lMinorVer={LMinorVer},lLocaleId={LLocaleId},bstrWrapperTool={BstrWrapperTool})", bstrTypeLibGuid, lMajorVer, lMinorVer, lLocaleId, bstrWrapperTool);
            return UIThread.DoOnUIThread(delegate(){
                VSCOMPONENTSELECTORDATA selector = new VSCOMPONENTSELECTORDATA();
				Scope.LogDebug("AddActiveX(bstrTypeLibGuid={BstrTypeLibGuid},lMajorVer={LMajorVer},lMinorVer={LMinorVer},lLocaleId={LLocaleId},bstrWrapperTool={BstrWrapperTool}): selector → {Selector}", bstrTypeLibGuid, lMajorVer, lMinorVer, lLocaleId, bstrWrapperTool, selector);
				Scope.LogDebug("AddActiveX(bstrTypeLibGuid={BstrTypeLibGuid},lMajorVer={LMajorVer},lMinorVer={LMinorVer},lLocaleId={LLocaleId},bstrWrapperTool={BstrWrapperTool}): selector.type → {Arg5}", bstrTypeLibGuid, lMajorVer, lMinorVer, lLocaleId, bstrWrapperTool, selector.type);
                selector.type = VSCOMPONENTTYPE.VSCOMPONENTTYPE_Com2;
                selector.guidTypeLibrary = new Guid(bstrTypeLibGuid);
                selector.lcidTypeLibrary = (uint)lLocaleId;
                selector.wTypeLibraryMajorVersion = (ushort)lMajorVer;
                selector.wTypeLibraryMinorVersion = (ushort)lMinorVer;

			Scope.LogDebug("<<< Exiting AddActiveX(bstrTypeLibGuid={BstrTypeLibGuid},lMajorVer={LMajorVer},lMinorVer={LMinorVer},lLocaleId={LLocaleId},bstrWrapperTool={BstrWrapperTool})", bstrTypeLibGuid, lMajorVer, lMinorVer, lLocaleId, bstrWrapperTool);
                return AddFromSelectorData(selector);
            });
        }

        public Reference AddProject(EnvDTE.Project pProject)
        {
			Scope.LogDebug(">>> Entering AddProject(pProject={PProject})", pProject);
            if (null == pProject)
            {
                return null;
            }
            return UIThread.DoOnUIThread(delegate(){
                // Get the solution.
                IVsSolution solution = container.ProjectMgr.Site.GetService(typeof(SVsSolution)) as IVsSolution;
				Scope.LogDebug("AddProject(pProject={PProject}): solution → {Solution}", pProject, solution);
                if (null == solution)
                {
                    return null;
                }

                // Get the hierarchy for this project.
                IVsHierarchy projectHierarchy;
                ErrorHandler.ThrowOnFailure(solution.GetProjectOfUniqueName(pProject.UniqueName, out projectHierarchy));

                // Create the selector data.
                VSCOMPONENTSELECTORDATA selector = new VSCOMPONENTSELECTORDATA();
				Scope.LogDebug("AddProject(pProject={PProject}): selector → {Selector}", pProject, selector);
				Scope.LogDebug("AddProject(pProject={PProject}): selector.type → {Arg1}", pProject, selector.type);
                selector.type = VSCOMPONENTTYPE.VSCOMPONENTTYPE_Project;

                // Get the project reference string.
                ErrorHandler.ThrowOnFailure(solution.GetProjrefOfProject(projectHierarchy, out selector.bstrProjRef));

                selector.bstrTitle = pProject.Name;
				Scope.LogDebug("AddProject(pProject={PProject}): selector.bstrTitle → {Arg1}", pProject, selector.bstrTitle);
				Scope.LogDebug("AddProject(pProject={PProject}): selector.bstrFile → {Arg1}", pProject, selector.bstrFile);
                selector.bstrFile = pProject.FullName;
			Scope.LogDebug("<<< Exiting AddProject(pProject={PProject})", pProject);
                return AddFromSelectorData(selector);
            });
        }

        public EnvDTE.Project ContainingProject
        {
            get
            {
                return UIThread.DoOnUIThread(delegate(){
                    return container.ProjectMgr.GetAutomationObject() as EnvDTE.Project;
                });
            }
        }

        public int Count
        {
            get
            {
                return UIThread.DoOnUIThread(delegate(){
                    return container.EnumReferences().Count;
                });
            }
        }

        public EnvDTE.DTE DTE
        {
            get
            {
                return UIThread.DoOnUIThread(delegate(){
                    return container.ProjectMgr.Site.GetService(typeof(EnvDTE.DTE)) as EnvDTE.DTE;
                });
            }
        }

        public Reference Find(string bstrIdentity)
        {
			Scope.LogDebug(">>> Entering Find(bstrIdentity={BstrIdentity})", bstrIdentity);
            if (string.IsNullOrEmpty(bstrIdentity))
            {
                return null;
            }
            return UIThread.DoOnUIThread(delegate(){
                foreach (Reference refNode in this)
                {
                    if (null != refNode)
                    {
                        if (0 == string.Compare(bstrIdentity, refNode.Identity, StringComparison.Ordinal))
                        {
                            return refNode;
                        }
                    }
                }
                return null;
            });
        }

        public IEnumerator GetEnumerator()
        {
			Scope.LogDebug(">>> Entering GetEnumerator()");
            return UIThread.DoOnUIThread(delegate(){
                List<Reference> references = new List<Reference>();
				Scope.LogDebug("GetEnumerator(): references → {References}", references);
                IEnumerator baseEnum = container.EnumReferences().GetEnumerator();
				Scope.LogDebug("GetEnumerator(): baseEnum → {BaseEnum}", baseEnum);
                if (null == baseEnum)
                {
                    return references.GetEnumerator();
                }
                while (baseEnum.MoveNext())
                {
                    ReferenceNode refNode = baseEnum.Current as ReferenceNode;
                    if (null == refNode)
                    {
                        continue;
                    }
                    Reference reference = refNode.Object as Reference;
                    if (null != reference)
                    {
                        references.Add(reference);
                    }
                }
			Scope.LogDebug("<<< Exiting GetEnumerator()");
                return references.GetEnumerator();
            });
        }

        public Reference Item(object index)
        {
			Scope.LogDebug(">>> Entering Item(index={Index})", index);
            return UIThread.DoOnUIThread(delegate(){
                string stringIndex = index as string;
                if (null != stringIndex)
                {
                    return FindByName(stringIndex);
                }
                // Note that this cast will throw if the index is not convertible to int.
                int intIndex = (int)index;
				Scope.LogDebug("Item(index={Index}): intIndex → {IntIndex}", index, intIndex);
                IList<ReferenceNode> refs = container.EnumReferences();
				Scope.LogDebug("Item(index={Index}): refs → {Refs}", index, refs);
                if (null == refs)
                {
					Scope.LogWarning("Throwing ArgumentOutOfRangeException from Item(index={Index})", index);
                    throw new ArgumentOutOfRangeException();
                }
                if ((intIndex <= 0) || (intIndex > refs.Count))
                {
                    throw new ArgumentOutOfRangeException();
                }
                // Let the implementation of IList<> throw in case of index not correct.
			Scope.LogDebug("<<< Exiting Item(index={Index})", index);
                return refs[intIndex - 1].Object as Reference;
            });
        }

        public object Parent
        {
            get
            {
                return UIThread.DoOnUIThread(delegate(){
                    return container.Parent.Object;
                });
            }
        }

        public event _dispReferencesEvents_ReferenceAddedEventHandler ReferenceAdded;
        public event _dispReferencesEvents_ReferenceChangedEventHandler ReferenceChanged;
        public event _dispReferencesEvents_ReferenceRemovedEventHandler ReferenceRemoved;

        private void OnReferenceAdded(object sender, HierarchyNodeEventArgs args)
        {
			Scope.LogDebug(">>> Entering OnReferenceAdded(sender={Sender},args={Args})", sender, args);
            // Validate the parameters.
            if ((container != sender as ReferenceContainerNode) || 
                (null == args) || (null == args.Child))
            {
                return;
            }

            // Check if there is any sink for this event.
            if (null == ReferenceAdded)
            {
                return;
            }

            // Check that the removed item implements the Reference interface.
            Reference reference = args.Child.Object as Reference;
            if (null != reference)
            {
                ReferenceAdded(reference);
            }
			Scope.LogDebug("<<< Exiting OnReferenceAdded(sender={Sender},args={Args})", sender, args);
        }

        private void OnReferenceChanged(object sender, HierarchyNodeEventArgs args)
        {
			Scope.LogDebug(">>> Entering OnReferenceChanged(sender={Sender},args={Args})", sender, args);
            // Check if there is any sink for this event.
            if (null == ReferenceChanged)
            {
                return;
            }

            // The sender of this event should be the reference node that was changed
            ReferenceNode refNode = sender as ReferenceNode;
            if (null == refNode)
            {
                return;
            }


            // Check that the removed item implements the Reference interface.
            Reference reference = refNode.Object as Reference;
            if (null != reference)
            {
                ReferenceChanged(reference);
            }
			Scope.LogDebug("<<< Exiting OnReferenceChanged(sender={Sender},args={Args})", sender, args);
        }

        private void OnReferenceRemoved(object sender, HierarchyNodeEventArgs args)
        {
			Scope.LogDebug(">>> Entering OnReferenceRemoved(sender={Sender},args={Args})", sender, args);
            // Validate the parameters.
            if ((container != sender as ReferenceContainerNode) ||
                (null == args) || (null == args.Child))
            {
                return;
            }

            // Check if there is any sink for this event.
            if (null == ReferenceRemoved)
            {
                return;
            }

            // Check that the removed item implements the Reference interface.
            Reference reference = args.Child.Object as Reference;
            if (null != reference)
            {
                ReferenceRemoved(reference);
            }
			Scope.LogDebug("<<< Exiting OnReferenceRemoved(sender={Sender},args={Args})", sender, args);
        }

        void IEventSource<_dispReferencesEvents>.OnSinkAdded(_dispReferencesEvents sink)
        {
            ReferenceAdded += new _dispReferencesEvents_ReferenceAddedEventHandler(sink.ReferenceAdded);
            ReferenceChanged += new _dispReferencesEvents_ReferenceChangedEventHandler(sink.ReferenceChanged);
            ReferenceRemoved += new _dispReferencesEvents_ReferenceRemovedEventHandler(sink.ReferenceRemoved);
        }

        void IEventSource<_dispReferencesEvents>.OnSinkRemoved(_dispReferencesEvents sink)
        {
            ReferenceAdded -= new _dispReferencesEvents_ReferenceAddedEventHandler(sink.ReferenceAdded);
            ReferenceChanged -= new _dispReferencesEvents_ReferenceChangedEventHandler(sink.ReferenceChanged);
            ReferenceRemoved -= new _dispReferencesEvents_ReferenceRemovedEventHandler(sink.ReferenceRemoved);
        }
    }
}
