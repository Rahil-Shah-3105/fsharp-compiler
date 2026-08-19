' Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

Imports Microsoft.VisualStudio.Editors.DesignerFramework
Imports Microsoft.VisualStudio.Editors.Interop
Imports System
Imports System.ComponentModel
Imports System.Windows.Forms
Imports System.Windows.Forms.Design
Imports System.Diagnostics
Imports System.Drawing
Imports System.ComponentModel.Design
Imports EnvDTE
Imports VSHelp = Microsoft.VisualStudio.VSHelp
Imports Microsoft.Extensions.Logging

Namespace Microsoft.VisualStudio.Editors.DesignerFramework

    '**************************************************************************
    ';BaseDialog
    '
    'Remarks:
    '   A base dialog class to create and bring up dialog properly within VS Designer.
    '   This class is converted from <DD>\wizard\vsdesigner\designer\microsoft\vsdesigner\VsDesignerDialog.cs
    '
    '   Ported from VSDesigner (VSDialog.cs)
    '
    '**************************************************************************
    Public Class BaseDialog
        Inherits Form
		Private Shared ReadOnly _logger As Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance

        '= PUBLIC =============================================================

        ';Constructors
        '==========

        ''' <summary>
        ''' Constructor needed to be able to visually design classes that inherit
        '''   from this base class (the form designer has to be able to create an
        '''   instance of the inherited form's base class - this class - and it can't
        '''   do that without an "appropriate" constructor).
        ''' Do not use this constructor in your code!
        ''' </summary>
        ''' <remarks>
        ''' Do not use this constructor in your code!
        ''' </remarks>
        <EditorBrowsable(EditorBrowsableState.Never)> _
        Public Sub New()
			_logger.LogDebug(">>> Entering New()")
            Debug.Fail("You should use the constructor with a ServiceProvider parameter")
			_logger.LogDebug("<<< Exiting New()")
			_logger.LogDebug(">>> Entering New(ServiceProvider={ServiceProvider})", ServiceProvider)
			_logger.LogDebug("New(ServiceProvider={ServiceProvider}): Me.m_ServiceProvider → {Arg1}", ServiceProvider, Me.m_ServiceProvider)
			_logger.LogDebug("New(ServiceProvider={ServiceProvider}): KeyPreview → {KeyPreview}", ServiceProvider, KeyPreview)
			_logger.LogDebug("New(ServiceProvider={ServiceProvider}): MaximizeBox → {MaximizeBox}", ServiceProvider, MaximizeBox)
			_logger.LogDebug("New(ServiceProvider={ServiceProvider}): MinimizeBox → {MinimizeBox}", ServiceProvider, MinimizeBox)
			_logger.LogDebug("New(ServiceProvider={ServiceProvider}): ShowInTaskbar → {ShowInTaskbar}", ServiceProvider, ShowInTaskbar)
			_logger.LogDebug("New(ServiceProvider={ServiceProvider}): StartPosition → {StartPosition}", ServiceProvider, StartPosition)
			_logger.LogDebug("<<< Exiting New(ServiceProvider={ServiceProvider})", ServiceProvider)
        End Sub

        '**************************************************************************
        ';New
        '
        'Summary:
        '   Initialize a new dialog box.
        'Params:
        '   ServiceProvider: The IServiceProvider required to find the help provider.
        'Exceptions:
        '   ArgumentNullException: If ServiceProvider is Nothing.
        '**************************************************************************
        Public Sub New(ByVal ServiceProvider As IServiceProvider)
            Debug.Assert(ServiceProvider IsNot Nothing, "ServiceProvider is NULL.")
            If ServiceProvider Is Nothing Then
                Throw New ArgumentNullException("ServiceProvider")
            End If

            Me.m_ServiceProvider = ServiceProvider

            ' Initialize default dialog settings
            KeyPreview = True
            MaximizeBox = False
            MinimizeBox = False
            ShowInTaskbar = False
            'Icon = null;
            StartPosition = FormStartPosition.CenterParent
            'FormBorderStyle = FormBorderStyle.FixedSingle;
            AddHandler Me.HelpRequested, AddressOf Me.OnHelpRequested
        End Sub 'New

        ';Methods
        '==========

        '**************************************************************************
        ';ShowDialog
        '
        'Summary:
        '   Show the dialog.
        '**************************************************************************
        Public Shadows Function ShowDialog() As DialogResult
            If Me.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog Then
                Me.Icon = Nothing
            End If
            If Me.m_UIService Is Nothing Then
                Me.m_UIService = CType(GetService(GetType(IUIService)), IUIService)
            End If

            If Not (Me.m_UIService Is Nothing) Then
                Return Me.m_UIService.ShowDialog(Me)
            Else
                Return MyBase.ShowDialog()
            End If
        End Function 'ShowDialog

        '= Public =============================================================

        '**************************************************************************
        ';ServiceProvider
        '
        'Summary:
        '   Gets or sets the IServiceProvider for this dialog.
        '**************************************************************************
        Public Property ServiceProvider() As IServiceProvider
            Get
                Debug.Assert(m_ServiceProvider IsNot Nothing, "No service provider.  Did you call the wrong constructor?")
                Return m_ServiceProvider
            End Get
            Set(ByVal Value As IServiceProvider)
                Debug.Assert(Value IsNot Nothing, "Bad service provider")
                m_ServiceProvider = Value
            End Set
        End Property

        '= PROTECTED ==========================================================

        ';Properties
        '==========

        '**************************************************************************
        ';F1Keyword
        '
        'Summary:
        '   Gets or sets the help keyword for this dialog.
        '**************************************************************************
        Protected Overridable Property F1Keyword() As String
            Get
                Return m_HelpKeyword
            End Get
            Set(ByVal Value As String)
                m_HelpKeyword = Value
            End Set
        End Property

        '**************************************************************************
        ';CurrentDesignerHost
        '
        'Summary:
        '   Gets the current designer host.
        '**************************************************************************
        Protected ReadOnly Property CurrentDesignerHost() As IDesignerHost
            Get
                Return CType(GetService(GetType(IDesignerHost)), IDesignerHost)
            End Get
        End Property

        ';Methods
        '==========

        '**************************************************************************
        ';ShowHelp
        '
        'Summary:
        '   Shows the help topic for the dialog.
        '**************************************************************************
        Protected Sub ShowHelp()
			_logger.LogDebug(">>> Entering ShowHelp()")
            If m_ServiceProvider IsNot Nothing AndAlso F1Keyword IsNot Nothing Then
                DesignUtil.DisplayTopicFromF1Keyword(m_ServiceProvider, F1Keyword)
            End If
			_logger.LogDebug("<<< Exiting ShowHelp()")
        End Sub 'ShowHelp

        '**************************************************************************
        ';SetFontStyles
        '
        'Summary:
        '   Set the font style of all controls on the dialog to its font style.
        '**************************************************************************
        Protected Sub SetFontStyles()
			_logger.LogDebug(">>> Entering SetFontStyles()")
            DesignUtil.SetFontStyles(Me)
			_logger.LogDebug("<<< Exiting SetFontStyles()")
        End Sub 'SetFontStyles

        '**************************************************************************
        ';GetService
        '
        'Summary:
        '   Get a service from the dialog's service provider.
        'Params:
        '   ServiceType: The service's type used to get the service.
        'Returns:
        '   An Object contains the service.
        '**************************************************************************
        Protected Overrides Function GetService(ByVal ServiceType As Type) As Object
			_logger.LogDebug(">>> Entering GetService(ServiceType={ServiceType})", ServiceType)
			_logger.LogDebug("<<< Exiting GetService(ServiceType={ServiceType})", ServiceType)
            Return ServiceProvider.GetService(ServiceType)
        End Function 'GetService

        ' Error reporting functions
        ' -------------------------

        '**************************************************************************
        ';ReportError
        '
        'Summary:
        '   Displays an error message box with the specified error message.
        'Params:
        '   ErrorMessage: The text to display in the message box.
        '**************************************************************************
        Protected Overloads Sub ReportError(ByVal ErrorMessage As String)
			_logger.LogDebug(">>> Entering ReportError(ErrorMessage={ErrorMessage})", ErrorMessage)
            DesignUtil.ReportError(ServiceProvider, ErrorMessage)
			_logger.LogDebug("<<< Exiting ReportError(ErrorMessage={ErrorMessage})", ErrorMessage)
			_logger.LogDebug(">>> Entering ReportError(errorMessage={ErrorMessage},helpLink={HelpLink})", errorMessage, helpLink)
			_logger.LogDebug("<<< Exiting ReportError(errorMessage={ErrorMessage},helpLink={HelpLink})", errorMessage, helpLink)
        End Sub 'ReportError

        '**************************************************************************
        ';ReportError
        '
        'Summary:
        '   Displays an error message box with the specified error message and help link.
        'Params:
        '   ServiceProvider: The IServiceProvider, used to get devenv shell as the parent of the message box.
        '   ErrorMessage: The text to display in the message box.
        '   HelpLink: Link to the help topic for this message box.
        '**************************************************************************
        Protected Overloads Sub ReportError(ByVal errorMessage As String, ByVal helpLink As String)
            DesignUtil.ReportError(ServiceProvider, errorMessage, helpLink)
        End Sub 'ReportError

        ' MessageBox functions
        ' --------------------

        '**************************************************************************
        ';ShowMessage
        '
        'Summary:
        '   Displays a message box with specified text, caption, buttons and icon.
        'Params:
        '   Message: The text to display in the message box.
        '   Caption: The text to display in the title bar of the message box.
        '   Buttons: One of the MessageBoxButtons values that specifies which buttons to display in the message box.
        '   Icon: One of the MessageBoxIcon values that specifies which icon to display in the message box.
        'Returns:
        '   One of the DialogResult values.
        '**************************************************************************
        Protected Overloads Function ShowMessage(ByVal Message As String, ByVal Caption As String, _
                ByVal Buttons As MessageBoxButtons, ByVal Icon As MessageBoxIcon) As DialogResult
				_logger.LogDebug(">>> Entering ShowMessage(Message={Message},Caption={Caption},_={_},Icon={Icon})", Message, Caption, _, Icon)
			_logger.LogDebug("<<< Exiting ShowMessage(Message={Message},Caption={Caption},_={_},Icon={Icon})", Message, Caption, _, Icon)
			_logger.LogDebug("<<< Exiting ShowMessage(Message={Message},Caption={Caption},_={_},Icon={Icon},_={_1})", Message, Caption, _, Icon, _)
            Return DesignerMessageBox.Show(ServiceProvider, Message, Caption, Buttons, Icon)
        End Function 'ShowMessage

        '**************************************************************************
        ';ShowMessage
        '
        'Summary:
        '   Displays a message box with specified text, caption, buttons, icons and default button.
        'Params:
        '   Message: The text to display in the message box.
        '   Caption: The text to display in the title bar of the message box.
        '   Buttons: One of the MessageBoxButtons values that specifies which buttons to display in the message box.
        '   Icon: One of the MessageBoxIcon values that specifies which icon to display in the message box.
        '   DefaultButton: One of the MessageBoxDefaultButton values that specifies the default button of the message box.
        'Returns:
        '   One of the DialogResult values.
        '**************************************************************************
        Protected Overloads Function ShowMessage(ByVal Message As String, ByVal Caption As String, _
                ByVal Buttons As MessageBoxButtons, ByVal Icon As MessageBoxIcon, _
                ByVal DefaultButton As MessageBoxDefaultButton) As DialogResult
            Return DesignerMessageBox.Show(ServiceProvider, Message, Caption, Buttons, Icon, DefaultButton)
        End Function 'ShowMessage

        '= PRIVATE ============================================================

        '**************************************************************************
        ';OnHelpRequested
        '
        'Summary:
        '   Handle the HelpRequested event.
        '**************************************************************************
        Private Overloads Sub OnHelpRequested(ByVal sender As Object, ByVal e As HelpEventArgs)
			_logger.LogDebug(">>> Entering OnHelpRequested(sender={Sender},e={E})", sender, e)
            If Not e.Handled Then
                ShowHelp()
                e.Handled = True
				_logger.LogDebug("OnHelpRequested(sender={Sender},e={E}): e.Handled → {Arg2}", sender, e, e.Handled)
            End If
			_logger.LogDebug("<<< Exiting OnHelpRequested(sender={Sender},e={E})", sender, e)
        End Sub 'OnHelpRequested

        Private m_ServiceProvider As IServiceProvider
        Private m_HelpKeyword As String
        Private m_UIService As IUIService

    End Class

End Namespace
