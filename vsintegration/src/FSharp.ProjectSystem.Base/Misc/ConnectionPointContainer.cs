// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections.Generic;

using Microsoft.VisualStudio.OLE.Interop;
using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.FSharp.ProjectSystem
{
    /// <summary>
    /// Class used to identify a source of events of type SinkType.
    /// </summary>
    [ComVisible(false)]
    internal interface IEventSource<SinkType>
        where SinkType : class
    {
        void OnSinkAdded(SinkType sink);
        void OnSinkRemoved(SinkType sink);
    }

    [ComVisible(true)]
    public class ConnectionPointContainer : IConnectionPointContainer
    {
		[assembly: SuppressMessage("Microsoft.Security", "CA2122:DoNotIndirectlyExposeMethodsWithLinkDemands", Scope = "member", Target = "Microsoft.VisualStudio.FSharp.ProjectSystem.ProjectNode.#SetOutputLogger(Microsoft.VisualStudio.Shell.Interop.IVsOutputWindowPane)")]
        private Dictionary<Guid, IConnectionPoint> connectionPoints;

        internal ConnectionPointContainer()
        {
			Scope.LogDebug(">>> Entering ConnectionPointContainer()");
            connectionPoints = new Dictionary<Guid, IConnectionPoint>();
			Scope.LogDebug("ConnectionPointContainer(): connectionPoints → {ConnectionPoints}", connectionPoints);
			Scope.LogDebug("<<< Exiting ConnectionPointContainer()");
        }

        internal void AddEventSource<SinkType>(IEventSource<SinkType> source)
            where SinkType : class
        {
			Scope.LogDebug(">>> Entering AddEventSource(source={Source})", source);
            if (null == source)
            {
				Scope.LogWarning("Throwing ArgumentNullException from AddEventSource(source={Source})", source);
                throw new ArgumentNullException("source");
            }
            if (connectionPoints.ContainsKey(typeof(SinkType).GUID))
            {
				Scope.LogWarning("Throwing ArgumentException from AddEventSource(source={Source})", source);
                throw new ArgumentException("EventSource guid already added to the list of connection points","source");
            }
            connectionPoints.Add(typeof(SinkType).GUID, new ConnectionPoint<SinkType>(this, source));
			Scope.LogDebug("<<< Exiting AddEventSource(source={Source})", source);
        }

        void IConnectionPointContainer.EnumConnectionPoints(out IEnumConnectionPoints ppEnum)
        {
            throw new NotImplementedException();
        }
        void IConnectionPointContainer.FindConnectionPoint(ref Guid riid, out IConnectionPoint ppCP)
        {
            ppCP = connectionPoints[riid];
        }
    }

    internal class ConnectionPoint<SinkType> : IConnectionPoint
        where SinkType : class
    {
        Dictionary<uint, SinkType> sinks;
        private uint nextCookie;
        private ConnectionPointContainer container;
        private IEventSource<SinkType> source;
        public ConnectionPoint(ConnectionPointContainer container, IEventSource<SinkType> source)
        {
			Scope.LogDebug(">>> Entering ConnectionPoint(container={Container},source={Source})", container, source);
            if (null == container)
            {
				Scope.LogWarning("Throwing ArgumentNullException from ConnectionPoint(container={Container},source={Source})", container, source);
                throw new ArgumentNullException("container");
            }
            if (null == source)
            {
                throw new ArgumentNullException("source");
            }
            this.container = container;
			Scope.LogDebug("ConnectionPoint(container={Container},source={Source}): container → {Container1}", container, source, container);
			Scope.LogDebug("ConnectionPoint(container={Container},source={Source}): this.container → {Arg2}", container, source, this.container);
            this.source = source;
            sinks = new Dictionary<uint, SinkType>();
			Scope.LogDebug("ConnectionPoint(container={Container},source={Source}): sinks → {Sinks}", container, source, sinks);
			Scope.LogDebug("ConnectionPoint(container={Container},source={Source}): source → {Source1}", container, source, source);
			Scope.LogDebug("ConnectionPoint(container={Container},source={Source}): this.source → {Arg2}", container, source, this.source);
            nextCookie = 1;
			Scope.LogDebug("<<< Exiting ConnectionPoint(container={Container},source={Source})", container, source);
        }

        public void Advise(object pUnkSink, out uint pdwCookie)
        {
			Scope.LogDebug(">>> Entering Advise(pUnkSink={PUnkSink})", pUnkSink);
            SinkType sink = pUnkSink as SinkType;
            if (null == sink)
            {
                Marshal.ThrowExceptionForHR(VSConstants.E_NOINTERFACE);
            }
            sinks.Add(nextCookie, sink);
            pdwCookie = nextCookie;
			Scope.LogDebug("Advise(pUnkSink={PUnkSink}): pdwCookie → {PdwCookie}", pUnkSink, pdwCookie);
            source.OnSinkAdded(sink);
            nextCookie += 1;
			Scope.LogDebug("<<< Exiting Advise(pUnkSink={PUnkSink})", pUnkSink);
        }

        public void EnumConnections(out IEnumConnections ppEnum)
        {
			Scope.LogDebug(">>> Entering EnumConnections()");
			Scope.LogWarning("Throwing NotImplementedException from EnumConnections()");
			Scope.LogDebug("<<< Exiting EnumConnections()");
            throw new NotImplementedException();
        }

        public void GetConnectionInterface(out Guid pIID)
        {
			Scope.LogDebug(">>> Entering GetConnectionInterface()");
            pIID = typeof(SinkType).GUID;
			Scope.LogDebug("GetConnectionInterface(): pIID → {PIID}", pIID);
			Scope.LogDebug("<<< Exiting GetConnectionInterface()");
        }

        public void GetConnectionPointContainer(out IConnectionPointContainer ppCPC)
        {
			Scope.LogDebug(">>> Entering GetConnectionPointContainer()");
            ppCPC = this.container;
			Scope.LogDebug("GetConnectionPointContainer(): ppCPC → {PpCPC}", ppCPC);
			Scope.LogDebug("<<< Exiting GetConnectionPointContainer()");
        }

        public void Unadvise(uint dwCookie)
        {
			Scope.LogDebug(">>> Entering Unadvise(dwCookie=<redacted>)");
            // This will throw if the cookie is not in the list.
            SinkType sink = sinks[dwCookie];
            sinks.Remove(dwCookie);
            source.OnSinkRemoved(sink);
			Scope.LogDebug("<<< Exiting Unadvise(dwCookie=<redacted>)");
        }
    }
}
