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
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.VisualStudio.FSharp.ProjectSystem;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem.Automation
{
    /// <summary>
    /// Contains all of the properties of a given object that are contained in a generic collection of properties.
    /// </summary>
    [SuppressMessage("Microsoft.Naming", "CA1710:IdentifiersShouldHaveCorrectSuffix")]
    [CLSCompliant(false), ComVisible(true)]
    public class OAProperties : EnvDTE.Properties
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private NodeProperties target;
        private Dictionary<string, EnvDTE.Property> properties = new Dictionary<string, EnvDTE.Property>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Defines the NodeProperties object that contains the defines the properties.
        /// </summary>
        public NodeProperties Target
        {
            get
            {
                return this.target;
            }
        }

        /// <summary>
        /// The hierarchy node for the object which properties this item represent
        /// </summary>
        public HierarchyNode Node
        {
            get
            {
                return this.Target.Node;
            }
        }

        /// <summary>
        /// Defines a dictionary of the properties contained.
        /// </summary>
        public Dictionary<string, EnvDTE.Property> Properties
        {
            get
            {
                return this.properties;
            }
        }

        internal OAProperties(NodeProperties target)
        {
			Scope.LogDebug(">>> Entering OAProperties(target={Target})", target);
            System.Diagnostics.Debug.Assert(target != null);

            this.target = target;
			Scope.LogDebug("OAProperties(target={Target}): target → {Target1}", target, target);
			Scope.LogDebug("OAProperties(target={Target}): this.target → {Arg1}", target, this.target);
            this.AddPropertiesFromType(target.GetType());
			Scope.LogDebug("<<< Exiting OAProperties(target={Target})", target);
        }

        /// <summary>
        /// For use by F# tooling only.
        /// </summary>
        public virtual object Application
        {
            get { return null; }
        }

        /// <summary>
        /// Gets a value indicating the number of objects in the collection.
        /// </summary>
        public int Count
        {
            get { return properties.Count; }
        }

        /// <summary>
        /// Gets the top-level extensibility object.
        /// </summary>
        public virtual EnvDTE.DTE DTE
        {
            get
            {
                return UIThread.DoOnUIThread(delegate() {
                    if (this.target == null || this.target.Node == null || this.target.Node.ProjectMgr == null || this.target.Node.ProjectMgr.IsClosed ||
                        this.target.Node.ProjectMgr.Site == null)
                    {
                        throw new InvalidOperationException();
                    }
                    return this.target.Node.ProjectMgr.Site.GetService(typeof(EnvDTE.DTE)) as EnvDTE.DTE;
                });
            }
        }

        /// <summary>
        /// Gets an enumeration for items in a collection. 
        /// </summary>
        /// <returns>An enumerator. </returns>
        public IEnumerator GetEnumerator()
        {
			Scope.LogDebug(">>> Entering GetEnumerator()");
            if (this.properties == null)
            {
                yield return null;
                yield break;
            }

            if (this.properties.Count == 0)
            {
                yield return new OANullProperty(this);
            }

            IEnumerator enumerator = this.properties.Values.GetEnumerator();
			Scope.LogDebug("GetEnumerator(): enumerator → {Enumerator}", enumerator);

            while (enumerator.MoveNext())
            {
                yield return enumerator.Current;
            }
			Scope.LogDebug("<<< Exiting GetEnumerator()");
        }

        /// <summary>
        /// Returns an indexed member of a Properties collection. 
        /// </summary>
        /// <param name="index">The index at which to return a member.</param>
        /// <returns>A Property object.</returns>
        public virtual EnvDTE.Property Item(object index)
        {
			Scope.LogDebug(">>> Entering Item(index={Index})", index);
            if (index is string)
            {
                string indexAsString = (string)index;
                if (this.properties.ContainsKey(indexAsString))
                {
                    return (EnvDTE.Property)this.properties[indexAsString];
                }
            }
            else if (index is int)
            {
                int realIndex = (int)index - 1;
				Scope.LogDebug("Item(index={Index}): realIndex → {RealIndex}", index, realIndex);
                if (realIndex >= 0 && realIndex < this.properties.Count)
                {
                    IEnumerator enumerator = this.properties.Values.GetEnumerator();
					Scope.LogDebug("Item(index={Index}): enumerator → {Enumerator}", index, enumerator);

                    int i = 0;
                    while (enumerator.MoveNext())
                    {
                        if (i++ == realIndex)
                        {
							Scope.LogDebug("<<< Exiting Item(index={Index})", index);
                            return (EnvDTE.Property)enumerator.Current;
                        }
                    }
                }
            }

            throw new ArgumentException(SR.GetString(SR.InvalidParameter, CultureInfo.CurrentUICulture), "index");
        }

        public virtual object Parent
        {
            get { return null; }
        }

        /// <summary>
        /// Add properties to the collection of properties filtering only those properties which are com-visible and AutomationBrowsable
        /// </summary>
        /// <param name="targetType">The type of NodeProperties the we should filter on</param>
        public void AddPropertiesFromType(Type targetType)
        {
			Scope.LogDebug(">>> Entering AddPropertiesFromType(targetType={TargetType})", targetType);
            Debug.Assert(targetType != null);

            // If the type is not COM visible, we do not expose any of the properties
            if (!IsComVisible(targetType))
                return;

            // Add all properties being ComVisible and AutomationVisible 
            PropertyInfo[] propertyInfos = targetType.GetProperties();
            foreach (PropertyInfo propertyInfo in propertyInfos)
            {
                if (!IsInMap(propertyInfo) && IsComVisible(propertyInfo) && IsAutomationVisible(propertyInfo))
                {
                    AddProperty(propertyInfo);
					Scope.LogDebug(">>> Entering IsComVisible(targetType={TargetType})", targetType);
					Scope.LogDebug("<<< Exiting IsComVisible(targetType={TargetType})", targetType);
                }
            }
			Scope.LogDebug("<<< Exiting AddPropertiesFromType(targetType={TargetType})", targetType);
        }

        /// <summary>
        /// Creates a new OAProperty object and adds it to the current list of properties
        /// </summary>
        /// <param name="propertyInfo">The property to be associated with an OAProperty object</param>
        public virtual void AddProperty(PropertyInfo propertyInfo)
        {
			Scope.LogDebug(">>> Entering AddProperty(propertyInfo={PropertyInfo})", propertyInfo);
            this.properties.Add(propertyInfo.Name, new OAProperty(this, propertyInfo));
			Scope.LogDebug("<<< Exiting AddProperty(propertyInfo={PropertyInfo})", propertyInfo);
        }

        private bool IsInMap(PropertyInfo propertyInfo)
        {
			Scope.LogDebug(">>> Entering IsInMap(propertyInfo={PropertyInfo})", propertyInfo);
			Scope.LogDebug("<<< Exiting IsInMap(propertyInfo={PropertyInfo})", propertyInfo);
            return this.properties.ContainsKey(propertyInfo.Name);
        }

        private bool IsAutomationVisible(PropertyInfo propertyInfo)
        {
			Scope.LogDebug(">>> Entering IsAutomationVisible(propertyInfo={PropertyInfo})", propertyInfo);
            object[] customAttributesOnProperty = propertyInfo.GetCustomAttributes(typeof(AutomationBrowsableAttribute), true);

            foreach (AutomationBrowsableAttribute attr in customAttributesOnProperty)
            {
                if (!attr.Browsable)
                {
                    return false;
                }
            }
			Scope.LogDebug("<<< Exiting IsAutomationVisible(propertyInfo={PropertyInfo})", propertyInfo);
            return true;
        }

        private bool IsComVisible(Type targetType)
        {
			Scope.LogDebug(">>> Entering IsComVisible(targetType={TargetType})", targetType);
            object[] customAttributesOnProperty = targetType.GetCustomAttributes(typeof(ComVisibleAttribute), true);

            foreach (ComVisibleAttribute attr in customAttributesOnProperty)
            {
                if (!attr.Value)
                {
                    return false;
                }
            }
			Scope.LogDebug("<<< Exiting IsComVisible(targetType={TargetType})", targetType);
            return true;
        }

        private bool IsComVisible(PropertyInfo propertyInfo)
        {
            object[] customAttributesOnProperty = propertyInfo.GetCustomAttributes(typeof(ComVisibleAttribute), true);

            foreach (ComVisibleAttribute attr in customAttributesOnProperty)
            {
                if (!attr.Value)
                {
                    return false;
                }
            }
			Scope.LogDebug("<<< Exiting IsComVisible(propertyInfo={PropertyInfo})", propertyInfo);
            return true;
        }
    }
}
