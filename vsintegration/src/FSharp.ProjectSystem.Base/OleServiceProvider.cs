// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows; 
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Collections;
using System.Text;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using ShellConstants = Microsoft.VisualStudio.Shell.Interop.Constants;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
	[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
    internal class OleServiceProvider : IOleServiceProvider, IDisposable
    {
        public delegate object ServiceCreatorCallback(Type serviceType);

        private class ServiceData : IDisposable
        {
            private Type serviceType;
            private object instance;
            private ServiceCreatorCallback creator;
            private bool shouldDispose;
            public ServiceData(Type serviceType, object instance, ServiceCreatorCallback callback, bool shouldDispose)
            {
				Scope.LogDebug(">>> Entering ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose})", serviceType, instance, callback, shouldDispose);
                if (null == serviceType)
                {
					Scope.LogWarning("Throwing ArgumentNullException from ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose})", serviceType, instance, callback, shouldDispose);
                    throw new ArgumentNullException("serviceType");
                }
                if ((null == instance) && (null == callback))
                {
                    throw new ArgumentNullException();
                }
                this.serviceType = serviceType;
				Scope.LogDebug("ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose}): serviceType → {ServiceType1}", serviceType, instance, callback, shouldDispose, serviceType);
				Scope.LogDebug("ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose}): this.serviceType → {Arg4}", serviceType, instance, callback, shouldDispose, this.serviceType);
                this.instance = instance;
                this.creator = callback;
				Scope.LogDebug("ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose}): instance → {Instance1}", serviceType, instance, callback, shouldDispose, instance);
				Scope.LogDebug("ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose}): creator → {Creator}", serviceType, instance, callback, shouldDispose, creator);
				Scope.LogDebug("ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose}): this.instance → {Arg4}", serviceType, instance, callback, shouldDispose, this.instance);
                this.shouldDispose = shouldDispose;
				Scope.LogDebug("<<< Exiting ServiceData(serviceType={ServiceType},instance={Instance},callback={Callback},shouldDispose={ShouldDispose})", serviceType, instance, callback, shouldDispose);
            }

            public object ServiceInstance
            {
                get
                {
                    if (null == instance)
                    {
                        instance = creator(serviceType);
                    }
                    return instance;
                }
            }

            public Guid Guid
            {
                get { return serviceType.GUID; }
            }

            public void Dispose()
            {
				Scope.LogDebug(">>> Entering Dispose()");
                if ((shouldDispose) && (null != instance))
                {
                    IDisposable disp = instance as IDisposable;
                    if (null != disp)
                    {
                        disp.Dispose();
                    }
                    instance = null;
					Scope.LogDebug("Dispose(): instance → {Instance}", instance);
                }
                creator = null;
				Scope.LogDebug("Dispose(): creator → {Creator}", creator);
				Scope.LogDebug("<<< Exiting Dispose()");
            }
        }

        private Dictionary<Guid, ServiceData> services = new Dictionary<Guid, ServiceData>();
        private bool isDisposed;
        /// <summary>
        /// Defines an object that will be a mutex for this object for synchronizing thread calls.
        /// </summary>
        private static volatile object Mutex = new object();

        public OleServiceProvider()
        {
		Scope.LogDebug(">>> Entering OleServiceProvider()");
		Scope.LogDebug("<<< Exiting OleServiceProvider()");
        }

        public int QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject)
        {
			Scope.LogDebug(">>> Entering QueryService(guidService={GuidService},riid={Riid})", guidService, riid);
            ppvObject = (IntPtr)0;
            int hr = VSConstants.S_OK;
			Scope.LogDebug("QueryService(guidService={GuidService},riid={Riid}): hr → {Hr}", guidService, riid, hr);
			Scope.LogDebug("QueryService(guidService={GuidService},riid={Riid}): ppvObject → {PpvObject}", guidService, riid, ppvObject);

            ServiceData serviceInstance = null;
			Scope.LogDebug("QueryService(guidService={GuidService},riid={Riid}): serviceInstance → {ServiceInstance}", guidService, riid, serviceInstance);

            if (services != null && services.ContainsKey(guidService))
            {
                serviceInstance = services[guidService];                
            }

            if (serviceInstance == null || serviceInstance.ServiceInstance == null)
            {
                return VSConstants.E_NOINTERFACE;
            }
            
            // Now check to see if the user asked for an IID other than
            // IUnknown.  If so, we must do another QI.
            //
            if (riid.Equals(NativeMethods.IID_IUnknown))
            {
                // Reference count added here for the caller to release.
                ppvObject = Marshal.GetIUnknownForObject(serviceInstance.ServiceInstance);
            }
            else
            {
                IntPtr pUnk = IntPtr.Zero;
				Scope.LogDebug("QueryService(guidService={GuidService},riid={Riid}): pUnk → {PUnk}", guidService, riid, pUnk);
                try
                {
                    pUnk = Marshal.GetIUnknownForObject(serviceInstance.ServiceInstance);
                    hr = Marshal.QueryInterface(pUnk, ref riid, out ppvObject);
                }
                finally
                {
                    // Currently holding 2 references, leave one for the caller.
                    if (pUnk != IntPtr.Zero)
                    {
                        Marshal.Release(pUnk);
                    }
                }
            }

			Scope.LogDebug("<<< Exiting QueryService(guidService={GuidService},riid={Riid})", guidService, riid);
            return hr;
        }


        /// <summary>
        /// The IDispose interface Dispose method for disposing the object deterministically.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Adds the given service to the service container.
        /// </summary>
        /// <param name="serviceType">The type of the service to add.</param>
        /// <param name="serviceInstance">An instance of the service.</param>
        /// <param name="shouldDisposeServiceInstance">true if the Dispose of the service provider is allowed to dispose the service instance.</param>
        public void AddService(Type serviceType, object serviceInstance, bool shouldDisposeServiceInstance)
        {
			Scope.LogDebug(">>> Entering AddService(serviceType={ServiceType},serviceInstance={ServiceInstance},shouldDisposeServiceInstance={ShouldDisposeServiceInstance})", serviceType, serviceInstance, shouldDisposeServiceInstance);
            // Create the description of this service. Note that we don't do any validation
            // of the parameter here because the constructor of ServiceData will do it for us.
            ServiceData service = new ServiceData(serviceType, serviceInstance, null, shouldDisposeServiceInstance);
			Scope.LogDebug("AddService(serviceType={ServiceType},serviceInstance={ServiceInstance},shouldDisposeServiceInstance={ShouldDisposeServiceInstance}): service → {Service}", serviceType, serviceInstance, shouldDisposeServiceInstance, service);

            // Now add the service description to the dictionary.
            AddService(service);
			Scope.LogDebug("<<< Exiting AddService(serviceType={ServiceType},serviceInstance={ServiceInstance},shouldDisposeServiceInstance={ShouldDisposeServiceInstance})", serviceType, serviceInstance, shouldDisposeServiceInstance);
        }

        public void AddService(Type serviceType, ServiceCreatorCallback callback, bool shouldDisposeServiceInstance)
        {
			Scope.LogDebug(">>> Entering AddService(serviceType={ServiceType},callback={Callback},shouldDisposeServiceInstance={ShouldDisposeServiceInstance})", serviceType, callback, shouldDisposeServiceInstance);
            // Create the description of this service. Note that we don't do any validation
            // of the parameter here because the constructor of ServiceData will do it for us.
            ServiceData service = new ServiceData(serviceType, null, callback, shouldDisposeServiceInstance);
			Scope.LogDebug("AddService(serviceType={ServiceType},callback={Callback},shouldDisposeServiceInstance={ShouldDisposeServiceInstance}): service → {Service}", serviceType, callback, shouldDisposeServiceInstance, service);

            // Now add the service description to the dictionary.
            AddService(service);
			Scope.LogDebug("<<< Exiting AddService(serviceType={ServiceType},callback={Callback},shouldDisposeServiceInstance={ShouldDisposeServiceInstance})", serviceType, callback, shouldDisposeServiceInstance);
        }

        private void AddService(ServiceData data)
        {
			Scope.LogDebug(">>> Entering AddService(data={Data})", data);
            // Make sure that the collection of services is created.
            if (null == services)
            {
                services = new Dictionary<Guid, ServiceData>();
            }
			Scope.LogDebug("AddService(data={Data}): services → {Services}", data, services);

            // Disallow the addition of duplicate services.
            if (services.ContainsKey(data.Guid))
            {
				Scope.LogWarning("Throwing InvalidOperationException from AddService(data={Data})", data);
                throw new InvalidOperationException();
            }

            services.Add(data.Guid, data);
			Scope.LogDebug("<<< Exiting AddService(data={Data})", data);
        }

        /// <devdoc>
        /// Removes the given service type from the service container.
        /// </devdoc>
        public void RemoveService(Type serviceType)
        {
			Scope.LogDebug(">>> Entering RemoveService(serviceType={ServiceType})", serviceType);
            if (serviceType == null)
            {
				Scope.LogWarning("Throwing ArgumentNullException from RemoveService(serviceType={ServiceType})", serviceType);
                throw new ArgumentNullException("serviceType");
            }

            if (services.ContainsKey(serviceType.GUID))
            {
                services.Remove(serviceType.GUID);
            }
			Scope.LogDebug("<<< Exiting RemoveService(serviceType={ServiceType})", serviceType);
        }

        /// <summary>
        /// The method that does the cleanup.
        /// </summary>
        /// <param name="disposing"></param>
        public virtual void Dispose(bool disposing)
        {
			Scope.LogDebug(">>> Entering Dispose(disposing={Disposing})", disposing);
            // Everybody can go here.
            if (!this.isDisposed)
            {
                // Synchronize calls to the Dispose simultaneously.
                lock (Mutex)
                {
                    if (!this.isDisposed)
                    {
                        if (disposing)
                        {
                            // Remove all our services
                            if (services != null)
                            {
                                foreach (ServiceData data in services.Values)
                                {
                                    data.Dispose();
                                }
                                services.Clear();
                                services = null;
								Scope.LogDebug("Dispose(disposing={Disposing}): services → {Services}", disposing, services);
                            }
                        }

                        this.isDisposed = true;
						Scope.LogDebug("Dispose(disposing={Disposing}): this.isDisposed → {Arg1}", disposing, this.isDisposed);
                    }
                }
            }
			Scope.LogDebug("<<< Exiting Dispose(disposing={Disposing})", disposing);
        }

    }
}
