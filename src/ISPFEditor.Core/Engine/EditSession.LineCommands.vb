Imports System.Text
Imports System.Text.RegularExpressions
Imports ISPFEditor.Core.Models

Namespace Engine
    Public Partial Class EditSession
        Private Class ParsedLineCmd
            Public Property LineIndex As Integer
            Public Property Command As String
            Public Property Count As Integer = 1
            Public Property HasExplicitCount As Boolean = False
            Public Property IsBlock As Boolean = False
            Public Property Raw As String = String.Empty
        End Class

        ''' <summary>
        ''' Executes all pending line commands typed into the 6-char prefix area.
        ''' Supports single, counted, paired block commands, copy/move destinations,
        ''' shifting, case changes, exclusions, labels, special lines, and text formatting.
        ''' </summary>
        Public Function ProcessPendingLineCommands(Optional excludedPlaceholderCommands As Dictionary(Of Integer, String) = Nothing,
                                                   Optional topOfDataCommand As String = "",
                                                   Optional hasPrimaryCommand As Boolean = False) As CommandResult
            ' Handle excluded placeholder commands (S, F, L) first
            If excludedPlaceholderCommands IsNot Nothing AndAlso excludedPlaceholderCommands.Count > 0 Then
                For Each kvp In excludedPlaceholderCommands
                    Dim startIdx = kvp.Key
                    Dim raw = kvp.Value.Trim().ToUpperInvariant()
                    If String.IsNullOrEmpty(raw) Then Continue For

                    Dim m = Regex.Match(raw, "^([SFL])(\d*)$")
                    If m.Success Then
                        Dim op = m.Groups(1).Value
                        Dim cnt = If(String.IsNullOrEmpty(m.Groups(2).Value), 1, Integer.Parse(m.Groups(2).Value))
                        Dim endIdx = startIdx
                        While endIdx < Lines.Count AndAlso Lines(endIdx).IsExcluded
                            endIdx += 1
                        End While
                        Dim totalEx = endIdx - startIdx
                        cnt = Math.Min(cnt, totalEx)

                        If op = "L" Then
                            For k = endIdx - cnt To endIdx - 1
                                Lines(k).IsExcluded = False
                            Next
                        Else
                            ' F or S: show first cnt lines
                            For k = startIdx To startIdx + cnt - 1
                                Lines(k).IsExcluded = False
                            Next
                        End If
                    End If
                Next
            End If

            ' Handle command typed on Top of Data (e.g. I, In, A, COLS, BNDS, MASK, TABS)
            Dim topInsertCount As Integer = 0
            Dim topDestA As Boolean = False
            If Not String.IsNullOrWhiteSpace(topOfDataCommand) Then
                Dim t = topOfDataCommand.Trim().ToUpperInvariant()
                Dim mi = Regex.Match(t, "^I(\d*)$")
                If mi.Success Then
                    topInsertCount = If(String.IsNullOrEmpty(mi.Groups(1).Value), 1, Integer.Parse(mi.Groups(1).Value))
                ElseIf t = "A" Then
                    topDestA = True
                ElseIf t = "COLS" Then
                    Profile.ColsVisible = Not Profile.ColsVisible
                ElseIf t = "BNDS" OrElse t = "BOUNDS" Then
                    Profile.BoundsVisible = Not Profile.BoundsVisible
                ElseIf t = "MASK" Then
                    Profile.MaskVisible = Not Profile.MaskVisible
                ElseIf t = "TABS" Then
                    Profile.TabsVisible = Not Profile.TabsVisible
                End If
            End If

            ' Collect pending commands from data lines
            Dim parsed As New List(Of ParsedLineCmd)()
            For i = 0 To Lines.Count - 1
                Dim raw = Lines(i).PendingLineCommand.Trim()
                If String.IsNullOrEmpty(raw) Then Continue For

                ' Label assignment: .name (1-5 alphanumeric, not starting with .Z)
                If raw.StartsWith(".") Then
                    Dim lbl = raw.ToUpperInvariant()
                    If lbl.Length >= 2 AndAlso lbl.Length <= 6 AndAlso Not lbl.StartsWith(".Z") Then
                        ' Remove duplicate label elsewhere
                        For Each ln In Lines
                            If String.Equals(ln.Label, lbl, StringComparison.OrdinalIgnoreCase) Then
                                ln.Label = String.Empty
                            End If
                        Next
                        Lines(i).Label = lbl
                        Lines(i).PendingLineCommand = String.Empty
                        Continue For
                    Else
                        Lines(i).IsError = True
                        Return CommandResult.Err("Invalid label", $"Label '{raw}' must be 1-5 alphanumeric chars and not start with .Z.")
                    End If
                End If

                Dim cmd = ParseSingleLineCommand(i, raw)
                If cmd Is Nothing Then
                    Lines(i).IsError = True
                    Return CommandResult.Err($"Invalid line cmd '{raw}'", $"Unrecognized line command '{raw}' on line {i + 1}.")
                End If
                parsed.Add(cmd)
            Next

            If parsed.Count = 0 AndAlso topInsertCount = 0 AndAlso Not topDestA Then
                FinalizeAndContinueInsertMode(hasPrimaryCommand)
                Return CommandResult.Ok()
            End If

            ' Check for read-only mode on mutating commands
            If IsReadOnly Then
                Dim mutating = parsed.Any(Function(p) Not {"X", "XX", "HX", "HXX", "COLS", "BNDS", "BOUNDS", "MASK", "TABS"}.Contains(p.Command))
                If mutating OrElse topInsertCount > 0 Then
                    Return CommandResult.Err("Browse mode", "Line modification commands are not allowed in BROWSE mode.")
                End If
            End If

            ' Pair up block commands (DD, CC, MM, RR, XX, <<, >>, ((, )), UCC, LCC, OO, HXX)
            Dim blockGroups = parsed.Where(Function(p) p.IsBlock).GroupBy(Function(p) p.Command).ToList()
            For Each grp In blockGroups
                If grp.Count() Mod 2 <> 0 Then
                    ' Leave block command pending so user can scroll to complete it!
                    Return CommandResult.Warn($"{grp.Key} pending", $"Block command '{grp.Key}' is incomplete. Enter matching '{grp.Key}' or RESET.")
                End If
            Next

            ' Check if copy/move has a destination (A, B, O, AK, BK, or Top-of-Data A)
            Dim hasCopyOrMove = parsed.Any(Function(p) p.Command = "C" OrElse p.Command = "CC" OrElse p.Command = "M" OrElse p.Command = "MM")
            Dim hasDest = topDestA OrElse parsed.Any(Function(p) p.Command = "A" OrElse p.Command = "B" OrElse p.Command = "AK" OrElse p.Command = "BK" OrElse p.Command = "O" OrElse p.Command = "OO")
            If hasCopyOrMove AndAlso Not hasDest Then
                Return CommandResult.Warn("Move/Copy pending", "Specify destination line command (A, B, or O) or RESET.")
            End If
            If hasDest AndAlso Not hasCopyOrMove Then
                Return CommandResult.Warn("Destination pending", "Specify source line command (C, CC, M, MM) or use COPY/PASTE.")
            End If

            PushUndo()

            ' Clear pending flags on lines we are about to execute
            For Each p In parsed
                Lines(p.LineIndex).PendingLineCommand = String.Empty
                Lines(p.LineIndex).IsError = False
            Next

            ' 1. Special line toggles (COLS, BNDS, MASK, TABS) & HX/HXX & X/XX
            For Each p In parsed
                Select Case p.Command
                    Case "COLS" : Profile.ColsVisible = Not Profile.ColsVisible
                    Case "BNDS", "BOUNDS" : Profile.BoundsVisible = Not Profile.BoundsVisible
                    Case "MASK" : Profile.MaskVisible = Not Profile.MaskVisible
                    Case "TABS" : Profile.TabsVisible = Not Profile.TabsVisible
                    Case "HX"
                        For k = p.LineIndex To Math.Min(Lines.Count - 1, p.LineIndex + p.Count - 1)
                            Lines(k).IsHexExpanded = Not Lines(k).IsHexExpanded
                        Next
                    Case "X"
                        For k = p.LineIndex To Math.Min(Lines.Count - 1, p.LineIndex + p.Count - 1)
                            Lines(k).IsExcluded = True
                        Next
                End Select
            Next

            ApplyPairedBlocks(parsed, "HXX", Sub(s, e, cnt)
                                                 For k = s To e : Lines(k).IsHexExpanded = Not Lines(k).IsHexExpanded : Next
                                             End Sub)
            ApplyPairedBlocks(parsed, "XX", Sub(s, e, cnt)
                                                For k = s To e : Lines(k).IsExcluded = True : Next
                                            End Sub)

            ' 2. In-place transformations: UC/UCC, LC/LCC, </<<, >/>>, (/((, )/))
            For Each p In parsed
                Select Case p.Command
                    Case "UC" : TransformCaseRange(p.LineIndex, p.LineIndex + p.Count - 1, True)
                    Case "LC" : TransformCaseRange(p.LineIndex, p.LineIndex + p.Count - 1, False)
                    Case "<" : ShiftDataRange(p.LineIndex, p.LineIndex, If(p.HasExplicitCount, p.Count, 2), left:=True)
                    Case ">" : ShiftDataRange(p.LineIndex, p.LineIndex, If(p.HasExplicitCount, p.Count, 2), left:=False)
                    Case "(" : ShiftColumnsRange(p.LineIndex, p.LineIndex, If(p.HasExplicitCount, p.Count, 2), left:=True)
                    Case ")" : ShiftColumnsRange(p.LineIndex, p.LineIndex, If(p.HasExplicitCount, p.Count, 2), left:=False)
                End Select
            Next

            ApplyPairedBlocks(parsed, "UCC", Sub(s, e, cnt) TransformCaseRange(s, e, True))
            ApplyPairedBlocks(parsed, "LCC", Sub(s, e, cnt) TransformCaseRange(s, e, False))
            ApplyPairedBlocks(parsed, "<<", Sub(s, e, cnt) ShiftDataRange(s, e, If(cnt > 0, cnt, 2), left:=True))
            ApplyPairedBlocks(parsed, ">>", Sub(s, e, cnt) ShiftDataRange(s, e, If(cnt > 0, cnt, 2), left:=False))
            ApplyPairedBlocks(parsed, "((", Sub(s, e, cnt) ShiftColumnsRange(s, e, If(cnt > 0, cnt, 2), left:=True))
            ApplyPairedBlocks(parsed, "))", Sub(s, e, cnt) ShiftColumnsRange(s, e, If(cnt > 0, cnt, 2), left:=False))

            ' 3. Copy / Move + Destination (A, B, AK, BK, O, OO)
            If hasCopyOrMove AndAlso hasDest Then
                ExecuteCopyOrMove(parsed, topDestA)
            End If

            ' 4. Structural mutations (bottom-to-top to preserve earlier indices):
            '    Repeat (R/RR), Delete (D/DD), Insert (I/TE), Split (TS), Flow (TF)
            ' Collect deletes
            Dim deleteIndices As New HashSet(Of Integer)()
            For Each p In parsed.Where(Function(x) x.Command = "D")
                For k = p.LineIndex To Math.Min(Lines.Count - 1, p.LineIndex + p.Count - 1)
                    deleteIndices.Add(k)
                Next
            Next
            ApplyPairedBlocks(parsed, "DD", Sub(s, e, cnt)
                                                For k = s To e : deleteIndices.Add(k) : Next
                                            End Sub)

            ' Repeat blocks (RR)
            Dim rrPairs = GetPairedBlocks(parsed, "RR")
            For i = rrPairs.Count - 1 To 0 Step -1
                Dim pair = rrPairs(i)
                Dim slice = Lines.GetRange(pair.StartIdx, pair.EndIdx - pair.StartIdx + 1)
                Dim insertAt = pair.EndIdx + 1
                For rep = 1 To Math.Max(1, pair.Count)
                    For Each ln In slice
                        Dim copy = ln.Clone()
                        Lines.Insert(insertAt, copy)
                        insertAt += 1
                    Next
                Next
                IsModified = True
            Next

            ' Single-line structural commands processed bottom-to-top
            Dim structural = parsed.Where(Function(p) {"R", "I", "TE", "TS", "TF"}.Contains(p.Command)) _
                                   .OrderByDescending(Function(p) p.LineIndex).ToList()
            For Each p In structural
                If p.LineIndex < 0 OrElse p.LineIndex >= Lines.Count Then Continue For
                Select Case p.Command
                    Case "R"
                        Dim src = Lines(p.LineIndex)
                        For rep = 1 To p.Count
                            Dim copy = src.Clone()
                            Lines.Insert(p.LineIndex + 1, copy)
                        Next
                        IsModified = True

                    Case "I", "TE"
                        Dim insertCount = If(p.Command = "TE" AndAlso Not p.HasExplicitCount, 10, p.Count)
                        For k = 1 To insertCount
                            Dim blank As New EditLine(Profile.MaskText) With {.IsInsertedBlank = True}
                            Lines.Insert(p.LineIndex + k, blank)
                        Next
                        CursorLineIndex = p.LineIndex + 1
                        CursorColumn = Math.Max(1, Profile.LeftBound)
                        IsModified = True

                    Case "TS"
                        Dim ln = Lines(p.LineIndex)
                        Dim splitPos = Math.Max(0, Math.Min(CursorColumn - 1, ln.Text.Length))
                        Dim leftPart = ln.Text.Substring(0, splitPos)
                        Dim rightPart = ln.Text.Substring(splitPos)
                        ln.Text = leftPart
                        For k = 1 To p.Count - 1
                            Lines.Insert(p.LineIndex + k, New EditLine(Profile.MaskText) With {.IsInsertedBlank = True})
                        Next
                        Lines.Insert(p.LineIndex + p.Count, New EditLine(rightPart))
                        IsModified = True

                    Case "TF"
                        ApplyTextFlow(p.LineIndex, If(p.HasExplicitCount, p.Count, 0))
                End Select
            Next

            ' Apply deletes bottom-to-top
            If deleteIndices.Count > 0 Then
                For Each idx In deleteIndices.OrderByDescending(Function(x) x)
                    If idx >= 0 AndAlso idx < Lines.Count Then
                        Lines.RemoveAt(idx)
                    End If
                Next
                If Lines.Count = 0 Then
                    Lines.Add(New EditLine(String.Empty))
                End If
                IsModified = True
            End If

            ' Top-of-data insert
            If topInsertCount > 0 Then
                For k = 0 To topInsertCount - 1
                    Lines.Insert(0, New EditLine(Profile.MaskText) With {.IsInsertedBlank = True})
                Next
                CursorLineIndex = 0
                CursorColumn = Math.Max(1, Profile.LeftBound)
                IsModified = True
            End If

            ' Collapse any previously inserted untouched blank lines (except freshly inserted ones)
            If Not parsed.Any(Function(p) p.Command = "I" OrElse p.Command = "TE") AndAlso topInsertCount = 0 Then
                CollapseUntouchedInsertedLines()
            End If

            Return CommandResult.Ok()
        End Function

        Private Function ParseSingleLineCommand(lineIndex As Integer, raw As String) As ParsedLineCmd
            Dim u = raw.Trim().ToUpperInvariant()
            If String.IsNullOrEmpty(u) Then Return Nothing

            ' Exact keyword commands
            If {"COLS", "BNDS", "BOUNDS", "MASK", "TABS", "AK", "BK"}.Contains(u) Then
                Return New ParsedLineCmd() With {.LineIndex = lineIndex, .Command = u, .Raw = raw}
            End If

            ' Block commands with optional count: DD, CC, MM, RRn, XX, <<n, >>n, ((n, ))n, UCC, LCC, OO, HXX
            Dim mBlock = Regex.Match(u, "^(DD|CC|MM|RR|XX|<<|>>|\(\(|\)\)|UCC|LCC|OO|HXX)(\d*)$")
            If mBlock.Success Then
                Dim hasCnt = Not String.IsNullOrEmpty(mBlock.Groups(2).Value)
                Dim cnt = If(hasCnt, Integer.Parse(mBlock.Groups(2).Value), 0)
                Return New ParsedLineCmd() With {
                    .LineIndex = lineIndex,
                    .Command = mBlock.Groups(1).Value,
                    .Count = cnt,
                    .HasExplicitCount = hasCnt,
                    .IsBlock = True,
                    .Raw = raw
                }
            End If

            ' Single / counted commands: I, D, C, M, R, A, B, O, X, UC, LC, HX, TS, TF, TE, <, >, (, )
            Dim mSingle = Regex.Match(u, "^(UC|LC|HX|TS|TF|TE|[IDCMRABOX<>()])(\d*)$")
            If mSingle.Success Then
                Dim hasCnt = Not String.IsNullOrEmpty(mSingle.Groups(2).Value)
                Dim cnt = If(hasCnt, Math.Max(1, Integer.Parse(mSingle.Groups(2).Value)), 1)
                Return New ParsedLineCmd() With {
                    .LineIndex = lineIndex,
                    .Command = mSingle.Groups(1).Value,
                    .Count = cnt,
                    .HasExplicitCount = hasCnt,
                    .IsBlock = False,
                    .Raw = raw
                }
            End If

            Return Nothing
        End Function

        Private Structure BlockRange
            Public StartIdx As Integer
            Public EndIdx As Integer
            Public Count As Integer
        End Structure

        Private Function GetPairedBlocks(parsed As List(Of ParsedLineCmd), blockCmd As String) As List(Of BlockRange)
            Dim list = parsed.Where(Function(p) p.IsBlock AndAlso p.Command = blockCmd).OrderBy(Function(p) p.LineIndex).ToList()
            Dim res As New List(Of BlockRange)()
            For i = 0 To list.Count - 2 Step 2
                Dim cnt = If(list(i).HasExplicitCount, list(i).Count, list(i + 1).Count)
                res.Add(New BlockRange() With {.StartIdx = list(i).LineIndex, .EndIdx = list(i + 1).LineIndex, .Count = cnt})
            Next
            Return res
        End Function

        Private Sub ApplyPairedBlocks(parsed As List(Of ParsedLineCmd), blockCmd As String, action As Action(Of Integer, Integer, Integer))
            For Each blk In GetPairedBlocks(parsed, blockCmd)
                action(blk.StartIdx, blk.EndIdx, blk.Count)
            Next
        End Sub

        Private Sub ExecuteCopyOrMove(parsed As List(Of ParsedLineCmd), topDestA As Boolean)
            Dim sourceIndices As New List(Of Integer)()
            Dim isMove As Boolean = False

            For Each p In parsed
                If p.Command = "C" OrElse p.Command = "M" Then
                    If p.Command = "M" Then isMove = True
                    For k = p.LineIndex To Math.Min(Lines.Count - 1, p.LineIndex + p.Count - 1)
                        sourceIndices.Add(k)
                    Next
                End If
            Next
            For Each blk In GetPairedBlocks(parsed, "CC")
                For k = blk.StartIdx To blk.EndIdx : sourceIndices.Add(k) : Next
            Next
            For Each blk In GetPairedBlocks(parsed, "MM")
                isMove = True
                For k = blk.StartIdx To blk.EndIdx : sourceIndices.Add(k) : Next
            Next

            Dim copiedLines = sourceIndices.Select(Function(idx) Lines(idx).Clone()).ToList()
            Dim dests = parsed.Where(Function(p) {"A", "B", "AK", "BK", "O", "OO"}.Contains(p.Command)).ToList()

            ' Handle Overlay (O / OO) first
            Dim overlayTargetIndices As New List(Of Integer)()
            For Each d In dests.Where(Function(x) x.Command = "O")
                For k = d.LineIndex To Math.Min(Lines.Count - 1, d.LineIndex + d.Count - 1)
                    overlayTargetIndices.Add(k)
                Next
            Next
            For Each blk In GetPairedBlocks(parsed, "OO")
                For k = blk.StartIdx To blk.EndIdx : overlayTargetIndices.Add(k) : Next
            Next

            If overlayTargetIndices.Count > 0 Then
                For i = 0 To Math.Min(copiedLines.Count, overlayTargetIndices.Count) - 1
                    Dim targetLine = Lines(overlayTargetIndices(i))
                    Dim srcText = copiedLines(i).Text
                    Dim maxLen = Math.Max(targetLine.Text.Length, srcText.Length)
                    Dim tChars = targetLine.Text.PadRight(maxLen, " "c).ToCharArray()
                    For c = 0 To srcText.Length - 1
                        If tChars(c) = " "c AndAlso srcText(c) <> " "c Then
                            tChars(c) = srcText(c)
                        End If
                    Next
                    targetLine.Text = New String(tChars).TrimEnd(" "c)
                Next
                IsModified = True
            End If

            ' Handle A / B / AK / BK insertions (record target line references before deleting move sources)
            Dim targetRefs As New List(Of Tuple(Of EditLine, Boolean, Integer))() ' (refLine, isAfter, repeatCount)
            For Each d In dests.Where(Function(x) {"A", "B", "AK", "BK"}.Contains(x.Command))
                Dim isAfter = (d.Command = "A" OrElse d.Command = "AK")
                targetRefs.Add(Tuple.Create(Lines(d.LineIndex), isAfter, Math.Max(1, d.Count)))
            Next

            If isMove Then
                For Each idx In sourceIndices.Distinct().OrderByDescending(Function(x) x)
                    Lines.RemoveAt(idx)
                Next
            End If

            If topDestA Then
                Dim pos = 0
                For Each ln In copiedLines
                    Dim clone = ln.Clone()
                    Lines.Insert(pos, clone)
                    pos += 1
                Next
                IsModified = True
            End If

            For Each t In targetRefs
                Dim refIdx = Lines.IndexOf(t.Item1)
                If refIdx < 0 Then Continue For
                Dim insertAt = If(t.Item2, refIdx + 1, refIdx)
                For rep = 1 To t.Item3
                    For Each ln In copiedLines
                        Dim clone = ln.Clone()
                        Lines.Insert(insertAt, clone)
                        insertAt += 1
                    Next
                Next
                IsModified = True
            Next

            If Lines.Count = 0 Then Lines.Add(New EditLine(String.Empty))
        End Sub

        Private Sub TransformCaseRange(startIdx As Integer, endIdx As Integer, toUpper As Boolean)
            Dim s = Math.Max(0, startIdx)
            Dim e = Math.Min(Lines.Count - 1, endIdx)
            For i = s To e
                Dim txt = Lines(i).Text
                Dim lb = Math.Max(0, Profile.LeftBound - 1)
                Dim rb = Math.Min(txt.Length, Profile.EffectiveRightBound(txt.Length))
                If lb < rb Then
                    Dim mid = txt.Substring(lb, rb - lb)
                    mid = If(toUpper, mid.ToUpperInvariant(), mid.ToLowerInvariant())
                    Lines(i).Text = txt.Substring(0, lb) & mid & txt.Substring(rb)
                    IsModified = True
                End If
            Next
        End Sub

        Private Sub ShiftDataRange(startIdx As Integer, endIdx As Integer, amount As Integer, left As Boolean)
            Dim s = Math.Max(0, startIdx)
            Dim e = Math.Min(Lines.Count - 1, endIdx)
            For i = s To e
                Dim txt = Lines(i).Text
                Dim lb = Math.Max(0, Profile.LeftBound - 1)
                Dim rb = If(Profile.RightBound > 0, Math.Min(txt.Length, Profile.RightBound), txt.Length)
                If lb >= txt.Length AndAlso left Then Continue For

                Dim prefix = If(lb <= txt.Length, txt.Substring(0, lb), txt.PadRight(lb, " "c))
                Dim body = If(lb < txt.Length, txt.Substring(lb, Math.Max(0, rb - lb)), String.Empty)
                Dim suffix = If(rb < txt.Length, txt.Substring(rb), String.Empty)

                If left Then
                    ' Remove up to 'amount' leading spaces (data shift preserves non-blanks)
                    Dim removed = 0
                    While removed < amount AndAlso body.Length > 0 AndAlso body(0) = " "c
                        body = body.Substring(1)
                        removed += 1
                    End While
                Else
                    body = New String(" "c, amount) & body
                    If Profile.RightBound > 0 Then
                        Dim maxBody = Profile.RightBound - lb
                        If body.Length > maxBody Then
                            body = body.TrimEnd(" "c)
                            If body.Length > maxBody Then body = body.Substring(0, maxBody)
                        End If
                    End If
                End If

                Lines(i).Text = prefix & body & suffix
                IsModified = True
            Next
        End Sub

        Private Sub ShiftColumnsRange(startIdx As Integer, endIdx As Integer, amount As Integer, left As Boolean)
            Dim s = Math.Max(0, startIdx)
            Dim e = Math.Min(Lines.Count - 1, endIdx)
            For i = s To e
                Dim txt = Lines(i).Text
                Dim lb = Math.Max(0, Profile.LeftBound - 1)
                Dim rb = If(Profile.RightBound > 0, Math.Min(txt.Length, Profile.RightBound), txt.Length)
                If lb >= txt.Length AndAlso left Then Continue For

                Dim prefix = If(lb <= txt.Length, txt.Substring(0, lb), txt.PadRight(lb, " "c))
                Dim body = If(lb < txt.Length, txt.Substring(lb, Math.Max(0, rb - lb)), String.Empty)
                Dim suffix = If(rb < txt.Length, txt.Substring(rb), String.Empty)

                If left Then
                    body = If(amount < body.Length, body.Substring(amount), String.Empty)
                Else
                    body = New String(" "c, amount) & body
                    If Profile.RightBound > 0 Then
                        Dim maxBody = Profile.RightBound - lb
                        If body.Length > maxBody Then body = body.Substring(0, maxBody)
                    End If
                End If

                Lines(i).Text = prefix & body & suffix
                IsModified = True
            Next
        End Sub

        Private Sub ApplyTextFlow(startIdx As Integer, explicitRightCol As Integer)
            Dim rightCol = If(explicitRightCol > 0, explicitRightCol, If(Profile.RightBound > 0, Profile.RightBound, 72))
            Dim leftCol = Math.Max(1, Profile.LeftBound)
            Dim maxWidth = Math.Max(10, rightCol - leftCol + 1)

            ' Gather paragraph lines until blank line or end
            Dim endIdx = startIdx
            Dim words As New List(Of String)()
            While endIdx < Lines.Count AndAlso Not String.IsNullOrWhiteSpace(Lines(endIdx).Text)
                words.AddRange(Lines(endIdx).Text.Trim().Split({" "c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries))
                endIdx += 1
            End While
            If words.Count = 0 Then Return

            Dim flowed As New List(Of String)()
            Dim cur As New StringBuilder()
            Dim indent = New String(" "c, leftCol - 1)

            For Each w In words
                If cur.Length = 0 Then
                    cur.Append(w)
                ElseIf cur.Length + 1 + w.Length <= maxWidth Then
                    cur.Append(" "c).Append(w)
                Else
                    flowed.Add(indent & cur.ToString())
                    cur.Clear()
                    cur.Append(w)
                End If
            Next
            If cur.Length > 0 Then flowed.Add(indent & cur.ToString())

            Lines.RemoveRange(startIdx, endIdx - startIdx)
            For i = 0 To flowed.Count - 1
                Lines.Insert(startIdx + i, New EditLine(flowed(i)))
            Next
            IsModified = True
        End Sub
    End Class
End Namespace
