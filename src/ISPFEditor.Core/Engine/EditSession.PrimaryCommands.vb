Imports System.IO
Imports System.Text
Imports ISPFEditor.Core.EncodingSupport
Imports ISPFEditor.Core.Highlighting
Imports ISPFEditor.Core.Models
Imports ISPFEditor.Core.Search

Namespace Engine
    Public Partial Class EditSession
        Public Function ExecutePrimaryCommand(rawCommand As String,
                                              Optional viewportRows As Integer = 20,
                                              Optional viewportCols As Integer = 72) As CommandResult
            Dim trimmed = If(rawCommand, String.Empty).Trim()
            If String.IsNullOrEmpty(trimmed) Then
                Return CommandResult.Ok()
            End If

            RecordCommandHistory(trimmed)

            ' Support :linecmd executed on the cursor line (.ZCSR)
            If trimmed.StartsWith(":") Then
                Dim lineCmd = trimmed.Substring(1).Trim()
                If CursorLineIndex >= 0 AndAlso CursorLineIndex < Lines.Count Then
                    Lines(CursorLineIndex).PendingLineCommand = lineCmd
                    Return ProcessPendingLineCommands()
                End If
                Return CommandResult.Err("No cursor line", "Place the cursor on a data line to run a :line command.")
            End If

            Dim tokens = SearchEngine.TokenizeArguments(trimmed)
            If tokens.Count = 0 Then Return CommandResult.Ok()

            Dim verb = tokens(0).ToUpperInvariant()
            Dim args = tokens.Skip(1).ToList()

            Dim result As CommandResult
            Select Case verb
                ' --- Session & File I/O ---
                Case "SAVE"
                    result = SaveFile()

                Case "END"
                    If IsModified AndAlso Profile.AutoSave AndAlso Mode = EditMode.Edit Then
                        Dim saveRes = SaveFile()
                        If saveRes.ReturnCode >= 12 Then Return saveRes
                    End If
                    result = CommandResult.Ok("Ended", "Edit session ended.")
                    result.ShouldExit = True

                Case "CANCEL", "CAN"
                    result = CommandResult.Ok("Cancelled", "Edit session cancelled without saving.")
                    result.ShouldExit = True

                Case "CREATE", "CRE", "REPLACE", "REP"
                    result = ExecuteCreateOrReplace(args, overwrite:=(verb = "REPLACE" OrElse verb = "REP"))

                Case "COPY", "MOVE"
                    result = ExecuteCopyOrMoveFile(args, deleteSource:=(verb = "MOVE"))

                Case "EDIT", "VIEW", "BROWSE"
                    If args.Count = 0 Then
                        result = CommandResult.Err("Missing file", $"Usage: {verb} <filepath>")
                    Else
                        Dim targetMode = If(verb = "VIEW", EditMode.View, If(verb = "BROWSE", EditMode.Browse, EditMode.Edit))
                        result = CommandResult.Ok($"Opening {args(0)}")
                        result.OpenFilePath = Unquote(args(0))
                        result.OpenFileMode = targetMode
                    End If

                Case "DIR", "DSLIST", "3.4", "FILES"
                    result = CommandResult.Ok("Directory list")
                    result.OpenDirectoryBrowser = True
                    result.TargetDirectory = If(args.Count > 0, Unquote(args(0)),
                        If(Not String.IsNullOrEmpty(FilePath), Path.GetDirectoryName(Path.GetFullPath(FilePath)), Environment.CurrentDirectory))

                ' --- Navigation & Scrolling ---
                Case "TOP"
                    TopDisplayRow = 0
                    CursorLineIndex = 0
                    result = CommandResult.Ok("Top of data")

                Case "BOTTOM", "BOT"
                    TopDisplayRow = Math.Max(0, BuildDisplayRows(viewportCols).Count - viewportRows)
                    CursorLineIndex = Math.Max(0, Lines.Count - 1)
                    result = CommandResult.Ok("Bottom of data")

                Case "UP"
                    Dim delta = ComputeScrollDelta(If(args.Count > 0, args(0), ""), viewportRows)
                    TopDisplayRow = Math.Max(0, TopDisplayRow - delta)
                    result = CommandResult.Ok()

                Case "DOWN"
                    Dim delta = ComputeScrollDelta(If(args.Count > 0, args(0), ""), viewportRows)
                    Dim maxTop = Math.Max(0, BuildDisplayRows(viewportCols).Count - 1)
                    TopDisplayRow = Math.Min(maxTop, TopDisplayRow + delta)
                    result = CommandResult.Ok()

                Case "LEFT"
                    Dim delta = ComputeScrollDelta(If(args.Count > 0, args(0), ""), viewportCols)
                    LeftColumn = Math.Max(1, LeftColumn - delta)
                    result = CommandResult.Ok()

                Case "RIGHT"
                    Dim delta = ComputeScrollDelta(If(args.Count > 0, args(0), ""), viewportCols)
                    LeftColumn = Math.Min(9999, LeftColumn + delta)
                    result = CommandResult.Ok()

                Case "LOCATE", "L", "LOC"
                    result = ExecuteLocate(args, viewportCols)

                ' --- Search, Change, Exclude, Delete, Flip, Hide, Reset ---
                Case "FIND", "F"
                    result = ExecuteFind(args, viewportCols)

                Case "RFIND"
                    result = ExecuteRFind(viewportCols)

                Case "CHANGE", "C", "CHG"
                    result = ExecuteChange(args, viewportCols)

                Case "RCHANGE"
                    result = ExecuteRChange(viewportCols)

                Case "EXCLUDE", "X"
                    result = ExecuteExclude(args)

                Case "FLIP"
                    result = ExecuteFlip(args)

                Case "HIDE"
                    Profile.HideExcluded = True
                    result = CommandResult.Ok("Excluded hidden", "Excluded line placeholders are now hidden. Use RESET HIDE to restore.")

                Case "DELETE", "DEL"
                    result = ExecuteDelete(args)

                Case "RESET", "RES"
                    result = ExecuteReset(args)

                Case "SORT"
                    result = ExecuteSort(args)

                Case "UNDO"
                    result = Undo()

                Case "CUT"
                    result = ExecuteCut(args)

                Case "PASTE"
                    result = ExecutePaste(args)

                ' --- Profile & Mode Toggles ---
                Case "PROFILE", "PRO"
                    Profile.ProfileVisible = Not Profile.ProfileVisible
                    result = CommandResult.Ok(If(Profile.ProfileVisible, "Profile shown", "Profile hidden"))

                Case "COLS"
                    Profile.ColsVisible = ParseOnOffToggle(args, Profile.ColsVisible)
                    result = CommandResult.Ok(If(Profile.ColsVisible, "COLS ON", "COLS OFF"))

                Case "BOUNDS", "BNDS"
                    result = ExecuteBounds(args)

                Case "TABS"
                    Profile.TabsVisible = ParseOnOffToggle(args, Profile.TabsVisible)
                    result = CommandResult.Ok(If(Profile.TabsVisible, "TABS ON", "TABS OFF"))

                Case "MASK"
                    If args.Count > 0 Then
                        Profile.MaskText = Unquote(String.Join(" ", args))
                        Profile.MaskVisible = True
                    Else
                        Profile.MaskVisible = Not Profile.MaskVisible
                    End If
                    result = CommandResult.Ok(If(Profile.MaskVisible, "MASK ON", "MASK OFF"))

                Case "HEX"
                    Profile.HexMode = ParseOnOffToggle(args, Profile.HexMode)
                    result = CommandResult.Ok(If(Profile.HexMode, "HEX ON", "HEX OFF"))

                Case "CAPS"
                    Profile.Caps = ParseOnOffToggle(args, Profile.Caps)
                    result = CommandResult.Ok(If(Profile.Caps, "CAPS ON", "CAPS OFF"))

                Case "NULLS"
                    Profile.Nulls = ParseOnOffToggle(args, Profile.Nulls)
                    result = CommandResult.Ok(If(Profile.Nulls, "NULLS ON", "NULLS OFF"))

                Case "NUMBER", "NUM"
                    Profile.NumberMode = ParseOnOffToggle(args, Profile.NumberMode)
                    result = CommandResult.Ok(If(Profile.NumberMode, "NUMBER ON", "NUMBER OFF"))

                Case "AUTONUM"
                    Profile.AutoNum = ParseOnOffToggle(args, Profile.AutoNum)
                    result = CommandResult.Ok(If(Profile.AutoNum, "AUTONUM ON", "AUTONUM OFF"))

                Case "RENUM"
                    If IsReadOnly Then
                        result = CommandResult.Err("Browse mode", "RENUM is not allowed in BROWSE mode.")
                    Else
                        PushUndo()
                        RenumberLines()
                        result = CommandResult.Ok("Lines renumbered")
                    End If

                Case "UNNUM"
                    If IsReadOnly Then
                        result = CommandResult.Err("Browse mode", "UNNUM is not allowed in BROWSE mode.")
                    Else
                        PushUndo()
                        UnnumberLines()
                        result = CommandResult.Ok("Numbers removed")
                    End If

                Case "AUTOSAVE"
                    Profile.AutoSave = ParseOnOffToggle(args, Profile.AutoSave)
                    result = CommandResult.Ok(If(Profile.AutoSave, "AUTOSAVE ON", "AUTOSAVE OFF"))

                Case "PRESERVE"
                    Profile.Preserve = ParseOnOffToggle(args, Profile.Preserve)
                    result = CommandResult.Ok(If(Profile.Preserve, "PRESERVE ON", "PRESERVE OFF"))

                Case "HILITE", "HI"
                    If args.Count > 0 Then
                        Dim argUpper = args(0).ToUpperInvariant()
                        If argUpper = "OFF" OrElse argUpper = "AUTO" Then
                            Profile.HiliteMode = argUpper
                        Else
                            Profile.HiliteMode = SyntaxHighlighter.NormalizeAlias(argUpper)
                        End If
                    Else
                        Profile.HiliteMode = If(Profile.HiliteMode = "OFF", "AUTO", "OFF")
                    End If
                    Dim resolved = SyntaxHighlighter.ResolveLanguage(Profile.HiliteMode, FilePath, If(Lines.Count > 0, Lines(0).Text, ""))
                    result = CommandResult.Ok($"HILITE {Profile.HiliteMode} ({resolved})", $"Syntax highlighting set to {Profile.HiliteMode} (active: {resolved}). Supported: {String.Join(", ", SyntaxHighlighter.GetSupportedLanguages())}")

                Case "PFSHOW"
                    Profile.ShowPfKeys = ParseOnOffToggle(args, Profile.ShowPfKeys)
                    result = CommandResult.Ok(If(Profile.ShowPfKeys, "PFSHOW ON", "PFSHOW OFF"))

                Case "SOURCE"
                    result = ExecuteSource(args)

                Case "MACRO", "EXEC"
                    If args.Count = 0 Then
                        result = CommandResult.Err("Missing macro", "Usage: MACRO <scriptpath> [args]")
                    Else
                        Dim macroPath = Unquote(args(0))
                        Dim macroArgs = String.Join(" ", args.Skip(1))
                        result = MacroRunner.ExecuteScriptFile(Me, macroPath, macroArgs)
                    End If

                Case "HELP"
                    result = CommandResult.Ok("ISPF Help", "Primary: FIND CHANGE EXCLUDE FLIP HIDE DELETE SORT LOCATE RESET UNDO CUT PASTE SAVE END CANCEL HEX COLS BNDS CAPS DIR MACRO | Line: I D DD C CC M MM R RR A B O < > ( ) X XX S F L UC LC TS TF TE HX .lbl")

                Case Else
                    result = CommandResult.Err($"Unknown cmd '{verb}'", $"Command '{verb}' is not a recognized ISPF Edit primary command. Type HELP for a summary.")
            End Select

            If Not String.IsNullOrEmpty(result.ShortMessage) Then
                SetMessage(result.ShortMessage, result.LongMessage)
            End If
            Return result
        End Function

        Private Function ExecuteLocate(args As List(Of String), viewportCols As Integer) As CommandResult
            If args.Count = 0 Then Return CommandResult.Err("Missing target", "Usage: LOCATE <lineNum | .label | CHANGE | ERROR | EXCLUDED | LABEL>")

            Dim target = args(0).ToUpperInvariant()
            Dim lineNum As Integer
            Dim targetLineIdx As Integer = -1

            If Integer.TryParse(target, lineNum) Then
                targetLineIdx = Math.Max(0, Math.Min(Lines.Count - 1, lineNum - 1))
            ElseIf target.StartsWith(".") Then
                targetLineIdx = ResolveLabel(target)
                If targetLineIdx < 0 Then Return CommandResult.Warn("Label not found", $"Label '{target}' is not defined.")
            Else
                Select Case target
                    Case "CHANGE", "CHG"
                        targetLineIdx = FindNextFlaggedLine(Function(l) l.IsChanged)
                    Case "ERROR", "ERR"
                        targetLineIdx = FindNextFlaggedLine(Function(l) l.IsError)
                    Case "EXCLUDED", "X"
                        targetLineIdx = FindNextFlaggedLine(Function(l) l.IsExcluded)
                    Case "LABEL"
                        targetLineIdx = FindNextFlaggedLine(Function(l) Not String.IsNullOrEmpty(l.Label))
                    Case Else
                        Return CommandResult.Err($"Invalid LOCATE '{target}'", $"Unknown LOCATE target '{target}'.")
                End Select
                If targetLineIdx < 0 Then Return CommandResult.Warn($"{target} not found", $"No line with {target} status found.")
            End If

            ScrollToLineIndex(targetLineIdx, viewportCols)
            Return CommandResult.Ok($"Located line {targetLineIdx + 1}")
        End Function

        Private Function FindNextFlaggedLine(predicate As Func(Of EditLine, Boolean)) As Integer
            Dim start = Math.Max(0, CursorLineIndex + 1)
            For i = start To Lines.Count - 1
                If predicate(Lines(i)) Then Return i
            Next
            For i = 0 To Math.Min(start - 1, Lines.Count - 1)
                If predicate(Lines(i)) Then Return i
            Next
            Return -1
        End Function

        Private Sub ScrollToLineIndex(lineIndex As Integer, viewportCols As Integer)
            CursorLineIndex = Math.Max(0, Math.Min(Lines.Count - 1, lineIndex))
            Dim rows = BuildDisplayRows(viewportCols)
            For r = 0 To rows.Count - 1
                If rows(r).Kind = DisplayRowKind.DataLine AndAlso rows(r).LineIndex = CursorLineIndex Then
                    TopDisplayRow = r
                    Exit For
                End If
            Next
        End Sub

        Private Function ResolveRange(startLabel As String, endLabel As String, ByRef startIdx As Integer, ByRef endIdx As Integer) As Boolean
            startIdx = 0
            endIdx = Math.Max(0, Lines.Count - 1)
            If Not String.IsNullOrEmpty(startLabel) Then
                Dim s = ResolveLabel(startLabel)
                If s < 0 Then Return False
                startIdx = s
                If Not String.IsNullOrEmpty(endLabel) Then
                    Dim e = ResolveLabel(endLabel)
                    If e < 0 Then Return False
                    endIdx = e
                Else
                    endIdx = s
                End If
                If startIdx > endIdx Then
                    Dim tmp = startIdx : startIdx = endIdx : endIdx = tmp
                End If
            End If
            Return True
        End Function

        Private Sub ResolveColumns(opts As SearchOptions, lineLength As Integer, ByRef startCol0 As Integer, ByRef endCol0Exclusive As Integer)
            If opts.Col1 > 0 Then
                startCol0 = opts.Col1 - 1
                If opts.Col2 > 0 Then
                    endCol0Exclusive = Math.Min(lineLength, opts.Col2)
                Else
                    ' Single column specified: match must begin at col1
                    endCol0Exclusive = Math.Min(lineLength, startCol0 + Math.Max(1, opts.FindSpec.Pattern.Length))
                End If
            Else
                startCol0 = Math.Max(0, Profile.LeftBound - 1)
                endCol0Exclusive = Math.Min(lineLength, Profile.EffectiveRightBound(lineLength))
            End If
        End Sub

        Private Function ExecuteFind(args As List(Of String), viewportCols As Integer) As CommandResult
            Dim errMsg As String = String.Empty
            Dim prevSpec = If(LastFindOptions IsNot Nothing, LastFindOptions.FindSpec, Nothing)
            Dim opts = SearchEngine.ParseOptions(args, expectReplace:=False, previousFind:=prevSpec, errorMessage:=errMsg)
            If opts Is Nothing Then Return CommandResult.Err("FIND syntax error", errMsg)

            LastFindOptions = opts
            Return RunFind(opts, viewportCols, isRepeat:=False)
        End Function

        Private Function ExecuteRFind(viewportCols As Integer) As CommandResult
            If LastFindOptions Is Nothing Then
                Return CommandResult.Warn("No FIND active", "Enter a FIND command before using RFIND.")
            End If
            Dim repeatOpts As New SearchOptions() With {
                .FindSpec = LastFindOptions.FindSpec,
                .Direction = If(LastFindOptions.Direction = SearchDirection.Prev OrElse LastFindOptions.Direction = SearchDirection.Last, SearchDirection.Prev, SearchDirection.Next),
                .Boundary = LastFindOptions.Boundary,
                .ExcludeMode = LastFindOptions.ExcludeMode,
                .Col1 = LastFindOptions.Col1,
                .Col2 = LastFindOptions.Col2,
                .StartLabel = LastFindOptions.StartLabel,
                .EndLabel = LastFindOptions.EndLabel
            }
            Return RunFind(repeatOpts, viewportCols, isRepeat:=True)
        End Function

        Private Function RunFind(opts As SearchOptions, viewportCols As Integer, isRepeat As Boolean) As CommandResult
            Dim rangeStart As Integer, rangeEnd As Integer
            If Not ResolveRange(opts.StartLabel, opts.EndLabel, rangeStart, rangeEnd) Then
                Return CommandResult.Err("Label not found", "One or more range labels were not found.")
            End If

            HighlightedMatches.Clear()
            Dim totalMatches As Integer = 0
            Dim matchedLines As Integer = 0
            Dim firstHitLine As Integer = -1
            Dim firstHitCol As Integer = 1

            If opts.Direction = SearchDirection.All Then
                For i = rangeStart To rangeEnd
                    If Not MatchesExcludeFilter(Lines(i), opts.ExcludeMode) Then Continue For
                    Dim sc As Integer, ec As Integer
                    ResolveColumns(opts, Lines(i).Text.Length, sc, ec)
                    Dim hits = SearchEngine.FindMatchesInLine(Lines(i).Text, opts.FindSpec, opts.Boundary, sc, ec)
                    If hits.Count > 0 Then
                        Lines(i).IsExcluded = False
                        HighlightedMatches(i) = hits
                        totalMatches += hits.Count
                        matchedLines += 1
                        If firstHitLine < 0 Then
                            firstHitLine = i
                            firstHitCol = hits(0).StartIndex + 1
                        End If
                    End If
                Next

                If totalMatches = 0 Then
                    Return CommandResult.Warn($"'{opts.FindSpec.Pattern}' not found", $"No occurrences of {opts.FindSpec.RawToken} found.", 4)
                End If
                ScrollToLineIndex(firstHitLine, viewportCols)
                CursorColumn = firstHitCol
                Return CommandResult.Ok($"{totalMatches} found on {matchedLines} lines", $"Found {totalMatches} occurrence(s) of {opts.FindSpec.RawToken} on {matchedLines} line(s).")
            End If

            ' Single-step FIND: FIRST, LAST, NEXT, PREV
            Dim forward = (opts.Direction = SearchDirection.Next OrElse opts.Direction = SearchDirection.First)
            Dim startLine = If(opts.Direction = SearchDirection.First, rangeStart,
                            If(opts.Direction = SearchDirection.Last, rangeEnd,
                            Math.Max(rangeStart, Math.Min(rangeEnd, CursorLineIndex))))

            Dim stepDir = If(forward, 1, -1)
            Dim iLine = startLine
            Dim wrapped = False

            For pass = 0 To (rangeEnd - rangeStart)
                If MatchesExcludeFilter(Lines(iLine), opts.ExcludeMode) Then
                    Dim sc As Integer, ec As Integer
                    ResolveColumns(opts, Lines(iLine).Text.Length, sc, ec)
                    Dim hits = SearchEngine.FindMatchesInLine(Lines(iLine).Text, opts.FindSpec, opts.Boundary, sc, ec)
                    For Each h In If(forward, hits, hits.AsEnumerable().Reverse())
                        If iLine = startLine AndAlso Not wrapped AndAlso (opts.Direction = SearchDirection.Next OrElse opts.Direction = SearchDirection.Prev) Then
                            If forward AndAlso (h.StartIndex + 1) <= CursorColumn AndAlso isRepeat Then Continue For
                            If Not forward AndAlso (h.StartIndex + 1) >= CursorColumn Then Continue For
                        End If
                        Lines(iLine).IsExcluded = False
                        HighlightedMatches(iLine) = New List(Of MatchSpan) From {h}
                        ScrollToLineIndex(iLine, viewportCols)
                        CursorColumn = h.StartIndex + 1
                        If CursorColumn < LeftColumn OrElse CursorColumn >= LeftColumn + viewportCols Then
                            LeftColumn = Math.Max(1, CursorColumn - 4)
                        End If
                        Dim wrapNote = If(wrapped, " (wrapped)", "")
                        Return CommandResult.Ok($"Chars '{opts.FindSpec.Pattern}' found{wrapNote}", $"Found {opts.FindSpec.RawToken} at line {iLine + 1}, col {CursorColumn}{wrapNote}.")
                    Next
                End If

                iLine += stepDir
                If forward AndAlso iLine > rangeEnd Then
                    iLine = rangeStart
                    wrapped = True
                ElseIf Not forward AndAlso iLine < rangeStart Then
                    iLine = rangeEnd
                    wrapped = True
                End If
            Next

            Return CommandResult.Warn($"'{opts.FindSpec.Pattern}' not found", $"No occurrences of {opts.FindSpec.RawToken} found.", 4)
        End Function

        Private Function ExecuteChange(args As List(Of String), viewportCols As Integer) As CommandResult
            If IsReadOnly Then Return CommandResult.Err("Browse mode", "CHANGE is not allowed in BROWSE mode.")
            Dim errMsg As String = String.Empty
            Dim prevSpec = If(LastChangeOptions IsNot Nothing, LastChangeOptions.FindSpec, If(LastFindOptions IsNot Nothing, LastFindOptions.FindSpec, Nothing))
            Dim opts = SearchEngine.ParseOptions(args, expectReplace:=True, previousFind:=prevSpec, errorMessage:=errMsg)
            If opts Is Nothing Then Return CommandResult.Err("CHANGE syntax error", errMsg)

            LastChangeOptions = opts
            LastFindOptions = opts
            Return RunChange(opts, viewportCols)
        End Function

        Private Function ExecuteRChange(viewportCols As Integer) As CommandResult
            If IsReadOnly Then Return CommandResult.Err("Browse mode", "RCHANGE is not allowed in BROWSE mode.")
            If LastChangeOptions Is Nothing Then Return CommandResult.Warn("No CHANGE active", "Enter a CHANGE command before using RCHANGE.")
            Dim repeatOpts As New SearchOptions() With {
                .FindSpec = LastChangeOptions.FindSpec,
                .ReplaceSpec = LastChangeOptions.ReplaceSpec,
                .Direction = If(LastChangeOptions.Direction = SearchDirection.Prev OrElse LastChangeOptions.Direction = SearchDirection.Last, SearchDirection.Prev, SearchDirection.Next),
                .Boundary = LastChangeOptions.Boundary,
                .ExcludeMode = LastChangeOptions.ExcludeMode,
                .Col1 = LastChangeOptions.Col1,
                .Col2 = LastChangeOptions.Col2,
                .StartLabel = LastChangeOptions.StartLabel,
                .EndLabel = LastChangeOptions.EndLabel
            }
            Return RunChange(repeatOpts, viewportCols)
        End Function

        Private Function RunChange(opts As SearchOptions, viewportCols As Integer) As CommandResult
            Dim rangeStart As Integer, rangeEnd As Integer
            If Not ResolveRange(opts.StartLabel, opts.EndLabel, rangeStart, rangeEnd) Then
                Return CommandResult.Err("Label not found", "One or more range labels were not found.")
            End If

            Dim totalChanges As Integer = 0
            Dim changedLines As Integer = 0
            Dim firstLine As Integer = -1

            If opts.Direction = SearchDirection.All Then
                PushUndo()
                For i = rangeStart To rangeEnd
                    If Not MatchesExcludeFilter(Lines(i), opts.ExcludeMode) Then Continue For
                    Dim sc As Integer, ec As Integer
                    ResolveColumns(opts, Lines(i).Text.Length, sc, ec)
                    Dim hits = SearchEngine.FindMatchesInLine(Lines(i).Text, opts.FindSpec, opts.Boundary, sc, ec)
                    If hits.Count > 0 Then
                        Dim txt = Lines(i).Text
                        For hIdx = hits.Count - 1 To 0 Step -1
                            Dim h = hits(hIdx)
                            Dim matched = txt.Substring(h.StartIndex, h.Length)
                            Dim repl = SearchEngine.BuildReplacementText(matched, opts.ReplaceSpec)
                            If Profile.Caps Then repl = repl.ToUpperInvariant()
                            txt = txt.Substring(0, h.StartIndex) & repl & txt.Substring(h.StartIndex + h.Length)
                            totalChanges += 1
                        Next
                        Lines(i).Text = txt
                        Lines(i).IsChanged = True
                        Lines(i).IsExcluded = False
                        changedLines += 1
                        If firstLine < 0 Then firstLine = i
                    End If
                Next

                If totalChanges = 0 Then
                    UndoStack.Pop()
                    Return CommandResult.Warn($"'{opts.FindSpec.Pattern}' not found", "No matching strings changed.", 4)
                End If
                IsModified = True
                ScrollToLineIndex(firstLine, viewportCols)
                Return CommandResult.Ok($"{totalChanges} changed on {changedLines} lines", $"Changed {totalChanges} occurrence(s) on {changedLines} line(s).")
            End If

            ' Single occurrence CHANGE
            Dim forward = (opts.Direction = SearchDirection.Next OrElse opts.Direction = SearchDirection.First)
            Dim startLine = If(opts.Direction = SearchDirection.First, rangeStart,
                            If(opts.Direction = SearchDirection.Last, rangeEnd,
                            Math.Max(rangeStart, Math.Min(rangeEnd, CursorLineIndex))))
            Dim stepDir = If(forward, 1, -1)
            Dim iLine = startLine

            For pass = 0 To (rangeEnd - rangeStart)
                If MatchesExcludeFilter(Lines(iLine), opts.ExcludeMode) Then
                    Dim sc As Integer, ec As Integer
                    ResolveColumns(opts, Lines(iLine).Text.Length, sc, ec)
                    Dim hits = SearchEngine.FindMatchesInLine(Lines(iLine).Text, opts.FindSpec, opts.Boundary, sc, ec)
                    If hits.Count > 0 Then
                        Dim h = If(forward, hits(0), hits(hits.Count - 1))
                        PushUndo()
                        Dim txt = Lines(iLine).Text
                        Dim matched = txt.Substring(h.StartIndex, h.Length)
                        Dim repl = SearchEngine.BuildReplacementText(matched, opts.ReplaceSpec)
                        If Profile.Caps Then repl = repl.ToUpperInvariant()
                        Lines(iLine).Text = txt.Substring(0, h.StartIndex) & repl & txt.Substring(h.StartIndex + h.Length)
                        Lines(iLine).IsChanged = True
                        Lines(iLine).IsExcluded = False
                        IsModified = True
                        ScrollToLineIndex(iLine, viewportCols)
                        CursorColumn = h.StartIndex + 1
                        Return CommandResult.Ok("Chars changed", $"Changed {opts.FindSpec.RawToken} to {opts.ReplaceSpec.RawToken} on line {iLine + 1}.")
                    End If
                End If
                iLine += stepDir
                If forward AndAlso iLine > rangeEnd Then iLine = rangeStart
                If Not forward AndAlso iLine < rangeStart Then iLine = rangeEnd
            Next

            Return CommandResult.Warn($"'{opts.FindSpec.Pattern}' not found", "No matching string found to change.", 4)
        End Function

        Private Function ExecuteExclude(args As List(Of String)) As CommandResult
            If args.Count = 0 Then Return CommandResult.Err("Missing argument", "Usage: EXCLUDE ALL | EXCLUDE <string> [ALL|NEXT|...] [.lbl1 .lbl2]")

            If args(0).Equals("ALL", StringComparison.OrdinalIgnoreCase) Then
                Dim s As Integer = 0, e As Integer = Lines.Count - 1
                Dim labels = args.Skip(1).Where(Function(a) a.StartsWith(".")).ToList()
                If labels.Count > 0 Then
                    ResolveRange(labels(0), If(labels.Count > 1, labels(1), labels(0)), s, e)
                End If
                For i = s To e
                    Lines(i).IsExcluded = True
                Next
                Return CommandResult.Ok($"{e - s + 1} lines excluded")
            End If

            Dim errMsg As String = String.Empty
            Dim opts = SearchEngine.ParseOptions(args, expectReplace:=False, previousFind:=If(LastFindOptions IsNot Nothing, LastFindOptions.FindSpec, Nothing), errorMessage:=errMsg)
            If opts Is Nothing Then Return CommandResult.Err("EXCLUDE syntax error", errMsg)

            Dim rangeStart As Integer, rangeEnd As Integer
            If Not ResolveRange(opts.StartLabel, opts.EndLabel, rangeStart, rangeEnd) Then
                Return CommandResult.Err("Label not found", "One or more range labels were not found.")
            End If

            Dim excludedCount As Integer = 0
            For i = rangeStart To rangeEnd
                If Lines(i).IsExcluded Then Continue For
                Dim sc As Integer, ec As Integer
                ResolveColumns(opts, Lines(i).Text.Length, sc, ec)
                Dim hits = SearchEngine.FindMatchesInLine(Lines(i).Text, opts.FindSpec, opts.Boundary, sc, ec)
                If hits.Count > 0 Then
                    Lines(i).IsExcluded = True
                    excludedCount += 1
                    If opts.Direction <> SearchDirection.All Then Exit For
                End If
            Next

            If excludedCount = 0 Then Return CommandResult.Warn("No lines excluded", $"No lines matched {opts.FindSpec.RawToken}.", 4)
            Return CommandResult.Ok($"{excludedCount} line(s) excluded")
        End Function

        Private Function ExecuteFlip(args As List(Of String)) As CommandResult
            Dim s As Integer = 0, e As Integer = Lines.Count - 1
            Dim labels = args.Where(Function(a) a.StartsWith(".")).ToList()
            If labels.Count > 0 AndAlso Not ResolveRange(labels(0), If(labels.Count > 1, labels(1), labels(0)), s, e) Then
                Return CommandResult.Err("Label not found", "Invalid label range for FLIP.")
            End If
            For i = s To e
                Lines(i).IsExcluded = Not Lines(i).IsExcluded
            Next
            Return CommandResult.Ok("Excluded flipped")
        End Function

        Private Function ExecuteDelete(args As List(Of String)) As CommandResult
            If IsReadOnly Then Return CommandResult.Err("Browse mode", "DELETE is not allowed in BROWSE mode.")
            Dim upperArgs = args.Select(Function(a) a.ToUpperInvariant()).ToList()
            Dim delX = upperArgs.Contains("X")
            Dim delNX = upperArgs.Contains("NX")
            If Not delX AndAlso Not delNX Then
                Return CommandResult.Err("Specify X or NX", "For safety, DELETE requires X (excluded) or NX (non-excluded), e.g. DELETE ALL X.")
            End If

            Dim s As Integer = 0, e As Integer = Lines.Count - 1
            Dim labels = upperArgs.Where(Function(a) a.StartsWith(".")).ToList()
            If labels.Count > 0 AndAlso Not ResolveRange(labels(0), If(labels.Count > 1, labels(1), labels(0)), s, e) Then
                Return CommandResult.Err("Label not found", "Invalid label range for DELETE.")
            End If

            PushUndo()
            Dim removed As Integer = 0
            For i = e To s Step -1
                If (delX AndAlso Lines(i).IsExcluded) OrElse (delNX AndAlso Not Lines(i).IsExcluded) Then
                    Lines.RemoveAt(i)
                    removed += 1
                End If
            Next

            If removed = 0 Then
                UndoStack.Pop()
                Return CommandResult.Warn("0 lines deleted", "No lines matched the DELETE criteria.", 4)
            End If
            If Lines.Count = 0 Then Lines.Add(New EditLine(String.Empty))
            IsModified = True
            Return CommandResult.Ok($"{removed} line(s) deleted")
        End Function

        Private Function ExecuteReset(args As List(Of String)) As CommandResult
            Dim upper = args.Select(Function(a) a.ToUpperInvariant()).ToHashSet()
            Dim resetAll = (upper.Count = 0 OrElse upper.Contains("ALL"))

            If resetAll OrElse upper.Contains("CHANGE") OrElse upper.Contains("CHG") Then
                For Each ln In Lines : ln.IsChanged = False : Next
            End If
            If resetAll OrElse upper.Contains("ERROR") OrElse upper.Contains("ERR") Then
                For Each ln In Lines : ln.IsError = False : Next
            End If
            If resetAll OrElse upper.Contains("COMMAND") OrElse upper.Contains("CMD") Then
                For Each ln In Lines : ln.PendingLineCommand = String.Empty : Next
            End If
            If resetAll OrElse upper.Contains("EXCLUDED") OrElse upper.Contains("X") Then
                For Each ln In Lines : ln.IsExcluded = False : Next
                Profile.HideExcluded = False
            End If
            If resetAll OrElse upper.Contains("HIDE") Then
                Profile.HideExcluded = False
            End If
            If resetAll OrElse upper.Contains("FIND") Then
                HighlightedMatches.Clear()
            End If
            If resetAll OrElse upper.Contains("SPECIAL") Then
                Profile.ProfileVisible = False
                Profile.ColsVisible = False
                Profile.BoundsVisible = False
                Profile.TabsVisible = False
                Profile.MaskVisible = False
                MessageLines.Clear()
            End If
            If upper.Contains("LABEL") OrElse upper.Contains("ALL") Then
                For Each ln In Lines : ln.Label = String.Empty : Next
            End If

            Return CommandResult.Ok("Reset complete")
        End Function

        Private Function ExecuteSort(args As List(Of String)) As CommandResult
            If IsReadOnly Then Return CommandResult.Err("Browse mode", "SORT is not allowed in BROWSE mode.")
            Dim s As Integer = 0, e As Integer = Lines.Count - 1
            Dim exclFilter As ExcludeFilter = ExcludeFilter.Any
            Dim sortKeys As New List(Of Tuple(Of Integer, Integer, Boolean))() ' (col1, col2, ascending)

            Dim i As Integer = 0
            Dim labels As New List(Of String)()
            While i < args.Count
                Dim u = args(i).ToUpperInvariant()
                Dim n1 As Integer
                If u = "X" Then
                    exclFilter = ExcludeFilter.ExcludedOnly
                ElseIf u = "NX" Then
                    exclFilter = ExcludeFilter.NonExcludedOnly
                ElseIf u.StartsWith(".") Then
                    labels.Add(u)
                ElseIf Integer.TryParse(u, n1) AndAlso n1 > 0 Then
                    Dim n2 = n1
                    Dim asc = True
                    If i + 1 < args.Count AndAlso Integer.TryParse(args(i + 1), n2) AndAlso n2 >= n1 Then
                        i += 1
                    End If
                    If i + 1 < args.Count Then
                        Dim dirTok = args(i + 1).ToUpperInvariant()
                        If dirTok = "D" OrElse dirTok = "DESC" Then
                            asc = False : i += 1
                        ElseIf dirTok = "A" OrElse dirTok = "ASC" Then
                            asc = True : i += 1
                        End If
                    End If
                    sortKeys.Add(Tuple.Create(n1, n2, asc))
                ElseIf u = "D" OrElse u = "DESC" Then
                    sortKeys.Add(Tuple.Create(Profile.LeftBound, If(Profile.RightBound > 0, Profile.RightBound, 9999), False))
                ElseIf u = "A" OrElse u = "ASC" Then
                    sortKeys.Add(Tuple.Create(Profile.LeftBound, If(Profile.RightBound > 0, Profile.RightBound, 9999), True))
                End If
                i += 1
            End While

            If labels.Count > 0 AndAlso Not ResolveRange(labels(0), If(labels.Count > 1, labels(1), labels(0)), s, e) Then
                Return CommandResult.Err("Label not found", "Invalid label range for SORT.")
            End If
            If sortKeys.Count = 0 Then
                sortKeys.Add(Tuple.Create(Profile.LeftBound, If(Profile.RightBound > 0, Profile.RightBound, 9999), True))
            End If

            PushUndo()
            Dim targetIndices As New List(Of Integer)()
            For idx = s To e
                If MatchesExcludeFilter(Lines(idx), exclFilter) Then targetIndices.Add(idx)
            Next
            Dim subset = targetIndices.Select(Function(idx) Lines(idx)).ToList()
            subset.Sort(Function(a, b)
                            For Each k In sortKeys
                                Dim ka = ExtractKey(a.Text, k.Item1, k.Item2)
                                Dim kb = ExtractKey(b.Text, k.Item1, k.Item2)
                                Dim cmp = String.Compare(ka, kb, StringComparison.Ordinal)
                                If cmp <> 0 Then Return If(k.Item3, cmp, -cmp)
                            Next
                            Return 0
                        End Function)

            For pos = 0 To targetIndices.Count - 1
                Lines(targetIndices(pos)) = subset(pos)
            Next
            IsModified = True
            Return CommandResult.Ok($"{subset.Count} line(s) sorted")
        End Function

        Private Function ExtractKey(text As String, col1 As Integer, col2 As Integer) As String
            Dim s = Math.Max(0, col1 - 1)
            If s >= text.Length Then Return String.Empty
            Dim len = Math.Min(text.Length - s, Math.Max(1, col2 - col1 + 1))
            Return text.Substring(s, len)
        End Function

        Private Function ExecuteCut(args As List(Of String)) As CommandResult
            Dim clipName = "DEFAULT"
            Dim appendMode = False
            Dim s As Integer = 0, e As Integer = Lines.Count - 1
            Dim labels As New List(Of String)()

            For Each a In args
                Dim u = a.ToUpperInvariant()
                If u = "APPEND" Then
                    appendMode = True
                ElseIf u = "REPLACE" Then
                    appendMode = False
                ElseIf u.StartsWith(".") Then
                    labels.Add(u)
                Else
                    clipName = u
                End If
            Next

            If labels.Count > 0 AndAlso Not ResolveRange(labels(0), If(labels.Count > 1, labels(1), labels(0)), s, e) Then
                Return CommandResult.Err("Label not found", "Invalid label range for CUT.")
            End If

            Dim data = Lines.GetRange(s, e - s + 1).Select(Function(l) l.Text).ToList()
            If appendMode AndAlso Clipboards.ContainsKey(clipName) Then
                Clipboards(clipName).AddRange(data)
            Else
                Clipboards(clipName) = data
            End If
            Return CommandResult.Ok($"{data.Count} lines cut to {clipName}")
        End Function

        Private Function ExecutePaste(args As List(Of String)) As CommandResult
            If IsReadOnly Then Return CommandResult.Err("Browse mode", "PASTE is not allowed in BROWSE mode.")
            Dim clipName = "DEFAULT"
            Dim insertBefore = False
            For Each a In args
                Dim u = a.ToUpperInvariant()
                If u = "BEFORE" Then
                    insertBefore = True
                ElseIf u = "AFTER" Then
                    insertBefore = False
                Else
                    clipName = u
                End If
            Next

            If Not Clipboards.ContainsKey(clipName) OrElse Clipboards(clipName).Count = 0 Then
                Return CommandResult.Warn("Clipboard empty", $"Clipboard '{clipName}' has no data.")
            End If

            PushUndo()
            Dim insertAt = Math.Max(0, Math.Min(Lines.Count, If(insertBefore, CursorLineIndex, CursorLineIndex + 1)))
            Dim clipLines = Clipboards(clipName)
            For Each txt In clipLines
                Lines.Insert(insertAt, New EditLine(txt))
                insertAt += 1
            Next
            IsModified = True
            Return CommandResult.Ok($"{clipLines.Count} lines pasted")
        End Function

        Private Function ExecuteCreateOrReplace(args As List(Of String), overwrite As Boolean) As CommandResult
            If args.Count = 0 Then Return CommandResult.Err("Missing file", "Usage: CREATE/REPLACE <filepath> [.lbl1 .lbl2]")
            Dim targetPath = Unquote(args(0))
            If Not overwrite AndAlso File.Exists(targetPath) Then
                Return CommandResult.Err("File exists", $"File '{targetPath}' already exists. Use REPLACE to overwrite.")
            End If
            Dim s As Integer = 0, e As Integer = Lines.Count - 1
            Dim labels = args.Skip(1).Where(Function(a) a.StartsWith(".")).ToList()
            If labels.Count > 0 AndAlso Not ResolveRange(labels(0), If(labels.Count > 1, labels(1), labels(0)), s, e) Then
                Return CommandResult.Err("Label not found", "Invalid label range.")
            End If

            Try
                If FileEncoding <> FileEncodingKind.Utf8 Then
                    Dim slice = Lines.GetRange(s, e - s + 1).Select(Function(l) l.Text)
                    File.WriteAllBytes(targetPath, EbcdicCodec.EncodeFile(slice, FileEncoding, EbcdicDelimiter, FixedLrecl))
                Else
                    Dim eol = If(Profile.UseCrLf, vbCrLf, vbLf)
                    Dim sb As New StringBuilder()
                    For i = s To e
                        sb.Append(Lines(i).Text).Append(eol)
                    Next
                    File.WriteAllText(targetPath, sb.ToString(), New UTF8Encoding(False))
                End If
                Return CommandResult.Ok($"Wrote {e - s + 1} lines", $"Wrote {e - s + 1} lines to {targetPath}")
            Catch ex As Exception
                Return CommandResult.Err("Write failed", ex.Message, 20)
            End Try
        End Function

        Private Function ExecuteCopyOrMoveFile(args As List(Of String), deleteSource As Boolean) As CommandResult
            If IsReadOnly Then Return CommandResult.Err("Browse mode", "COPY/MOVE is not allowed in BROWSE mode.")
            If args.Count = 0 Then Return CommandResult.Err("Missing file", "Usage: COPY/MOVE <filepath>")
            Dim srcPath = Unquote(args(0))
            If Not File.Exists(srcPath) Then Return CommandResult.Err("File not found", $"File not found: {srcPath}")

            Try
                PushUndo()
                Dim incoming = File.ReadAllLines(srcPath, Encoding.UTF8)
                Dim insertAt = Math.Max(0, Math.Min(Lines.Count, CursorLineIndex + 1))
                For Each txt In incoming
                    Lines.Insert(insertAt, New EditLine(txt))
                    insertAt += 1
                Next
                If deleteSource Then File.Delete(srcPath)
                IsModified = True
                Return CommandResult.Ok($"{incoming.Length} lines copied", $"Inserted {incoming.Length} lines from {srcPath}")
            Catch ex As Exception
                Return CommandResult.Err("Copy failed", ex.Message, 20)
            End Try
        End Function

        Private Function ExecuteSource(args As List(Of String)) As CommandResult
            If args.Count = 0 Then
                Dim desc = EbcdicCodec.FormatEncodingLabel(FileEncoding)
                If FileEncoding <> FileEncodingKind.Utf8 AndAlso EbcdicDelimiter = EbcdicLineDelimiter.FixedRecord Then
                    desc &= $" LRECL={FixedLrecl}"
                End If
                Return CommandResult.Ok($"SOURCE {desc}", $"Active file encoding: {desc}. Usage: SOURCE ASCII | UTF8 | EBCDIC | CP037 | CP1047 | LRECL <n>")
            End If

            Dim u = args(0).ToUpperInvariant()
            Select Case u
                Case "ASCII", "UTF8", "UTF-8"
                    FileEncoding = FileEncodingKind.Utf8
                    FixedLrecl = 0
                    Return CommandResult.Ok("SOURCE UTF8", "File will be saved as UTF-8 / ASCII.")
                Case "EBCDIC", "CP1047", "IBM1047", "1047"
                    FileEncoding = FileEncodingKind.EbcdicCp1047
                    Return CommandResult.Ok("SOURCE CP1047", "File will be saved as EBCDIC CP1047.")
                Case "CP037", "IBM037", "037", "37"
                    FileEncoding = FileEncodingKind.EbcdicCp037
                    Return CommandResult.Ok("SOURCE CP037", "File will be saved as EBCDIC CP037.")
                Case "LRECL"
                    Dim n As Integer
                    If args.Count >= 2 AndAlso Integer.TryParse(args(1), n) AndAlso n > 0 Then
                        FixedLrecl = n
                        EbcdicDelimiter = EbcdicLineDelimiter.FixedRecord
                        If FileEncoding = FileEncodingKind.Utf8 Then FileEncoding = FileEncodingKind.EbcdicCp1047
                        Return CommandResult.Ok($"LRECL {n}", $"Fixed EBCDIC record length set to {n} bytes (padded with 0x40 on save).")
                    End If
                    Return CommandResult.Err("Invalid LRECL", "Usage: SOURCE LRECL <positive integer>")
                Case "NEL"
                    EbcdicDelimiter = EbcdicLineDelimiter.Nel
                    FixedLrecl = 0
                    Return CommandResult.Ok("EBCDIC NEL (0x15)")
                Case "LF"
                    EbcdicDelimiter = EbcdicLineDelimiter.Lf
                    FixedLrecl = 0
                    Return CommandResult.Ok("EBCDIC LF (0x25)")
                Case Else
                    Return CommandResult.Err($"Invalid SOURCE '{u}'", "Usage: SOURCE ASCII | UTF8 | EBCDIC | CP037 | CP1047 | LRECL <n>")
            End Select
        End Function

        Private Function ExecuteBounds(args As List(Of String)) As CommandResult
            If args.Count = 0 Then
                Profile.BoundsVisible = Not Profile.BoundsVisible
                Return CommandResult.Ok(If(Profile.BoundsVisible, "BNDS shown", "BNDS hidden"))
            End If
            If args(0) = "*" Then
                Profile.LeftBound = 1
                Profile.RightBound = 0
                Return CommandResult.Ok("BOUNDS reset (1 *)")
            End If
            Dim lb As Integer, rb As Integer = 0
            If Integer.TryParse(args(0), lb) AndAlso lb >= 1 Then
                If args.Count >= 2 Then
                    If args(1) = "*" Then
                        rb = 0
                    ElseIf Not Integer.TryParse(args(1), rb) OrElse rb < lb Then
                        Return CommandResult.Err("Invalid BOUNDS", "Right bound must be >= left bound or '*'.")
                    End If
                End If
                Profile.LeftBound = lb
                Profile.RightBound = rb
                Return CommandResult.Ok($"BOUNDS {lb} {If(rb > 0, rb.ToString(), "*")}")
            End If
            Return CommandResult.Err("Invalid BOUNDS", "Usage: BOUNDS [left right | *]")
        End Function

        Private Function MatchesExcludeFilter(line As EditLine, filter As ExcludeFilter) As Boolean
            Select Case filter
                Case ExcludeFilter.ExcludedOnly : Return line.IsExcluded
                Case ExcludeFilter.NonExcludedOnly : Return Not line.IsExcluded
                Case Else : Return True
            End Select
        End Function

        Private Function ParseOnOffToggle(args As List(Of String), current As Boolean) As Boolean
            If args.Count = 0 Then Return Not current
            Select Case args(0).ToUpperInvariant()
                Case "ON" : Return True
                Case "OFF" : Return False
                Case Else : Return Not current
            End Select
        End Function

        Private Function Unquote(s As String) As String
            If s.Length >= 2 AndAlso ((s.StartsWith("'") AndAlso s.EndsWith("'")) OrElse (s.StartsWith("""") AndAlso s.EndsWith(""""))) Then
                Return s.Substring(1, s.Length - 2)
            End If
            Return s
        End Function
    End Class
End Namespace
