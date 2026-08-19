// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Collections.Generic;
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
    internal class EnumDependencies : IVsEnumDependencies
    {
        private List<IVsDependency> dependencyList = new List<IVsDependency>();

        private uint nextIndex = 0;

        public EnumDependencies(IList<IVsDependency> dependencyList)
        {
            foreach (IVsDependency dependency in dependencyList)
            {
                this.dependencyList.Add(dependency);
            }
			Scope.LogDebug(">>> Entering EnumDependencies(dependencyList={DependencyList})", dependencyList);
			Scope.LogDebug("<<< Exiting EnumDependencies(dependencyList={DependencyList})", dependencyList);
        }

        public EnumDependencies(IList<IVsBuildDependency> dependencyList)
        {
            foreach (IVsBuildDependency dependency in dependencyList)
            {
                this.dependencyList.Add(dependency);
            }
        }

        public int Clone(out IVsEnumDependencies enumDependencies)
        {
			Scope.LogDebug(">>> Entering Clone()");
            enumDependencies = new EnumDependencies(this.dependencyList);
            enumDependencies.Skip(this.nextIndex);
			Scope.LogDebug("Clone(): enumDependencies → {EnumDependencies}", enumDependencies);
			Scope.LogDebug("<<< Exiting Clone()");
            return VSConstants.S_OK;
        }

        public int Next(uint elements, IVsDependency[] dependencies, out uint elementsFetched)
        {
			Scope.LogDebug(">>> Entering Next(elements={Elements},dependencies={Dependencies})", elements, dependencies);
            uint fetched = 0;
            int count = this.dependencyList.Count;
			Scope.LogDebug("Next(elements={Elements},dependencies={Dependencies}): count → {Count}", elements, dependencies, count);

            while (this.nextIndex < count && elements > 0 && fetched < count)
            {
                dependencies[fetched] = this.dependencyList[(int)this.nextIndex];
                this.nextIndex++;
                fetched++;
                elements--;

            }

            elementsFetched = fetched;
			Scope.LogDebug("Next(elements={Elements},dependencies={Dependencies}): elementsFetched → {ElementsFetched}", elements, dependencies, elementsFetched);

            // Did we get 'em all?
			Scope.LogDebug("<<< Exiting Next(elements={Elements},dependencies={Dependencies})", elements, dependencies);
            return (elements == 0 ? VSConstants.S_OK : VSConstants.S_FALSE);
        }

        public int Reset()
        {
			Scope.LogDebug(">>> Entering Reset()");
            this.nextIndex = 0;
			Scope.LogDebug("Reset(): this.nextIndex → {Arg0}", this.nextIndex);
			Scope.LogDebug("<<< Exiting Reset()");
            return VSConstants.S_OK;
        }

        public int Skip(uint elements)
        {
			Scope.LogDebug(">>> Entering Skip(elements={Elements})", elements);
            this.nextIndex += elements;
            uint count = (uint)this.dependencyList.Count;
			Scope.LogDebug("Skip(elements={Elements}): count → {Count}", elements, count);

            if (this.nextIndex > count)
            {
                this.nextIndex = count;
				Scope.LogDebug("Skip(elements={Elements}): this.nextIndex → {Arg1}", elements, this.nextIndex);
			Scope.LogDebug("<<< Exiting Skip(elements={Elements})", elements);
                return VSConstants.S_FALSE;
            }
            return VSConstants.S_OK;
        }
    }
}
