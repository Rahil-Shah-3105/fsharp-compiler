' Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

Imports System
Imports System.Drawing
Imports System.Windows.Forms
Imports Microsoft.VisualStudio.Shell.Interop
Imports System.Runtime.InteropServices
Imports VSHelp = Microsoft.VisualStudio.VSHelp
Imports Design = Microsoft.VisualStudio.Shell.Design
Imports Microsoft.Extensions.Logging


Namespace Microsoft.VisualStudio.Editors.DesignerFramework

    '**************************************************************************
    ';DesignUtil
    '
    'Remarks:
    '   This class contains utility methods used in the DesignerFramework.
    '   This class is converted from <DD>\wizard\vsdesigner\designer\microsoft\vsdesigner\data\DesignUtil.cs
    '**************************************************************************
    Friend NotInheritable Class DesignUtil
	Private Shared ReadOnly _logger As Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance

        '= FRIEND =============================================================

        '**************************************************************************
        ';ReportError
        '
        'Summary:
        '   Displays an error message box with the specified error message.
        'Params:
        '   ServiceProvider: The IServiceProvider, used to get devenv shell as the parent of the message box.
        '   ErrorMessage: The text to display in the message box.
        '**************************************************************************
        Friend Overloads Shared Sub ReportError(ByVal ServiceProvider As IServiceProvider, ByVal ErrorMessage As String)
			_logger.LogDebug(">>> Entering ReportError(ServiceProvider={ServiceProvider},ErrorMessage={ErrorMessage})", ServiceProvider, ErrorMessage)
            ReportError(ServiceProvider, ErrorMessage, Nothing)
			_logger.LogDebug("<<< Exiting ReportError(ServiceProvider={ServiceProvider},ErrorMessage={ErrorMessage})", ServiceProvider, ErrorMessage)
			_logger.LogDebug(">>> Entering ReportError(ServiceProvider={ServiceProvider},ErrorMessage={ErrorMessage},_={_})", ServiceProvider, ErrorMessage, _)
			_logger.LogDebug("<<< Exiting ReportError(ServiceProvider={ServiceProvider},ErrorMessage={ErrorMessage},_={_})", ServiceProvider, ErrorMessage, _)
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
        Friend Overloads Shared Sub ReportError(ByVal ServiceProvider As IServiceProvider, ByVal ErrorMessage As String, _
                ByVal HelpLink As String)


            DesignerMessageBox.Show(ServiceProvider, ErrorMessage, GetDefaultCaption(ServiceProvider), _
                    MessageBoxButtons.OK, MessageBoxIcon.Error, HelpLink:=HelpLink)
        End Sub 'ReportError

        '**************************************************************************
        ';ShowWarning
        '
        'Summary:
        '   Displays a warning message box with the specified error message.
        'Params:
        '   ServiceProvider: The IServiceProvider, used to get devenv shell as the parent of the message box.
        '   Message: The text to display in the message box.
        '**************************************************************************
        Friend Shared Sub ShowWarning(ByVal ServiceProvider As IServiceProvider, ByVal Message As String)
			_logger.LogDebug(">>> Entering ShowWarning(ServiceProvider={ServiceProvider},Message={Message})", ServiceProvider, Message)
            DesignerMessageBox.Show(ServiceProvider, Message, GetDefaultCaption(ServiceProvider), MessageBoxButtons.OK, _
                    MessageBoxIcon.Warning)
					_logger.LogDebug("<<< Exiting ShowWarning(ServiceProvider={ServiceProvider},Message={Message})", ServiceProvider, Message)
        End Sub 'ShowWarning

        '**************************************************************************
        ';ShowMessage
        '
        'Summary:
        '   Displays a message box with specified text, caption, buttons and icon.
        'Params:
        '   ServiceProvider: The IServiceProvider, used to get devenv shell as the parent of the message box.
        '   Message: The text to display in the message box.
        '   Caption: The text to display in the title bar of the message box.
        '   Buttons: One of the MessageBoxButtons values that specifies which buttons to display in the message box.
        '   Icon: One of the MessageBoxIcon values that specifies which icon to display in the message box.
        'Returns:
        '   One of the DialogResult values.
        '**************************************************************************
        Friend Overloads Shared Function ShowMessage(ByVal ServiceProvider As IServiceProvider, ByVal Message As String, _
                ByVal Caption As String, ByVal Buttons As MessageBoxButtons, ByVal Icon As MessageBoxIcon) As DialogResult
				_logger.LogDebug(">>> Entering ShowMessage(ServiceProvider={ServiceProvider},Message={Message},_={_},Buttons={Buttons},Icon={Icon})", ServiceProvider, Message, _, Buttons, Icon)
			_logger.LogDebug("<<< Exiting ShowMessage(ServiceProvider={ServiceProvider},Message={Message},_={_},Buttons={Buttons},Icon={Icon})", ServiceProvider, Message, _, Buttons, Icon)
			_logger.LogDebug("<<< Exiting ShowMessage(ServiceProvider={ServiceProvider},Message={Message},_={_},Buttons={Buttons},Icon={Icon},_={_1})", ServiceProvider, Message, _, Buttons, Icon, _)
            Return DesignerMessageBox.Show(ServiceProvider, Message, Caption, Buttons, Icon)
        End Function 'ShowMessage

        '**************************************************************************
        ';ShowMessage
        '
        'Summary:
        '   Displays a message box with specified text, caption, buttons, icons and default button.
        'Params:
        '   ServiceProvider: The IServiceProvider, used to get devenv shell as the parent of the message box.
        '   Message: The text to display in the message box.
        '   Caption: The text to display in the title bar of the message box.
        '   Buttons: One of the MessageBoxButtons values that specifies which buttons to display in the message box.
        '   Icon: One of the MessageBoxIcon values that specifies which icon to display in the message box.
        '   DefaultButton: One of the MessageBoxDefaultButton values that specifies the default button of the message box.
        'Returns:
        '   One of the DialogResult values.
        '**************************************************************************
        Friend Overloads Shared Function ShowMessage(ByVal ServiceProvider As IServiceProvider, ByVal Message As String, _
                        ByVal Caption As String, ByVal Buttons As MessageBoxButtons, ByVal Icon As MessageBoxIcon, _
                        ByVal DefaultButton As MessageBoxDefaultButton) As DialogResult
            Return DesignerMessageBox.Show(ServiceProvider, Message, Caption, Buttons, Icon, DefaultButton)
        End Function 'ShowMessage

        ''' <summary>
        ''' Get the default caption from IVsUIShell, or fall back to localized resource
        ''' </summary>
        ''' <param name="sp"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Friend Shared Function GetDefaultCaption(ByVal sp As IServiceProvider) As String
			_logger.LogDebug(">>> Entering GetDefaultCaption(sp={Sp})", sp)
			_logger.LogDebug("GetDefaultCaption(sp={Sp}): caption → {Caption}", sp, caption)
            Dim caption As String = ""
            Dim uiShell As IVsUIShell = Nothing
            If sp IsNot Nothing Then
                uiShell = DirectCast(sp.GetService(GetType(IVsUIShell)), IVsUIShell)
				_logger.LogDebug("GetDefaultCaption(sp={Sp}): uiShell → {UiShell}", sp, uiShell)
            End If

            If uiShell Is Nothing OrElse Interop.NativeMethods.Failed(uiShell.GetAppName(caption)) Then
                caption = SR.GetString(SR.DFX_Error_Default_Caption)
            End If

			_logger.LogDebug("<<< Exiting GetDefaultCaption(sp={Sp})", sp)
            Return caption
        End Function

        ''' <summary>
        ''' Show help (if at all possible) swallowing any COM exceptions
        ''' </summary>
        ''' <param name="ServiceProvider"></param>
        ''' <param name="keyword"></param>
        ''' <remarks></remarks>
        Friend Shared Sub DisplayTopicFromF1Keyword(ByVal ServiceProvider As IServiceProvider, ByVal keyword As String)
			_logger.LogDebug(">>> Entering DisplayTopicFromF1Keyword(ServiceProvider={ServiceProvider},keyword={Keyword})", ServiceProvider, keyword)
            If ServiceProvider Is Nothing Then
                System.Diagnostics.Debug.Fail("NULL serviceprovider - can't show help!")
                Return
            End If

            If keyword Is Nothing Then
                System.Diagnostics.Debug.Fail("NULL help keyword - can't show help!")
                Return
            End If

            Dim vshelp As VSHelp.Help = CType(ServiceProvider.GetService(GetType(VSHelp.Help)), VSHelp.Help)
			_logger.LogDebug("DisplayTopicFromF1Keyword(ServiceProvider={ServiceProvider},keyword={Keyword}): vshelp → {Vshelp}", ServiceProvider, keyword, vshelp)

            If vshelp Is Nothing Then
                System.Diagnostics.Debug.Fail("Failed to get VSHelp.Help service from given service provider - can't show help!")
                Return
            End If

            Try
                vshelp.DisplayTopicFromF1Keyword(keyword)
            Catch ex As System.Runtime.InteropServices.COMException
				_logger.LogError("Exception in DisplayTopicFromF1Keyword(ServiceProvider={ServiceProvider},keyword={Keyword}): {Arg2}", ServiceProvider, keyword, ex.getMessage())
                ' DisplayTopicFromF1Keyword may throw COM exceptions even though dexplore shows the appropriate error message
                System.Diagnostics.Debug.Assert(System.Runtime.InteropServices.Marshal.GetHRForException(ex) = &H80040305, String.Format("Unknown COM Exception {0} when trying to show help topic {1}", ex, keyword))
            End Try
			_logger.LogDebug("<<< Exiting DisplayTopicFromF1Keyword(ServiceProvider={ServiceProvider},keyword={Keyword})", ServiceProvider, keyword)
        End Sub

        '**************************************************************************
        ';SetFontStyles
        '
        'Summary:
        '   Iterate all controls on a form and make them recreate their fonts with the desired font style.
        'Params:
        '   TopControl: The top-level control containing other controls.
        'Remarks:
        '   This method should be called especially in the OnFontChanged handler. 
        '   This way, when the VS shell font is given to us (it changes) then controls that have a different style 
        '       of the font (bolded for example) will recreate their font and use the VS shell font but bolded.
        '**************************************************************************
        Friend Overloads Shared Sub SetFontStyles(ByVal TopControl As Control)
			_logger.LogDebug(">>> Entering SetFontStyles(TopControl={TopControl})", TopControl)
            SetFontStyles(TopControl, TopControl, TopControl.Font)
			_logger.LogDebug("<<< Exiting SetFontStyles(TopControl={TopControl})", TopControl)
			_logger.LogDebug(">>> Entering SetFontStyles(TopControl={TopControl},Parent={Parent},ReferenceFont={ReferenceFont})", TopControl, Parent, ReferenceFont)
			_logger.LogDebug("<<< Exiting SetFontStyles(TopControl={TopControl},Parent={Parent},ReferenceFont={ReferenceFont})", TopControl, Parent, ReferenceFont)
        End Sub 'SetFontStyles

        '= PRIVATE ============================================================

        '**************************************************************************
        ';SetFontStyles
        '
        'Summary:
        '   Recursive method to set the fonts of all the controls on a form.
        'Params:
        '   TopControl: The top-level control containing other controls. Each child control 
        '       will compare their fonts with this control to know whether their styles are different.
        '   Parent: The parent control used to iterate through all the control.
        '   ReferenceFont: The font to set to.
        '**************************************************************************
        Private Overloads Shared Sub SetFontStyles(ByVal TopControl As Control, ByVal Parent As Control, ByVal ReferenceFont As Font)
            For Each ChildControl As Control In Parent.Controls
                If Not (ChildControl.Controls Is Nothing) AndAlso ChildControl.Controls.Count > 0 Then
                    SetFontStyles(TopControl, ChildControl, ReferenceFont)
                End If

                If Not ChildControl.Font.Equals(TopControl.Font) Then
                    ChildControl.Font = New Font(ReferenceFont, ChildControl.Font.Style)
                End If
            Next ChildControl
        End Sub 'SetFontStyles


        ''' <summary>
        ''' Gets the signed hi word of an IntPtr
        ''' </summary>
        ''' <param name="Number">The IntPtr to get the word from</param>
        ''' <returns>The signed hi word</returns>
        ''' <remarks></remarks>
        Public Shared Function SignedHiWord(ByVal Number As IntPtr) As Integer
			_logger.LogDebug(">>> Entering SignedHiWord(Number={Number})", Number)
			_logger.LogDebug("<<< Exiting SignedHiWord(Number={Number})", Number)
            Return (CType(Number, Integer) >> 16) And &HFFFF
        End Function


        ''' <summary>
        ''' Gets the signed lo word of an IntPtr
        ''' </summary>
        ''' <param name="Number">The IntPtr to get the word from</param>
        ''' <returns>The signed lo word</returns>
        ''' <remarks></remarks>
        Public Shared Function SignedLoWord(ByVal Number As IntPtr) As Integer
			_logger.LogDebug(">>> Entering SignedLoWord(Number={Number})", Number)
			_logger.LogDebug("<<< Exiting SignedLoWord(Number={Number})", Number)
            Return (CType(Number, Integer) And &HFFFF)
        End Function


        ''' <summary>
        ''' Calculate the event args for raising the context menu show event for a control.
        ''' </summary>
        ''' <param name="m">Window's message.</param>
        ''' <returns>The context event args to use for raising the event.</returns>
        ''' <remarks></remarks>
        Public Shared Function GetContextMenuMouseEventArgs(ByVal Control As Control, ByRef m As Message) As MouseEventArgs
			_logger.LogDebug(">>> Entering GetContextMenuMouseEventArgs(Control={Control},m={M})", Control, m)
			_logger.LogDebug("GetContextMenuMouseEventArgs(Control={Control},m={M}): x → {X}", Control, m, x)
			_logger.LogDebug("GetContextMenuMouseEventArgs(Control={Control},m={M}): y → {Y}", Control, m, y)
            Dim x As Integer = DesignUtil.SignedLoWord(m.LParam)
            Dim y As Integer = DesignUtil.SignedHiWord(m.LParam)

            ' Shift-F10 or Context Menu keyboard key will result in LParam being -1.
            If m.LParam.ToInt64 = -1 Then
                Dim p As Point = Cursor.Position
                x = p.X
                y = p.Y
            End If

            'CONSIDER: If mouse is not in client area, don't show the context menu. 
			_logger.LogDebug("<<< Exiting GetContextMenuMouseEventArgs(Control={Control},m={M})", Control, m)
            Return New MouseEventArgs(System.Windows.Forms.MouseButtons.Right, 1, x, y, 0)
        End Function

        ''' <summary>
        ''' Generate a valid language independent namespace name. Differs from GenerateValidLanguageIndependentIdentifier
        ''' by allowing "." embedded in the string and zero length strings...
        ''' </summary>
        ''' <param name="value"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Friend Shared Function GenerateValidLanguageIndependentNamespace(ByVal value As String) As String
            If value = "" Then
                Return value
            Else
                Dim subStrings() As String = value.Split(New Char() {"."c})
                For index As Integer = 0 To subStrings.Length - 1
                    subStrings(index) = GenerateValidLanguageIndependentIdentifier(subStrings(index))
                Next
                Return String.Join(".", subStrings)
            End If
        End Function

        ''' <summary>
        ''' Generate a valid language independent identifier from the given string value
        ''' </summary>
        ''' <param name="value"></param>
        ''' <returns></returns>
        ''' <remarks>Will throw an ArgumentException if it fails</remarks>
        Friend Shared Function GenerateValidLanguageIndependentIdentifier(ByVal value As String) As String
            Const replacementChar As Char = "_"c

            If System.CodeDom.Compiler.CodeGenerator.IsValidLanguageIndependentIdentifier(value) Then
                Return value
            End If

            Dim chars() As Char = value.ToCharArray()

            If chars.Length = 0 Then
                Throw Common.CreateArgumentException("value")
            End If

            Dim result As New System.Text.StringBuilder

            ' First char cannot be a number
            If (Char.GetUnicodeCategory(chars(0)) = System.Globalization.UnicodeCategory.DecimalDigitNumber) Then
                result.Append(replacementChar)
            End If

            ' each char must be Lu, Ll, Lt, Lm, Lo, Nd, Mn, Mc, Pc
            ' 
            For Each ch As Char In chars
                Dim uc As System.Globalization.UnicodeCategory = Char.GetUnicodeCategory(ch)
                Select Case uc
                    Case System.Globalization.UnicodeCategory.UppercaseLetter, _
                        System.Globalization.UnicodeCategory.LowercaseLetter, _
                        System.Globalization.UnicodeCategory.TitlecaseLetter, _
                        System.Globalization.UnicodeCategory.ModifierLetter, _
                        System.Globalization.UnicodeCategory.OtherLetter, _
                        System.Globalization.UnicodeCategory.DecimalDigitNumber, _
                        System.Globalization.UnicodeCategory.NonSpacingMark, _
                        System.Globalization.UnicodeCategory.SpacingCombiningMark, _
                        System.Globalization.UnicodeCategory.ConnectorPunctuation
                        result.Append(ch)
                    Case Else
                        result.Append(replacementChar)
                End Select
            Next ch

            Dim cleanIdentifier As String = result.ToString()
            If Not System.CodeDom.Compiler.CodeGenerator.IsValidLanguageIndependentIdentifier(cleanIdentifier) Then
                System.Diagnostics.Debug.Fail(String.Format("Failed to clean up identifier '{0}'", cleanIdentifier))
                Throw Common.CreateArgumentException("value")
            End If

            Return cleanIdentifier
        End Function

        ''' <summary>
        ''' Try to get the encoding used by a DocData
        ''' </summary>
        ''' <param name="dd"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Friend Shared Function GetEncoding(ByVal dd As Design.Serialization.DocData) As System.Text.Encoding
            ' Try to get the encoding of the textbuffer that we are going to write to...
            'Try
            '    Static GUID_VsBufferEncodingVSTFF As New Guid("{16417F39-A6B7-4c90-89FA-770D2C60440B}")
            '    Dim oEncoding As Object = Nothing
            '    Dim userData As TextManager.Interop.IVsUserData = TryCast(dd.Buffer, TextManager.Interop.IVsUserData)
            '    If userData IsNot Nothing Then
            '        VSErrorHandler.ThrowOnFailure(userData.GetData(GUID_VsBufferEncodingVSTFF, oEncoding))
            '        If oEncoding IsNot Nothing Then
            '            Return System.Text.Encoding.GetEncoding(CInt(oEncoding) And TextManager.Interop.__VSTFF.VSTFF_CPMASK)
            '        End If
            '    End If
            'Catch ex As Exception
            '    Common.RethrowIfUnrecoverable(ex)
            'End Try
            Return System.Text.Encoding.Default
        End Function

        ''' <summary>
        ''' Returns true is ClickOnce is available for this project
        ''' </summary>
        ''' <remarks></remarks>
        Friend Shared Function IsClickOnceSupported(ByVal hier As IVsHierarchy) As Boolean
            If Common.ShellUtil.IsWebProject(hier) Then
                Return False
            End If

            Dim publishableServicePtr As IntPtr
            Try
                Dim cfgs(1) As IVsCfg
                Common.ShellUtil.GetConfigProvider(hier).GetCfgs(1, cfgs)
                Dim cgfs2 As IVsProjectCfg2 = TryCast(cfgs(0), IVsProjectCfg2)
                cgfs2.get_CfgType(GetType(IVsPublishableProjectCfg).GUID, publishableServicePtr)
                Dim publishableService As IVsPublishableProjectCfg = DirectCast(Marshal.GetObjectForIUnknown(publishableServicePtr), IVsPublishableProjectCfg)
                Dim publishable(1) As Integer
                Dim ready(1) As Integer
                Dim hr As Integer = publishableService.QueryStartPublish(0, publishable, ready)
                VSErrorHandler.ThrowOnFailure(hr)
                Return CBool(publishable(0))
            Finally
                If Not publishableServicePtr.Equals(0) Then
                    Marshal.Release(publishableServicePtr)
                    publishableServicePtr = New IntPtr(0)
                End If
            End Try
        End Function

    End Class 'DesignUtil

End Namespace



