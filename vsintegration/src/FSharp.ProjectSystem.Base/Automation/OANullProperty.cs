// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Reflection;
using IServiceProvider = System.IServiceProvider;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.FSharp.ProjectSystem;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
    /// <summary>
    /// This object defines a so called null object that is returned as instead of null. This is because callers in VSCore usually crash if a null property is returned for them.
    /// </summary>
    [CLSCompliant(false), ComVisible(true)]
    public class OANullProperty : EnvDTE.Property
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private OAProperties parent;

        internal OANullProperty(OAProperties parent)
        {
			Scope.LogDebug(">>> Entering OANullProperty(parent={Parent})", parent);
            this.parent = parent;
			Scope.LogDebug("OANullProperty(parent={Parent}): parent → {Parent1}", parent, parent);
			Scope.LogDebug("OANullProperty(parent={Parent}): this.parent → {Arg1}", parent, this.parent);
			Scope.LogDebug("<<< Exiting OANullProperty(parent={Parent})", parent);
        }

        public object Application
        {
            get { return String.Empty; }
        }

        public EnvDTE.Properties Collection
        {
            get
            {
                //todo: EnvDTE.Property.Collection
                return this.parent;
            }
        }

        public EnvDTE.DTE DTE
        {
            get { return null; }
        }

        public object get_IndexedValue(object index1, object index2, object index3, object index4)
        {
			Scope.LogDebug(">>> Entering get_IndexedValue(index1={Index1},index2={Index2},index3={Index3},index4={Index4})", index1, index2, index3, index4);
			Scope.LogDebug("<<< Exiting get_IndexedValue(index1={Index1},index2={Index2},index3={Index3},index4={Index4})", index1, index2, index3, index4);
            return String.Empty;
        }

        public void let_Value(object value)
        {
			Scope.LogDebug(">>> Entering let_Value(value={Value})", value);
            //todo: let_Value
			Scope.LogDebug("<<< Exiting let_Value(value={Value})", value);
        }

        public void set_IndexedValue(object index1, object index2, object index3, object index4, object value)
        {
		Scope.LogDebug(">>> Entering set_IndexedValue(index1={Index1},index2={Index2},index3={Index3},index4={Index4},value={Value})", index1, index2, index3, index4, value);

		Scope.LogDebug("<<< Exiting set_IndexedValue(index1={Index1},index2={Index2},index3={Index3},index4={Index4},value={Value})", index1, index2, index3, index4, value);
        }

        public string Name
        {
            get { return String.Empty; }
        }

        public short NumIndices
        {
            get { return 0; }
        }

        public object Object
        {
            get { return this.parent.Target; }
            set
            {
            }
        }

        public EnvDTE.Properties Parent
        {
            get { return this.parent; }
        }

        public object Value
        {
            get { return String.Empty; }
            set { }
        }
    }
}
