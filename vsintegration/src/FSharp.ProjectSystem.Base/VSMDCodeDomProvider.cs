// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.CodeDom.Compiler;
using Microsoft.VisualStudio.Designer.Interfaces;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class VSMDCodeDomProvider : IVSMDCodeDomProvider
    {
        private CodeDomProvider provider;
        public VSMDCodeDomProvider(CodeDomProvider provider)
        {
			Scope.LogDebug(">>> Entering VSMDCodeDomProvider(provider={Provider})", provider);
            if (provider == null)
				Scope.LogWarning("Throwing ArgumentNullException from VSMDCodeDomProvider(provider={Provider})", provider);
                throw new ArgumentNullException("provider");
            this.provider = provider;
			Scope.LogDebug("VSMDCodeDomProvider(provider={Provider}): this.provider → {Arg1}", provider, this.provider);
        }

        object IVSMDCodeDomProvider.CodeDomProvider
        {
            get { return provider; }
        }
    }
}
