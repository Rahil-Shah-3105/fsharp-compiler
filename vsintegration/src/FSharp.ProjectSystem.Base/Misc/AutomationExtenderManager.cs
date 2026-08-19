// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

namespace Microsoft.VisualStudio.Editors.PropertyPages 
{
    using EnvDTE;
    using Microsoft.Win32;
    using Microsoft.VisualStudio.Shell.Interop;
    using System;
    using System.Collections;
    using System.Collections.Generic;   
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Reflection;
    using System.Runtime.InteropServices;   
    using System.Runtime.Serialization.Formatters;
    using System.Windows.Forms.ComponentModel.Com2Interop;
        
    using System.Windows.Forms.Design;

    public sealed class AutomationExtenderManager {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private static string extenderPropName = "ExtenderCATID";
        
        private ObjectExtenders extensionMgr = null;


        internal AutomationExtenderManager(ObjectExtenders oe) {
			Scope.LogDebug(">>> Entering AutomationExtenderManager(oe={Oe})", oe);
            this.extensionMgr = oe;
			Scope.LogDebug("AutomationExtenderManager(oe={Oe}): this.extensionMgr → {Arg1}", oe, this.extensionMgr);
			Scope.LogDebug("<<< Exiting AutomationExtenderManager(oe={Oe})", oe);
        }
        
        public static AutomationExtenderManager GetAutomationExtenderManager(IServiceProvider sp) {
			Scope.LogDebug(">>> Entering GetAutomationExtenderManager(sp={Sp})", sp);
			Scope.LogDebug("<<< Exiting GetAutomationExtenderManager(sp={Sp})", sp);
            return new AutomationExtenderManager((ObjectExtenders)sp.GetService(typeof(ObjectExtenders)));
        }

        public bool GetAllExtenders(object[] selectedObjects, ArrayList allExtenders)
        {
			Scope.LogDebug(">>> Entering GetAllExtenders(selectedObjects={SelectedObjects},allExtenders={AllExtenders})", selectedObjects, allExtenders);
            Hashtable[] extenderList = null;
            bool nullListFound = false;
			Scope.LogDebug("<<< Exiting GetAllExtenders(selectedObjects={SelectedObjects},allExtenders={AllExtenders})", selectedObjects, allExtenders);
			Scope.LogDebug("<<< Exiting GetAllExtenders(selectedObjects={SelectedObjects},allExtenders={AllExtenders},extenderList={ExtenderList},nullListFound={NullListFound})", selectedObjects, allExtenders, extenderList, nullListFound);
            return GetAllExtenders(selectedObjects, allExtenders, ref extenderList, ref nullListFound);
        }

        public bool GetAllExtenders(object[] selectedObjects, ArrayList allExtenders, ref Hashtable[] extenderList, ref bool nullListFound)
        {
            // 1 : handle intrinsic extensions
            string catID = null;

            // do the intersection of intrinsic extensions
            for (int i = 0; i < selectedObjects.Length; i++) {
                string id = GetCatID(selectedObjects[i]);
               
                // make sure this value is equal to
                // all the others.
                //
                if (catID == null && i == 0) {
                    catID = id;
                }
                else if (catID == null || !catID.Equals(id)) {
                    catID = null;
                    break;
                }
            }

            // okay, now we've got a common catID, get the names of each extender for each object for it
            // here is also where we'll pickup the contextual extenders
            //

            // ask the extension manager for any contextual IDs
            string[] contextualCATIDs = GetContextualCatIDs(extensionMgr);

            // if we didn't get an intersection and we didn't get any contextual
            // extenders, quit!
            //
            if ((contextualCATIDs == null || contextualCATIDs.Length == 0) && catID == null) {
                return false;
            }

            extenderList = new Hashtable[selectedObjects.Length];
            int firstWithItems = -1;

            // right, here we go; build up the mappings from extender names to extensions
            //
            for (int i = 0; i < selectedObjects.Length;i++) {
            
                // NOTE: this doesn't actually replace extenderList[i], it
                // just adds items to it and returns a new one if one didn't
                // get passed in.  So it is possible to get extenders from both
                // the catID and the contextualCATID.
                //
                if (catID != null) {
                    extenderList[i] = GetExtenders(extensionMgr, catID, selectedObjects[i], extenderList[i]);
                }

                if (contextualCATIDs != null) {
                    for (int c = 0; c < contextualCATIDs.Length; c++) {
                        extenderList[i] = GetExtenders(extensionMgr, contextualCATIDs[c], selectedObjects[i], extenderList[i]);
                    }
                }

                // did we create items for the first time?
                //
                if (firstWithItems == -1 && extenderList[i] != null && extenderList[i].Count > 0) {
                    firstWithItems = i;
                }
                
                // make sure the first one has items, otherwise
                // we can't do an intersection, so quit
                //
                if (i == 0 && firstWithItems == -1) {
                     break;
                }
            }

            // the very first item must have extenders or we can skip the merge too
            //
            if (firstWithItems == 0) {

                // now we've gotta merge the extender names to get the common ones...
                // so we just walk through the list of the first one and see if all
                // the others have the values...
                string[] hashKeys = new string[extenderList[0].Keys.Count];
                extenderList[0].Keys.CopyTo(hashKeys, 0);
                nullListFound = false;

                // walk through all the others looking for the common items.
                for (int n = 0; !nullListFound && n < hashKeys.Length; n++)
                {
                    bool found = true;
                    string name = (string)hashKeys[n];

                    // add it to the total list
                    allExtenders.Add(extenderList[0][name]);

                    // walk through all the extender lists looking for 
                    // and item of this name.  If one doesn't have it,
                    // we remove it from all the lists, but continue
                    // to walk through because we need to 
                    // add all of the extenders to the global list
                    // for the IFilterProperties walk below
                    //
                    for (int i = 1; i < extenderList.Length; i++) {
                        // if we find a null list, quit
                        if (extenderList[i] == null || extenderList[i].Count == 0) {
                            nullListFound = true;
                            break;
                        }

                        object extender = extenderList[i][name];

                        // do we have this item?
                        if (found) {
                            found &= (extender != null);
                        }

                        // add it to the total list
                        allExtenders.Add(extender);

                        // if we don't find it, remove it from this list
                        //
                        if (!found) {
                            // If this item is in the
                            // middle of the list, do we need to go back
                            // through and remove it from the prior lists?
                            //
                            extenderList[i].Remove(name);
                        }
                    }

                    // if we don't find it, remove it from the list
                    //
                    if (!found) {
                        object extenderItem = extenderList[0][name];
                        extenderList[0].Remove(name);
                    }
                 
                }
            }
            return true;
        }

        public object[] GetExtendedObjects(object[] selectedObjects) { // INTENTIONAL CHANGE from VSIP version of AutomationExtenderManager.cs: internal to public
			Scope.LogDebug(">>> Entering GetExtendedObjects(selectedObjects={SelectedObjects})", selectedObjects);
            if (extensionMgr == null || selectedObjects == null || selectedObjects.Length == 0) {
                return selectedObjects;
            }

            Hashtable[] extenderList = null;
            ArrayList allExtenders = new ArrayList();
			Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): allExtenders → {AllExtenders}", selectedObjects, allExtenders);
            bool fail = false;
            if (!GetAllExtenders(selectedObjects, allExtenders, ref extenderList, ref fail))
                return selectedObjects;

            // do the IFilterProperties stuff
            // here we walk through all the items and apply I filter properties...
            // 1: do the used items
            // 2: do the discarded items.
            // 
            // this makes me queasy just thinking about it.
            //
            IEnumerator extEnum = allExtenders.GetEnumerator();
			Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): extEnum → {ExtEnum}", selectedObjects, extEnum);
            Hashtable modifiedObjects = new Hashtable();
			Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): modifiedObjects → {ModifiedObjects}", selectedObjects, modifiedObjects);

            while (extEnum.MoveNext())
            {
                object extender = extEnum.Current;
                IFilterProperties dteFilter = extender as IFilterProperties;
                AutomationExtMgr_IFilterProperties privateFilter = extender as AutomationExtMgr_IFilterProperties;

                Debug.Assert(privateFilter == null || dteFilter != null, "How did we get a private filter but no public DTE filter?");

                if (dteFilter != null)
                {
                    vsFilterProperties filter;

                    // ugh, walk through all the properties of all the objects
                    // and see if this guy would like to filter them
                    // icky and n^2, but that's the spec...
                    //
                    for (int x = 0; x < selectedObjects.Length; x++)
                    {
                        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(selectedObjects[x], new Attribute[0]); // INTENTIONAL CHANGE from VSIP version of AutomationExtenderManager.cs: passing in empty Attribute array instead of {BrowsableAttribute.Yes} - see comments at beginning
						Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): props → {Props}", selectedObjects, props);
                        props.Sort();
                        for (int p = 0; p < props.Count; p++)
                        {
                            filter = vsFilterProperties.vsFilterPropertiesNone;
                            if (privateFilter != null)
                            {
                                if (VSConstants.S_OK != privateFilter.IsPropertyHidden(props[p].Name, out filter))
                                {
                                    filter = vsFilterProperties.vsFilterPropertiesNone;
                                }
                            }
                            else
                            {
                                filter = dteFilter.IsPropertyHidden(props[p].Name);
                            }

                            FilteredObjectWrapper filteredObject = (FilteredObjectWrapper)modifiedObjects[selectedObjects[x]];
							Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): filteredObject → {FilteredObject}", selectedObjects, filteredObject);
                            if (filteredObject == null)
                            {
                                filteredObject = new FilteredObjectWrapper(selectedObjects[x]);
                                modifiedObjects[selectedObjects[x]] = filteredObject;
                            }

                            switch (filter)
                            {
                                case vsFilterProperties.vsFilterPropertiesAll:
                                    filteredObject.FilterProperty(props[p], BrowsableAttribute.No);
                                    break;
                                case vsFilterProperties.vsFilterPropertiesSet:
                                    filteredObject.FilterProperty(props[p], ReadOnlyAttribute.Yes);
                                    break;
                            }
                        }
                    }
                }
            }

            // finally, wrap any extended objects in extender proxies for browsing...
            //
            bool applyExtenders = extenderList[0].Count > 0 && !fail;
            if (modifiedObjects.Count > 0 || applyExtenders)
            {


                // create the return array
                selectedObjects = (object[])selectedObjects.Clone();
				Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): selectedObjects → {SelectedObjects1}", selectedObjects, selectedObjects);
                Dictionary<object, ExtendedObjectWrapper> objectsWrapperCollection = new Dictionary<object, ExtendedObjectWrapper>();
				Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): objectsWrapperCollection → {ObjectsWrapperCollection}", selectedObjects, objectsWrapperCollection);
                for (int i = 0; i < selectedObjects.Length; i++)
                {
                    object originalObj = selectedObjects[i];
                    object obj = modifiedObjects[originalObj];
					Scope.LogDebug("GetExtendedObjects(selectedObjects={SelectedObjects}): obj → {Obj}", selectedObjects, obj);
                    if (obj == null)
                    {
                        if (applyExtenders)
                        {
                            obj = originalObj;
                        }
                        else
                        {
                            continue;
                        }
                    }
                    selectedObjects[i] = new ExtendedObjectWrapper(obj, extenderList[i], objectsWrapperCollection, originalObj);
                }
            }

            // phewwwy, done!
			Scope.LogDebug("<<< Exiting GetExtendedObjects(selectedObjects={SelectedObjects})", selectedObjects);
            return selectedObjects;
        }

        private static string GetCatID(object component) {
			Scope.LogDebug(">>> Entering GetCatID(component={Component})", component);
            // 1 : handle intrinsic extensions
            string catID = null;
			Scope.LogDebug("GetCatID(component={Component}): catID → {CatID}", component, catID);

            if (Marshal.IsComObject(component)) {
                bool success = false;
				Scope.LogDebug("GetCatID(component={Component}): success → {Success}", component, success);
                Type descriptorType = Type.GetType("System.Windows.Forms.ComponentModel.Com2Interop.ComNativeDescriptor, " + typeof(System.Windows.Forms.Form).Assembly.FullName);
				Scope.LogDebug("GetCatID(component={Component}): descriptorType → {DescriptorType}", component, descriptorType);
                Debug.Assert(descriptorType != null, "No comnative descriptor; we can't get native property values");
                if (descriptorType != null) {
                    MethodInfo getPropertyValue = descriptorType.GetMethod("GetNativePropertyValue", BindingFlags.Static | BindingFlags.Public);
					Scope.LogDebug("GetCatID(component={Component}): getPropertyValue → {GetPropertyValue}", component, getPropertyValue);
                    Debug.Assert(getPropertyValue != null, "Unable to find GetNativePropertyValue on ComNativeDescriptor");
                    if (getPropertyValue != null)
                    {
                        object[] args = new object[] {component, extenderPropName, success};
                        catID = (string)getPropertyValue.Invoke(null, args);
                        success = (bool)args[2];
                    }
                }
            }
            else {
                PropertyInfo propCatID = TypeDescriptor.GetReflectionType(component).GetProperty(extenderPropName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.GetProperty);
				Scope.LogDebug("GetCatID(component={Component}): propCatID → {PropCatID}", component, propCatID);
                if (propCatID != null) {
                    object[] tempIndex = null;
                    catID = (string)propCatID.GetValue(component, tempIndex);
                }
            }

            if (catID != null && catID.Length > 0) {
                try {
                    // is this a valid catID string?
                    Guid g = new Guid(catID);
					Scope.LogDebug("GetCatID(component={Component}): g → {G}", component, g);
                }
                catch (FormatException) {
					Scope.LogError("Exception in GetCatID(component={Component}): {Arg1}", component, FormatException.getMessage());
                    Debug.Fail("'" + catID + "' is not a valid CatID (GUID) string");
                    catID = null;
                }
            }
            else {
                catID = null;
            }
            
			Scope.LogDebug("<<< Exiting GetCatID(component={Component})", component);
            return catID;
        }
        
        private static string[] GetContextualCatIDs(ObjectExtenders extensionMgr) {
			Scope.LogDebug(">>> Entering GetContextualCatIDs(extensionMgr={ExtensionMgr})", extensionMgr);
            string[] catIds = null;

            try {
                Object obj = extensionMgr.GetContextualExtenderCATIDs();
			Scope.LogError("Exception in GetContextualCatIDs(extensionMgr={ExtensionMgr}): {Arg1}", extensionMgr, FormatException.Message);
			Scope.LogDebug("<<< Exiting GetContextualCatIDs(extensionMgr={ExtensionMgr})", extensionMgr);
				Scope.LogDebug("GetContextualCatIDs(extensionMgr={ExtensionMgr}): obj → {Obj}", extensionMgr, obj);

#if DEBUG
                string vType = obj.GetType().FullName;
#endif

                if (obj.GetType().IsArray) {
                    Array catIDArray = (Array)obj;
					Scope.LogDebug("GetContextualCatIDs(extensionMgr={ExtensionMgr}): catIDArray → {CatIDArray}", extensionMgr, catIDArray);
                    if (typeof(string).IsAssignableFrom(catIDArray.GetType().GetElementType())) {
                        catIds = (string[])catIDArray;
                    }
					Scope.LogDebug("GetContextualCatIDs(extensionMgr={ExtensionMgr}): catIds → {CatIds}", extensionMgr, catIds);
                }
            }
            catch {
            }

            return catIds;
        }

        private static string[] GetExtenderNames(ObjectExtenders extensionMgr, string catID, object extendee) {
		Scope.LogDebug(">>> Entering GetExtenderNames(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee})", extensionMgr, catID, extendee);

            if (extensionMgr == null) {
                return new string[0];
            }

            try {
                Object obj = extensionMgr.GetExtenderNames(catID, extendee);
				Scope.LogDebug("GetExtenderNames(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee}): obj → {Obj}", extensionMgr, catID, extendee, obj);

                if (obj == null || Convert.IsDBNull(obj)) {
                    return new string[0];
                }

                if (obj is Array && typeof(string).IsAssignableFrom(obj.GetType().GetElementType())) {
                    return(string[])((Array)obj);
                }
            }
            catch  {
				Scope.LogError("Exception in GetExtenderNames(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee}): {Arg3}", extensionMgr, catID, extendee, FormatException.Message);
			Scope.LogDebug("<<< Exiting GetExtenderNames(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee})", extensionMgr, catID, extendee);
                return new string[0];
            }

            return new string[0];
        }

        private static Hashtable GetExtenders(ObjectExtenders extensionMgr, string catID, object extendee, Hashtable ht) {
			Scope.LogDebug(">>> Entering GetExtenders(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee},ht={Ht})", extensionMgr, catID, extendee, ht);
            if (extensionMgr == null) {
                return null;
            }

            if (ht == null) {
                ht = new Hashtable();
				Scope.LogDebug("GetExtenders(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee},ht={Ht}): ht → {Ht1}", extensionMgr, catID, extendee, ht, ht);
            }

            object pDisp = extendee;

            // generate the extender name list.
            string[] extenderNames = GetExtenderNames(extensionMgr, catID, pDisp);

            for (int i = 0; i < extenderNames.Length; i++) {
                try {
                    object pDispExtender = extensionMgr.GetExtender(catID, extenderNames[i], pDisp);
					Scope.LogDebug("GetExtenders(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee},ht={Ht}): pDispExtender → {PDispExtender}", extensionMgr, catID, extendee, ht, pDispExtender);

                    if (pDispExtender != null) {
                        // we've got one, so add it to our list
                        ht.Add(extenderNames[i], pDispExtender);
                    }
                }
                catch {
				Scope.LogError("Exception in GetExtenders(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee},ht={Ht}): {Arg4}", extensionMgr, catID, extendee, ht, FormatException.Message);
                }
            }
			Scope.LogDebug("<<< Exiting GetExtenders(extensionMgr={ExtensionMgr},catID={CatID},extendee={Extendee},ht={Ht})", extensionMgr, catID, extendee, ht);
            return ht;
        }
        
    }
    
    [ComImport, Guid("aade1f59-6ace-43d1-8fca-42af3a5c4f3c"),InterfaceTypeAttribute(ComInterfaceType.InterfaceIsDual)]
    internal interface  AutomationExtMgr_IFilterProperties {
   
           [return: System.Runtime.InteropServices.MarshalAs(UnmanagedType.I4)]
           [PreserveSig]                             
           int IsPropertyHidden(string name, [Out]out vsFilterProperties propertyHidden);
   
     }


    internal class ExtendedObjectWrapper : ICustomTypeDescriptor {
    #if DEBUG
        private static int count = 0;
        private int identity;
    #endif
    
        private object baseObject;
        
        // a hash table hashed on property names, with a ExtenderItem of the property and the
        // object it belongs to.
        private Hashtable extenderList;
        private Dictionary<string, object> extenderDictionaryCorrected = new Dictionary<string, object>();
        private Dictionary<object, ExtendedObjectWrapper> collection = null;

        internal ExtendedObjectWrapper(object baseObject, Hashtable extenderList, Dictionary<object, ExtendedObjectWrapper> collection, object originalBaseObject) {
		Scope.LogDebug(">>> Entering ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject})", baseObject, extenderList, collection, originalBaseObject);
        #if DEBUG
            this.identity = ++count;
			Scope.LogDebug("ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject}): identity → {Identity}", baseObject, extenderList, collection, originalBaseObject, identity);
			Scope.LogDebug("ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject}): this.identity → {Arg4}", baseObject, extenderList, collection, originalBaseObject, this.identity);
			Scope.LogDebug("ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject}): baseObject → {BaseObject1}", baseObject, extenderList, collection, originalBaseObject, baseObject);
			Scope.LogDebug("ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject}): extenderList → {ExtenderList1}", baseObject, extenderList, collection, originalBaseObject, extenderList);
        #endif 
            this.baseObject = baseObject;
            this.collection = collection != null ? collection : new Dictionary<object, ExtendedObjectWrapper>(); 
			Scope.LogDebug("ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject}): this.baseObject → {Arg4}", baseObject, extenderList, collection, originalBaseObject, this.baseObject);
            this.extenderList = CreateExtendedProperties(extenderList);
            this.collection[originalBaseObject] = this;
			Scope.LogDebug("<<< Exiting ExtendedObjectWrapper(baseObject={BaseObject},extenderList={ExtenderList},collection={Collection},originalBaseObject={OriginalBaseObject})", baseObject, extenderList, collection, originalBaseObject);
        }


        /// <devdoc>
        ///     Creates the extended descriptors for an object given a list of extenders
        ///     and property names.
        /// </devdoc>
        private Hashtable CreateExtendedProperties(Hashtable extenderList) {
			Scope.LogDebug(">>> Entering CreateExtendedProperties(extenderList={ExtenderList})", extenderList);
            string[] keys = new string[extenderList.Keys.Count];
            extenderList.Keys.CopyTo(keys, 0);
            Hashtable extenders = new Hashtable();
			Scope.LogDebug("CreateExtendedProperties(extenderList={ExtenderList}): extenders → {Extenders}", extenderList, extenders);

            for (int i = 0; i < keys.Length; i++) {
                string name = keys[i];
                object extender = extenderList[name];
                this.extenderDictionaryCorrected[name] = extender;
                PropertyDescriptorCollection props = TypeDescriptor.GetProperties(extender, new Attribute[0]); // INTENTIONAL CHANGE from VSIP version of AutomationExtenderManager.cs: passing in empty Attribute array instead of {BrowsableAttribute.Yes} - see comments at beginning
				Scope.LogDebug("CreateExtendedProperties(extenderList={ExtenderList}): props → {Props}", extenderList, props);
                props.Sort();

                if (props != null) {
                    for (int p = 0; p < props.Count; p++) {
                        #if DEBUG
                            string pname = props[p].Name;
                            Debug.Assert(extenders[pname] == null, "multiple extenders of name '" + pname + "' detected");
                        #endif
                        extenders[props[p].Name] = new ExtenderItem(props[p], extender, this, name);
                    }
                }
            }
			Scope.LogDebug("<<< Exiting CreateExtendedProperties(extenderList={ExtenderList})", extenderList);
            return extenders;
        }

        /// <devdoc>
        ///     Retrieves an array of member attributes for the given object.
        /// </devdoc>
        AttributeCollection ICustomTypeDescriptor.GetAttributes() {
            return TypeDescriptor.GetAttributes(baseObject);
        }

        /// <devdoc>
        ///     Retrieves the class name for this object.  If null is returned,
        ///     the type name is used.
        /// </devdoc>
        string ICustomTypeDescriptor.GetClassName() {
            return TypeDescriptor.GetClassName(baseObject);
        }

        /// <devdoc>
        ///     Retrieves the name for this object.  If null is returned,
        ///     the default is used.
        /// </devdoc>
        string ICustomTypeDescriptor.GetComponentName() {
            return TypeDescriptor.GetComponentName(baseObject);
        }

        TypeConverter ICustomTypeDescriptor.GetConverter() {
            return TypeDescriptor.GetConverter(baseObject);
        }

        EventDescriptor ICustomTypeDescriptor.GetDefaultEvent() {
            return null;
        }


        PropertyDescriptor ICustomTypeDescriptor.GetDefaultProperty() {
            return TypeDescriptor.GetDefaultProperty(baseObject);
        }

        object ICustomTypeDescriptor.GetEditor(Type editorBaseType) {
			Scope.LogDebug(">>> Entering GetEditor(editorBaseType={EditorBaseType})", editorBaseType);
			Scope.LogDebug("<<< Exiting GetEditor(editorBaseType={EditorBaseType})", editorBaseType);
            return TypeDescriptor.GetEditor(baseObject, editorBaseType);
        }

        /// <devdoc>
        ///     Retrieves an array of events that the given component instance
        ///     provides.  This may differ from the set of events the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional events.
        /// </devdoc>
        EventDescriptorCollection ICustomTypeDescriptor.GetEvents() {
            return TypeDescriptor.GetEvents(baseObject);
        }

        /// <devdoc>
        ///     Retrieves an array of events that the given component instance
        ///     provides.  This may differ from the set of events the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional events.  The returned array of events will be
        ///     filtered by the given set of attributes.
        /// </devdoc>
        EventDescriptorCollection ICustomTypeDescriptor.GetEvents(Attribute[] attributes) {
            return TypeDescriptor.GetEvents(baseObject, attributes);
        }

        /// <devdoc>
        ///     Retrieves an array of properties that the given component instance
        ///     provides.  This may differ from the set of properties the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional properties.
        /// </devdoc>
        PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties() {
            return ((ICustomTypeDescriptor)this).GetProperties(new Attribute[0]);
        }

        /// <devdoc>
        ///     Retrieves an array of properties that the given component instance
        ///     provides.  This may differ from the set of properties the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional properties.  The returned array of properties will be
        ///     filtered by the given set of attributes.
        /// </devdoc>
        PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties(Attribute[] attributes) {
            PropertyDescriptorCollection baseProps = TypeDescriptor.GetProperties(baseObject, attributes);

            PropertyDescriptor[] extProps = new PropertyDescriptor[extenderList.Count];

            IEnumerator propEnum = extenderList.Values.GetEnumerator();
            int count = 0;

            while (propEnum.MoveNext()) {
                PropertyDescriptor pd = (PropertyDescriptor)propEnum.Current;
                if (pd.Attributes.Contains(attributes)) {
                    extProps[count++] = pd;
                }
            }

            PropertyDescriptor[] allProps = new PropertyDescriptor[baseProps.Count + count];
            baseProps.CopyTo(allProps, 0);
            Array.Copy(extProps, 0, allProps, baseProps.Count, count);
            return new PropertyDescriptorCollection(allProps);
        }

        object ICustomTypeDescriptor.GetPropertyOwner(PropertyDescriptor pd) {
            if (pd != null) {
                ExtenderItem item = (ExtenderItem)extenderList[pd.Name];
                if (item != null && (pd == item.property || pd == item)) {
                    return item.extender;
                }
            }
            
            object unwrappedObject = baseObject;
            
            while (unwrappedObject is ICustomTypeDescriptor) {
                object lastObj = unwrappedObject;
                unwrappedObject = ((ICustomTypeDescriptor)unwrappedObject).GetPropertyOwner(pd);
                if (lastObj == unwrappedObject) {
                    break;
                }
            }
            
            return unwrappedObject;
        }

        internal object GetCorrectExtender(object extender, string propertyKey, object component)
        {
			Scope.LogDebug(">>> Entering GetCorrectExtender(extender={Extender},propertyKey={PropertyKey},component={Component})", extender, propertyKey, component);
            ExtendedObjectWrapper correctWrapper = this;

			Scope.LogDebug("GetCorrectExtender(extender={Extender},propertyKey={PropertyKey},component={Component}): correctWrapper → {CorrectWrapper}", extender, propertyKey, component, correctWrapper);
            if (component != null)
            {
                if (component is ExtendedObjectWrapper)
                {
                    correctWrapper = component as ExtendedObjectWrapper;
                    if (correctWrapper == null)
                    {
                        correctWrapper = this;
                    }
                }
                else
                {
                    if (!collection.TryGetValue(component, out correctWrapper) || correctWrapper == null)
                    {
                        correctWrapper = this;
                    }
                }
            }
            

            object correctExtender = extender;
			Scope.LogDebug("GetCorrectExtender(extender={Extender},propertyKey={PropertyKey},component={Component}): correctExtender → {CorrectExtender}", extender, propertyKey, component, correctExtender);
            if (correctWrapper != null && (!correctWrapper.extenderDictionaryCorrected.TryGetValue(propertyKey, out correctExtender) || correctExtender == null))
            {
                correctExtender = extender;
            }

			Scope.LogDebug(">>> Entering CorrectExtender(component={Component})", component);
			Scope.LogDebug("<<< Exiting CorrectExtender(component={Component})", component);
			Scope.LogDebug("<<< Exiting GetCorrectExtender(extender={Extender},propertyKey={PropertyKey},component={Component})", extender, propertyKey, component);
            return correctExtender;
        }

        private class ExtenderItem : PropertyDescriptor {
            internal readonly PropertyDescriptor property;
            internal readonly object             extender;
            internal ExtendedObjectWrapper owner;
            internal string propertyKey;

            internal ExtenderItem(PropertyDescriptor prop, object extenderObject, ExtendedObjectWrapper owner, string propertyKey) : base(prop) {
				Scope.LogDebug(">>> Entering ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey})", prop, extenderObject, owner, propertyKey);
                Debug.Assert(prop != null, "Null property passed to ExtenderItem");
                Debug.Assert(extenderObject != null, "Null extenderObject passed to ExtenderItem");
                this.property = prop;
				Scope.LogInformation("ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey}): property → {Property}", prop, extenderObject, owner, propertyKey, property);
				Scope.LogDebug("ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey}): this.property → {Arg4}", prop, extenderObject, owner, propertyKey, this.property);
				Scope.LogDebug("ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey}): owner → {Owner1}", prop, extenderObject, owner, propertyKey, owner);
                this.extender = extenderObject;
                this.owner = owner;
				Scope.LogDebug("ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey}): extender → {Extender}", prop, extenderObject, owner, propertyKey, extender);
                this.propertyKey = propertyKey;
				Scope.LogDebug("ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey}): this.extender → {Arg4}", prop, extenderObject, owner, propertyKey, this.extender);
				Scope.LogDebug("<<< Exiting ExtenderItem(prop={Prop},extenderObject={ExtenderObject},owner={Owner},propertyKey={PropertyKey})", prop, extenderObject, owner, propertyKey);
            }

            internal object CorrectExtender(object component)
            {
                return owner.GetCorrectExtender(extender, propertyKey, component);
            }
            
            public override Type ComponentType {
                get {
                    return property.ComponentType;
                }
            }

            public override TypeConverter Converter {
                get {
                    return property.Converter;
                }
            }
        
            public override bool IsLocalizable {
                get {
                    return property.IsLocalizable;
               }
            }
            
            public override bool IsReadOnly { 
                get{
                    return property.IsReadOnly;
                }
            }

            public override Type PropertyType { 
                get{
                    return property.PropertyType;
                }
            }
            
            public override bool CanResetValue(object component) {
				Scope.LogDebug(">>> Entering CanResetValue(component={Component})", component);
				Scope.LogDebug("<<< Exiting CanResetValue(component={Component})", component);
                return property.CanResetValue(CorrectExtender(component));
            }
            
            public override string DisplayName {
                get {
                    return property.DisplayName;
                }
            }

            public override object GetEditor(Type editorBaseType) {
                return property.GetEditor(editorBaseType);
            }
            
            public override object GetValue(object component) {
				Scope.LogDebug(">>> Entering GetValue(component={Component})", component);
				Scope.LogDebug("<<< Exiting GetValue(component={Component})", component);
                return property.GetValue(CorrectExtender(component));
            }
            
            public override void ResetValue(object component) {
                property.ResetValue(CorrectExtender(component));
            }

            public override void SetValue(object component, object value) {
                property.SetValue(CorrectExtender(component), value);
				Scope.LogDebug(">>> Entering SetValue(component={Component},value={Value})", component, value);
				Scope.LogWarning("Throwing NotSupportedException from SetValue(component={Component},value={Value})", component, value);
				Scope.LogDebug("<<< Exiting SetValue(component={Component},value={Value})", component, value);
            }


            public override bool ShouldSerializeValue(object component) {
				Scope.LogDebug(">>> Entering ShouldSerializeValue(component={Component})", component);
				Scope.LogDebug("<<< Exiting ShouldSerializeValue(component={Component})", component);
                return property.ShouldSerializeValue(CorrectExtender(component));
            }


            // BEGIN INTENTIONAL CHANGES from VSIP version of AutomationExtenderManager.cs
            //   Clients interested in receiving the ValueChanged
            //   event through the ExtenderItem property descriptor subclass
            //   need to have their request forwarded to the wrapped property,
            //   which is where the change will actually take place and from
            //   where the ValueChanged event will actually be fired.  So we override
            //   AddValueChanged and RemoveValueChanged.  Note that
            //   like SetValue, we pass in the extender as the component, ignoring
            //   the component passed in.  Otherwise the event would not fire properly.

            public override void AddValueChanged(object component, EventHandler handler)
            {
				Scope.LogDebug(">>> Entering AddValueChanged(component={Component},handler={Handler})", component, handler);
                property.AddValueChanged(CorrectExtender(component), handler);
				Scope.LogDebug("<<< Exiting AddValueChanged(component={Component},handler={Handler})", component, handler);
            }

            public override void RemoveValueChanged(object component, EventHandler handler)
            {
				Scope.LogDebug(">>> Entering RemoveValueChanged(component={Component},handler={Handler})", component, handler);
                property.RemoveValueChanged(CorrectExtender(component), handler);
				Scope.LogDebug("<<< Exiting RemoveValueChanged(component={Component},handler={Handler})", component, handler);
            }

            // END INTENTIONAL CHANGES


        }
    }
    
    internal class FilteredObjectWrapper : ICustomTypeDescriptor {
        private object baseObject;
        private Hashtable filteredProps;

        internal FilteredObjectWrapper(object baseObject) {
			Scope.LogDebug(">>> Entering FilteredObjectWrapper(baseObject={BaseObject})", baseObject);
            this.baseObject = baseObject;
            this.filteredProps = new Hashtable();
			Scope.LogDebug("FilteredObjectWrapper(baseObject={BaseObject}): this.baseObject → {Arg1}", baseObject, this.baseObject);
			Scope.LogDebug("FilteredObjectWrapper(baseObject={BaseObject}): filteredProps → {FilteredProps}", baseObject, filteredProps);
			Scope.LogDebug("<<< Exiting FilteredObjectWrapper(baseObject={BaseObject})", baseObject);
        }
        
        /// <devdoc>
        ///     Filters the given property with the given member attribute.  We only
        ///     support filtering by adding a single attribute here.
        /// </devdoc>
        internal void FilterProperty(PropertyDescriptor prop, Attribute attr) {
			Scope.LogDebug(">>> Entering FilterProperty(prop={Prop},attr={Attr})", prop, attr);
            filteredProps[prop] = attr;
			Scope.LogDebug("<<< Exiting FilterProperty(prop={Prop},attr={Attr})", prop, attr);
        }

        /// <devdoc>
        ///     Retrieves an array of member attributes for the given object.
        /// </devdoc>
        AttributeCollection ICustomTypeDescriptor.GetAttributes() {
            return TypeDescriptor.GetAttributes(baseObject);
        }

        /// <devdoc>
        ///     Retrieves the class name for this object.  If null is returned,
        ///     the type name is used.
        /// </devdoc>
        string ICustomTypeDescriptor.GetClassName() {
            return TypeDescriptor.GetClassName(baseObject);
        }

        /// <devdoc>
        ///     Retrieves the name for this object.  If null is returned,
        ///     the default is used.
        /// </devdoc>
        string ICustomTypeDescriptor.GetComponentName() {
            return TypeDescriptor.GetComponentName(baseObject);
        }

        TypeConverter ICustomTypeDescriptor.GetConverter() {
            return TypeDescriptor.GetConverter(baseObject);
        }

        EventDescriptor ICustomTypeDescriptor.GetDefaultEvent() {
            return null;
        }

        PropertyDescriptor ICustomTypeDescriptor.GetDefaultProperty() {
            return TypeDescriptor.GetDefaultProperty(baseObject);
        }

        object ICustomTypeDescriptor.GetEditor(Type editorBaseType) {
            return TypeDescriptor.GetEditor(baseObject, editorBaseType);
        }

        /// <devdoc>
        ///     Retrieves an array of events that the given component instance
        ///     provides.  This may differ from the set of events the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional events.
        /// </devdoc>
        EventDescriptorCollection ICustomTypeDescriptor.GetEvents() {
            return TypeDescriptor.GetEvents(baseObject);
        }

        /// <devdoc>
        ///     Retrieves an array of events that the given component instance
        ///     provides.  This may differ from the set of events the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional events.  The returned array of events will be
        ///     filtered by the given set of attributes.
        /// </devdoc>
        EventDescriptorCollection ICustomTypeDescriptor.GetEvents(Attribute[] attributes) {
            return TypeDescriptor.GetEvents(baseObject, attributes);
        }

        /// <devdoc>
        ///     Retrieves an array of properties that the given component instance
        ///     provides.  This may differ from the set of properties the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional properties.
        /// </devdoc>
        PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties() {
            return ((ICustomTypeDescriptor)this).GetProperties(new Attribute[0]);
        }

        /// <devdoc>
        ///     Retrieves an array of properties that the given component instance
        ///     provides.  This may differ from the set of properties the class
        ///     provides.  If the component is sited, the site may add or remove
        ///     additional properties.  The returned array of properties will be
        ///     filtered by the given set of attributes.
        /// </devdoc>
        PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties(Attribute[] attributes) {
            PropertyDescriptorCollection baseProps = TypeDescriptor.GetProperties(baseObject, attributes);
            
            if (filteredProps.Keys.Count > 0) {
                ArrayList propList = new ArrayList();
                
                foreach (PropertyDescriptor prop in baseProps) {
                    Attribute attr = (Attribute)filteredProps[prop];
                    if (attr != null) {
                        //BEGIN INTENTIONAL CHANGES from VSIP version of AutomationExtenderManager.cs
                        PropertyDescriptor filteredProp;
                        if (attr is System.ComponentModel.ReadOnlyAttribute)
                        {
                            // If we're filtering this property to be read-only, we want to simply wrap it
                            //   with a class that makes the property appear read-only.  We don't use 
                            //   TypeDescriptor.CreateProperty() because it doesn't work well with
                            //   Com2PropertyDescriptor (gives an exception trying to get the value).
                            //   We can't change this behavior for properties we're "hiding"
                            //   without changing current behavior in the project designer.
                            filteredProp = new ReadOnlyPropertyDescriptorWrapper(prop);
                        }
                        else
                        {
                            filteredProp = TypeDescriptor.CreateProperty(baseObject.GetType(), prop, attr);
                        }
                        //END INTENTIONAL CHANGES

                        if (filteredProp.Attributes.Contains(attributes))
                        {
                            propList.Add(filteredProp);
                        }
                    }
                    else {
                        propList.Add(prop);
                    }
                }
                
                PropertyDescriptor[] propArray = new PropertyDescriptor[propList.Count];
                propList.CopyTo(propArray, 0);
                baseProps = new PropertyDescriptorCollection(propArray);
            }
            
            return baseProps;
        }

        object ICustomTypeDescriptor.GetPropertyOwner(PropertyDescriptor pd) {
            return baseObject;
        }


        ////////////////////////////////////////

        /// <summary>
        /// Wraps a PropertyDescriptor but changes it to read-only.  All other
        ///   functionality is delegated to the original property descriptor.
        /// </summary>
        internal class ReadOnlyPropertyDescriptorWrapper : PropertyDescriptor
        {
            PropertyDescriptor prop;

            public ReadOnlyPropertyDescriptorWrapper(PropertyDescriptor prop)
                : base(prop.Name, AttributeCollectionToArray(prop.Attributes))
            {
				Scope.LogDebug(">>> Entering ReadOnlyPropertyDescriptorWrapper(prop={Prop})", prop);
                this.prop = prop;
				Scope.LogDebug("ReadOnlyPropertyDescriptorWrapper(prop={Prop}): prop → {Prop1}", prop, prop);
				Scope.LogDebug("ReadOnlyPropertyDescriptorWrapper(prop={Prop}): this.prop → {Arg1}", prop, this.prop);
				Scope.LogDebug("<<< Exiting ReadOnlyPropertyDescriptorWrapper(prop={Prop})", prop);
            }

            /// <summary>
            /// Creates an Attribute array from an AttributeCollection instance
            /// </summary>
            /// <param name="collection"></param>
            /// <returns></returns>
            private static Attribute[] AttributeCollectionToArray(AttributeCollection collection)
            {
				Scope.LogDebug(">>> Entering AttributeCollectionToArray(collection={Collection})", collection);
                Attribute[] array = new Attribute[collection.Count];
                collection.CopyTo(array, 0);
				Scope.LogDebug("<<< Exiting AttributeCollectionToArray(collection={Collection})", collection);
                return array;
            }

            public override bool CanResetValue(object component)
            {
				Scope.LogDebug(">>> Entering ResetValue(component={Component})", component);
				Scope.LogDebug("<<< Exiting ResetValue(component={Component})", component);
                return false; //override original property descriptor
            }

            public override Type ComponentType
            {
                get
                {
                    return prop.ComponentType;
                }
            }

            public override object GetValue(object component)
            {
                return prop.GetValue(component);
            }

            public override bool IsReadOnly
            {
                get
                {
                    return true; //override original property descriptor
                }
            }

            public override Type PropertyType
            {
                get
                {
                    return prop.PropertyType;
                }
            }

            public override void ResetValue(object component)
            {
                throw new NotSupportedException(); //override original property descriptor
            }

            public override void SetValue(object component, object value)
            {
                throw new NotSupportedException(); //override original property descriptor
            }

            public override bool ShouldSerializeValue(object component)
            {
                return prop.ShouldSerializeValue(component);
            }

            public override TypeConverter Converter
            {
                get
                {
                    return prop.Converter;
                }
            }
        }



    }
}

