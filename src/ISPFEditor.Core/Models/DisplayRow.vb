Namespace Models
    Public Class DisplayRow
        Public Property Kind As DisplayRowKind
        Public Property PrefixText As String = String.Empty
        Public Property DataText As String = String.Empty
        ''' <summary>0-based index into EditSession.Lines, or -1 if non-data row.</summary>
        Public Property LineIndex As Integer = -1
        Public Property ExcludedStartIndex As Integer = -1
        Public Property ExcludedCount As Integer = 0
        Public Property IsChanged As Boolean = False
        Public Property IsError As Boolean = False
        Public Property HasLabel As Boolean = False

        Public ReadOnly Property IsEditablePrefix As Boolean
            Get
                Return Kind = DisplayRowKind.DataLine OrElse
                       Kind = DisplayRowKind.ExcludedPlaceholder OrElse
                       Kind = DisplayRowKind.TopOfData OrElse
                       Kind = DisplayRowKind.ColsLine OrElse
                       Kind = DisplayRowKind.BoundsLine OrElse
                       Kind = DisplayRowKind.MaskLine OrElse
                       Kind = DisplayRowKind.TabsLine OrElse
                       Kind = DisplayRowKind.NoteLine OrElse
                       Kind = DisplayRowKind.MessageLine
            End Get
        End Property

        Public ReadOnly Property IsEditableData As Boolean
            Get
                Return Kind = DisplayRowKind.DataLine OrElse
                       Kind = DisplayRowKind.HexUpperLine OrElse
                       Kind = DisplayRowKind.HexLowerLine OrElse
                       Kind = DisplayRowKind.MaskLine OrElse
                       Kind = DisplayRowKind.BoundsLine OrElse
                       Kind = DisplayRowKind.TabsLine
            End Get
        End Property
    End Class

    Public Class CommandResult
        Public Property ReturnCode As Integer = 0
        Public Property ShortMessage As String = String.Empty
        Public Property LongMessage As String = String.Empty
        Public Property ShouldExit As Boolean = False
        Public Property OpenFilePath As String = String.Empty
        Public Property OpenFileMode As EditMode = EditMode.Edit
        Public Property OpenDirectoryBrowser As Boolean = False
        Public Property TargetDirectory As String = String.Empty

        Public Shared Function Ok(Optional shortMsg As String = "", Optional longMsg As String = "") As CommandResult
            Return New CommandResult() With {
                .ReturnCode = 0,
                .ShortMessage = shortMsg,
                .LongMessage = If(String.IsNullOrEmpty(longMsg), shortMsg, longMsg)
            }
        End Function

        Public Shared Function Warn(shortMsg As String, Optional longMsg As String = "", Optional rc As Integer = 4) As CommandResult
            Return New CommandResult() With {
                .ReturnCode = rc,
                .ShortMessage = shortMsg,
                .LongMessage = If(String.IsNullOrEmpty(longMsg), shortMsg, longMsg)
            }
        End Function

        Public Shared Function Err(shortMsg As String, Optional longMsg As String = "", Optional rc As Integer = 12) As CommandResult
            Return New CommandResult() With {
                .ReturnCode = rc,
                .ShortMessage = shortMsg,
                .LongMessage = If(String.IsNullOrEmpty(longMsg), shortMsg, longMsg)
            }
        End Function
    End Class
End Namespace
