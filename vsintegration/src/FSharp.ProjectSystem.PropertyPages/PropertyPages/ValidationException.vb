' Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

Imports System
Imports System.Diagnostics
Imports System.Windows.Forms
Imports Microsoft.Extensions.Logging

Namespace Microsoft.VisualStudio.Editors.PropertyPages

    ''' <summary>
    ''' The exception will be thrown when validation failed...
    ''' </summary>
    ''' <remarks></remarks>
    Friend Class ValidationException
        Inherits ApplicationException
		Private Shared ReadOnly _logger As Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance

        Private m_validationResult As ValidationResult
        Private m_control As Control

        Public Sub New(ByVal result As ValidationResult, ByVal message As String, Optional ByVal control As Control = Nothing, Optional ByVal InnerException As Exception = Nothing)
			_logger.LogDebug(">>> Entering New(result={Result},message={Message},control={Control},InnerException={InnerException})", result, message, control, InnerException)
            MyBase.New(message, InnerException)

            m_validationResult = result
			_logger.LogDebug("New(result={Result},message={Message},control={Control},InnerException={InnerException}): m_validationResult → {M_validationResult}", result, message, control, InnerException, m_validationResult)
			_logger.LogDebug("New(result={Result},message={Message},control={Control},InnerException={InnerException}): m_control → {M_control}", result, message, control, InnerException, m_control)
            m_control = control
			_logger.LogDebug("<<< Exiting New(result={Result},message={Message},control={Control},InnerException={InnerException})", result, message, control, InnerException)
        End Sub

        Public ReadOnly Property Result() As ValidationResult
            Get
                Return m_validationResult
            End Get
        End Property

        Public Sub RestoreFocus()
			_logger.LogDebug(">>> Entering RestoreFocus()")
            If m_control IsNot Nothing Then
                m_control.Focus()
                If TypeOf m_control Is TextBox Then
                    CType(m_control, TextBox).SelectAll()
                End If
            End If
			_logger.LogDebug("<<< Exiting RestoreFocus()")
        End Sub
    End Class
End Namespace
