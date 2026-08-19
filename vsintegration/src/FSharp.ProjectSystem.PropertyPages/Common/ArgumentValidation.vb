' Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

Imports Microsoft.VisualBasic
Imports System
Imports Microsoft.Extensions.Logging

Namespace Microsoft.VisualStudio.Editors.Common

    Friend Module ArgumentValidation
	Private Shared ReadOnly _logger As Microsoft.Extensions.Logging.ILogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance

        ''' <summary>
        ''' Throws ArgumentNullException if the argument is Nothing
        ''' </summary>
        ''' <param name="argument"></param>
        ''' <param name="parameter"></param>
        ''' <remarks></remarks>
        Public Sub ValidateArgumentNotNothing(ByVal argument As Object, ByVal parameter As String)
			_logger.LogDebug(">>> Entering ValidateArgumentNotNothing(argument={Argument},parameter={Parameter})", argument, parameter)
            If argument Is Nothing Then
                Throw New ArgumentNullException(parameter)
            End If
			_logger.LogDebug("<<< Exiting ValidateArgumentNotNothing(argument={Argument},parameter={Parameter})", argument, parameter)
        End Sub

        ''' <summary>
        ''' Throws ArgumentException if the argument is Nothing or empty string
        ''' </summary>
        ''' <param name="argument"></param>
        ''' <param name="parameter"></param>
        ''' <remarks></remarks>
        Public Sub ValidateArgumentNotNothingOrEmptyString(ByVal argument As String, ByVal parameter As String)
			_logger.LogDebug(">>> Entering ValidateArgumentNotNothingOrEmptyString(argument={Argument},parameter={Parameter})", argument, parameter)
            If argument Is Nothing OrElse argument.Length = 0 Then
                Throw CreateArgumentException(parameter)
            End If
			_logger.LogDebug("<<< Exiting ValidateArgumentNotNothingOrEmptyString(argument={Argument},parameter={Parameter})", argument, parameter)
        End Sub


        ''' <summary>
        ''' Creates an ArgumentException based on the name of the argument that is invalid.
        ''' </summary>
        ''' <param name="argumentName"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Public Function CreateArgumentException(ByVal argumentName As String) As Exception
			_logger.LogDebug(">>> Entering CreateArgumentException(argumentName={ArgumentName})", argumentName)
			_logger.LogDebug("<<< Exiting CreateArgumentException(argumentName={ArgumentName})", argumentName)
            Return New ArgumentException(String.Format(My.Resources.Designer.General_InvalidArgument_1Arg, argumentName))
        End Function
    End Module
End Namespace
