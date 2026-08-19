' Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

Imports System
Imports System.Runtime.InteropServices
Imports Microsoft.Extensions.Logging
Private Shared ReadOnly _logger As Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance

Namespace Microsoft.VisualStudio.Editors.Interop

    <ComVisible(False), _
    ComImport(), _
    Guid("1EAA526A-0898-11d3-B868-00C04F79F802"), _
    InterfaceType(ComInterfaceType.InterfaceIsIUnknown)> _
    Friend Interface IVsAppId

        ' HRESULT SetSite([in] IServiceProvider *pSP);
        Sub SetSite(<MarshalAs(UnmanagedType.Interface)> ByVal pSP As Microsoft.VisualStudio.OLE.Interop.IServiceProvider)
		_logger.LogDebug(">>> Entering SetSite()")

        ' HRESULT GetProperty([in] VSAPROPID propid,
        '                     [out] VARIANT *pvar);
        <PreserveSig()> _
        Function GetProperty(ByVal propid As Integer, _
                         <Out(), MarshalAs(UnmanagedType.Struct)> ByRef pvar As Object) As Integer
						_logger.LogDebug(">>> Entering GetProperty(propid={Propid},_={_})", propid, _)

        ' HRESULT SetProperty([in] VSAPROPID propid,
        '                     [in] VARIANT var);
        Sub SetProperty(ByVal propid As Integer, _
                         <[In](), MarshalAs(UnmanagedType.Struct)> ByVal var As Object)
						_logger.LogDebug(">>> Entering SetProperty(propid={Propid},_={_})", propid, _)

        ' HRESULT GetGuidProperty([in] VSAPROPID propid,
        '                         [out] GUID *pguid);
        Sub GetGuidProperty(ByVal propid As Integer, _
                             <Out()> ByRef pguid As Guid)
							_logger.LogDebug(">>> Entering GetGuidProperty(propid={Propid},_={_})", propid, _)

        ' HRESULT SetGuidProperty([in] VSAPROPID propid,
        '                         [in] REFGUID rguid);
        Sub SetGuidProperty(ByVal propid As Integer, <[In]()> ByRef rguid As Guid)
		_logger.LogDebug(">>> Entering SetGuidProperty(propid={Propid})", propid)

        ' HRESULT Initialize();  ' called after main initialization and before command executing and entering main loop
        Sub Initialize()
		_logger.LogDebug(">>> Entering Initialize()")
    End Interface

End Namespace
