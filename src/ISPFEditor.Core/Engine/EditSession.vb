Imports System.IO
Imports System.Text
Imports ISPFEditor.Core.EncodingSupport
Imports ISPFEditor.Core.Macros
Imports ISPFEditor.Core.Models
Imports ISPFEditor.Core.Search

Namespace Engine
    Public Partial Class EditSession
        Public Property FilePath As String = String.Empty
        Public Property Mode As EditMode = EditMode.Edit
        Public Property Profile As EditProfile = New EditProfile()
        Public Property FileEncoding As FileEncodingKind = FileEncodingKind.Utf8
        Public Property EbcdicDelimiter As EbcdicLineDelimiter = EbcdicLineDelimiter.Nel
        Public Property FixedLrecl As Integer = 0
        Public Property Lines As New List(Of EditLine)()
        Public Property IsModified As Boolean = False

        ''' <summary>0-based index of the top visible row in BuildDisplayRows().</summary>
        Public Property TopDisplayRow As Integer = 0
        ''' <summary>1-based leftmost visible data column.</summary>
        Public Property LeftColumn As Integer = 1
        ''' <summary>0-based line index of cursor in Lines (-1 if not on a data line).</summary>
        Public Property CursorLineIndex As Integer = 0
        ''' <summary>1-based column of cursor in data area.</summary>
        Public Property CursorColumn As Integer = 1

        Public Property CommandHistory As New List(Of String)()
        Private _historyIndex As Integer = -1

        Public Property UndoStack As New Stack(Of List(Of EditLine))()
        Public Property Clipboards As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)

        Public Property LastFindOptions As SearchOptions = Nothing
        Public Property LastChangeOptions As SearchOptions = Nothing
        Public Property HighlightedMatches As New Dictionary(Of Integer, List(Of MatchSpan))()

        Public Property MessageLines As New List(Of String)()
        Public Property LastShortMessage As String = String.Empty
        Public Property LastLongMessage As String = String.Empty

        Public ReadOnly Property MacroRunner As New MacroEngine()

        Public ReadOnly Property IsReadOnly As Boolean
            Get
                Return Mode = EditMode.Browse
            End Get
        End Property

        Public ReadOnly Property DisplayFileName As String
            Get
                If String.IsNullOrWhiteSpace(FilePath) Then Return "*NEW*"
                Return FilePath
            End Get
        End Property

        Public Sub New()
            Lines.Add(New EditLine(String.Empty))
        End Sub

        Public Const MaxFileSizeBytes As Long = 64L * 1024L * 1024L ' 64 MB safety limit

        Public Shared Function OpenFile(filePath As String,
                                        Optional mode As EditMode = EditMode.Edit,
                                        Optional forcedEncoding As FileEncodingKind? = Nothing,
                                        Optional fixedLrecl As Integer = 0) As EditSession
            Dim session As New EditSession() With {
                .FilePath = filePath,
                .Mode = mode
            }
            Dim profName = EditProfile.ProfileNameFromPath(filePath)
            session.Profile = EditProfile.LoadForName(profName)
            session.Lines.Clear()

            If Not String.IsNullOrWhiteSpace(filePath) AndAlso File.Exists(filePath) Then
                Dim fileLen = New FileInfo(filePath).Length
                If fileLen > MaxFileSizeBytes Then
                    Dim sizeMb = fileLen / (1024.0 * 1024.0)
                    Throw New InvalidOperationException($"File is too large ({sizeMb:0.1} MB). Maximum supported file size is {MaxFileSizeBytes \ (1024L * 1024L)} MB.")
                End If
                Dim rawBytes = File.ReadAllBytes(filePath)
                Dim enc As FileEncodingKind
                If forcedEncoding.HasValue Then
                    enc = forcedEncoding.Value
                ElseIf EbcdicCodec.LooksLikeEbcdic(rawBytes) Then
                    enc = FileEncodingKind.EbcdicCp1047
                Else
                    enc = FileEncodingKind.Utf8
                End If
                session.FileEncoding = enc

                If enc <> FileEncodingKind.Utf8 Then
                    Dim delim As EbcdicLineDelimiter
                    Dim detectedLrecl As Integer
                    Dim decodedLines = EbcdicCodec.DecodeFile(rawBytes, enc, fixedLrecl, delim, detectedLrecl)
                    session.EbcdicDelimiter = delim
                    session.FixedLrecl = detectedLrecl
                    For Each l In decodedLines
                        session.Lines.Add(New EditLine(l))
                    Next
                    Dim recNote = If(delim = EbcdicLineDelimiter.FixedRecord, $" LRECL={detectedLrecl}", "")
                    session.LastShortMessage = $"{session.Lines.Count} line(s) [{EbcdicCodec.FormatEncodingLabel(enc)}{recNote}]"
                Else
                    Dim raw = Encoding.UTF8.GetString(rawBytes)
                    session.Profile.UseCrLf = raw.Contains(vbCrLf)
                    Dim normalized = raw.Replace(vbCrLf, vbLf)
                    Dim splitLines = normalized.Split(ControlChars.Lf)
                    Dim count = splitLines.Length
                    If count > 0 AndAlso splitLines(count - 1) = String.Empty AndAlso raw.Length > 0 Then
                        count -= 1
                    End If
                    For i = 0 To count - 1
                        session.Lines.Add(New EditLine(splitLines(i)))
                    Next
                    If session.Lines.Count = 0 Then
                        session.Lines.Add(New EditLine(String.Empty))
                    End If
                    session.LastShortMessage = $"{session.Lines.Count} line(s) loaded"
                End If
            Else
                If forcedEncoding.HasValue Then
                    session.FileEncoding = forcedEncoding.Value
                    If fixedLrecl > 0 Then
                        session.EbcdicDelimiter = EbcdicLineDelimiter.FixedRecord
                        session.FixedLrecl = fixedLrecl
                    End If
                End If
                session.Lines.Add(New EditLine(String.Empty))
                session.LastShortMessage = If(session.FileEncoding <> FileEncodingKind.Utf8, $"New file [{EbcdicCodec.FormatEncodingLabel(session.FileEncoding)}]", "New file")
            End If

            session.IsModified = False
            session.TopDisplayRow = 0
            session.LeftColumn = 1
            session.CursorLineIndex = 0
            session.CursorColumn = 1
            Return session
        End Function

        Public Function SaveFile(Optional targetPath As String = Nothing) As CommandResult
            If Mode = EditMode.Browse Then
                Return CommandResult.Err("Browse mode", "SAVE is not allowed in BROWSE mode.")
            End If
            If Mode = EditMode.View AndAlso String.IsNullOrWhiteSpace(targetPath) Then
                Return CommandResult.Err("View mode", "SAVE is disabled in VIEW mode; use REPLACE or CREATE to save to a file.")
            End If

            Dim dest = If(String.IsNullOrWhiteSpace(targetPath), FilePath, targetPath)
            If String.IsNullOrWhiteSpace(dest) Then
                Return CommandResult.Err("No file name", "Specify a file name (e.g. REPLACE filename) to save.")
            End If

            Try
                Dim dir = Path.GetDirectoryName(dest)
                If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then
                    Directory.CreateDirectory(dir)
                End If

                CollapseUntouchedInsertedLines()

                If Profile.AutoNum AndAlso Profile.NumberMode Then
                    RenumberLines()
                End If

                If FileEncoding <> FileEncodingKind.Utf8 Then
                    Dim outLines = Lines.Select(Function(l) If(Profile.Preserve OrElse EbcdicDelimiter = EbcdicLineDelimiter.FixedRecord, l.Text, l.Text.TrimEnd(" "c)))
                    Dim outBytes = EbcdicCodec.EncodeFile(outLines, FileEncoding, EbcdicDelimiter, FixedLrecl)
                    File.WriteAllBytes(dest, outBytes)
                Else
                    Dim eol = If(Profile.UseCrLf, vbCrLf, vbLf)
                    Dim sb As New StringBuilder()
                    For i = 0 To Lines.Count - 1
                        Dim txt = Lines(i).Text
                        If Not Profile.Preserve Then
                            txt = txt.TrimEnd(" "c)
                        End If
                        sb.Append(txt)
                        sb.Append(eol)
                    Next
                    File.WriteAllText(dest, sb.ToString(), New UTF8Encoding(encoderShouldEmitUTF8Identifier:=False))
                End If
                If String.IsNullOrWhiteSpace(targetPath) Then
                    IsModified = False
                    Profile.SaveToStore()
                End If
                Dim encTag = If(FileEncoding <> FileEncodingKind.Utf8, $" [{EbcdicCodec.FormatEncodingLabel(FileEncoding)}]", "")
                Dim msg = $"Data saved ({Lines.Count} lines){encTag}"
                SetMessage(msg, $"Saved {Lines.Count} lines to {dest}{encTag}")
                Return CommandResult.Ok(msg, $"Saved {Lines.Count} lines to {dest}{encTag}")
            Catch ex As Exception
                Dim err = $"Save failed: {ex.Message}"
                SetMessage("Save failed", err)
                Return CommandResult.Err("Save failed", err, 20)
            End Try
        End Function

        Public Sub SetMessage(shortMsg As String, Optional longMsg As String = "")
            LastShortMessage = If(shortMsg, String.Empty)
            LastLongMessage = If(String.IsNullOrEmpty(longMsg), LastShortMessage, longMsg)
        End Sub

        Public Sub PushUndo()
            Dim snapshot As New List(Of EditLine)(Lines.Count)
            For Each ln In Lines
                snapshot.Add(ln.Clone())
            Next
            UndoStack.Push(snapshot)
            ' Cap undo depth at 100 transactions to keep memory bounded
            If UndoStack.Count > 100 Then
                Dim arr = UndoStack.ToArray()
                UndoStack.Clear()
                For i = 99 To 0 Step -1
                    UndoStack.Push(arr(i))
                Next
            End If
        End Sub

        Public Function Undo() As CommandResult
            If UndoStack.Count = 0 Then
                Return CommandResult.Warn("Nothing to undo", "No previous edit transactions are available to undo.")
            End If
            Lines = UndoStack.Pop()
            If Lines.Count = 0 Then
                Lines.Add(New EditLine(String.Empty))
            End If
            IsModified = True
            HighlightedMatches.Clear()
            Return CommandResult.Ok("Undo complete", "Reverted the previous edit operation.")
        End Function

        Public Sub RecordCommandHistory(cmd As String)
            If String.IsNullOrWhiteSpace(cmd) Then Return
            If CommandHistory.Count = 0 OrElse Not String.Equals(CommandHistory(CommandHistory.Count - 1), cmd, StringComparison.Ordinal) Then
                CommandHistory.Add(cmd)
            End If
            _historyIndex = CommandHistory.Count
        End Sub

        Public Function RetrievePreviousCommand() As String
            If CommandHistory.Count = 0 Then Return String.Empty
            If _historyIndex <= 0 Then
                _historyIndex = CommandHistory.Count - 1
            Else
                _historyIndex -= 1
            End If
            Return CommandHistory(_historyIndex)
        End Function

        Public Function ResolveLabel(label As String) As Integer
            If String.IsNullOrWhiteSpace(label) Then Return -1
            Dim upper = label.Trim().ToUpperInvariant()
            Select Case upper
                Case ".ZFIRST", ".ZF"
                    Return If(Lines.Count > 0, 0, -1)
                Case ".ZLAST", ".ZL"
                    Return If(Lines.Count > 0, Lines.Count - 1, -1)
                Case ".ZCSR"
                    Return Math.Max(0, Math.Min(CursorLineIndex, Lines.Count - 1))
                Case Else
                    For i = 0 To Lines.Count - 1
                        If String.Equals(Lines(i).Label, upper, StringComparison.OrdinalIgnoreCase) Then
                            Return i
                        End If
                    Next
                    Return -1
            End Select
        End Function

        Public Sub CollapseUntouchedInsertedLines()
            For i = Lines.Count - 1 To 0 Step -1
                If Lines(i).IsInsertedBlank Then
                    Dim untouched = String.IsNullOrWhiteSpace(Lines(i).Text) OrElse
                                    (Not String.IsNullOrEmpty(Profile.MaskText) AndAlso Lines(i).Text = Profile.MaskText)
                    If untouched AndAlso Lines.Count > 1 Then
                        Lines.RemoveAt(i)
                    Else
                        Lines(i).IsInsertedBlank = False
                    End If
                End If
            Next
        End Sub

        ''' <summary>
        ''' Implements authentic ISPF continuous insert mode on Enter:
        ''' - Untouched/blank inserted ('''''') lines are collapsed and exit insert mode.
        ''' - If text was typed into an inserted line (and no primary command was entered),
        '''   that line is finalized and a new '''''' line is automatically opened below it.
        ''' </summary>
        Public Function FinalizeAndContinueInsertMode(hasPrimaryCommand As Boolean) As Boolean
            Dim anyInserted = Lines.Any(Function(l) l.IsInsertedBlank)
            If Not anyInserted Then Return False

            Dim lastTypedLine As EditLine = Nothing
            For Each ln In Lines
                If ln.IsInsertedBlank Then
                    Dim untouched = String.IsNullOrWhiteSpace(ln.Text) OrElse
                                    (Not String.IsNullOrEmpty(Profile.MaskText) AndAlso ln.Text = Profile.MaskText)
                    If Not untouched Then
                        lastTypedLine = ln
                    End If
                End If
            Next

            ' Collapse untouched blank inserted lines and finalize typed ones
            For i = Lines.Count - 1 To 0 Step -1
                If Lines(i).IsInsertedBlank Then
                    Dim untouched = String.IsNullOrWhiteSpace(Lines(i).Text) OrElse
                                    (Not String.IsNullOrEmpty(Profile.MaskText) AndAlso Lines(i).Text = Profile.MaskText)
                    If untouched AndAlso Lines.Count > 1 Then
                        Lines.RemoveAt(i)
                    Else
                        Lines(i).IsInsertedBlank = False
                    End If
                End If
            Next

            ' If the user typed text on an inserted line and did not run a primary command,
            ' automatically open another '''''' line right below it (ISPF continuous insert!)
            If lastTypedLine IsNot Nothing AndAlso Not hasPrimaryCommand Then
                Dim typedIdx = Lines.IndexOf(lastTypedLine)
                If typedIdx >= 0 Then
                    Dim nextBlank As New EditLine(Profile.MaskText) With {.IsInsertedBlank = True}
                    Lines.Insert(typedIdx + 1, nextBlank)
                    CursorLineIndex = typedIdx + 1
                    CursorColumn = Math.Max(1, Profile.LeftBound)
                    Return True
                End If
            End If

            CursorLineIndex = Math.Max(0, Math.Min(CursorLineIndex, Lines.Count - 1))
            Return False
        End Function

        Public Sub UpdateLineText(lineIndex As Integer, newText As String, Optional recordUndo As Boolean = False)
            If IsReadOnly OrElse lineIndex < 0 OrElse lineIndex >= Lines.Count Then Return
            Dim textToSet = If(newText, String.Empty)
            If Profile.Caps Then
                textToSet = textToSet.ToUpperInvariant()
            End If
            If Lines(lineIndex).Text = textToSet Then Return
            If recordUndo Then PushUndo()
            Lines(lineIndex).Text = textToSet
            Lines(lineIndex).IsInsertedBlank = False
            IsModified = True
        End Sub

        Public Sub EditCharAt(lineIndex As Integer, col1 As Integer, ch As Char, insertMode As Boolean)
            If IsReadOnly OrElse lineIndex < 0 OrElse lineIndex >= Lines.Count OrElse col1 < 1 Then Return
            Dim c = If(Profile.Caps, Char.ToUpperInvariant(ch), ch)
            Dim line = Lines(lineIndex)
            Dim idx = col1 - 1
            Dim text = line.Text

            If idx > text.Length Then
                text = text.PadRight(idx, " "c)
            End If

            If insertMode Then
                text = text.Insert(idx, c.ToString())
            Else
                If idx < text.Length Then
                    text = text.Substring(0, idx) & c & text.Substring(idx + 1)
                Else
                    text = text & c
                End If
            End If

            line.Text = text
            IsModified = True
        End Sub

        Public Sub DeleteCharAt(lineIndex As Integer, col1 As Integer)
            If IsReadOnly OrElse lineIndex < 0 OrElse lineIndex >= Lines.Count OrElse col1 < 1 Then Return
            Dim line = Lines(lineIndex)
            Dim idx = col1 - 1
            If idx < line.Text.Length Then
                line.Text = line.Text.Remove(idx, 1)
                IsModified = True
            End If
        End Sub

        Public Function EditHexNibble(lineIndex As Integer, col1 As Integer, isUpperNibble As Boolean, hexChar As Char) As Boolean
            If IsReadOnly OrElse lineIndex < 0 OrElse lineIndex >= Lines.Count OrElse col1 < 1 Then Return False
            Dim nibbleVal As Integer
            Dim upper = Char.ToUpperInvariant(hexChar)
            If upper >= "0"c AndAlso upper <= "9"c Then
                nibbleVal = AscW(upper) - AscW("0"c)
            ElseIf upper >= "A"c AndAlso upper <= "F"c Then
                nibbleVal = 10 + (AscW(upper) - AscW("A"c))
            Else
                Return False
            End If

            Dim line = Lines(lineIndex)
            Dim idx = col1 - 1
            Dim text = line.Text
            If idx >= text.Length Then
                text = text.PadRight(idx + 1, " "c)
            End If

            Dim curByte As Integer = If(FileEncoding <> FileEncodingKind.Utf8,
                                        CInt(EbcdicCodec.CharToByte(text(idx), FileEncoding)),
                                        AscW(text(idx)) And &HFF)
            Dim newByte = CByte(If(isUpperNibble, (nibbleVal << 4) Or (curByte And &HF), (curByte And &HF0) Or nibbleVal))
            Dim newChar = If(FileEncoding <> FileEncodingKind.Utf8,
                             EbcdicCodec.ByteToChar(newByte, FileEncoding),
                             ChrW(newByte))
            line.Text = text.Substring(0, idx) & newChar & text.Substring(idx + 1)
            line.IsInsertedBlank = False
            IsModified = True
            Return True
        End Function

        Public Function BuildColsRuler(leftCol As Integer, width As Integer) As String
            Dim sb As New StringBuilder(width)
            For offset = 0 To width - 1
                Dim col = leftCol + offset
                If col Mod 10 = 0 Then
                    Dim tens = (col \ 10) Mod 10
                    sb.Append(tens.ToString())
                ElseIf col Mod 5 = 0 Then
                    sb.Append("+"c)
                Else
                    sb.Append("-"c)
                End If
            Next
            Return sb.ToString()
        End Function

        Public Function BuildBoundsLine(leftCol As Integer, width As Integer) As String
            Dim chars(width - 1) As Char
            For i = 0 To width - 1
                chars(i) = " "c
            Next
            Dim lbPos = Profile.LeftBound - leftCol
            If lbPos >= 0 AndAlso lbPos < width Then
                chars(lbPos) = "<"c
            End If
            If Profile.RightBound > 0 Then
                Dim rbPos = Profile.RightBound - leftCol
                If rbPos >= 0 AndAlso rbPos < width Then
                    chars(rbPos) = ">"c
                End If
            End If
            Return New String(chars)
        End Function

        Public Function BuildDisplayRows(dataWidth As Integer) As List(Of DisplayRow)
            Dim rows As New List(Of DisplayRow)()
            Dim w = Math.Max(20, dataWidth)

            ' Top of Data banner
            rows.Add(New DisplayRow() With {
                .Kind = DisplayRowKind.TopOfData,
                .PrefixText = "******",
                .DataText = CenterBanner(" Top of Data ", w, "*"c)
            })

            If Profile.ProfileVisible Then
                Dim encDesc = If(FileEncoding = FileEncodingKind.Utf8, "VARIABLE - UTF8",
                              If(EbcdicDelimiter = EbcdicLineDelimiter.FixedRecord,
                                 $"FIXED {FixedLrecl} - {EbcdicCodec.FormatEncodingLabel(FileEncoding)}",
                                 $"VARIABLE - {EbcdicCodec.FormatEncodingLabel(FileEncoding)}"))
                rows.Add(New DisplayRow() With {
                    .Kind = DisplayRowKind.ProfileLine,
                    .PrefixText = "=PROF>",
                    .DataText = Profile.FormatProfileLine().Replace("VARIABLE - UTF8", encDesc)
                })
            End If

            If Profile.ColsVisible Then
                rows.Add(New DisplayRow() With {
                    .Kind = DisplayRowKind.ColsLine,
                    .PrefixText = "=COLS>",
                    .DataText = BuildColsRuler(LeftColumn, w)
                })
            End If

            If Profile.BoundsVisible Then
                rows.Add(New DisplayRow() With {
                    .Kind = DisplayRowKind.BoundsLine,
                    .PrefixText = "=BNDS>",
                    .DataText = BuildBoundsLine(LeftColumn, w)
                })
            End If

            If Profile.TabsVisible Then
                rows.Add(New DisplayRow() With {
                    .Kind = DisplayRowKind.TabsLine,
                    .PrefixText = "=TABS>",
                    .DataText = Profile.TabsLine
                })
            End If

            If Profile.MaskVisible Then
                rows.Add(New DisplayRow() With {
                    .Kind = DisplayRowKind.MaskLine,
                    .PrefixText = "=MASK>",
                    .DataText = Profile.MaskText
                })
            End If

            For Each msg In MessageLines
                rows.Add(New DisplayRow() With {
                    .Kind = DisplayRowKind.MessageLine,
                    .PrefixText = "==MSG>",
                    .DataText = msg
                })
            Next

            Dim i As Integer = 0
            While i < Lines.Count
                If Lines(i).IsExcluded Then
                    Dim startEx = i
                    While i < Lines.Count AndAlso Lines(i).IsExcluded
                        i += 1
                    End While
                    Dim exCount = i - startEx
                    If Not Profile.HideExcluded Then
                        rows.Add(New DisplayRow() With {
                            .Kind = DisplayRowKind.ExcludedPlaceholder,
                            .PrefixText = "- - - ",
                            .DataText = $"-  -  -  -  -  -  -  -  -  -  -  -  {exCount} Line(s) not Displayed",
                            .ExcludedStartIndex = startEx,
                            .ExcludedCount = exCount
                        })
                    End If
                Else
                    Dim ln = Lines(i)
                    Dim prefix As String
                    If Not String.IsNullOrEmpty(ln.PendingLineCommand) Then
                        prefix = ln.PendingLineCommand.PadRight(6).Substring(0, 6)
                    ElseIf ln.IsError Then
                        prefix = "==ERR>"
                    ElseIf ln.IsInsertedBlank Then
                        prefix = "''''''"
                    ElseIf Not String.IsNullOrEmpty(ln.Label) Then
                        prefix = ln.Label.PadRight(6).Substring(0, 6)
                    ElseIf ln.IsChanged Then
                        prefix = "==CHG>"
                    Else
                        prefix = (i + 1).ToString("D6")
                    End If

                    rows.Add(New DisplayRow() With {
                        .Kind = DisplayRowKind.DataLine,
                        .PrefixText = prefix,
                        .DataText = ln.Text,
                        .LineIndex = i,
                        .IsChanged = ln.IsChanged,
                        .IsError = ln.IsError,
                        .HasLabel = Not String.IsNullOrEmpty(ln.Label)
                    })

                    If Profile.HexMode OrElse ln.IsHexExpanded Then
                        Dim upperSb As New StringBuilder(ln.Text.Length)
                        Dim lowerSb As New StringBuilder(ln.Text.Length)
                        For Each ch In ln.Text
                            Dim b As Integer = If(FileEncoding <> FileEncodingKind.Utf8,
                                                  CInt(EbcdicCodec.CharToByte(ch, FileEncoding)),
                                                  AscW(ch) And &HFF)
                            upperSb.Append(((b >> 4) And &HF).ToString("X"))
                            lowerSb.Append((b And &HF).ToString("X"))
                        Next
                        rows.Add(New DisplayRow() With {
                            .Kind = DisplayRowKind.HexUpperLine,
                            .PrefixText = "      ",
                            .DataText = upperSb.ToString(),
                            .LineIndex = i
                        })
                        rows.Add(New DisplayRow() With {
                            .Kind = DisplayRowKind.HexLowerLine,
                            .PrefixText = "      ",
                            .DataText = lowerSb.ToString(),
                            .LineIndex = i
                        })
                    End If

                    i += 1
                End If
            End While

            ' Bottom of Data banner
            rows.Add(New DisplayRow() With {
                .Kind = DisplayRowKind.BottomOfData,
                .PrefixText = "******",
                .DataText = CenterBanner(" Bottom of Data ", w, "*"c)
            })

            Return rows
        End Function

        Public Function ComputeScrollDelta(amountToken As String, pageSize As Integer, Optional cursorOffsetInViewport As Integer = -1) As Integer
            Dim tok = If(String.IsNullOrWhiteSpace(amountToken), Profile.ScrollAmount, amountToken).Trim().ToUpperInvariant()
            Dim num As Integer
            If Integer.TryParse(tok, num) AndAlso num > 0 Then
                Return num
            End If

            Select Case tok
                Case "M", "MAX"
                    Return Integer.MaxValue \ 4
                Case "P", "PAGE"
                    Return Math.Max(1, pageSize)
                Case "H", "HALF"
                    Return Math.Max(1, pageSize \ 2)
                Case "D", "DATA"
                    Return Math.Max(1, pageSize - 1)
                Case "C", "CSR"
                    If cursorOffsetInViewport > 0 AndAlso cursorOffsetInViewport < pageSize Then
                        Return cursorOffsetInViewport
                    End If
                    Return Math.Max(1, pageSize)
                Case Else
                    Return Math.Max(1, pageSize)
            End Select
        End Function

        Private Function CenterBanner(title As String, width As Integer, fillChar As Char) As String
            If width <= title.Length Then Return title.Substring(0, width)
            Dim padTotal = width - title.Length
            Dim leftPad = padTotal \ 2
            Dim rightPad = padTotal - leftPad
            Return New String(fillChar, leftPad) & title & New String(fillChar, rightPad)
        End Function

        Public Sub RenumberLines()
            For i = 0 To Lines.Count - 1
                Dim seq = ((i + 1) * 100).ToString("D8")
                Dim txt = Lines(i).Text
                If txt.Length < 72 Then
                    txt = txt.PadRight(72, " "c)
                ElseIf txt.Length > 72 Then
                    txt = txt.Substring(0, 72)
                End If
                Lines(i).Text = txt & seq
            Next
            IsModified = True
        End Sub

        Public Sub UnnumberLines()
            For i = 0 To Lines.Count - 1
                Dim txt = Lines(i).Text
                If txt.Length >= 80 Then
                    Dim tail = txt.Substring(72, 8)
                    If tail.All(AddressOf Char.IsDigit) Then
                        Lines(i).Text = txt.Substring(0, 72).TrimEnd(" "c)
                    End If
                End If
            Next
            Profile.NumberMode = False
            Profile.AutoNum = False
            IsModified = True
        End Sub
    End Class
End Namespace
