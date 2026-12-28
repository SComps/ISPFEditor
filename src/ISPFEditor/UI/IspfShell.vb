Imports ISPFEditor.Core.EncodingSupport
Imports ISPFEditor.Core.Engine
Imports ISPFEditor.Core.Models
Imports Terminal.Gui.App
Imports Terminal.Gui.ViewBase
Imports Terminal.Gui.Views

Namespace UI
    ''' <summary>
    ''' Top-level ISPF shell supporting multi-session SWAP (F9) / SPLIT (F2),
    ''' EDIT / VIEW / BROWSE sessions, and Option 3.4 Directory Browser.
    ''' </summary>
    Public Class IspfShell
        Inherits Runnable

        Private ReadOnly _app As IApplication
        Private ReadOnly _sessions As New List(Of View)()
        Private _activeIndex As Integer = -1

        Public Sub New(app As IApplication)
            _app = app
            X = 0
            Y = 0
            Width = [Dim].Fill()
            Height = [Dim].Fill()
        End Sub

        Public Sub OpenFileSession(filePath As String,
                                   Optional mode As EditMode = EditMode.Edit,
                                   Optional forcedEncoding As FileEncodingKind? = Nothing,
                                   Optional fixedLrecl As Integer = 0)
            Dim session As EditSession
            Try
                session = EditSession.OpenFile(filePath, mode, forcedEncoding, fixedLrecl)
            Catch ex As Exception
                If _activeIndex >= 0 AndAlso _activeIndex < _sessions.Count Then
                    Dim activeBrowser = TryCast(_sessions(_activeIndex), DirectoryBrowserView)
                    If activeBrowser IsNot Nothing Then
                        activeBrowser.SetStatusMessage($"Cannot open: {ex.Message}")
                        Return
                    End If
                    Dim activeEditor = TryCast(_sessions(_activeIndex), IspfEditorView)
                    If activeEditor IsNot Nothing Then
                        activeEditor.Session.SetMessage("Open failed", ex.Message)
                        activeEditor.SetNeedsDraw()
                        Return
                    End If
                End If
                Throw
            End Try
            Dim editorView As New IspfEditorView(session) With {
                .OnRequestExit = Sub() CloseActiveSession(),
                .OnRequestOpenFile = Sub(p, m) OpenFileSession(p, m),
                .OnRequestOpenBrowser = Sub(d) OpenDirectoryBrowser(d),
                .OnRequestSplit = Sub() OpenDirectoryBrowser(If(String.IsNullOrEmpty(session.FilePath), Environment.CurrentDirectory, IO.Path.GetDirectoryName(IO.Path.GetFullPath(session.FilePath)))),
                .OnRequestSwap = Sub() SwapToNextSession()
            }
            AddAndActivate(editorView)
        End Sub

        Public Sub OpenDirectoryBrowser(directoryPath As String)
            Dim browser As New DirectoryBrowserView(directoryPath) With {
                .OnOpenFile = Sub(p, m) OpenFileSession(p, m),
                .OnExit = Sub() CloseActiveSession()
            }
            AddAndActivate(browser)
        End Sub

        Private Sub AddAndActivate(view As View)
            _sessions.Add(view)
            ActivateSession(_sessions.Count - 1)
        End Sub

        Private Sub ActivateSession(index As Integer)
            If index < 0 OrElse index >= _sessions.Count Then Return
            RemoveAll()
            _activeIndex = index
            Dim activeView = _sessions(_activeIndex)
            Dim browser = TryCast(activeView, DirectoryBrowserView)
            If browser IsNot Nothing Then
                browser.RefreshDirectory()
            End If
            Add(activeView)
            activeView.SetFocus()
            SetNeedsDraw()
        End Sub

        Private Sub SwapToNextSession()
            If _sessions.Count <= 1 Then Return
            Dim nextIdx = (_activeIndex + 1) Mod _sessions.Count
            ActivateSession(nextIdx)
        End Sub

        Private Sub CloseActiveSession()
            If _activeIndex >= 0 AndAlso _activeIndex < _sessions.Count Then
                _sessions.RemoveAt(_activeIndex)
            End If
            If _sessions.Count = 0 Then
                _app.RequestStop(Me)
            Else
                ActivateSession(Math.Min(_activeIndex, _sessions.Count - 1))
            End If
        End Sub
    End Class
End Namespace
