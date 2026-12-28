Namespace Models
    Public Class EditLine
        Public Property Text As String = String.Empty
        Public Property IsExcluded As Boolean = False
        Public Property IsChanged As Boolean = False
        Public Property IsError As Boolean = False
        Public Property IsHexExpanded As Boolean = False
        Public Property IsInsertedBlank As Boolean = False
        Public Property Label As String = String.Empty
        Public Property PendingLineCommand As String = String.Empty

        Public Sub New()
        End Sub

        Public Sub New(text As String)
            Me.Text = If(text, String.Empty)
        End Sub

        Public Function Clone() As EditLine
            Return New EditLine() With {
                .Text = Me.Text,
                .IsExcluded = Me.IsExcluded,
                .IsChanged = Me.IsChanged,
                .IsError = Me.IsError,
                .IsHexExpanded = Me.IsHexExpanded,
                .IsInsertedBlank = Me.IsInsertedBlank,
                .Label = Me.Label,
                .PendingLineCommand = String.Empty
            }
        End Function
    End Class
End Namespace
