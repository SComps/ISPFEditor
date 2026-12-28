Imports System.IO
Imports System.IO.Enumeration
Imports ISPFEditor.Core.Models
Imports Terminal.Gui.Drawing
Imports Terminal.Gui.Input
Imports Terminal.Gui.ViewBase

Namespace UI
    ''' <summary>
    ''' ISPF Option 3.4 (DSLIST) style directory and file browser.
    ''' Supports wildcard filtering (Filter ===> / FILTER / F / RESET), Windows drive-level navigation,
    ''' and line commands: E / S (Edit or enter dir/drive), V (View), B (Browse), D (Delete).
    ''' </summary>
    Public Class DirectoryBrowserView
        Inherits View

        Private Enum BrowserFocusZone
            FileList
            CommandLine
            FilterField
        End Enum

        Private Const DrivesSentinel As String = "::DRIVES::"

        Private Class DirEntry
            Public Property Name As String
            Public Property DisplayName As String
            Public Property FullPath As String
            Public Property IsDirectory As Boolean
            Public Property IsDriveEntry As Boolean
            Public Property TypeLabel As String = String.Empty
            Public Property SizeBytes As Long
            Public Property LastModified As DateTime?
            Public Property ExtraInfo As String = String.Empty
            Public Property PendingCmd As String = String.Empty
        End Class

        Public Property CurrentDirectory As String
        Public Property FilterPattern As String = "*"

        Private ReadOnly _entries As New List(Of DirEntry)()
        Private _isDriveListMode As Boolean = False
        Private _topIndex As Integer = 0
        Private _selectedRow As Integer = 0
        Private _focusZone As BrowserFocusZone = BrowserFocusZone.FileList
        Private _commandBuffer As String = String.Empty
        Private _commandCursor As Integer = 0
        Private _filterBuffer As String = "*"
        Private _filterCursor As Integer = 1
        Private _statusMsg As String = "Line cmds: E/S=Edit  V=View  B=Browse  D=Delete"

        Public Property OnOpenFile As Action(Of String, EditMode)
        Public Property OnExit As Action

        Public Sub New(initialDirectory As String)
            CanFocus = True
            X = 0
            Y = 0
            Width = [Dim].Fill()
            Height = [Dim].Fill()
            AddHandler ViewportChanged, AddressOf OnViewportResized
            LoadDirectory(If(String.IsNullOrWhiteSpace(initialDirectory), Environment.CurrentDirectory, initialDirectory))
        End Sub

        Private Sub OnViewportResized(sender As Object, e As DrawEventArgs)
            Dim bodyH = Math.Max(1, Viewport.Height - 4)
            _selectedRow = Math.Max(0, Math.Min(_selectedRow, bodyH - 1))
            If _entries.Count > 0 Then
                _topIndex = Math.Max(0, Math.Min(_topIndex, Math.Max(0, _entries.Count - 1)))
            Else
                _topIndex = 0
            End If
            SetNeedsDraw()
        End Sub

        Public Sub SetStatusMessage(message As String)
            _statusMsg = If(message, String.Empty)
            SetNeedsDraw()
        End Sub

        Public Sub RefreshDirectory()
            If _isDriveListMode Then
                LoadDriveList()
                Return
            End If
            If String.IsNullOrWhiteSpace(CurrentDirectory) Then Return

            Dim prevSelectedName As String = String.Empty
            Dim prevIdx = _topIndex + _selectedRow
            If prevIdx >= 0 AndAlso prevIdx < _entries.Count Then
                prevSelectedName = _entries(prevIdx).Name
            End If
            Dim prevTop = _topIndex

            LoadDirectory(CurrentDirectory)

            ' Restore scroll/selection to the previously highlighted entry if still present
            If Not String.IsNullOrEmpty(prevSelectedName) Then
                Dim foundIdx = _entries.FindIndex(Function(e) String.Equals(e.Name, prevSelectedName, StringComparison.OrdinalIgnoreCase))
                If foundIdx >= 0 Then
                    Dim bodyH = Math.Max(1, Viewport.Height - 4)
                    _topIndex = Math.Max(0, Math.Min(prevTop, Math.Max(0, _entries.Count - 1)))
                    If foundIdx < _topIndex OrElse foundIdx >= _topIndex + bodyH Then
                        _topIndex = Math.Max(0, foundIdx - bodyH \ 2)
                    End If
                    _selectedRow = foundIdx - _topIndex
                End If
            End If
            SetNeedsDraw()
        End Sub

        Public Sub LoadDriveList()
            Try
                _isDriveListMode = True
                CurrentDirectory = "Computer (Drives)"
                _entries.Clear()

                For Each drv In DriveInfo.GetDrives().OrderBy(Function(d) d.Name, StringComparer.OrdinalIgnoreCase)
                    Dim label As String = String.Empty
                    Dim extra As String = String.Empty
                    Dim typeText As String = drv.DriveType.ToString()
                    Try
                        If drv.IsReady Then
                            label = drv.VolumeLabel
                            Dim freeGb = drv.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0)
                            Dim totalGb = drv.TotalSize / (1024.0 * 1024.0 * 1024.0)
                            extra = $"{freeGb:0.0}G / {totalGb:0.0}G free"
                        Else
                            extra = "Not Ready"
                        End If
                    Catch
                        extra = "Unavailable"
                    End Try

                    Dim disp = If(String.IsNullOrWhiteSpace(label), $"[{drv.Name}]", $"[{drv.Name}] {label}")
                    _entries.Add(New DirEntry() With {
                        .Name = drv.Name,
                        .DisplayName = disp,
                        .FullPath = drv.RootDirectory.FullName,
                        .IsDirectory = True,
                        .IsDriveEntry = True,
                        .TypeLabel = typeText,
                        .ExtraInfo = extra
                    })
                Next

                _topIndex = 0
                _selectedRow = 0
                _statusMsg = $"{_entries.Count} drive(s) | Select a drive with Enter or E/S"
                SetNeedsDraw()
            Catch ex As Exception
                _statusMsg = $"Error listing drives: {ex.Message}"
                SetNeedsDraw()
            End Try
        End Sub

        Public Sub LoadDirectory(dirPath As String)
            If String.Equals(dirPath, DrivesSentinel, StringComparison.Ordinal) Then
                LoadDriveList()
                Return
            End If

            Try
                Dim full = Path.GetFullPath(dirPath)
                If Not Directory.Exists(full) Then
                    _statusMsg = $"Directory not found: {full}"
                    SetNeedsDraw()
                    Return
                End If

                _isDriveListMode = False
                CurrentDirectory = full
                _entries.Clear()

                Dim parent = Directory.GetParent(full)
                If parent IsNot Nothing Then
                    _entries.Add(New DirEntry() With {
                        .Name = "..",
                        .DisplayName = "[..]",
                        .FullPath = parent.FullName,
                        .IsDirectory = True,
                        .TypeLabel = "<UP>",
                        .LastModified = parent.LastWriteTime
                    })
                ElseIf OperatingSystem.IsWindows() Then
                    ' At Windows drive root (e.g. C:\ or E:\) -> allow going up to Drive List
                    _entries.Add(New DirEntry() With {
                        .Name = "..",
                        .DisplayName = "[..]",
                        .FullPath = DrivesSentinel,
                        .IsDirectory = True,
                        .TypeLabel = "<DRIVES>",
                        .ExtraInfo = "All Drives"
                    })
                End If

                Dim dirCount As Integer = 0
                For Each d In Directory.GetDirectories(full).OrderBy(Function(x) x, StringComparer.OrdinalIgnoreCase)
                    Try
                        Dim info As New DirectoryInfo(d)
                        _entries.Add(New DirEntry() With {
                            .Name = info.Name,
                            .DisplayName = $"[{info.Name}]",
                            .FullPath = info.FullName,
                            .IsDirectory = True,
                            .TypeLabel = "<DIR>",
                            .LastModified = info.LastWriteTime
                        })
                        dirCount += 1
                    Catch
                        ' Skip inaccessible directories
                    End Try
                Next

                Dim totalFiles As Integer = 0
                Dim matchedFiles As Integer = 0
                Dim activeFilter = NormalizeFilter(FilterPattern)

                For Each f In Directory.GetFiles(full).OrderBy(Function(x) x, StringComparer.OrdinalIgnoreCase)
                    Try
                        Dim info As New FileInfo(f)
                        totalFiles += 1
                        If MatchesFilter(info.Name, activeFilter) Then
                            _entries.Add(New DirEntry() With {
                                .Name = info.Name,
                                .DisplayName = info.Name,
                                .FullPath = info.FullName,
                                .IsDirectory = False,
                                .SizeBytes = info.Length,
                                .LastModified = info.LastWriteTime
                            })
                            matchedFiles += 1
                        End If
                    Catch
                        ' Skip inaccessible files
                    End Try
                Next

                _topIndex = 0
                _selectedRow = 0
                If activeFilter <> "*" Then
                    _statusMsg = $"{dirCount} dir(s), {matchedFiles}/{totalFiles} file(s) [Filter: {activeFilter}]"
                Else
                    _statusMsg = $"{dirCount} dir(s), {totalFiles} file(s) | E/S=Edit V=View B=Browse D=Delete"
                End If
                SetNeedsDraw()
            Catch ex As Exception
                _statusMsg = $"Error: {ex.Message}"
                SetNeedsDraw()
            End Try
        End Sub

        Public Shared Function NormalizeFilter(pattern As String) As String
            Dim p = If(pattern, String.Empty).Trim()
            If String.IsNullOrEmpty(p) OrElse p.Equals("OFF", StringComparison.OrdinalIgnoreCase) OrElse p = "*.*" Then
                Return "*"
            End If
            Return p
        End Function

        Public Shared Function MatchesFilter(fileName As String, pattern As String) As Boolean
            Dim norm = NormalizeFilter(pattern)
            If norm = "*" Then Return True

            ' Support multiple semicolon- or comma-separated wildcards (e.g. "*.cob;*.jcl")
            Dim parts = norm.Split({";"c, ","c}, StringSplitOptions.RemoveEmptyEntries)
            For Each rawPart In parts
                Dim expr = rawPart.Trim()
                If String.IsNullOrEmpty(expr) Then Continue For
                ' If user typed a plain substring without wildcards, treat as *substr*
                If Not expr.Contains("*"c) AndAlso Not expr.Contains("?"c) Then
                    expr = "*" & expr & "*"
                End If
                If FileSystemName.MatchesSimpleExpression(expr, fileName, ignoreCase:=True) Then
                    Return True
                End If
            Next
            Return False
        End Function

        Protected Overrides Function OnDrawingContent(context As DrawContext) As Boolean
            Dim w = Viewport.Width
            Dim h = Viewport.Height
            If w <= 0 OrElse h <= 0 Then Return True

            ' Row 0: Header
            Move(0, 0)
            SetAttribute(IspfTheme.TitleModeAttr)
            Dim hdrPrefix = If(w >= 7, "DSLIST ", "DSLIST".Substring(0, w))
            AddStr(hdrPrefix)
            If w > hdrPrefix.Length Then
                SetAttribute(IspfTheme.HeaderAttr)
                Dim filtTag = If(NormalizeFilter(FilterPattern) <> "*", $" [Filter: {FilterPattern}]", String.Empty)
                AddStr(Fit($"3.4 - {CurrentDirectory}{filtTag}", w - hdrPrefix.Length))
            End If

            If h < 2 Then Return True

            ' Row 1: Command ===> ... Filter ===> ...
            DrawCommandAndFilterLine(w)

            If h < 3 Then Return True

            ' Dynamic column widths based on current terminal width
            Dim dataAvail = Math.Max(0, w - 7)
            Dim showDate = (dataAvail >= 40)
            Dim showSize = (dataAvail >= 24)
            Dim dateW = If(showDate, 18, 0)
            Dim sizeW = If(showSize, 12, 0)
            Dim sepW = If(showSize, 1, 0) + If(showDate, 1, 0)
            Dim nameW = Math.Max(8, dataAvail - sizeW - dateW - sepW)

            ' Row 2: Column headers
            Move(0, 2)
            SetAttribute(IspfTheme.SpecialLineAttr)
            Dim col3Title = If(_isDriveListMode, "Space / Status", "Modified")
            Dim colHdr = "Cmd    " & Fit(If(_isDriveListMode, "Drive", "Name"), nameW) &
                         If(showSize, " " & Fit("Type/Size", sizeW), String.Empty) &
                         If(showDate, " " & Fit(col3Title, dateW), String.Empty)
            AddStr(Fit(colHdr, w))

            If h < 4 Then Return True

            ' Rows 3..h-2: Entries
            Dim bodyH = Math.Max(0, h - 4)
            For vRow = 0 To bodyH - 1
                Dim y = 3 + vRow
                Dim idx = _topIndex + vRow
                Move(0, y)
                If idx < _entries.Count Then
                    Dim e = _entries(idx)
                    Dim isSel = (_focusZone = BrowserFocusZone.FileList AndAlso vRow = _selectedRow)
                    Dim cmdText = Fit(e.PendingCmd, Math.Min(6, w))
                    SetAttribute(If(isSel, IspfTheme.CursorAttr, If(Not String.IsNullOrEmpty(e.PendingCmd), IspfTheme.PrefixPendingAttr, IspfTheme.PrefixAttr)))
                    AddStr(cmdText)

                    If w > 6 Then
                        SetAttribute(IspfTheme.PrefixAttr)
                        AddStr(" ")
                    End If

                    If dataAvail > 0 Then
                        Dim nameStr = Fit(If(String.IsNullOrEmpty(e.DisplayName), e.Name, e.DisplayName), nameW)
                        Dim sizeVal = If(e.IsDirectory, If(String.IsNullOrEmpty(e.TypeLabel), "<DIR>", e.TypeLabel), e.SizeBytes.ToString("N0"))
                        Dim sizeStr = If(showSize, " " & Fit(sizeVal, sizeW), String.Empty)
                        Dim col3Val = If(Not String.IsNullOrEmpty(e.ExtraInfo), e.ExtraInfo,
                                      If(e.LastModified.HasValue, e.LastModified.Value.ToString("yyyy-MM-dd HH:mm"), String.Empty))
                        Dim dateStr = If(showDate, " " & Fit(col3Val, dateW), String.Empty)
                        Dim lineStr = Fit(nameStr & sizeStr & dateStr, dataAvail)
                        SetAttribute(If(e.IsDirectory, IspfTheme.HeaderAttr, IspfTheme.DataAttr))
                        AddStr(lineStr)
                    End If
                Else
                    SetAttribute(IspfTheme.DataAttr)
                    AddStr(New String(" "c, w))
                End If
            Next

            ' Bottom bar
            Move(0, h - 1)
            SetAttribute(IspfTheme.PfBarAttr)
            AddStr(Fit($"F3=Exit  F7=Up  F8=Down  Tab=Cmd/Filter  | {_statusMsg}", w))
            Return True
        End Function

        Private Sub DrawCommandAndFilterLine(w As Integer)
            Dim compact = (w < 46)
            Dim cmdPrompt = If(compact, "Cmd=> ", "Command ===> ")
            Dim fltPrompt = If(compact, " Flt=> ", " Filter ===> ")
            Dim fltFieldW = If(w >= 72, 16, If(w >= 46, 10, 0))
            Dim showFilter = (fltFieldW > 0 AndAlso w >= cmdPrompt.Length + fltPrompt.Length + fltFieldW + 6)
            Dim cmdFieldW = If(showFilter,
                               Math.Max(1, w - cmdPrompt.Length - fltPrompt.Length - fltFieldW),
                               Math.Max(1, w - cmdPrompt.Length))

            Move(0, 1)
            SetAttribute(IspfTheme.PromptAttr)
            AddStr(Fit(cmdPrompt, Math.Min(w, cmdPrompt.Length)))

            Dim viewStart = If(_commandCursor >= cmdFieldW, _commandCursor - cmdFieldW + 1, 0)
            Dim visCmd = If(viewStart < _commandBuffer.Length, _commandBuffer.Substring(viewStart), String.Empty)
            Dim cmdDisp = Fit(visCmd, cmdFieldW)
            Dim relCur = _commandCursor - viewStart
            For i = 0 To cmdFieldW - 1
                Dim isCur = (_focusZone = BrowserFocusZone.CommandLine AndAlso i = relCur)
                SetAttribute(If(isCur, IspfTheme.CursorAttr, IspfTheme.InputAttr))
                AddStr(cmdDisp(i).ToString())
            Next

            If showFilter Then
                SetAttribute(IspfTheme.PromptAttr)
                AddStr(fltPrompt)

                Dim fltStart = If(_filterCursor >= fltFieldW, _filterCursor - fltFieldW + 1, 0)
                Dim visFlt = If(fltStart < _filterBuffer.Length, _filterBuffer.Substring(fltStart), String.Empty)
                Dim fltDisp = Fit(visFlt, fltFieldW)
                Dim relFltCur = _filterCursor - fltStart
                For i = 0 To fltFieldW - 1
                    Dim isCur = (_focusZone = BrowserFocusZone.FilterField AndAlso i = relFltCur)
                    SetAttribute(If(isCur, IspfTheme.CursorAttr, IspfTheme.InputAttr))
                    AddStr(fltDisp(i).ToString())
                Next
            End If
        End Sub

        Protected Overrides Function OnKeyDown(key As Key) As Boolean
            Dim bodyH = Math.Max(1, Viewport.Height - 4)

            If key = Key.F3 OrElse key = Key.Esc Then
                OnExit?.Invoke()
                Return True
            ElseIf key = Key.F7 OrElse key = Key.PageUp Then
                _topIndex = Math.Max(0, _topIndex - bodyH)
                SetNeedsDraw()
                Return True
            ElseIf key = Key.F8 OrElse key = Key.PageDown Then
                _topIndex = Math.Min(Math.Max(0, _entries.Count - 1), _topIndex + bodyH)
                SetNeedsDraw()
                Return True
            ElseIf key = Key.Home Then
                _focusZone = BrowserFocusZone.CommandLine
                _commandCursor = _commandBuffer.Length
                SetNeedsDraw()
                Return True
            ElseIf key = Key.Tab Then
                CycleFocus(forward:=Not key.IsShift)
                SetNeedsDraw()
                Return True
            ElseIf key = Key.Enter Then
                ExecuteBrowserCommands()
                Return True
            End If

            Select Case _focusZone
                Case BrowserFocusZone.CommandLine
                    HandleTextFieldKey(key, _commandBuffer, _commandCursor)
                Case BrowserFocusZone.FilterField
                    HandleTextFieldKey(key, _filterBuffer, _filterCursor)
                Case BrowserFocusZone.FileList
                    HandleFileListKey(key, bodyH)
            End Select

            SetNeedsDraw()
            Return True
        End Function

        Private Sub CycleFocus(forward As Boolean)
            If forward Then
                Select Case _focusZone
                    Case BrowserFocusZone.FileList : _focusZone = BrowserFocusZone.CommandLine
                    Case BrowserFocusZone.CommandLine : _focusZone = BrowserFocusZone.FilterField
                    Case BrowserFocusZone.FilterField : _focusZone = BrowserFocusZone.FileList
                End Select
            Else
                Select Case _focusZone
                    Case BrowserFocusZone.FileList : _focusZone = BrowserFocusZone.FilterField
                    Case BrowserFocusZone.FilterField : _focusZone = BrowserFocusZone.CommandLine
                    Case BrowserFocusZone.CommandLine : _focusZone = BrowserFocusZone.FileList
                End Select
            End If
        End Sub

        Private Sub HandleTextFieldKey(key As Key, ByRef buffer As String, ByRef cursor As Integer)
            If key = Key.CursorDown Then
                _focusZone = BrowserFocusZone.FileList
            ElseIf key = Key.Backspace AndAlso cursor > 0 Then
                buffer = buffer.Remove(cursor - 1, 1)
                cursor -= 1
            ElseIf key = Key.DeleteChar OrElse key = Key.Delete Then
                If cursor < buffer.Length Then buffer = buffer.Remove(cursor, 1)
            ElseIf key = Key.CursorLeft Then
                cursor = Math.Max(0, cursor - 1)
            ElseIf key = Key.CursorRight Then
                cursor = Math.Min(buffer.Length, cursor + 1)
            ElseIf key = Key.End Then
                cursor = buffer.Length
            Else
                Dim ch = ExtractPrintable(key)
                If ch <> ControlChars.NullChar Then
                    buffer = buffer.Insert(cursor, ch.ToString())
                    cursor += 1
                End If
            End If
        End Sub

        Private Sub HandleFileListKey(key As Key, bodyH As Integer)
            If key = Key.CursorUp Then
                If _selectedRow > 0 Then
                    _selectedRow -= 1
                ElseIf _topIndex > 0 Then
                    _topIndex -= 1
                Else
                    _focusZone = BrowserFocusZone.CommandLine
                End If
            ElseIf key = Key.CursorDown Then
                If _selectedRow + 1 < bodyH AndAlso _topIndex + _selectedRow + 1 < _entries.Count Then
                    _selectedRow += 1
                ElseIf _topIndex + bodyH < _entries.Count Then
                    _topIndex += 1
                End If
            ElseIf key = Key.Backspace Then
                Dim idx = _topIndex + _selectedRow
                If idx >= 0 AndAlso idx < _entries.Count AndAlso _entries(idx).PendingCmd.Length > 0 Then
                    _entries(idx).PendingCmd = _entries(idx).PendingCmd.Substring(0, _entries(idx).PendingCmd.Length - 1)
                End If
            ElseIf key = Key.DeleteChar OrElse key = Key.Delete Then
                Dim idx = _topIndex + _selectedRow
                If idx >= 0 AndAlso idx < _entries.Count Then
                    _entries(idx).PendingCmd = String.Empty
                End If
            Else
                Dim ch = ExtractPrintable(key)
                Dim idx = _topIndex + _selectedRow
                If ch <> ControlChars.NullChar AndAlso idx >= 0 AndAlso idx < _entries.Count AndAlso _entries(idx).PendingCmd.Length < 6 Then
                    _entries(idx).PendingCmd &= Char.ToUpperInvariant(ch)
                End If
            End If
        End Sub

        Private Sub ApplyFilter(newPattern As String)
            FilterPattern = NormalizeFilter(newPattern)
            _filterBuffer = FilterPattern
            _filterCursor = _filterBuffer.Length
            If Not _isDriveListMode Then
                LoadDirectory(CurrentDirectory)
            End If
        End Sub

        Private Sub ExecuteBrowserCommands()
            ' 1. If the Filter field changed or is focused, apply filter first
            Dim newFilter = NormalizeFilter(_filterBuffer)
            If _focusZone = BrowserFocusZone.FilterField OrElse Not String.Equals(newFilter, FilterPattern, StringComparison.OrdinalIgnoreCase) Then
                ApplyFilter(newFilter)
                If _focusZone = BrowserFocusZone.FilterField Then
                    _focusZone = BrowserFocusZone.FileList
                    Return
                End If
            End If

            ' 2. Check command line
            Dim cmd = _commandBuffer.Trim()
            If Not String.IsNullOrEmpty(cmd) Then
                _commandBuffer = String.Empty
                _commandCursor = 0
                Dim parts = cmd.Split(" "c, 2, StringSplitOptions.RemoveEmptyEntries)
                Dim verb = parts(0).ToUpperInvariant()
                Dim arg = If(parts.Length > 1, parts(1).Trim(), String.Empty)

                ' Direct drive switch on Windows (e.g. "C:" or "D:\")
                If OperatingSystem.IsWindows() AndAlso parts.Length = 1 AndAlso
                   ((cmd.Length = 2 AndAlso Char.IsLetter(cmd(0)) AndAlso cmd(1) = ":"c) OrElse
                    (cmd.Length = 3 AndAlso Char.IsLetter(cmd(0)) AndAlso cmd(1) = ":"c AndAlso (cmd(2) = "\"c OrElse cmd(2) = "/"c))) Then
                    LoadDirectory(cmd(0) & ":\")
                    Return
                End If

                ' Direct bare wildcard pattern typed on command line (e.g. "*.cob"); paths with slashes/wildcards are handled by TryNavigateDirectPath
                If parts.Length = 1 AndAlso (cmd.Contains("*"c) OrElse cmd.Contains("?"c)) AndAlso Not cmd.Contains("\"c) AndAlso Not cmd.Contains("/"c) Then
                    ApplyFilter(cmd)
                    Return
                End If

                Select Case verb
                    Case "END", "CANCEL", "CAN", "EXIT"
                        OnExit?.Invoke()
                        Return
                    Case "DRIVES", "DRIVE"
                        If OperatingSystem.IsWindows() Then
                            LoadDriveList()
                        Else
                            LoadDirectory("/")
                        End If
                        Return
                    Case "FILTER", "F", "FLT"
                        ApplyFilter(If(String.IsNullOrEmpty(arg), "*", arg))
                        Return
                    Case "RESET", "RES"
                        ApplyFilter("*")
                        Return
                    Case "REFRESH", "REF"
                        RefreshDirectory()
                        Return
                    Case "CD"
                        If Not String.IsNullOrEmpty(arg) Then
                            If arg = ".." AndAlso Not _isDriveListMode AndAlso OperatingSystem.IsWindows() AndAlso Directory.GetParent(CurrentDirectory) Is Nothing Then
                                LoadDriveList()
                            ElseIf Path.IsPathRooted(arg) OrElse _isDriveListMode Then
                                LoadDirectory(arg)
                            Else
                                LoadDirectory(Path.Combine(CurrentDirectory, arg))
                            End If
                        End If
                        Return
                    Case "S", "E", "EDIT"
                        If Not String.IsNullOrEmpty(arg) AndAlso Not _isDriveListMode Then
                            OnOpenFile?.Invoke(Path.Combine(CurrentDirectory, arg), EditMode.Edit)
                        End If
                        Return
                    Case "V", "VIEW"
                        If Not String.IsNullOrEmpty(arg) AndAlso Not _isDriveListMode Then
                            OnOpenFile?.Invoke(Path.Combine(CurrentDirectory, arg), EditMode.View)
                        End If
                        Return
                    Case "B", "BROWSE"
                        If Not String.IsNullOrEmpty(arg) AndAlso Not _isDriveListMode Then
                            OnOpenFile?.Invoke(Path.Combine(CurrentDirectory, arg), EditMode.Browse)
                        End If
                        Return
                End Select

                ' Direct path entry on Command ===> (absolute, relative, ~, .., or path\wildcard like E:\forks\*.vb)
                If TryNavigateDirectPath(cmd) Then
                    Return
                End If
                _statusMsg = $"Unknown command or path not found: {cmd}"
                SetNeedsDraw()
                Return
            End If

            ' 3. Execute pending line commands
            Dim hadLineCmd = False
            For Each e In _entries.ToList()
                Dim c = e.PendingCmd.Trim().ToUpperInvariant()
                If String.IsNullOrEmpty(c) Then Continue For
                hadLineCmd = True
                e.PendingCmd = String.Empty

                Select Case c
                    Case "E", "S"
                        If e.IsDirectory Then
                            LoadDirectory(e.FullPath)
                            Return
                        Else
                            OnOpenFile?.Invoke(e.FullPath, EditMode.Edit)
                            Return
                        End If
                    Case "V"
                        If Not e.IsDirectory Then
                            OnOpenFile?.Invoke(e.FullPath, EditMode.View)
                            Return
                        End If
                    Case "B"
                        If Not e.IsDirectory Then
                            OnOpenFile?.Invoke(e.FullPath, EditMode.Browse)
                            Return
                        End If
                    Case "D"
                        If Not e.IsDirectory Then
                            Try
                                File.Delete(e.FullPath)
                                _statusMsg = $"Deleted {e.Name}"
                                LoadDirectory(CurrentDirectory)
                                Return
                            Catch ex As Exception
                                _statusMsg = $"Delete failed: {ex.Message}"
                            End Try
                        End If
                End Select
            Next

            ' 4. If Enter was pressed on a selected row with no typed command, open it directly
            If Not hadLineCmd AndAlso _focusZone = BrowserFocusZone.FileList Then
                Dim idx = _topIndex + _selectedRow
                If idx >= 0 AndAlso idx < _entries.Count Then
                    Dim sel = _entries(idx)
                    If sel.IsDirectory Then
                        LoadDirectory(sel.FullPath)
                    Else
                        OnOpenFile?.Invoke(sel.FullPath, EditMode.Edit)
                    End If
                End If
            End If
            SetNeedsDraw()
        End Sub

        Private Function TryNavigateDirectPath(rawInput As String) As Boolean
            Dim p = rawInput.Trim()
            If p.Length >= 2 AndAlso ((p.StartsWith("""") AndAlso p.EndsWith("""")) OrElse (p.StartsWith("'") AndAlso p.EndsWith("'"))) Then
                p = p.Substring(1, p.Length - 2)
            End If
            If String.IsNullOrEmpty(p) Then Return False

            ' Expand ~ to user home directory
            If p = "~" OrElse p.StartsWith("~/") OrElse p.StartsWith("~\") Then
                Dim home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                p = If(p.Length = 1, home, Path.Combine(home, p.Substring(2)))
            End If

            ' Handle ".." directly from a Windows drive root -> Drive List
            If p = ".." AndAlso Not _isDriveListMode AndAlso OperatingSystem.IsWindows() AndAlso Directory.GetParent(CurrentDirectory) Is Nothing Then
                LoadDriveList()
                Return True
            End If

            ' Support path + wildcard filter in one shot (e.g. "E:\forks\*.vb" or "/var/log/*.log")
            If p.Contains("*"c) OrElse p.Contains("?"c) Then
                Dim dirPart = Path.GetDirectoryName(p)
                Dim filePattern = Path.GetFileName(p)
                If Not String.IsNullOrEmpty(dirPart) Then
                    Dim resolvedDir = If(Path.IsPathRooted(dirPart) OrElse _isDriveListMode, dirPart, Path.Combine(CurrentDirectory, dirPart))
                    If Directory.Exists(resolvedDir) Then
                        FilterPattern = NormalizeFilter(filePattern)
                        _filterBuffer = FilterPattern
                        _filterCursor = _filterBuffer.Length
                        LoadDirectory(resolvedDir)
                        Return True
                    End If
                End If
                Return False
            End If

            ' Resolve absolute or relative path
            Dim candidate = If(Path.IsPathRooted(p) OrElse _isDriveListMode, p, Path.Combine(CurrentDirectory, p))
            Try
                If Directory.Exists(candidate) Then
                    LoadDirectory(candidate)
                    Return True
                ElseIf File.Exists(candidate) Then
                    OnOpenFile?.Invoke(Path.GetFullPath(candidate), EditMode.Edit)
                    Return True
                End If
            Catch
                ' Invalid path characters
            End Try

            Return False
        End Function

        Private Function Fit(s As String, width As Integer) As String
            If width <= 0 Then Return String.Empty
            Dim txt = If(s, String.Empty)
            If txt.Length > width Then Return txt.Substring(0, width)
            Return txt.PadRight(width, " "c)
        End Function

        Private Function ExtractPrintable(key As Key) As Char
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
