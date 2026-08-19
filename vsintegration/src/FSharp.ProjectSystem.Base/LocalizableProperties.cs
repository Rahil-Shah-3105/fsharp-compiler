// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Designer.Interfaces;
using System;
using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml;
using System.Diagnostics;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{    
    /// <summary>
    /// Enables a managed object to expose properties and attributes for COM objects.
    /// </summary>
    [ComVisible(true)]
    public class LocalizableProperties : ICustomTypeDescriptor
    {
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]

        internal LocalizableProperties()
        {
		Scope.LogDebug(">>> Entering LocalizableProperties()");
		Scope.LogDebug("<<< Exiting LocalizableProperties()");
        }

        public virtual AttributeCollection GetAttributes() 
        {
			Scope.LogDebug(">>> Entering GetAttributes()");
            AttributeCollection col = TypeDescriptor.GetAttributes(this, true);
			Scope.LogDebug("GetAttributes(): col → {Col}", col);
			Scope.LogDebug("<<< Exiting GetAttributes()");
            return col;
        }

        public virtual EventDescriptor GetDefaultEvent() 
        {
			Scope.LogDebug(">>> Entering GetDefaultEvent()");
            EventDescriptor ed = TypeDescriptor.GetDefaultEvent(this, true);
			Scope.LogDebug("GetDefaultEvent(): ed → {Ed}", ed);
			Scope.LogDebug("<<< Exiting GetDefaultEvent()");
            return ed;
        }
        
        public virtual PropertyDescriptor GetDefaultProperty() 
        {
			Scope.LogDebug(">>> Entering GetDefaultProperty()");
            PropertyDescriptor pd = TypeDescriptor.GetDefaultProperty(this, true);
			Scope.LogDebug("GetDefaultProperty(): pd → {Pd}", pd);
			Scope.LogDebug("<<< Exiting GetDefaultProperty()");
            return pd;
        }
        
        public virtual object GetEditor(Type editorBaseType) 
        {
			Scope.LogDebug(">>> Entering GetEditor(editorBaseType={EditorBaseType})", editorBaseType);
            object o = TypeDescriptor.GetEditor(this, editorBaseType, true);
			Scope.LogDebug("GetEditor(editorBaseType={EditorBaseType}): o → {O}", editorBaseType, o);
			Scope.LogDebug("<<< Exiting GetEditor(editorBaseType={EditorBaseType})", editorBaseType);
            return o;
        }
        
        public virtual EventDescriptorCollection GetEvents() 
        {
			Scope.LogDebug(">>> Entering GetEvents()");
            EventDescriptorCollection edc = TypeDescriptor.GetEvents(this, true);
			Scope.LogDebug("GetEvents(): edc → {Edc}", edc);
			Scope.LogDebug("<<< Exiting GetEvents()");
			Scope.LogDebug("<<< Exiting GetEvents(attributes={Attributes})", attributes);
            return edc;
        }
        
        public virtual EventDescriptorCollection GetEvents(System.Attribute[] attributes) 
        {
            EventDescriptorCollection edc = TypeDescriptor.GetEvents(this, attributes, true);
			Scope.LogDebug("GetEvents(attributes={Attributes}): edc → {Edc}", attributes, edc);
            return edc;
        }
        
        public virtual object GetPropertyOwner(PropertyDescriptor pd) 
        {
			Scope.LogDebug(">>> Entering GetPropertyOwner(pd={Pd})", pd);
			Scope.LogDebug("<<< Exiting GetPropertyOwner(pd={Pd})", pd);
            return this;
        }
        
        public virtual PropertyDescriptorCollection GetProperties() 
        {
			Scope.LogDebug(">>> Entering GetProperties()");
            PropertyDescriptorCollection pcol = GetProperties(null);
			Scope.LogDebug("GetProperties(): pcol → {Pcol}", pcol);
			Scope.LogDebug("<<< Exiting GetProperties()");
			Scope.LogDebug("<<< Exiting GetProperties(attributes={Attributes})", attributes);
            return pcol;
        }
        
        public virtual PropertyDescriptorCollection GetProperties(System.Attribute[] attributes) 
        {
            ArrayList newList = new ArrayList();
            PropertyDescriptorCollection props = TypeDescriptor.GetProperties(this, attributes, true);

            for (int i = 0; i < props.Count; i++)
                newList.Add(CreateDesignPropertyDescriptor(props[i]));

            return new PropertyDescriptorCollection((PropertyDescriptor[])newList.ToArray(typeof(PropertyDescriptor)));
        }

        public virtual PropertyDescriptor CreateDesignPropertyDescriptor(PropertyDescriptor propertyDescriptor) 
        {
			Scope.LogDebug(">>> Entering CreateDesignPropertyDescriptor(propertyDescriptor={PropertyDescriptor})", propertyDescriptor);
			Scope.LogDebug("<<< Exiting CreateDesignPropertyDescriptor(propertyDescriptor={PropertyDescriptor})", propertyDescriptor);
            return new DesignPropertyDescriptor(propertyDescriptor);
        }

        public virtual string GetComponentName() 
        {
			Scope.LogDebug(">>> Entering GetComponentName()");
            string name = TypeDescriptor.GetComponentName(this, true);
			Scope.LogDebug("<<< Exiting GetComponentName()");
            return name;
        }
        
        public virtual TypeConverter GetConverter() 
        {
			Scope.LogDebug(">>> Entering GetConverter()");
            TypeConverter tc = TypeDescriptor.GetConverter(this, true);
			Scope.LogDebug("GetConverter(): tc → {Tc}", tc);
			Scope.LogDebug("<<< Exiting GetConverter()");
            return tc;
        }
        
        public virtual string GetClassName() 
        {
			Scope.LogDebug(">>> Entering GetClassName()");
			Scope.LogDebug("<<< Exiting GetClassName()");
            return this.GetType().FullName;
        }
    }
}
