Imports System.Text
Imports ISPFEditor.Core.EncodingSupport
Imports ISPFEditor.Core.Engine
Imports ISPFEditor.Core.Highlighting
Imports ISPFEditor.Core.Models
Imports ISPFEditor.Core.Search
Imports Terminal.Gui.Drawing
Imports Terminal.Gui.Input
Imports Terminal.Gui.ViewBase
Imports TuiAttr = Terminal.Gui.Drawing.Attribute

Namespace UI
    Public Enum FocusZone
        CommandLine
        ScrollField
        PrefixArea
        DataArea
    End Enum

    Public Class IspfEditorView
        Inherits View

        Private Const PrefixWidth As Integer = 6
        Private Const DataStartCol As Integer = 7 ' 6 prefix chars + 1 separator space

        Public Property Session As EditSession

        Private _focusZone As FocusZone = FocusZone.CommandLine
        Private _commandBuffer As String = String.Empty
        Private _commandCursor As Integer = 0
        Private _scrollBuffer As String = "CSR"
        Private _scrollCursor As Integer = 0

        ''' <summary>0-based row offset within the visible data viewport (not absolute DisplayRow index).</summary>
        Private _viewportRow As Integer = 0
        ''' <summary>0..5 cursor offset inside the 6-char prefix area.</summary>
        Private _prefixCursor As Integer = 0
        ''' <summary>0-based column offset within the visible data area.</summary>
        Private _dataViewportCol As Integer = 0

        Private _insertMode As Boolean = False
        Private _showLongMessage As Boolean = False

        ' Pending commands typed on non-data rows (keyed by ExcludedStartIndex) or TopOfData
        Private ReadOnly _excludedPending As New Dictionary(Of Integer, String)()
        Private _topOfDataPending As String = String.Empty

        ' Callbacks to IspfShell
        Public Property OnRequestExit As Action
        Public Property OnRequestOpenFile As Action(Of String, EditMode)
        Public Property OnRequestOpenBrowser As Action(Of String)
        Public Property OnRequestSplit As Action
        Public Property OnRequestSwap As Action

        Public Sub New(session As EditSession)
            Me.Session = session
            Me._scrollBuffer = If(String.IsNullOrWhiteSpace(session.Profile.ScrollAmount), "CSR", session.Profile.ScrollAmount)
            CanFocus = True
            X = 0
            Y = 0
            Width = [Dim].Fill()
            Height = [Dim].Fill()
            AddHandler ViewportChanged, AddressOf OnViewportResized
        End Sub

        Private Sub OnViewportResized(sender As Object, e As DrawEventArgs)
            Dim bodyH = DataViewportHeight
            Dim dataW = Math.Max(1, DataViewportWidth)
            Dim rows = Session.BuildDisplayRows(dataW)

            If rows.Count > 0 Then
                Session.TopDisplayRow = Math.Max(0, Math.Min(Session.TopDisplayRow, Math.Max(0, rows.Count - 1)))
            Else
                Session.TopDisplayRow = 0
            End If

            _viewportRow = Math.Max(0, Math.Min(_viewportRow, bodyH - 1))
            If _dataViewportCol >= dataW Then
                ' Keep cursor on the same absolute column by adjusting LeftColumn if needed
                Dim absCol = Session.LeftColumn + _dataViewportCol
                _dataViewportCol = Math.Max(0, dataW - 1)
                Session.LeftColumn = Math.Max(1, absCol - _dataViewportCol)
            End If

            SetNeedsDraw()
        End Sub

        Private ReadOnly Property HeaderRows As Integer
            Get
                Return If(_showLongMessage, 3, 2)
            End Get
        End Property

        Private ReadOnly Property FooterRows As Integer
            Get
                Return If(Session.Profile.ShowPfKeys, 1, 0)
            End Get
        End Property

        Private ReadOnly Property DataViewportHeight As Integer
            Get
                Return Math.Max(1, Viewport.Height - HeaderRows - FooterRows)
            End Get
        End Property

        Private ReadOnly Property DataViewportWidth As Integer
            Get
                Return Math.Max(0, Viewport.Width - DataStartCol)
            End Get
        End Property

        Private ReadOnly Property ScrollDataWidth As Integer
            Get
                Return Math.Max(1, DataViewportWidth)
            End Get
        End Property

        Protected Overrides Function OnDrawingContent(context As DrawContext) As Boolean
            Try
                Dim w = Viewport.Width
                Dim h = Viewport.Height
                If w <= 0 OrElse h <= 0 Then Return True

                Dim dataW = DataViewportWidth
                Dim bodyH = DataViewportHeight
                Dim rows = Session.BuildDisplayRows(dataW)

                ' Clamp TopDisplayRow and viewportRow
                If Session.TopDisplayRow >= rows.Count Then
                    Session.TopDisplayRow = Math.Max(0, rows.Count - 1)
                End If
                If _viewportRow >= bodyH Then _viewportRow = bodyH - 1
                If _viewportRow < 0 Then _viewportRow = 0

                ' --- Row 0: Header Line ---
                DrawHeaderLine(w, dataW)

                ' --- Row 1: Command ===> ... Scroll ===> ... ---
                If h >= 2 Then
                    DrawCommandLine(w)
                End If

                ' --- Row 2 (optional): Long Message Line ---
                If _showLongMessage AndAlso h >= 3 Then
                    SetAttribute(IspfTheme.LongMsgAttr)
                    Move(0, 2)
                    AddStr(SanitizeString(FitString(Session.LastLongMessage, w)))
                End If

                ' --- Data Area ---
                Dim yStart = HeaderRows
                If h > yStart Then
                    Dim actualBodyH = Math.Max(0, h - yStart - FooterRows)
                    For vRow = 0 To actualBodyH - 1
                        Dim screenY = yStart + vRow
                        Dim dispIdx = Session.TopDisplayRow + vRow
                        If dispIdx < rows.Count Then
                            DrawDisplayRow(rows(dispIdx), screenY, vRow, w, dataW)
                        Else
                            SetAttribute(IspfTheme.DataAttr)
                            Move(0, screenY)
                            AddStr(New String(" "c, w))
                        End If
                    Next
                End If

                ' --- Bottom Row: PF Key Bar ---
                If Session.Profile.ShowPfKeys AndAlso h > HeaderRows Then
                    DrawPfBar(w, h - 1)
                End If
            Catch ex As Exception
                Session.SetMessage("Display error", ex.Message)
            End Try

            Return True
        End Function

        Private Sub DrawHeaderLine(w As Integer, dataW As Integer)
            Dim modeStr = Session.Mode.ToString().ToUpperInvariant().PadRight(6)
            Dim modFlag = If(Session.IsModified, "*", " ")
            Dim insFlag = If(_insertMode, "INS", "OVR")
            Dim encFlag = If(Session.FileEncoding <> FileEncodingKind.Utf8, $"[{EbcdicCodec.FormatEncodingLabel(Session.FileEncoding)}]", String.Empty)
            Dim rightCol = Session.LeftColumn + Math.Max(1, dataW) - 1
            Dim colInfo = If(w >= 65, $"Columns {Session.LeftColumn:D5} {rightCol:D5} [{insFlag}]{encFlag}",
                          If(w >= 45, $"Cols {Session.LeftColumn}-{rightCol}{encFlag}", String.Empty))
            Dim shortMsg = If(String.IsNullOrEmpty(Session.LastShortMessage), String.Empty, $" {Session.LastShortMessage}")

            Dim fixedLen = modeStr.Length + 1 + If(String.IsNullOrEmpty(colInfo), 0, colInfo.Length + 1)
            Dim maxMsgLen = Math.Max(0, Math.Min(shortMsg.Length, w \ 3))
            If shortMsg.Length > maxMsgLen Then
                shortMsg = shortMsg.Substring(0, maxMsgLen)
            End If

            Dim availForFile = Math.Max(0, w - fixedLen - shortMsg.Length)
            Dim fileDisp = Session.DisplayFileName
            If availForFile <= 0 Then
                fileDisp = String.Empty
            ElseIf fileDisp.Length > availForFile Then
                If availForFile > 3 Then
                    fileDisp = "..." & fileDisp.Substring(fileDisp.Length - (availForFile - 3))
                Else
                    fileDisp = fileDisp.Substring(0, availForFile)
                End If
            Else
                fileDisp = fileDisp.PadRight(availForFile)
            End If

            Move(0, 0)
            Dim remaining = w
            Dim WriteSeg = Sub(text As String, attr As TuiAttr)
                               If remaining <= 0 OrElse String.IsNullOrEmpty(text) Then Return
                               Dim seg = If(text.Length > remaining, text.Substring(0, remaining), text)
                               SetAttribute(attr)
                               AddStr(seg)
                               remaining -= seg.Length
                           End Sub

            WriteSeg(modeStr & modFlag, IspfTheme.TitleModeAttr)
            WriteSeg(fileDisp, IspfTheme.HeaderAttr)
            If Not String.IsNullOrEmpty(colInfo) Then
                WriteSeg(" " & colInfo, IspfTheme.HeaderAttr)
            End If
            WriteSeg(shortMsg, IspfTheme.ShortMsgAttr)
            If remaining > 0 Then
                WriteSeg(New String(" "c, remaining), IspfTheme.HeaderAttr)
            End If
        End Sub

        Private Sub DrawCommandLine(w As Integer)
            Dim compact = (w < 42)
            Dim cmdPrompt = If(compact, "Cmd=> ", "Command ===> ")
            Dim scrollPrompt = If(compact, " Scr=> ", " Scroll ===> ")
            Dim scrollFieldWidth = 4
            Dim showScroll = (w >= cmdPrompt.Length + scrollPrompt.Length + scrollFieldWidth + 4)
            Dim cmdFieldWidth = If(showScroll,
                                   Math.Max(1, w - cmdPrompt.Length - scrollPrompt.Length - scrollFieldWidth),
                                   Math.Max(1, w - cmdPrompt.Length))

            Move(0, 1)
            SetAttribute(IspfTheme.PromptAttr)
            AddStr(FitString(cmdPrompt, Math.Min(w, cmdPrompt.Length)))

            ' Horizontal scroll inside command input buffer when command > cmdFieldWidth
            Dim viewStart = 0
            If _commandCursor >= cmdFieldWidth Then
                viewStart = _commandCursor - cmdFieldWidth + 1
            End If
            Dim visibleCmd = If(viewStart < _commandBuffer.Length, _commandBuffer.Substring(viewStart), String.Empty)
            Dim cmdDisplay = FitString(visibleCmd, cmdFieldWidth)
            Dim relCursor = _commandCursor - viewStart

            For i = 0 To cmdFieldWidth - 1
                Dim isCursor = (_focusZone = FocusZone.CommandLine AndAlso i = relCursor)
                SetAttribute(If(isCursor, IspfTheme.CursorAttr, IspfTheme.InputAttr))
                AddStr(cmdDisplay(i).ToString())
            Next

            If showScroll Then
                SetAttribute(IspfTheme.PromptAttr)
                AddStr(scrollPrompt)

                Dim scrollDisplay = FitString(_scrollBuffer, scrollFieldWidth)
                For i = 0 To scrollFieldWidth - 1
                    Dim isCursor = (_focusZone = FocusZone.ScrollField AndAlso i = Math.Min(_scrollCursor, scrollFieldWidth - 1))
                    SetAttribute(If(isCursor, IspfTheme.CursorAttr, IspfTheme.InputAttr))
                    AddStr(scrollDisplay(i).ToString())
                Next
            End If
        End Sub

        Private Sub DrawDisplayRow(row As DisplayRow, screenY As Integer, vRow As Integer, w As Integer, dataW As Integer)
            ' Prefix Area (cols 0..5, clamped to w)
            Dim prefDrawW = Math.Min(PrefixWidth, w)
            Dim prefixText = row.PrefixText
            If row.Kind = DisplayRowKind.ExcludedPlaceholder AndAlso _excludedPending.ContainsKey(row.ExcludedStartIndex) Then
                prefixText = _excludedPending(row.ExcludedStartIndex)
            ElseIf row.Kind = DisplayRowKind.TopOfData AndAlso Not String.IsNullOrEmpty(_topOfDataPending) Then
                prefixText = _topOfDataPending
            End If
            prefixText = FitString(prefixText, PrefixWidth)

            Dim prefAttr = ChoosePrefixAttr(row)
            Move(0, screenY)
            For c = 0 To prefDrawW - 1
                Dim isCur = (_focusZone = FocusZone.PrefixArea AndAlso vRow = _viewportRow AndAlso c = _prefixCursor)
                SetAttribute(If(isCur, IspfTheme.CursorAttr, prefAttr))
                AddStr(prefixText(c).ToString())
            Next

            If w <= PrefixWidth Then Return

            ' Separator space at col 6
            SetAttribute(IspfTheme.PrefixAttr)
            AddStr(" ")

            If dataW <= 0 Then Return

            ' Data Area (cols 7..w-1)
            Dim slice = ExtractVisibleSlice(row, dataW)
            Dim baseAttr = ChooseDataAttr(row)
            Dim matches As List(Of MatchSpan) = Nothing
            If row.Kind = DisplayRowKind.DataLine AndAlso Session.HighlightedMatches.ContainsKey(row.LineIndex) Then
                matches = Session.HighlightedMatches(row.LineIndex)
            End If

            ' Syntax highlighting spans for DataLine when HILITE is active
            Dim syntaxSpans As List(Of SyntaxSpan) = Nothing
            If row.Kind = DisplayRowKind.DataLine AndAlso Session.Profile.HiliteMode <> "OFF" Then
                Dim firstLine = If(Session.Lines.Count > 0, Session.Lines(0).Text, String.Empty)
                Dim lang = SyntaxHighlighter.ResolveLanguage(Session.Profile.HiliteMode, Session.FilePath, firstLine)
                If lang <> "OFF" Then
                    syntaxSpans = SyntaxHighlighter.TokenizeLine(row.DataText, lang)
                End If
            End If

            For c = 0 To dataW - 1
                Dim absCol0 = (Session.LeftColumn - 1) + c
                Dim isCur = (_focusZone = FocusZone.DataArea AndAlso vRow = _viewportRow AndAlso c = _dataViewportCol)
                Dim attr = baseAttr
                If isCur Then
                    attr = IspfTheme.CursorAttr
                ElseIf matches IsNot Nothing AndAlso IsInMatches(absCol0, matches) Then
                    attr = IspfTheme.MatchHighlightAttr
                ElseIf syntaxSpans IsNot Nothing Then
                    attr = ChooseSyntaxAttr(absCol0, syntaxSpans, baseAttr)
                End If
                SetAttribute(attr)
                Dim ch = SanitizeDisplayChar(If(c < slice.Length, slice(c), " "c))
                Move(DataStartCol + c, screenY)
                AddStr(ch.ToString())
            Next
        End Sub

        ''' <summary>
        ''' Ensures every rendered cell is a guaranteed single-width printable character
        ''' so binary/wide/surrogate characters never overflow Terminal.Gui's grapheme buffer.
        ''' </summary>
        Private Shared Function SanitizeDisplayChar(ch As Char) As Char
            Dim code = AscW(ch)
            If code >= 32 AndAlso code <= 126 Then Return ch
            If code >= 160 AndAlso code <= 255 AndAlso code <> 173 Then Return ch
            Return "."c
        End Function

        Private Shared Function SanitizeString(s As String) As String
            If String.IsNullOrEmpty(s) Then Return String.Empty
            Dim chars(s.Length - 1) As Char
            For i = 0 To s.Length - 1
                chars(i) = SanitizeDisplayChar(s(i))
            Next
            Return New String(chars)
        End Function

        Private Function ChooseSyntaxAttr(absCol0 As Integer, spans As List(Of SyntaxSpan), fallback As TuiAttr) As TuiAttr
            For Each sp In spans
                If absCol0 >= sp.StartIndex AndAlso absCol0 < sp.StartIndex + sp.Length Then
                    Select Case sp.Kind
                        Case SyntaxTokenKind.Keyword : Return IspfTheme.KeywordAttr
                        Case SyntaxTokenKind.TypeName : Return IspfTheme.TypeAttr
                        Case SyntaxTokenKind.Comment : Return IspfTheme.CommentAttr
                        Case SyntaxTokenKind.StringLiteral : Return IspfTheme.StringAttr
                        Case SyntaxTokenKind.Number : Return IspfTheme.NumberAttr
                        Case SyntaxTokenKind.Variable : Return IspfTheme.VariableAttr
                        Case SyntaxTokenKind.Preprocessor : Return IspfTheme.PreprocessorAttr
                        Case SyntaxTokenKind.Operator : Return IspfTheme.OperatorAttr
                        Case Else : Return fallback
                    End Select
                End If
            Next
            Return fallback
        End Function

        Private Sub DrawPfBar(w As Integer, y As Integer)
            Dim bar = "F1=Help F2=Split F3=End F5=Rfind F6=Rchg F7=Up F8=Down F9=Swap F10=Left F11=Right F12=Retrv"
            Move(0, y)
            SetAttribute(IspfTheme.PfBarAttr)
            AddStr(FitString(bar, w))
        End Sub

        Private Function ChoosePrefixAttr(row As DisplayRow) As TuiAttr
            Select Case row.Kind
                Case DisplayRowKind.TopOfData, DisplayRowKind.BottomOfData
                    Return If(Not String.IsNullOrEmpty(_topOfDataPending) AndAlso row.Kind = DisplayRowKind.TopOfData, IspfTheme.PrefixPendingAttr, IspfTheme.BannerAttr)
                Case DisplayRowKind.ProfileLine, DisplayRowKind.ColsLine, DisplayRowKind.BoundsLine, DisplayRowKind.TabsLine, DisplayRowKind.MaskLine
                    Return IspfTheme.SpecialLineAttr
                Case DisplayRowKind.ExcludedPlaceholder
                    Return If(_excludedPending.ContainsKey(row.ExcludedStartIndex), IspfTheme.PrefixPendingAttr, IspfTheme.ExcludedAttr)
                Case DisplayRowKind.MessageLine
                    Return IspfTheme.PrefixErrorAttr
                Case DisplayRowKind.DataLine
                    If row.LineIndex >= 0 AndAlso Not String.IsNullOrEmpty(Session.Lines(row.LineIndex).PendingLineCommand) Then
                        Return IspfTheme.PrefixPendingAttr
                    End If
                    If row.IsError Then Return IspfTheme.PrefixErrorAttr
                    If row.HasLabel Then Return IspfTheme.PrefixLabelAttr
                    If row.IsChanged Then Return IspfTheme.PrefixChangedAttr
                    Return IspfTheme.PrefixAttr
                Case Else
                    Return IspfTheme.HexAttr
            End Select
        End Function

        Private Function ChooseDataAttr(row As DisplayRow) As TuiAttr
            Select Case row.Kind
                Case DisplayRowKind.TopOfData, DisplayRowKind.BottomOfData : Return IspfTheme.BannerAttr
                Case DisplayRowKind.ProfileLine, DisplayRowKind.ColsLine, DisplayRowKind.BoundsLine, DisplayRowKind.TabsLine, DisplayRowKind.MaskLine : Return IspfTheme.SpecialLineAttr
                Case DisplayRowKind.ExcludedPlaceholder : Return IspfTheme.ExcludedAttr
                Case DisplayRowKind.HexUpperLine, DisplayRowKind.HexLowerLine : Return IspfTheme.HexAttr
                Case DisplayRowKind.MessageLine : Return IspfTheme.PrefixErrorAttr
                Case Else : Return IspfTheme.DataAttr
            End Select
        End Function

        Private Function ExtractVisibleSlice(row As DisplayRow, dataW As Integer) As String
            Select Case row.Kind
                Case DisplayRowKind.TopOfData, DisplayRowKind.BottomOfData, DisplayRowKind.ColsLine, DisplayRowKind.BoundsLine, DisplayRowKind.ExcludedPlaceholder, DisplayRowKind.ProfileLine, DisplayRowKind.MessageLine
                    Return FitString(row.DataText, dataW)
                Case Else
                    Dim start0 = Math.Max(0, Session.LeftColumn - 1)
                    If start0 >= row.DataText.Length Then Return New String(" "c, dataW)
                    Dim subStr = row.DataText.Substring(start0)
                    Return FitString(subStr, dataW)
            End Select
        End Function

        Private Function IsInMatches(col0 As Integer, matches As List(Of MatchSpan)) As Boolean
            For Each m In matches
                If col0 >= m.StartIndex AndAlso col0 < m.StartIndex + m.Length Then Return True
            Next
            Return False
        End Function

        Private Function FitString(s As String, width As Integer) As String
            If width <= 0 Then Return String.Empty
            Dim text = If(s, String.Empty)
            If text.Length > width Then Return text.Substring(0, width)
            If text.Length < width Then Return text.PadRight(width, " "c)
            Return text
        End Function

        Protected Overrides Function OnKeyDown(key As Key) As Boolean
            Dim dataW = ScrollDataWidth
            Dim bodyH = DataViewportHeight
            Dim rows = Session.BuildDisplayRows(dataW)

            ' --- Global PF Keys (F1 - F12) ---
            If key = Key.F1 Then
                If Not _showLongMessage AndAlso Not String.IsNullOrEmpty(Session.LastLongMessage) Then
                    _showLongMessage = True
                Else
                    Session.ExecutePrimaryCommand("HELP", bodyH, dataW)
                    _showLongMessage = True
                End If
                SetNeedsDraw()
                Return True
            ElseIf key = Key.F2 Then
                OnRequestSplit?.Invoke()
                Return True
            ElseIf key = Key.F3 Then
                ExecuteAndHandleResult(Session.ExecutePrimaryCommand("END", bodyH, dataW))
                Return True
            ElseIf key = Key.F5 Then
                ExecuteAndHandleResult(Session.ExecutePrimaryCommand("RFIND", bodyH, dataW))
                SyncCursorToSession(dataW)
                Return True
            ElseIf key = Key.F6 Then
                ExecuteAndHandleResult(Session.ExecutePrimaryCommand("RCHANGE", bodyH, dataW))
                SyncCursorToSession(dataW)
                Return True
            ElseIf key = Key.F7 OrElse key = Key.PageUp Then
                PerformVerticalScroll(up:=True, bodyH:=bodyH, dataW:=dataW)
                Return True
            ElseIf key = Key.F8 OrElse key = Key.PageDown Then
                PerformVerticalScroll(up:=False, bodyH:=bodyH, dataW:=dataW)
                Return True
            ElseIf key = Key.F9 Then
                OnRequestSwap?.Invoke()
                Return True
            ElseIf key = Key.F10 Then
                PerformHorizontalScroll(left:=True, dataW:=dataW)
                Return True
            ElseIf key = Key.F11 Then
                PerformHorizontalScroll(left:=False, dataW:=dataW)
                Return True
            ElseIf key = Key.F12 Then
                Dim prev = Session.RetrievePreviousCommand()
                If Not String.IsNullOrEmpty(prev) Then
                    _commandBuffer = prev
                    _commandCursor = _commandBuffer.Length
                    _focusZone = FocusZone.CommandLine
                    SetNeedsDraw()
                End If
                Return True
            End If

            ' --- Global 3270 Navigation Keys ---
            If key = Key.Esc Then
                If _showLongMessage Then
                    _showLongMessage = False
                Else
                    _focusZone = FocusZone.CommandLine
                    _commandCursor = _commandBuffer.Length
                End If
                SetNeedsDraw()
                Return True
            End If

            If key = Key.InsertChar Then
                _insertMode = Not _insertMode
                SetNeedsDraw()
                Return True
            End If

            If key = Key.Home Then
                _focusZone = FocusZone.CommandLine
                _commandCursor = 0
                SetNeedsDraw()
                Return True
            End If

            ' Enter = 3270 Attention Key (executes pending line commands + primary command)
            If key = Key.Enter Then
                If key.IsCtrl Then
                    ' Ctrl+Enter = 3270 NewLine (advance to next data line)
                    MoveToNextDataLine(rows, bodyH)
                    SetNeedsDraw()
                    Return True
                End If
                HandleEnterAttention(bodyH, dataW)
                Return True
            End If

            If key = Key.Tab Then
                HandleTab(rows, bodyH, forward:=Not key.IsShift)
                SetNeedsDraw()
                Return True
            End If

            ' --- Zone-specific Key Handling ---
            Select Case _focusZone
                Case FocusZone.CommandLine
                    HandleCommandLineKey(key, rows, bodyH)
                Case FocusZone.ScrollField
                    HandleScrollFieldKey(key, rows, bodyH)
                Case FocusZone.PrefixArea
                    HandlePrefixAreaKey(key, rows, bodyH)
                Case FocusZone.DataArea
                    HandleDataAreaKey(key, rows, bodyH, dataW)
            End Select

            UpdateSessionCursorFromViewport(rows)
            SetNeedsDraw()
            Return True
        End Function

        Private Sub HandleEnterAttention(bodyH As Integer, dataW As Integer)
            _showLongMessage = False
            Session.Profile.ScrollAmount = If(String.IsNullOrWhiteSpace(_scrollBuffer), "CSR", _scrollBuffer.Trim().ToUpperInvariant())

            Dim cmd = _commandBuffer.Trim()

            ' 1. Execute pending line commands (or continue/exit ISPF insert mode)
            Dim lineRes = Session.ProcessPendingLineCommands(_excludedPending, _topOfDataPending, hasPrimaryCommand:=Not String.IsNullOrEmpty(cmd))
            _excludedPending.Clear()
            _topOfDataPending = String.Empty
            If lineRes.ReturnCode >= 4 AndAlso Not String.IsNullOrEmpty(lineRes.ShortMessage) Then
                Session.SetMessage(lineRes.ShortMessage, lineRes.LongMessage)
            End If

            ' 2. Execute primary command if typed
            If Not String.IsNullOrEmpty(cmd) Then
                _commandBuffer = String.Empty
                _commandCursor = 0
                Dim res = Session.ExecutePrimaryCommand(cmd, bodyH, dataW)
                ExecuteAndHandleResult(res)
                SyncCursorToSession(dataW)
            Else
                SyncCursorToSession(dataW)
                ' If cursor is now on an active inserted '''''' line, focus DataArea so user can type immediately
                If Session.CursorLineIndex >= 0 AndAlso Session.CursorLineIndex < Session.Lines.Count AndAlso Session.Lines(Session.CursorLineIndex).IsInsertedBlank Then
                    _focusZone = FocusZone.DataArea
                End If
                SetNeedsDraw()
            End If
        End Sub

        Private Sub ExecuteAndHandleResult(res As CommandResult)
            If res Is Nothing Then Return
            If Not String.IsNullOrEmpty(res.ShortMessage) Then
                Session.SetMessage(res.ShortMessage, res.LongMessage)
            End If
            If res.ShouldExit Then
                OnRequestExit?.Invoke()
                Return
            End If
            If Not String.IsNullOrEmpty(res.OpenFilePath) Then
                OnRequestOpenFile?.Invoke(res.OpenFilePath, res.OpenFileMode)
                Return
            End If
            If res.OpenDirectoryBrowser Then
                OnRequestOpenBrowser?.Invoke(res.TargetDirectory)
                Return
            End If
            SetNeedsDraw()
        End Sub

        Private Sub PerformVerticalScroll(up As Boolean, bodyH As Integer, dataW As Integer)
            Dim overrideTok = _commandBuffer.Trim()
            Dim useOverride = Not String.IsNullOrEmpty(overrideTok) AndAlso IsScrollOverrideToken(overrideTok)
            If useOverride Then
                _commandBuffer = String.Empty
                _commandCursor = 0
            End If

            Dim amtTok = If(useOverride, overrideTok, _scrollBuffer)
            Dim csrOffset = If(_focusZone = FocusZone.PrefixArea OrElse _focusZone = FocusZone.DataArea, _viewportRow, -1)
            Dim delta = Session.ComputeScrollDelta(amtTok, bodyH, csrOffset)

            Dim totalRows = Session.BuildDisplayRows(dataW).Count
            If up Then
                Session.TopDisplayRow = Math.Max(0, Session.TopDisplayRow - delta)
            Else
                Session.TopDisplayRow = Math.Min(Math.Max(0, totalRows - 1), Session.TopDisplayRow + delta)
            End If

            ' Revert MAX scroll field after one-shot use
            If Not useOverride AndAlso (_scrollBuffer.Equals("MAX", StringComparison.OrdinalIgnoreCase) OrElse _scrollBuffer.Equals("M", StringComparison.OrdinalIgnoreCase)) Then
                _scrollBuffer = Session.Profile.PreviousScrollAmount
            End If
            SetNeedsDraw()
        End Sub

        Private Sub PerformHorizontalScroll(left As Boolean, dataW As Integer)
            Dim overrideTok = _commandBuffer.Trim()
            Dim useOverride = Not String.IsNullOrEmpty(overrideTok) AndAlso IsScrollOverrideToken(overrideTok)
            If useOverride Then
                _commandBuffer = String.Empty
                _commandCursor = 0
            End If
            Dim amtTok = If(useOverride, overrideTok, _scrollBuffer)
            Dim csrOffset = If(_focusZone = FocusZone.DataArea, _dataViewportCol, -1)
            Dim delta = Session.ComputeScrollDelta(amtTok, dataW, csrOffset)

            If left Then
                Session.LeftColumn = Math.Max(1, Session.LeftColumn - delta)
            Else
                Session.LeftColumn = Math.Min(9999, Session.LeftColumn + delta)
            End If
            SetNeedsDraw()
        End Sub

        Private Function IsScrollOverrideToken(tok As String) As Boolean
            Dim n As Integer
            If Integer.TryParse(tok, n) AndAlso n > 0 Then Return True
            Return {"M", "MAX", "P", "PAGE", "H", "HALF", "D", "DATA", "C", "CSR"}.Contains(tok.ToUpperInvariant())
        End Function

        Private Sub HandleTab(rows As List(Of DisplayRow), bodyH As Integer, forward As Boolean)
            If forward Then
                Select Case _focusZone
                    Case FocusZone.CommandLine
                        _focusZone = FocusZone.ScrollField
                        _scrollCursor = 0
                    Case FocusZone.ScrollField
                        _focusZone = FocusZone.PrefixArea
                        _prefixCursor = 0
                    Case FocusZone.PrefixArea
                        _focusZone = FocusZone.DataArea
                        _dataViewportCol = 0
                    Case FocusZone.DataArea
                        _focusZone = FocusZone.PrefixArea
                        _prefixCursor = 0
                        If _viewportRow + 1 < bodyH AndAlso Session.TopDisplayRow + _viewportRow + 1 < rows.Count Then
                            _viewportRow += 1
                        End If
                End Select
            Else
                Select Case _focusZone
                    Case FocusZone.DataArea
                        _focusZone = FocusZone.PrefixArea
                        _prefixCursor = 0
                    Case FocusZone.PrefixArea
                        If _viewportRow > 0 Then
                            _viewportRow -= 1
                            _focusZone = FocusZone.DataArea
                        Else
                            _focusZone = FocusZone.ScrollField
                        End If
                    Case FocusZone.ScrollField
                        _focusZone = FocusZone.CommandLine
                    Case FocusZone.CommandLine
                        _focusZone = FocusZone.DataArea
                End Select
            End If
        End Sub

        Private Sub MoveToNextDataLine(rows As List(Of DisplayRow), bodyH As Integer)
            _focusZone = FocusZone.DataArea
            _dataViewportCol = Math.Max(0, Session.Profile.LeftBound - Session.LeftColumn)
            If _viewportRow + 1 < bodyH AndAlso Session.TopDisplayRow + _viewportRow + 1 < rows.Count Then
                _viewportRow += 1
            ElseIf Session.TopDisplayRow + bodyH < rows.Count Then
                Session.TopDisplayRow += 1
            End If
        End Sub

        Private Sub HandleCommandLineKey(key As Key, rows As List(Of DisplayRow), bodyH As Integer)
            If key = Key.CursorDown Then
                _focusZone = FocusZone.DataArea
                _viewportRow = Math.Min(_viewportRow, Math.Max(0, rows.Count - Session.TopDisplayRow - 1))
                Return
            ElseIf key = Key.CursorLeft Then
                _commandCursor = Math.Max(0, _commandCursor - 1)
                Return
            ElseIf key = Key.CursorRight Then
                _commandCursor = Math.Min(_commandBuffer.Length, _commandCursor + 1)
                Return
            ElseIf key = Key.End Then
                _commandCursor = _commandBuffer.Length
                Return
            ElseIf key = Key.Backspace Then
                If _commandCursor > 0 Then
                    _commandBuffer = _commandBuffer.Remove(_commandCursor - 1, 1)
                    _commandCursor -= 1
                End If
                Return
            ElseIf key = Key.DeleteChar OrElse key = Key.Delete Then
                If _commandCursor < _commandBuffer.Length Then
                    _commandBuffer = _commandBuffer.Remove(_commandCursor, 1)
                End If
                Return
            End If

            Dim ch = ExtractPrintableChar(key)
            If ch <> ControlChars.NullChar Then
                If _insertMode OrElse _commandCursor >= _commandBuffer.Length Then
                    _commandBuffer = _commandBuffer.Insert(_commandCursor, ch.ToString())
                Else
                    _commandBuffer = _commandBuffer.Substring(0, _commandCursor) & ch & _commandBuffer.Substring(_commandCursor + 1)
                End If
                _commandCursor += 1
            End If
        End Sub

        Private Sub HandleScrollFieldKey(key As Key, rows As List(Of DisplayRow), bodyH As Integer)
            If key = Key.CursorDown Then
                _focusZone = FocusZone.DataArea
                Return
            ElseIf key = Key.CursorLeft Then
                _scrollCursor = Math.Max(0, _scrollCursor - 1)
                Return
            ElseIf key = Key.CursorRight Then
                _scrollCursor = Math.Min(3, _scrollCursor + 1)
                Return
            ElseIf key = Key.Backspace Then
                If _scrollCursor > 0 AndAlso _scrollCursor <= _scrollBuffer.Length Then
                    _scrollBuffer = _scrollBuffer.Remove(_scrollCursor - 1, 1)
                    _scrollCursor -= 1
                End If
                Return
            End If

            Dim ch = ExtractPrintableChar(key)
            If ch <> ControlChars.NullChar AndAlso _scrollCursor < 4 Then
                Dim u = Char.ToUpperInvariant(ch)
                If _scrollCursor >= _scrollBuffer.Length Then
                    _scrollBuffer = (_scrollBuffer & u)
                Else
                    _scrollBuffer = _scrollBuffer.Substring(0, _scrollCursor) & u & _scrollBuffer.Substring(_scrollCursor + 1)
                End If
                If _scrollBuffer.Length > 4 Then _scrollBuffer = _scrollBuffer.Substring(0, 4)
                _scrollCursor = Math.Min(3, _scrollCursor + 1)
                If Not (_scrollBuffer = "M" OrElse _scrollBuffer = "MAX") Then
                    Session.Profile.PreviousScrollAmount = _scrollBuffer
                End If
            End If
        End Sub

        Private Sub HandlePrefixAreaKey(key As Key, rows As List(Of DisplayRow), bodyH As Integer)
            If key = Key.CursorUp Then
                If _viewportRow > 0 Then
                    _viewportRow -= 1
                ElseIf Session.TopDisplayRow > 0 Then
                    Session.TopDisplayRow -= 1
                Else
                    _focusZone = FocusZone.CommandLine
                End If
                Return
            ElseIf key = Key.CursorDown Then
                If _viewportRow + 1 < bodyH AndAlso Session.TopDisplayRow + _viewportRow + 1 < rows.Count Then
                    _viewportRow += 1
                ElseIf Session.TopDisplayRow + bodyH < rows.Count Then
                    Session.TopDisplayRow += 1
                End If
                Return
            ElseIf key = Key.CursorLeft Then
                If _prefixCursor > 0 Then _prefixCursor -= 1
                Return
            ElseIf key = Key.CursorRight Then
                If _prefixCursor < PrefixWidth - 1 Then
                    _prefixCursor += 1
                Else
                    _focusZone = FocusZone.DataArea
                    _dataViewportCol = 0
                End If
                Return
            End If

            Dim dispIdx = Session.TopDisplayRow + _viewportRow
            If dispIdx < 0 OrElse dispIdx >= rows.Count Then Return
            Dim row = rows(dispIdx)

            If key = Key.Backspace Then
                Dim cur = GetPendingPrefix(row)
                If _prefixCursor > 0 Then _prefixCursor -= 1
                If _prefixCursor < cur.Length Then
                    SetPendingPrefix(row, cur.Remove(_prefixCursor, 1))
                End If
                Return
            ElseIf key = Key.DeleteChar OrElse key = Key.Delete Then
                SetPendingPrefix(row, String.Empty)
                _prefixCursor = 0
                Return
            End If

            Dim ch = ExtractPrintableChar(key)
            If ch <> ControlChars.NullChar Then
                Dim cur = GetPendingPrefix(row)
                If cur.Length < _prefixCursor Then cur = cur.PadRight(_prefixCursor, " "c)
                If _prefixCursor < cur.Length Then
                    cur = cur.Substring(0, _prefixCursor) & ch & cur.Substring(_prefixCursor + 1)
                Else
                    cur &= ch
                End If
                If cur.Length > PrefixWidth Then cur = cur.Substring(0, PrefixWidth)
                SetPendingPrefix(row, cur)
                If _prefixCursor < PrefixWidth - 1 Then _prefixCursor += 1
            End If
        End Sub

        Private Sub HandleDataAreaKey(key As Key, rows As List(Of DisplayRow), bodyH As Integer, dataW As Integer)
            If key = Key.CursorUp Then
                If _viewportRow > 0 Then
                    _viewportRow -= 1
                ElseIf Session.TopDisplayRow > 0 Then
                    Session.TopDisplayRow -= 1
                Else
                    _focusZone = FocusZone.CommandLine
                End If
                Return
            ElseIf key = Key.CursorDown Then
                If _viewportRow + 1 < bodyH AndAlso Session.TopDisplayRow + _viewportRow + 1 < rows.Count Then
                    _viewportRow += 1
                ElseIf Session.TopDisplayRow + bodyH < rows.Count Then
                    Session.TopDisplayRow += 1
                End If
                Return
            ElseIf key = Key.CursorLeft Then
                If _dataViewportCol > 0 Then
                    _dataViewportCol -= 1
                ElseIf Session.LeftColumn > 1 Then
                    Session.LeftColumn -= 1
                Else
                    _focusZone = FocusZone.PrefixArea
                    _prefixCursor = PrefixWidth - 1
                End If
                Return
            ElseIf key = Key.CursorRight Then
                If _dataViewportCol + 1 < dataW Then
                    _dataViewportCol += 1
                Else
                    Session.LeftColumn += 1
                End If
                Return
            ElseIf key = Key.End Then
                Dim dispIdxEnd = Session.TopDisplayRow + _viewportRow
                If dispIdxEnd >= 0 AndAlso dispIdxEnd < rows.Count Then
                    Dim len = rows(dispIdxEnd).DataText.Length
                    _dataViewportCol = Math.Max(0, Math.Min(dataW - 1, len - (Session.LeftColumn - 1)))
                End If
                Return
            End If

            Dim dispIdx = Session.TopDisplayRow + _viewportRow
            If dispIdx < 0 OrElse dispIdx >= rows.Count Then Return
            Dim row = rows(dispIdx)
            Dim absCol1 = Session.LeftColumn + _dataViewportCol

            If row.Kind = DisplayRowKind.DataLine AndAlso row.LineIndex >= 0 Then
                If key = Key.Backspace Then
                    If absCol1 > 1 Then
                        Session.DeleteCharAt(row.LineIndex, absCol1 - 1)
                        If _dataViewportCol > 0 Then _dataViewportCol -= 1 Else Session.LeftColumn = Math.Max(1, Session.LeftColumn - 1)
                    End If
                    Return
                ElseIf key = Key.DeleteChar OrElse key = Key.Delete Then
                    Session.DeleteCharAt(row.LineIndex, absCol1)
                    Return
                End If

                Dim ch = ExtractPrintableChar(key)
                If ch <> ControlChars.NullChar Then
                    Session.EditCharAt(row.LineIndex, absCol1, ch, _insertMode)
                    If _dataViewportCol + 1 < dataW Then
                        _dataViewportCol += 1
                    Else
                        Session.LeftColumn += 1
                    End If
                End If
            ElseIf (row.Kind = DisplayRowKind.HexUpperLine OrElse row.Kind = DisplayRowKind.HexLowerLine) AndAlso row.LineIndex >= 0 Then
                Dim ch = ExtractPrintableChar(key)
                If ch <> ControlChars.NullChar Then
                    If Session.EditHexNibble(row.LineIndex, absCol1, isUpperNibble:=(row.Kind = DisplayRowKind.HexUpperLine), hexChar:=ch) Then
                        If _dataViewportCol + 1 < dataW Then _dataViewportCol += 1
                    End If
                End If
            ElseIf row.Kind = DisplayRowKind.MaskLine Then
                Dim ch = ExtractPrintableChar(key)
                If ch <> ControlChars.NullChar Then
                    Dim idx = absCol1 - 1
                    Dim m = Session.Profile.MaskText
                    If idx > m.Length Then m = m.PadRight(idx, " "c)
                    If idx < m.Length Then
                        m = m.Substring(0, idx) & ch & m.Substring(idx + 1)
                    Else
                        m &= ch
                    End If
                    Session.Profile.MaskText = m
                    If _dataViewportCol + 1 < dataW Then _dataViewportCol += 1
                End If
            End If
        End Sub

        Private Function GetPendingPrefix(row As DisplayRow) As String
            If row.Kind = DisplayRowKind.DataLine AndAlso row.LineIndex >= 0 Then
                Return Session.Lines(row.LineIndex).PendingLineCommand
            ElseIf row.Kind = DisplayRowKind.ExcludedPlaceholder Then
                Dim v As String = String.Empty
                _excludedPending.TryGetValue(row.ExcludedStartIndex, v)
                Return If(v, String.Empty)
            ElseIf row.Kind = DisplayRowKind.TopOfData Then
                Return _topOfDataPending
            End If
            Return String.Empty
        End Function

        Private Sub SetPendingPrefix(row As DisplayRow, value As String)
            If row.Kind = DisplayRowKind.DataLine AndAlso row.LineIndex >= 0 Then
                Session.Lines(row.LineIndex).PendingLineCommand = value
            ElseIf row.Kind = DisplayRowKind.ExcludedPlaceholder Then
                If String.IsNullOrEmpty(value) Then
                    _excludedPending.Remove(row.ExcludedStartIndex)
                Else
                    _excludedPending(row.ExcludedStartIndex) = value
                End If
            ElseIf row.Kind = DisplayRowKind.TopOfData Then
                _topOfDataPending = value
            End If
        End Sub

        Private Sub UpdateSessionCursorFromViewport(rows As List(Of DisplayRow))
            Dim dispIdx = Session.TopDisplayRow + _viewportRow
            If dispIdx >= 0 AndAlso dispIdx < rows.Count AndAlso rows(dispIdx).LineIndex >= 0 Then
                Session.CursorLineIndex = rows(dispIdx).LineIndex
                Session.CursorColumn = Session.LeftColumn + _dataViewportCol
            End If
        End Sub

        Private Sub SyncCursorToSession(dataW As Integer)
            Dim rows = Session.BuildDisplayRows(dataW)
            Dim targetRow = -1
            For r = 0 To rows.Count - 1
                If rows(r).Kind = DisplayRowKind.DataLine AndAlso rows(r).LineIndex = Session.CursorLineIndex Then
                    targetRow = r
                    Exit For
                End If
            Next

            If targetRow >= 0 Then
                Dim bodyH = DataViewportHeight
                If targetRow < Session.TopDisplayRow Then
                    Session.TopDisplayRow = targetRow
                ElseIf targetRow >= Session.TopDisplayRow + bodyH Then
                    Session.TopDisplayRow = Math.Max(0, targetRow - bodyH + 1)
                End If
                _viewportRow = targetRow - Session.TopDisplayRow
                _dataViewportCol = Math.Max(0, Math.Min(Math.Max(0, dataW - 1), Session.CursorColumn - Session.LeftColumn))
            End If
            SetNeedsDraw()
        End Sub

        Private Function ExtractPrintableChar(key As Key) As Char
            If key.IsCtrl OrElse key.IsAlt Then Return ControlChars.NullChar
            Dim rune = key.AsRune
            If rune.Value >= 32 AndAlso rune.Value <= &HFFFF Then
                Dim ch = ChrW(rune.Value)
                If Not Char.IsControl(ch) Then Return ch
            End If
            Return ControlChars.NullChar
        End Function
    End Class
End Namespace
